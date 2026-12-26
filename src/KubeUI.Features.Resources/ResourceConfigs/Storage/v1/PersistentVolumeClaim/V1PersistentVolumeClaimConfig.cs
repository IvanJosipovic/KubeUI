using k8s.Models;

namespace KubeUI.Features.Resources.Storage.v1.PersistentVolumeClaim;

public sealed partial class V1PersistentVolumeClaimConfig : ResourceConfig<V1PersistentVolumeClaim>
{
    public V1PersistentVolumeClaimConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.StorageId);
    public override int Order => 0;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V1PersistentVolumeClaim, string>()
            {
                Key = "storage-class",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeClaimConfig_Storage_Class.CurrentValue()!,
                Field = x => x.Spec.StorageClassName,
            },
            new ResourceListColumn<V1PersistentVolumeClaim, decimal>()
            {
                Key = "size",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeClaimConfig_Size.CurrentValue()!,
                Display = x => x.Spec.Resources?.Requests is { } requests
                    && requests.TryGetValue("storage", out var storage)
                        ? storage?.CanonicalizeString(ResourceQuantity.SuffixFormat.BinarySI) ?? ""
                        : "",
                Field = x => x.Spec.Resources?.Requests is { } requests
                    && requests.TryGetValue("storage", out var storage)
                        ? storage?.ToDecimal() ?? 0
                        : 0,
            },
            new ResourceListColumn<V1PersistentVolumeClaim, int>()
            {
                Key = "pods",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeClaimConfig_Pods.CurrentValue()!,
                Field = x => Cluster.Runtime.GetResourceList<V1Pod>().Count(pod => pod.Spec?.Volumes?.Any(volume => volume.PersistentVolumeClaim?.ClaimName == x.Metadata?.Name) == true),
            },
            AgeColumn(),
            new ResourceListColumn<V1PersistentVolumeClaim, string>()
            {
                Key = "status",
                Name = ResourcesLanguageManager.Instance.V1PersistentVolumeClaimConfig_Status.CurrentValue()!,
                Field = x => x.Status.Phase,
            },
        ];
    }

    public override Control[] Properties(V1PersistentVolumeClaim resource) => [new PropertiesView()];
}
