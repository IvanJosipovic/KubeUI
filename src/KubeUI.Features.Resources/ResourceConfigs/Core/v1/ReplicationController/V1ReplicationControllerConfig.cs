using k8s.Models;

namespace KubeUI.Features.Resources.Core.v1.ReplicationController;

public sealed partial class V1ReplicationControllerConfig : ResourceConfig<V1ReplicationController>
{
    public V1ReplicationControllerConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.WorkloadsId);
    public override int Order => 20;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V1ReplicationController, int>()
            {
                Key = "replicas",
                Name = ResourcesLanguageManager.Instance.V1ReplicationControllerConfig_Replicas.CurrentValue()!,
                Field = x => x.Status?.Replicas ?? 0,
            },
            new ResourceListColumn<V1ReplicationController, int>()
            {
                Key = "replicas-desired",
                Name = ResourcesLanguageManager.Instance.V1ReplicationControllerConfig_DesiredReplicas.CurrentValue()!,
                Field = x => x.Spec?.Replicas ?? 0,
            },
            new ResourceListColumn<V1ReplicationController, string>()
            {
                Key = "selector",
                Name = ResourcesLanguageManager.Instance.V1ReplicationControllerConfig_Selector.CurrentValue()!,
                Field = x => x.Spec?.Selector is { Count: > 0 } selector ? string.Join(", ", selector.Select(item => item.Key + "=" + item.Value)) : "",
            },
        ];
    }
}
