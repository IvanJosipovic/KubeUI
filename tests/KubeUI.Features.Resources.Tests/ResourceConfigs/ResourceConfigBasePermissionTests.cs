using Avalonia.Headless.XUnit;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;
using k8s.Models;
using KubeUI.Features.Resources.Editor;
using KubeUI.Controls.Presentation;
using KubernetesClient.Informer.Client;
using KubeUI.App.Shell.Navigation;
using KubeUI.App.Infrastructure.Presentation;
using KubeUI.Features.Resources;
using KubeUI.Features.Resources.Common;
using KubeUI.Kubernetes;
using Shouldly;

namespace KubeUI.Features.Resources.Tests.ResourceConfigs;

public sealed class ResourceConfigBasePermissionTests
{
    [AvaloniaFact]
    public void kind_specific_template_creates_fresh_typed_resource_with_default_identity()
    {
        var services = Application.Current.GetTestServices();
        var config = new TemplatedPodConfig(services);

        var first = config.CreateResource();
        var second = config.CreateResource();

        first.ShouldBeOfType<V1Pod>();
        first.ShouldNotBeSameAs(second);
        first.Kind.ShouldBe(config.Kind.Kind);
        first.ApiVersion.ShouldBe(config.Kind.GroupApiVersion);
        first.Metadata.Name.ShouldBe("sample-pod");
        first.Metadata.NamespaceProperty.ShouldBe("default");
        first.Spec.Containers.ShouldHaveSingleItem().Image.ShouldBe("example:latest");
    }

    [AvaloniaFact]
    public async Task typed_resource_uses_config_overrides_for_template_columns_and_actions()
    {
        var services = Application.Current.GetTestServices();
        using var cluster = await Application.Current.CreateClusterAsync(connect: false);
        var config = new ContributedPodConfig(services);
        config.Initialize(cluster);

        var resource = config.CreateResource();

        resource.Metadata.Labels["source"].ShouldBe("config");
        config.Columns().ShouldContain(column => column.Name == "Configured");
        config.GetCustomMenuItems(Array.Empty<V1Pod>()).Single().Title.ShouldBe("Configured action");
    }

    [AvaloniaFact]
    public void permissions_manifest_includes_default_and_custom_permissions()
    {
        var services = Application.Current.GetTestServices();
        var config = new TrackingResourceConfig(services);

        config.Permissions().ShouldBe(
        [
            (Verb.Create, null),
            (Verb.Delete, null),
            (Verb.List, null),
            (Verb.Patch, null),
            (Verb.Update, null),
            (Verb.Watch, null),
            (Verb.Get, "status")
        ]);
    }

    [AvaloniaFact]
    public void default_context_menu_includes_resource_editor_for_a_single_resource()
    {
        var services = Application.Current.GetTestServices();
        var config = new TrackingResourceConfig(services);
        var pod = new V1Pod { Metadata = new V1ObjectMeta { Name = "pod-1", NamespaceProperty = "default" } };

        var items = config.GetDefaultMenuItems(new[] { pod }).ToArray();
        items
            .ShouldContain(item => item.Title == "View YAML");
        items.ShouldContain(item => item.Title == ResourcesLanguageManager.Instance.ResourceConfigBase_MenuItem_EditYaml.CurrentValue());

        var edit = items
            .Single(item => item.Title == ResourcesLanguageManager.Instance.ResourceConfigBase_MenuItem_Edit.CurrentValue());

        edit.Command.ShouldNotBeNull();
        edit.CommandParameter.ShouldBeAssignableTo<IList<V1Pod>>().ShouldBe([pod]);
    }

