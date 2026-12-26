using k8s.Models;

namespace KubeUI.Features.Resources.Configuration.v1.ValidatingAdmissionPolicy;

public sealed partial class V1ValidatingAdmissionPolicyConfig : ResourceConfig<V1ValidatingAdmissionPolicy>
{
    public V1ValidatingAdmissionPolicyConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.ConfigurationId);
    public override int Order => 22;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1ValidatingAdmissionPolicy, int>()
            {
                Key = "validations",
                Name = ResourcesLanguageManager.Instance.V1ValidatingAdmissionPolicyConfig_Validations.CurrentValue()!,
                Field = x => x.Spec?.Validations?.Count ?? 0,
            },
            new ResourceListColumn<V1ValidatingAdmissionPolicy, string>()
            {
                Key = "failure-policy",
                Name = ResourcesLanguageManager.Instance.V1ValidatingAdmissionPolicyConfig_FailurePolicy.CurrentValue()!,
                Field = x => x.Spec?.FailurePolicy ?? "",
            },
            AgeColumn(),
        ];
    }
}
