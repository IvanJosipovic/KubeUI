using k8s.Models;

namespace KubeUI.Features.Resources.Configuration.v1.ValidatingAdmissionPolicyBinding;

public sealed partial class V1ValidatingAdmissionPolicyBindingConfig : ResourceConfig<V1ValidatingAdmissionPolicyBinding>
{
    public V1ValidatingAdmissionPolicyBindingConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.ConfigurationId);
    public override int Order => 23;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1ValidatingAdmissionPolicyBinding, string>()
            {
                Key = "policy",
                Name = ResourcesLanguageManager.Instance.V1ValidatingAdmissionPolicyBindingConfig_Policy.CurrentValue()!,
                Field = x => x.Spec?.PolicyName ?? "",
            },
            new ResourceListColumn<V1ValidatingAdmissionPolicyBinding, string>()
            {
                Key = "validation-actions",
                Name = ResourcesLanguageManager.Instance.V1ValidatingAdmissionPolicyBindingConfig_ValidationActions.CurrentValue()!,
                Field = x => x.Spec?.ValidationActions is { Count: > 0 } actions ? string.Join(", ", actions) : "",
            },
            AgeColumn(),
        ];
    }
}
