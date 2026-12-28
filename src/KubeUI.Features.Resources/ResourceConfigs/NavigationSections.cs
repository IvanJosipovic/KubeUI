namespace KubeUI.Features.Resources;

/// <summary>Built-in navigation sections shared by statically registered resource kinds.</summary>
public static class NavigationSections
{
    /// <summary>Stable id of the Workloads section.</summary>
    public const string WorkloadsId = "workloads";
    /// <summary>Stable id of the Configuration section.</summary>
    public const string ConfigurationId = "configuration";
    /// <summary>Stable id of the Network section.</summary>
    public const string NetworkId = "network";
    /// <summary>Stable id of the Devices section.</summary>
    public const string DevicesId = "devices";
    /// <summary>Stable id of the Storage section.</summary>
    public const string StorageId = "storage";
    /// <summary>Stable id of the Access Control section.</summary>
    public const string AccessControlId = "access-control";
    /// <summary>Stable id of the Custom Resources section.</summary>
    public const string CustomResourcesId = "custom-resources";
    /// <summary>Stable id of the Integrations section.</summary>
    public const string IntegrationsId = "integrations";
    /// <summary>Legacy Cilium section id. Cilium is now grouped under the Network section.</summary>
    [Obsolete("Cilium is grouped under the Network section. Use NetworkId instead.")]
    public const string CiliumId = "cilium";
    /// <summary>Gets the Workloads section.</summary>
    public static NavigationSection Workloads { get; } = new(
        WorkloadsId, ResourcesLanguageManager.Instance.ResourceConfig_Category_Workloads.CurrentValue()!, 8, null);

    /// <summary>Gets the Configuration section.</summary>
    public static NavigationSection Configuration { get; } = new(
        ConfigurationId, ResourcesLanguageManager.Instance.ResourceConfig_Category_Configuration.CurrentValue()!, 9, null);

    /// <summary>Gets the Network section.</summary>
    public static NavigationSection Network { get; } = new(
        NetworkId, ResourcesLanguageManager.Instance.ResourceConfig_Category_Network.CurrentValue()!, 10, null);

    /// <summary>Gets the Devices section.</summary>
    public static NavigationSection Devices { get; } = new(
        DevicesId, ResourcesLanguageManager.Instance.ResourceConfig_Category_Devices.CurrentValue()!, 11, null);

    /// <summary>Gets the Storage section.</summary>
    public static NavigationSection Storage { get; } = new(
        StorageId, ResourcesLanguageManager.Instance.ResourceConfig_Category_Storage.CurrentValue()!, 12, null);

    /// <summary>Gets the Access Control section.</summary>
    public static NavigationSection AccessControl { get; } = new(
        AccessControlId, ResourcesLanguageManager.Instance.ResourceConfig_Category_AccessControl.CurrentValue()!, 13, null);

    /// <summary>Gets the Custom Resources section.</summary>
    public static NavigationSection CustomResources { get; } = new(
        CustomResourcesId, ResourcesLanguageManager.Instance.ResourceConfig_Category_CustomResourceDefinitions.CurrentValue()!, 15, null);

    /// <summary>Gets the Integrations section.</summary>
    public static NavigationSection Integrations { get; } = new(
        IntegrationsId, ResourcesLanguageManager.Instance.ResourceConfig_Category_Integrations.CurrentValue()!, 16, null);

    /// <summary>Order used by navigation sections immediately before custom resources.</summary>
    public static int BeforeCustomResourcesOrder => CustomResources.Order - 1;

    /// <summary>Order used by navigation sections that follow the custom resources section.</summary>
    public static int AfterCustomResourcesOrder => CustomResources.Order + 1;

    /// <summary>Gets all built-in sections in display order.</summary>
    /// <summary>Gets all built-in sections in display order.</summary>
    public static IReadOnlyList<NavigationSection> BuiltIn { get; } =
    [
        Workloads,
        Configuration,
        Network,
        Devices,
        Storage,
        AccessControl,
        CustomResources,
        Integrations,
    ];

    /// <summary>Finds a built-in section by id.</summary>
    /// <summary>Finds a built-in section by id.</summary>
    /// <param name="id">Stable section id.</param>
    /// <returns>The matching section, or <see langword="null"/>.</returns>
    public static NavigationSection? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        foreach (var section in BuiltIn)
        {
            if (string.Equals(section.Id, id, StringComparison.Ordinal))
            {
                return section;
            }
        }

        return null;
    }
}
