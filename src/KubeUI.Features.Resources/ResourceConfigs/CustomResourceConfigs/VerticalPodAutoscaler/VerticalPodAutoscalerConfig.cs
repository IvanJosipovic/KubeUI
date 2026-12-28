namespace KubeUI.Features.Resources.CustomResourceConfigs.VerticalPodAutoscaler;

public sealed class VerticalPodAutoscalerConfig : CustomResourceConfig
{
    public override string ApiGroup => "autoscaling.k8s.io";

    public override string KindName => "VerticalPodAutoscaler";

    public override NavigationPlacement Navigation => ConfigurationNavigation.ScalingAndAvailability;
}
