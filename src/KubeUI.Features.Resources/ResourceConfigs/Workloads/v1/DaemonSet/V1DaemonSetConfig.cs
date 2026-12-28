using FluentIcons.Common;
using k8s.Models;
using KubernetesClient.Informer.Client;
using KubeUI.Features.Resources.Common;
using KubeUI.Kubernetes;

namespace KubeUI.Features.Resources.Workloads.v1.DaemonSet;

public sealed partial class V1DaemonSetConfig : ResourceConfig<V1DaemonSet>
{
    public V1DaemonSetConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.WorkloadsId);

    public override int Order => 2;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V1DaemonSet, int>()
            {
                Key = "desired",
                Name = ResourcesLanguageManager.Instance.V1DaemonSetConfig_Desired.CurrentValue()!,
                Field = x => x.Status?.DesiredNumberScheduled ?? 0,
            },
            new ResourceListColumn<V1DaemonSet, int>()
            {
                Key = "current",
                Name = ResourcesLanguageManager.Instance.V1DaemonSetConfig_Current.CurrentValue()!,
                Field = x => x.Status?.CurrentNumberScheduled ?? 0,
            },
            new ResourceListColumn<V1DaemonSet, int>()
            {
                Key = "ready",
                Name = ResourcesLanguageManager.Instance.V1DaemonSetConfig_Ready.CurrentValue()!,
                Field = x => x.Status?.NumberReady ?? 0,
            },
            new ResourceListColumn<V1DaemonSet, int>()
            {
                Key = "up-to-date",
                Name = ResourcesLanguageManager.Instance.V1DaemonSetConfig_Up_To_Date.CurrentValue()!,
                Field = x => x.Status?.UpdatedNumberScheduled ?? 0,
            },
            new ResourceListColumn<V1DaemonSet, int>()
            {
                Key = "available",
                Name = ResourcesLanguageManager.Instance.V1DaemonSetConfig_Available.CurrentValue()!,
                Field = x => x.Status?.NumberAvailable ?? 0,
            },
            new ResourceListColumn<V1DaemonSet, string>()
            {
                Key = "node-selector",
                Name = ResourcesLanguageManager.Instance.V1DaemonSetConfig_Node_Selector.CurrentValue()!,
                Field = x => x.Spec?.Selector?.MatchLabels is { Count: > 0 } matchLabels ? string.Join(", ", matchLabels.Select(label => label.Key + "=" + label.Value)) : "",
            },
            AgeColumn(),
        ];
    }

    protected override IEnumerable<MenuItemViewModel> CreateCustomMenuItems(IEnumerable<V1DaemonSet>? selectedItems)
    {
        return [
            CreatePodLogsMenuItem(selectedItems),
            new()
            {
                Title = ResourcesLanguageManager.Instance.V1DaemonSetConfig_MenuItem_Restart.CurrentValue()!,
                FluentIcon = Icon.ArrowSync,
                Command = RestartCommand,
                CommandParameter = selectedItems?.ToList()
            },
        ];
    }

    protected override bool IsRestartable(V1DaemonSet resource) =>
        !string.Equals(resource.Spec?.UpdateStrategy?.Type, "OnDelete", StringComparison.Ordinal);

    /// <summary>Requests permission to read pod logs for daemon set workloads.</summary>
    public override IEnumerable<AuthorizationRequest> AuthorizationRequests()
    {
        return base.AuthorizationRequests().Append(
            new AuthorizationRequest(GroupApiVersionKind.From<V1Pod>(), Verb.Get, "log"));
    }

    public override Control[] Properties(V1DaemonSet resource) => [new PropertiesView()];
}
