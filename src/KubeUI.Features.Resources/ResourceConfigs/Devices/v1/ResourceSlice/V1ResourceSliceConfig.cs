using k8s.Models;

namespace KubeUI.Features.Resources.Devices.v1.ResourceSlice;

public sealed partial class V1ResourceSliceConfig : ResourceConfig<V1ResourceSlice>
{
    public V1ResourceSliceConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.DevicesId);

    public override int Order => 3;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1ResourceSlice, string>()
            {
                Key = "driver",
                Name = ResourcesLanguageManager.Instance.V1ResourceSliceConfig_Driver.CurrentValue()!,
                Field = resource => resource.Spec?.Driver ?? string.Empty,
            },
            new ResourceListColumn<V1ResourceSlice, string>()
            {
                Key = "pool",
                Name = ResourcesLanguageManager.Instance.V1ResourceSliceConfig_Pool.CurrentValue()!,
                Field = resource => resource.Spec?.Pool?.Name ?? string.Empty,
            },
            new ResourceListColumn<V1ResourceSlice, string>()
            {
                Key = "node",
                Name = ResourcesLanguageManager.Instance.V1ResourceSliceConfig_Node.CurrentValue()!,
                Field = GetNodeAccess,
            },
            new ResourceListColumn<V1ResourceSlice, int>()
            {
                Key = "devices",
                Name = ResourcesLanguageManager.Instance.V1ResourceSliceConfig_Devices.CurrentValue()!,
                Field = resource => resource.Spec?.Devices?.Count ?? 0,
            },
            AgeColumn(),
        ];
    }

    private static string GetNodeAccess(V1ResourceSlice resource)
    {
        if (!string.IsNullOrEmpty(resource.Spec?.NodeName))
        {
            return resource.Spec.NodeName;
        }

        if (resource.Spec?.NodeSelector is not null)
        {
            return ResourcesLanguageManager.Instance.V1ResourceSliceConfig_SelectedNodes.CurrentValue()!;
        }

        if (resource.Spec?.AllNodes == true)
        {
            return ResourcesLanguageManager.Instance.V1ResourceSliceConfig_AllNodes.CurrentValue()!;
        }

        return resource.Spec?.PerDeviceNodeSelection == true
            ? ResourcesLanguageManager.Instance.V1ResourceSliceConfig_PerDevice.CurrentValue()!
            : string.Empty;
    }
}
