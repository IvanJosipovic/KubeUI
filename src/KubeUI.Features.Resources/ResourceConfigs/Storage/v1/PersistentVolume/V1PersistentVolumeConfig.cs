using k8s.Models;

namespace KubeUI.Features.Resources.Storage.v1.PersistentVolume;

public sealed partial class V1PersistentVolumeConfig : ResourceConfig<V1PersistentVolume>
{
    public V1PersistentVolumeConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.StorageId);
    public override int Order => 1;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1PersistentVolume, string>()
            {
                Key = "storage-class",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeConfig_Storage_Class.CurrentValue()!,
                Field = x => x.Spec.StorageClassName,
            },
            new ResourceListColumn<V1PersistentVolume, decimal>()
            {
                Key = "capacity",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeConfig_Capacity.CurrentValue()!,
                Display = x => x.Spec.Capacity is { } capacity
                    && capacity.TryGetValue("storage", out var storage)
                        ? storage?.CanonicalizeString(ResourceQuantity.SuffixFormat.BinarySI) ?? ""
                        : "",
                Field = x => x.Spec.Capacity is { } capacity
                    && capacity.TryGetValue("storage", out var storage)
                        ? storage?.ToDecimal() ?? 0
                        : 0,
            },
            new ResourceListColumn<V1PersistentVolume, string>()
            {
                Key = "claim",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeConfig_Claim.CurrentValue()!,
                Field = x => x.Spec.ClaimRef?.Name!,
            },
            AgeColumn(),
            new ResourceListColumn<V1PersistentVolume, string>()
            {
                Key = "status",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeConfig_Status.CurrentValue()!,
                Field = x => x.Status.Phase,
            },
        ];
    }

    public override Control[] Properties(V1PersistentVolume resource) => [new PropertiesView()];
}
