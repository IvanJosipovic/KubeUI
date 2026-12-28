using k8s.Models;

namespace KubeUI.Features.Resources.AccessControl.v1.CertificateSigningRequest;

public sealed partial class V1CertificateSigningRequestConfig : ResourceConfig<V1CertificateSigningRequest>
{
    public V1CertificateSigningRequestConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.AccessControlId);

    public override int Order => 5;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1CertificateSigningRequest, string>()
            {
                Key = "status",
                Name = ResourcesLanguageManager.Instance.ResourceConfigBase_Status.CurrentValue()!,
                Field = GetState,
            },
            new ResourceListColumn<V1CertificateSigningRequest, string>()
            {
                Key = "signer",
                Name = ResourcesLanguageManager.Instance.V1CertificateSigningRequestConfig_Signer.CurrentValue()!,
                Field = resource => resource.Spec?.SignerName ?? string.Empty,
            },
            new ResourceListColumn<V1CertificateSigningRequest, string>()
            {
                Key = "requestor",
                Name = ResourcesLanguageManager.Instance.V1CertificateSigningRequestConfig_Requestor.CurrentValue()!,
                Field = resource => resource.Spec?.Username ?? string.Empty,
            },
            AgeColumn(),
        ];
    }

    private static string GetState(V1CertificateSigningRequest resource)
    {
        var conditions = resource.Status?.Conditions;
        if (conditions?.Any(condition => condition.Type == "Failed" && condition.Status == "True") == true)
        {
            return "Failed";
        }

        if (conditions?.Any(condition => condition.Type == "Denied" && condition.Status == "True") == true)
        {
            return "Denied";
        }

        if (conditions?.Any(condition => condition.Type == "Approved" && condition.Status == "True") == true)
        {
            return resource.Status?.Certificate is not { Length: > 0 } ? "Approved" : "Issued";
        }

        return "Pending";
    }
}
