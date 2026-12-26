using System.Globalization;
using k8s.Models;

namespace KubeUI.Features.Resources.Network.v1.EndpointSlice;

public sealed partial class V1EndpointSliceConfig : ResourceConfig<V1EndpointSlice>
{
    public V1EndpointSliceConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override bool IsNamespaced => true;
    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.NetworkId);
    public override int Order => 2;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<V1EndpointSlice, string>()
            {
                Key = "address-type",
                Name = ResourcesLanguageManager.Instance.V1EndpointSliceConfig_Address_Type.CurrentValue()!,
                Field = x => x.AddressType ?? "",
            },
            new ResourceListColumn<V1EndpointSlice, int>()
            {
                Key = "endpoints",
                Name = ResourcesLanguageManager.Instance.V1EndpointSliceConfig_Endpoints.CurrentValue()!,
                Field = x => x.Endpoints?.Count ?? 0,
            },
            new ResourceListColumn<V1EndpointSlice, string>()
            {
                Key = "ports",
                Name = ResourcesLanguageManager.Instance.V1EndpointSliceConfig_Ports.CurrentValue()!,
                Field = x => x.Ports is { Count: > 0 } ports ? string.Join(", ", ports.Select(port => port.Port?.ToString(CultureInfo.InvariantCulture) ?? "")) : "",
            },
            AgeColumn(),
        ];
    }

    public override Control[] Properties(V1EndpointSlice resource) => [new PropertiesView()];
}
