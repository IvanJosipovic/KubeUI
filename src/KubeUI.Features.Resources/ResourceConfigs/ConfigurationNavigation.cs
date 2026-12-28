namespace KubeUI.Features.Resources;

internal static class ConfigurationNavigation
{
    public static NavigationPlacement ScalingAndAvailability
        => InGroup("scaling-and-availability", ResourcesLanguageManager.Instance.ConfigurationNavigation_ScalingAndAvailability.CurrentValue()!, 10);

    public static NavigationPlacement SchedulingAndRuntime
        => InGroup("scheduling-and-runtime", ResourcesLanguageManager.Instance.ConfigurationNavigation_SchedulingAndRuntime.CurrentValue()!, 20);

    public static NavigationPlacement AdmissionControl
        => InGroup("admission-control", ResourcesLanguageManager.Instance.ConfigurationNavigation_AdmissionControl.CurrentValue()!, 30);

    private static NavigationPlacement InGroup(string id, string name, int order)
        => NavigationPlacement.InSection(
            NavigationSections.ConfigurationId,
            [new NavigationGroup(id, name, order, null)]);
}
