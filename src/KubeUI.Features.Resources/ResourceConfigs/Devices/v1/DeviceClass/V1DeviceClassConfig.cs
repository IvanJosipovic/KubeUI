using System.Globalization;
using k8s.Models;

namespace KubeUI.Features.Resources.Devices.v1.DeviceClass;

public sealed partial class V1DeviceClassConfig : ResourceConfig<V1DeviceClass>
{
    public V1DeviceClassConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.DevicesId);

    public override int Order => 0;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1DeviceClass, string>()
            {
                Key = "selectors",
                Name = ResourcesLanguageManager.Instance.V1DeviceClassConfig_Selectors.CurrentValue()!,
                Field = resource => resource.Spec?.Selectors is not { Count: > 0 } selectors
                    ? ResourcesLanguageManager.Instance.V1DeviceClassConfig_AllDevices.CurrentValue()!
                    : selectors.Count.ToString(CultureInfo.InvariantCulture),
            },
            new ResourceListColumn<V1DeviceClass, string>()
            {
                Key = "drivers",
                Name = ResourcesLanguageManager.Instance.V1DeviceClassConfig_Drivers.CurrentValue()!,
                Field = resource => string.Join(", ",
                    resource.Spec?.Config?
                        .Select(configuration => configuration.Opaque?.Driver)
                        .Where(driver => !string.IsNullOrEmpty(driver))
                        .Distinct(StringComparer.Ordinal)
                    ?? []),
            },
            new ResourceListColumn<V1DeviceClass, string>()
            {
                Key = "extended-resource",
                Name = ResourcesLanguageManager.Instance.V1DeviceClassConfig_ExtendedResource.CurrentValue()!,
                Field = resource => resource.Spec?.ExtendedResourceName ?? string.Empty,
            },
            AgeColumn(),
        ];
    }
}