    [AvaloniaFact]
    public async Task new_yaml_resource_is_opened_in_the_documents_dock()
    {
        using var cluster = await Application.Current.CreateClusterAsync();
        var factory = Application.Current.GetRequiredTestService<IFactory>();
        var layout = factory.CreateLayout().ShouldNotBeNull();
        factory.InitLayout(layout);
        var documents = factory.GetDockable<IDocumentDock>("Documents").ShouldNotBeNull();
        var config = new TrackingResourceConfig(Application.Current.GetTestServices());
        config.Initialize(cluster);

        config.NewResourceCommand.Execute(null);

        var yamlEditor = documents.VisibleDockables!.OfType<ResourceYamlViewModel>().Single();
        try
        {
            documents.VisibleDockables!.ShouldContain(yamlEditor);
        }
        finally
        {
            factory.RemoveDockable(yamlEditor, collapse: false);
            yamlEditor.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task new_ui_editor_command_opens_resource_editor_not_yaml_view()
    {
        using var cluster = await Application.Current.CreateClusterAsync();
        var factory = Application.Current.GetRequiredTestService<IFactory>();
        var layout = factory.CreateLayout().ShouldNotBeNull();
        factory.InitLayout(layout);
        var documents = factory.GetDockable<IDocumentDock>("Documents").ShouldNotBeNull();
        var config = new TrackingResourceConfig(Application.Current.GetTestServices());
        config.Initialize(cluster);
        IResourceConfig resourceConfig = config;

        resourceConfig.NewResourceUiEditorCommand
            .ShouldBeAssignableTo<IAsyncRelayCommand>()
            .CanExecute(null)
            .ShouldBeTrue();
        await resourceConfig.NewResourceUiEditorCommand
            .ShouldBeAssignableTo<IAsyncRelayCommand>()
            .ExecuteAsync(null);

        var editor = documents.VisibleDockables!.OfType<ResourceEditorViewModel>().Single();
        try
        {
            documents.VisibleDockables!.OfType<ResourceYamlViewModel>().ShouldBeEmpty();
            editor.IsCreateMode.ShouldBeTrue();
            Application.Current.GetRequiredTestService<ViewLocator>()
                .Build(editor)
                .ShouldBeOfType<ResourceEditorView>();
        }
        finally
        {
            factory.RemoveDockable(editor, collapse: false);
            editor.Dispose();
        }
    }

    private sealed class TrackingResourceConfig : ResourceConfigBase<V1Pod>
    {
        public TrackingResourceConfig(IServiceProvider serviceProvider)
            : base(serviceProvider)
        {
        }

        public override bool IsNamespaced => true;

        public override Task SeedResource(bool waitForReady, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public override IList<(Verb verb, string? subResource)> CustomPermissions() =>
        [
            (Verb.Get, "status")
        ];
    }

    private sealed class TemplatedPodConfig(IServiceProvider serviceProvider) : ResourceConfig<V1Pod>(serviceProvider)
    {
        public override bool IsNamespaced => true;

        public override Task SeedResource(bool waitForReady, CancellationToken cancellationToken)
            => Task.CompletedTask;

        protected override V1Pod CreateInitialResourceTemplate()
            => new()
            {
                Metadata = new V1ObjectMeta { Name = "sample-pod" },
                Spec = new V1PodSpec
                {
                    Containers = [new V1Container { Name = "example", Image = "example:latest" }]
                }
            };

        public V1Pod CreateResource() => CreateNewResource();
    }

    private sealed class ContributedPodConfig(IServiceProvider serviceProvider)
        : ResourceConfig<V1Pod>(serviceProvider)
    {
        private static readonly ResourceListColumn<V1Pod, string> ConfiguredColumn = new()
        {
            Key = "configured",
            Name = "Configured",
            Field = _ => "value",
        };

        public override bool IsNamespaced => true;
        public override Task SeedResource(bool waitForReady, CancellationToken cancellationToken) => Task.CompletedTask;
        public V1Pod CreateResource() => CreateNewResource();

        protected override V1Pod CreateInitialResourceTemplate() => new()
        {
            Metadata = new V1ObjectMeta { Labels = new Dictionary<string, string> { ["source"] = "config" } },
            Spec = new V1PodSpec { Containers = [new V1Container { Name = "app", Image = "example:latest" }] },
        };

        protected override IList<IResourceListColumn> CreateDefaultColumns()
        {
            var columns = base.CreateDefaultColumns();
            columns.Insert(columns.Count - 1, ConfiguredColumn);
            return columns;
        }

        protected override IEnumerable<MenuItemViewModel> CreateCustomMenuItems(IEnumerable<V1Pod>? selectedItems)
            => [new MenuItemViewModel { Title = "Configured action" }];
    }
}
