using FluentIcons.Common;
using k8s.Models;
using KubeUI.Controls.Docking;
using KubeUI.Features.Resources.Common;
using KubeUI.Features.Resources.List;
using KubeUI.Kubernetes;

namespace KubeUI.Features.Resources.CustomResourceDefinition;

public sealed partial class V1CustomResourceDefinitionConfig : ResourceConfig<V1CustomResourceDefinition>
{
    public override bool SeedOnConnect => true;
    public V1CustomResourceDefinitionConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override int Order => 13;

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(
        NavigationSections.CustomResourcesId,
        name: ResourcesLanguageManager.Instance.V1CustomResourceDefinitionConfig_NavigationName.CurrentValue()!,
        order: -1);

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            new ResourceListColumn<V1CustomResourceDefinition, string>()
            {
                Key = "name",
                Name = ResourcesLanguageManager.Instance.V1CustomResourceDefinitionConfig_Resource.CurrentValue()!,
                Field = x => x.Spec.Names.Kind,
                Sort = SortDirection.Ascending,
                Width = new GridLength(2, GridUnitType.Star),
            },
            new ResourceListColumn<V1CustomResourceDefinition, string>()
            {
                Key = "group",
                Name = ResourcesLanguageManager.Instance.V1CustomResourceDefinitionConfig_Group.CurrentValue()!,
                Field = x => x.Spec.Group,
            },
            new ResourceListColumn<V1CustomResourceDefinition, string>()
            {
                Key = "version",
                Name = ResourcesLanguageManager.Instance.V1CustomResourceDefinitionConfig_Version.CurrentValue()!,
                Field = x =>
                {
                    var versions = x.Spec?.Versions;
                    var version = versions?.FirstOrDefault(item => item.Storage) ?? versions?.FirstOrDefault();
                    return version?.Name ?? string.Empty;
                },
            },
            new ResourceListColumn<V1CustomResourceDefinition, string>()
            {
                Key = "scope",
                Name = ResourcesLanguageManager.Instance.V1CustomResourceDefinitionConfig_Scope.CurrentValue()!,
                Field = x => x.Spec.Scope,
            },
            AgeColumn(),
        ];
    }

    public override Control[] Properties(V1CustomResourceDefinition resource) => [new PropertiesView()];

    protected override IEnumerable<MenuItemViewModel> CreateCustomMenuItems(IEnumerable<V1CustomResourceDefinition>? selectedItems)
    {
        var selectedItem = selectedItems?.FirstOrDefault();

        return [
            new()
            {
                Title = ResourcesLanguageManager.Instance.V1CustomResourceDefinitionConfig_MenuItem_ViewItems.CurrentValue()!,
                FluentIcon = Icon.AppsList,
                Command = ListCRDCommand,
                CommandParameter = selectedItem
            },
        ];
    }

    [RelayCommand(CanExecute = nameof(CanListCRD))]
    private void ListCRD(V1CustomResourceDefinition crd)
    {
        if (!crd.TryGetResourceKind(out var kind))
        {
            return;
        }
        if (!Cluster.Runtime.ModelCatalog.IsCustomResource(kind))
        {
            return;
        }

        var vm = ServiceProvider.GetRequiredService<ResourceListViewModel<GenericKubernetesObject>>();
        vm.InitializeResource(Cluster, kind);

        _factory.AddToDocuments(vm);
    }

    private bool CanListCRD(V1CustomResourceDefinition? crd)
    {
        if (crd == null || crd.Spec == null)
        {
            return false;
        }

        if (!crd.TryGetResourceKind(out var kind))
        {
            return false;
        }
        if (!Cluster.Runtime.ModelCatalog.IsCustomResource(kind))
        {
            return false;
        }

        if (!Cluster.TryGetResourceConfig(kind, out var resourceConfig))
        {
            return false;
        }

        return resourceConfig.PermissionsLoaded && resourceConfig.CanListAndWatch;
    }
}
