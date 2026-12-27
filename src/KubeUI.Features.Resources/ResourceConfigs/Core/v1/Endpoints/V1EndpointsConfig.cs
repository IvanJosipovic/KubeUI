using k8s.Models;

namespace KubeUI.Features.Resources.Core.v1.Endpoints;

public sealed partial class V1EndpointsConfig : ResourceConfig<V1Endpoints>
{
    public V1EndpointsConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.NetworkId);
    public override int Order => 20;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V1Endpoints, int>()
            {
                Key = "endpoints",
                Name = ResourcesLanguageManager.Instance.V1EndpointsConfig_Endpoints.CurrentValue()!,
                Field = x => x.Subsets?.Sum(subset =>
                    (subset.Addresses?.Count ?? 0) + (subset.NotReadyAddresses?.Count ?? 0)) ?? 0,
            },
            AgeColumn(),
        ];
    }
}
