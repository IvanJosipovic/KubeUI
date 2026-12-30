using System.Windows.Input;
using FluentIcons.Common;
using KubernetesClient.Informer.Client;
using KubeUI.Features.Clusters.Assets;
using KubeUI.Features.Clusters.Workspace;
using KubeUI.Features.Resources.Assets;
using KubeUI.Kubernetes;
using Swordfish.NET.Collections;

namespace KubeUI.App.Shell.Navigation;

/// <summary>One fixed cluster-level navigation link.</summary>
/// <param name="Key">Stable key used in the link id and target resolution.</param>
/// <param name="Name">Localized display name.</param>
/// <param name="Order">Sort position relative to siblings.</param>
/// <param name="Icon">Link icon.</param>
internal sealed record NavigationTarget(string Key, string Name, int Order, Icon Icon);

public static class NavigationTargets
{
    public const string ClusterSettings = "cluster-settings";
    public const string ClusterWorkspace = "cluster-workspace";
    public const string PortForwarders = "port-forwarders";
    public const string Visualization = "visualization";
    public const string LoadYaml = "load-yaml";
    public const string LoadFolder = "load-folder";

    /// <summary>Gets the fixed links every connected cluster shows above its sections.</summary>
    internal static IReadOnlyList<NavigationTarget> FixedClusterLinks { get; } =
    [
        new(ClusterWorkspace, AppLanguageManager.Instance.ClusterView_Title.CurrentValue()!, -500, Icon.Desktop),
        new(Visualization, ResourcesLanguageManager.Instance.VisualizationView_Title.CurrentValue()!, -490, Icon.DataUsage),
        new(ClusterSettings, ClustersLanguageManager.Instance.ClusterSettingsView_Title.CurrentValue()!, -480, Icon.Settings),
        new(LoadYaml, AppLanguageManager.Instance.NavigationView_LoadYaml.CurrentValue()!, -470, Icon.ArrowUpload),
        new(LoadFolder, AppLanguageManager.Instance.NavigationView_LoadFolder.CurrentValue()!, -460, Icon.FolderAdd),
    ];

    internal static NavigationTarget Find(string key)
        => FixedClusterLinks.First(target => string.Equals(target.Key, key, StringComparison.Ordinal));
}

public interface IExpandableNavigationNode
{
    bool IsExpanded { get; set; }
}

public partial class ClusterNavigationNode : NavigationItem, IDisposable
{
    private string _runtimeName;

    public ClusterNavigationNode(ClusterWorkspace cluster)
    {
        Cluster = cluster;
        _runtimeName = cluster.Runtime.Name;
        if (cluster.Runtime is INotifyPropertyChanged runtime)
        {
            runtime.PropertyChanged += OnRuntimePropertyChanged;
        }
        UpdateConnectionNavigation(cluster.Runtime.Connected);
    }

    public ClusterWorkspace Cluster { get; }

    public string ConnectionMenuHeader => Cluster.Runtime.Connected
        ? AppLanguageManager.Instance.NavigationView_ContextMenu_Disconnect.CurrentValue()!
        : AppLanguageManager.Instance.NavigationView_ContextMenu_Connect.CurrentValue()!;

    public Icon ConnectionMenuIcon => Cluster.Runtime.Connected
        ? Icon.Dismiss
        : Icon.Link;

    private void OnRuntimePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IClusterRuntime.Connected))
        {
            OnPropertyChanged(nameof(ConnectionMenuHeader));
            OnPropertyChanged(nameof(ConnectionMenuIcon));
        }
    }

    [ObservableProperty]
    public partial ICommand? ToggleConnectionCommand { get; set; }

    [ObservableProperty]
    public partial ICommand? OpenSettingsCommand { get; set; }

    [ObservableProperty]
    public partial ICommand? OpenInformerStatsCommand { get; set; }

    internal void UpdateNavigationIds(string oldName, string newName)
    {
        if (string.Equals(oldName, newName, StringComparison.Ordinal))
        {
            return;
        }

        var oldPrefix = oldName + "-";
        foreach (var item in NavigationItems)
        {
            UpdateNavigationId(item, oldPrefix, newName);
        }
    }

    internal void UpdateNavigationName(string newName)
    {
        UpdateNavigationIds(_runtimeName, newName);
        _runtimeName = newName;
    }

    private static void UpdateNavigationId(NavigationItem item, string oldPrefix, string newName)
    {
        if (item.Id.StartsWith(oldPrefix, StringComparison.Ordinal))
        {
            item.Id = newName + item.Id[(oldPrefix.Length - 1)..];
        }

        foreach (var child in item.NavigationItems)
        {
            UpdateNavigationId(child, oldPrefix, newName);
        }
    }

    internal void UpdateConnectionNavigation(bool connected)
    {
        NavigationItems.Clear();
        if (!connected)
        {
            return;
        }

        foreach (var target in NavigationTargets.FixedClusterLinks)
        {
            NavigationItems.Add(new NavigationLink
            {
                Cluster = Cluster,
                Id = $"{Cluster.Runtime.Name}-{target.Key}",
                Name = target.Name,
                ViewModelKey = target.Key,
                Order = target.Order,
                FluentIcon = target.Icon,
            });
        }
    }

    public void Dispose()
    {
        if (Cluster.Runtime is INotifyPropertyChanged runtime)
        {
            runtime.PropertyChanged -= OnRuntimePropertyChanged;
        }

        GC.SuppressFinalize(this);
    }
}

public partial class NavigationItem : ObservableObject, IExpandableNavigationNode
{
    [ObservableProperty]
    public partial string Id { get; set; }

    [ObservableProperty]
    public partial string? SvgIcon { get; set; }

    [ObservableProperty]
    public partial string? SvgIconDark { get; set; }

    [ObservableProperty]
    public partial string? StyleIcon { get; set; }

    [ObservableProperty]
    public partial Icon? FluentIcon { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<NavigationItem> NavigationItems { get; set; } = new ObservableSortedCollection<NavigationItem>(new NavigationItemOrderComparer());

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial int Order { get; set; }
}

public partial class NavigationLink : NavigationItem
{
    [ObservableProperty]
    public partial ClusterWorkspace Cluster { get; set; }

    [ObservableProperty]
    public partial string? ViewModelKey { get; set; }

    [ObservableProperty]
    public partial string? DocumentId { get; set; }

    [ObservableProperty]
    public partial GroupApiVersionKind? ResourceKind { get; set; }

    [ObservableProperty]
    public partial IObservable<int>? Count { get; set; }

    internal GroupApiVersionKind? CountResourceKind { get; set; }

    [ObservableProperty]
    public partial ICommand? OpenCommand { get; set; }

    [ObservableProperty]
    public partial ICommand? OpenInNewTabCommand { get; set; }

    [ObservableProperty]
    public partial IImage? ResourceIcon { get; set; }
}

public class NavigationItemNameComparer : IComparer<NavigationItem>
{
    public int Compare(NavigationItem? x, NavigationItem? y)
    {
        return x?.Name.CompareTo(y?.Name, StringComparison.Ordinal) ?? 0;
    }
}

public class NavigationItemOrderComparer : IComparer<NavigationItem>
{
    public int Compare(NavigationItem? x, NavigationItem? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var order = x.Order.CompareTo(y.Order);

        if (order != 0)
        {
            return order;
        }

        var name = string.Compare(x.Name, y.Name, StringComparison.Ordinal);

        if (name != 0)
        {
            return name;
        }

        return string.Compare(x.Id, y.Id, StringComparison.Ordinal);
    }
}
