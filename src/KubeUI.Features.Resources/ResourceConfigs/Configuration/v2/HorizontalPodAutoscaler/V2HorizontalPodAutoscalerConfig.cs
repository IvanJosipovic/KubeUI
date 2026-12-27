using k8s.Models;

namespace KubeUI.Features.Resources.Configuration.v2.HorizontalPodAutoscaler;

public sealed partial class V2HorizontalPodAutoscalerConfig : ResourceConfig<V2HorizontalPodAutoscaler>
{
    public V2HorizontalPodAutoscalerConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.ConfigurationId);
    public override int Order => 4;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V2HorizontalPodAutoscaler, string>()
            {
                Key = "metrics",
                Name = ResourcesLanguageManager.Instance.V2HorizontalPodAutoscalerConfig_Metrics.CurrentValue()!,
                Field = x => x.Spec?.Metrics is { Count: > 0 } metrics ? string.Join(", ", metrics.Select(metric => metric.Type + (metric.Resource?.Name is { Length: > 0 } name ? "/" + name : ""))) : "",
            },
            new ResourceListColumn<V2HorizontalPodAutoscaler, int>()
            {
                Key = "min-pods",
                Name = ResourcesLanguageManager.Instance.V2HorizontalPodAutoscalerConfig_Min_Pods.CurrentValue()!,
                Field = x => x.Spec?.MinReplicas ?? 0,
            },
            new ResourceListColumn<V2HorizontalPodAutoscaler, int>()
            {
                Key = "max-pods",
                Name = ResourcesLanguageManager.Instance.V2HorizontalPodAutoscalerConfig_Max_Pods.CurrentValue()!,
                Field = x => x.Spec?.MaxReplicas ?? 0,
            },
            new ResourceListColumn<V2HorizontalPodAutoscaler, int>()
            {
                Key = "replicas",
                Name = ResourcesLanguageManager.Instance.V2HorizontalPodAutoscalerConfig_Replicas.CurrentValue()!,
                Field = x => x.Status?.CurrentReplicas ?? 0,
            },
            AgeColumn(),
            new ResourceListColumn<V2HorizontalPodAutoscaler, string>()
            {
                Key = "status",
                Name = ResourcesLanguageManager.Instance.ResourceConfigBase_Status.CurrentValue()!,
                Field = x => x.Status?.Conditions?.FirstOrDefault(c => c.Status == "True")?.Type ?? "",
            },
        ];
    }

    public override Control[] Properties(V2HorizontalPodAutoscaler resource) => [new PropertiesView()];
}
