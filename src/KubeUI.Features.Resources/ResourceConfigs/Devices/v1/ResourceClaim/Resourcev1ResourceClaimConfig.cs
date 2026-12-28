using k8s.Models;

namespace KubeUI.Features.Resources.Devices.v1.ResourceClaim;

public sealed partial class Resourcev1ResourceClaimConfig : ResourceConfig<Resourcev1ResourceClaim>
{
    public Resourcev1ResourceClaimConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }

    public override bool IsNamespaced => true;

    public override NavigationPlacement Navigation => NavigationPlacement.InSection(NavigationSections.DevicesId);

    public override int Order => 1;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            NamespaceColumn(),
            new ResourceListColumn<Resourcev1ResourceClaim, string>()
            {
                Key = "status",
                Name = ResourcesLanguageManager.Instance.ResourceConfigBase_Status.CurrentValue()!,
                Field = GetState,
            },
            new ResourceListColumn<Resourcev1ResourceClaim, string>()
            {
                Key = "device-classes",
                Name = ResourcesLanguageManager.Instance.Resourcev1ResourceClaimConfig_DeviceClasses.CurrentValue()!,
                Field = resource => string.Join(", ", GetRequestedDeviceClasses(resource)),
            },
            new ResourceListColumn<Resourcev1ResourceClaim, string>()
            {
                Key = "devices",
                Name = ResourcesLanguageManager.Instance.Resourcev1ResourceClaimConfig_Devices.CurrentValue()!,
                Field = resource => string.Join(", ",
                    resource.Status?.Allocation?.Devices?.Results?
                        .Select(result => $"{result.Driver}/{result.Pool}/{result.Device}") ?? []),
            },
            new ResourceListColumn<Resourcev1ResourceClaim, string>()
            {
                Key = "node",
                Name = ResourcesLanguageManager.Instance.Resourcev1ResourceClaimConfig_Node.CurrentValue()!,
                Field = GetAllocatedNodeName,
            },
            AgeColumn(),
        ];
    }

    private static string GetState(Resourcev1ResourceClaim resource)
    {
        if (resource.Status?.Allocation is null)
        {
            return "Pending";
        }

        var consumerCount = resource.Status.ReservedFor?.Count ?? 0;
        return consumerCount == 0 ? "Allocated" : $"In Use by {consumerCount}";
    }

    private static IEnumerable<string> GetRequestedDeviceClasses(Resourcev1ResourceClaim resource)
        => resource.Spec?.Devices?.Requests?
            .SelectMany(request => request.Exactly is not null
                ? [request.Exactly.DeviceClassName]
                : request.FirstAvailable?.Select(subrequest => subrequest.DeviceClassName) ?? [])
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.Ordinal)
            ?? [];

    private static string GetAllocatedNodeName(Resourcev1ResourceClaim resource)
    {
        var terms = resource.Status?.Allocation?.NodeSelector?.NodeSelectorTerms;
        if (terms is not { Count: 1 })
        {
            return string.Empty;
        }

        var values = terms[0].MatchFields?
            .FirstOrDefault(field => field.Key == "metadata.name" && field.OperatorProperty == "In")?
            .Values;

        return values is { Count: 1 } ? values[0] : string.Empty;
    }
}
