using k8s.Models;
using KubeUI.Kubernetes;

namespace KubeUI.Features.Resources.CustomResourceConfigs.VerticalPodAutoscaler;

public sealed partial class VerticalPodAutoscalerConfig : CustomResourceConfig
{
    public override string ApiGroup => "autoscaling.k8s.io";
    public override string KindName => "VerticalPodAutoscaler";

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        var columns = base.CreateDefaultColumns().ToList();
        var age = columns.FirstOrDefault(column => column.Key == "age");
        var status = columns.FirstOrDefault(column => column.Key == "status");
        if (age is not null && status is not null)
        {
            columns.Remove(age);
            columns.Insert(columns.IndexOf(status), age);
        }

        return columns;
    }

    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            new ResourceListColumn<GenericKubernetesObject, string>()
            {
                Key = "mode",
                Name = ResourcesLanguageManager.Instance.VerticalPodAutoscalerConfig_Mode.CurrentValue()!,
                Field = x => x.Properties.TryGetValue("spec", out var spec)
                    && spec.ValueKind == System.Text.Json.JsonValueKind.Object
                    && spec.TryGetProperty("updatePolicy", out var policy)
                    && policy.ValueKind == System.Text.Json.JsonValueKind.Object
                    && policy.TryGetProperty("updateMode", out var mode)
                    ? mode.ToString() ?? string.Empty
                    : string.Empty,
            },
            StatusColumn(x => x.Properties.TryGetValue("status", out var status)
                && status.ValueKind == System.Text.Json.JsonValueKind.Object
                && status.TryGetProperty("conditions", out var conditions)
                && conditions.ValueKind == System.Text.Json.JsonValueKind.Array
                ? conditions.ToString() ?? string.Empty
                : string.Empty),
        ];
    }
}
