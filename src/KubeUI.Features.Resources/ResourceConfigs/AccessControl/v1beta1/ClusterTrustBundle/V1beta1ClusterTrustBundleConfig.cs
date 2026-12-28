using k8s.Models;

namespace KubeUI.Features.Resources.AccessControl.v1beta1.ClusterTrustBundle;

public sealed partial class V1beta1ClusterTrustBundleConfig : ResourceConfig<V1beta1ClusterTrustBundle>
{
    public V1beta1ClusterTrustBundleConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.AccessControlId);

    public override int Order => 6;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1beta1ClusterTrustBundle, string>()
            {
                Key = "signer",
                Name = ResourcesLanguageManager.Instance.V1beta1ClusterTrustBundleConfig_Signer.CurrentValue()!,
                Field = resource => resource.Spec?.SignerName ?? string.Empty,
            },
            new ResourceListColumn<V1beta1ClusterTrustBundle, int>()
            {
                Key = "certificates",
                Name = ResourcesLanguageManager.Instance.V1beta1ClusterTrustBundleConfig_Certificates.CurrentValue()!,
                Field = resource => CountCertificates(resource.Spec?.TrustBundle),
            },
            AgeColumn(),
        ];
    }

    private static int CountCertificates(string? trustBundle)
        => string.IsNullOrEmpty(trustBundle)
            ? 0
            : trustBundle.Split("-----BEGIN CERTIFICATE-----", StringSplitOptions.None).Length - 1;
}
