using k8s.Models;

namespace KubeUI.Features.Resources.Devices.v1.ResourceClaimTemplate;

public sealed partial class V1ResourceClaimTemplateConfig : ResourceConfig<V1ResourceClaimTemplate>
{
    public V1ResourceClaimTemplateConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override bool IsNamespaced => true;

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.DevicesId);

    public override int Order => 2;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V1ResourceClaimTemplate, int>()
            {
                Key = "requests",
                Name = ResourcesLanguageManager.Instance.V1ResourceClaimTemplateConfig_Requests.CurrentValue()!,
                Field = resource => resource.Spec?.Spec?.Devices?.Requests?.Count ?? 0,
            },
            new ResourceListColumn<V1ResourceClaimTemplate, string>()
            {
                Key = "device-classes",
                Name = ResourcesLanguageManager.Instance.V1ResourceClaimTemplateConfig_DeviceClasses.CurrentValue()!,
                Field = resource => string.Join(", ", GetRequestedDeviceClasses(resource)),
            },
            AgeColumn(),
        ];
    }

    private static IEnumerable<string> GetRequestedDeviceClasses(V1ResourceClaimTemplate resource)
        => resource.Spec?.Spec?.Devices?.Requests?
            .SelectMany(request => request.Exactly is not null
                ? [request.Exactly.DeviceClassName]
                : request.FirstAvailable?.Select(subrequest => subrequest.DeviceClassName) ?? [])
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.Ordinal)
            ?? [];
}
