using k8s.Models;

namespace KubeUI.Features.Resources.Configuration.v2.HorizontalPodAutoscaler;

public sealed partial class V2HorizontalPodAutoscalerConfig : ResourceConfig<V2HorizontalPodAutoscaler>
{
    public V2HorizontalPodAutoscalerConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => ConfigurationNavigation.ScalingAndAvailability;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V2HorizontalPodAutoscaler, string>()
            {
                Key = "metrics",
                Name = ResourcesLanguageManager.Instance.V2HorizontalPodAutoscalerConfig_Metrics.CurrentValue()!,
                Field = x => x.Spec?.Metrics is { Count: > 0 } metrics
                    ? string.Join(", ", metrics.Select(static metric =>
                    {
                        var name = metric.Type switch
                        {
                            "Resource" => metric.Resource?.Name,
                            "ContainerResource" => metric.ContainerResource?.Name,
                            "External" => metric.External?.Metric?.Name,
                            "Object" => metric.ObjectProperty?.Metric?.Name,
                            "Pods" => metric.Pods?.Metric?.Name,
                            _ => null,
                        };
                        return string.IsNullOrEmpty(name) ? metric.Type : $"{metric.Type}/{name}";
                    }))
                    : string.Empty,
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
