using k8s.Models;

namespace KubeUI.Features.Resources.Configuration.v1.MutatingAdmissionPolicyBinding;

public sealed partial class V1MutatingAdmissionPolicyBindingConfig : ResourceConfig<V1MutatingAdmissionPolicyBinding>
{
    public V1MutatingAdmissionPolicyBindingConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.ConfigurationId);
    public override int Order => 21;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1MutatingAdmissionPolicyBinding, string>()
            {
                Key = "policy",
                Name = ResourcesLanguageManager.Instance.V1MutatingAdmissionPolicyBindingConfig_Policy.CurrentValue()!,
                Field = x => x.Spec?.PolicyName ?? "",
            },
            AgeColumn(),
        ];
    }
}
