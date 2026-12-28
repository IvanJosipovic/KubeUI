using k8s.Models;

namespace KubeUI.Features.Resources.Storage.v1.VolumeAttributesClass;

public sealed partial class V1VolumeAttributesClassConfig : ResourceConfig<V1VolumeAttributesClass>
{
    public V1VolumeAttributesClassConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.StorageId);

    public override int Order => 3;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1VolumeAttributesClass, string>()
            {
                Key = "driver",
                Name = ResourcesLanguageManager.Instance.V1VolumeAttributesClassConfig_Driver.CurrentValue()!,
                Field = resource => resource.DriverName ?? string.Empty,
            },
            AgeColumn(),
        ];
    }
}
