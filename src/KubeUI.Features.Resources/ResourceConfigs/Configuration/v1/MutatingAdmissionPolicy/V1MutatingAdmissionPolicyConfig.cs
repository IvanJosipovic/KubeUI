using k8s.Models;

namespace KubeUI.Features.Resources.Configuration.v1.MutatingAdmissionPolicy;

public sealed partial class V1MutatingAdmissionPolicyConfig : ResourceConfig<V1MutatingAdmissionPolicy>
{
    public V1MutatingAdmissionPolicyConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.ConfigurationId);
    public override int Order => 20;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1MutatingAdmissionPolicy, int>()
            {
                Key = "mutations",
                Name = ResourcesLanguageManager.Instance.V1MutatingAdmissionPolicyConfig_Mutations.CurrentValue()!,
                Field = x => x.Spec?.Mutations?.Count ?? 0,
            },
            new ResourceListColumn<V1MutatingAdmissionPolicy, string>()
            {
                Key = "reinvocation-policy",
                Name = ResourcesLanguageManager.Instance.V1MutatingAdmissionPolicyConfig_ReinvocationPolicy.CurrentValue()!,
                Field = x => x.Spec?.ReinvocationPolicy ?? "",
            },
            new ResourceListColumn<V1MutatingAdmissionPolicy, string>()
            {
                Key = "failure-policy",
                Name = ResourcesLanguageManager.Instance.V1MutatingAdmissionPolicyConfig_FailurePolicy.CurrentValue()!,
                Field = x => x.Spec?.FailurePolicy ?? "",
            },
            AgeColumn(),
        ];
    }
}
