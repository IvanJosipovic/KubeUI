using System.Globalization;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using DynamicData;
using KubernetesClient.Informer.Client;
using KubeUI.Features.Clusters.Workspace;
using KubeUI.Kubernetes;

namespace KubeUI.Features.Clusters.InformerStats;

public sealed partial class ClusterInformerStatsViewModel : ViewModelBase, IInitializeCluster, IDisposable
{
    private readonly IThreadDispatcher _dispatcher;
    private readonly SourceCache<ClusterInformerStatsRow, IResourceInformer> _rows = new(static row => row.Informer);
    private readonly Dictionary<GroupApiVersionKind, (IResourceContainer Container, IDisposable Subscription)> _containerSubscriptions = [];
    private readonly IDisposable _countSubscription;
    private readonly DynamicTableViewSource<ClusterInformerStatsRow, IResourceInformer> _tableSource;
    private IClusterRuntime? _runtime;
    private bool _disposed;

    public ClusterInformerStatsViewModel(IThreadDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _countSubscription = _rows.CountChanged.Subscribe(count => InformerCount = count);
        _tableSource = new DynamicTableViewSource<ClusterInformerStatsRow, IResourceInformer>(
            _rows,
            static row => row.Informer,
            CreateColumns(),
            options: new DynamicTableViewSourceOptions
            {
                SelectionIdentityMode = DynamicTableViewSelectionIdentityMode.Key
            });
        _tableSource.SetSort([
            new DynamicTableViewSortDescriptor("kind", ListSortDirection.Ascending),
            new DynamicTableViewSortDescriptor("apiGroup", ListSortDirection.Ascending),
        ]);
    }

    public ClusterWorkspace? Cluster { get; private set; }

    public IDynamicTableViewSource TableSource
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _tableSource;
        }
    }

    [ObservableProperty]
    public partial int InformerCount { get; private set; }

    public static string GetDocumentId(ClusterWorkspace cluster)
        => $"{nameof(ClusterInformerStatsViewModel)}-{cluster.InstanceId:N}";

    public void Initialize(ClusterWorkspace cluster)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_runtime is not null)
        {
            _runtime.ResourceSeeded -= OnResourceSeeded;
            _runtime.ResourceContainerAdded -= OnResourceContainerAdded;
            _runtime.ResourceUnseeded -= OnResourceUnseeded;
        }

        DetachAllContainers();
        Cluster = cluster;
        _runtime = cluster.Runtime;
        _runtime.ResourceSeeded += OnResourceSeeded;
        _runtime.ResourceContainerAdded += OnResourceContainerAdded;
        _runtime.ResourceUnseeded += OnResourceUnseeded;
        Id = GetDocumentId(cluster);
        Title = string.Format(
            CultureInfo.CurrentCulture,
            ClustersLanguageManager.Instance.ClusterInformerStatsView_TitleFormat.CurrentValue()!,
            cluster.DisplayName);

        foreach (var pair in cluster.Runtime.Objects)
        {
            if (cluster.Runtime.Objects.TryGetValue(pair.Key, out var current) && ReferenceEquals(pair.Value, current))
            {
                AttachContainer(pair.Key, pair.Value);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_runtime is not null)
        {
            _runtime.ResourceSeeded -= OnResourceSeeded;
            _runtime.ResourceContainerAdded -= OnResourceContainerAdded;
            _runtime.ResourceUnseeded -= OnResourceUnseeded;
        }

        DetachAllContainers();
        _tableSource.Dispose();
        _countSubscription.Dispose();
        _rows.Dispose();
    }

    internal static IReadOnlyList<DynamicTableViewColumn<ClusterInformerStatsRow>> CreateColumns()
    {
        var kindColumn = DynamicTableViewColumn<ClusterInformerStatsRow>.Create(
            "kind",
            ClustersLanguageManager.Instance.ClusterInformerStatsView_Kind.CurrentValue()!,
            static row => row.Kind.Kind);
        var apiGroupColumn = DynamicTableViewColumn<ClusterInformerStatsRow>.Create(
            "apiGroup",
            ClustersLanguageManager.Instance.ClusterInformerStatsView_ApiGroup.CurrentValue()!,
            static row => row.Kind.Group ?? string.Empty);
        var apiVersionColumn = DynamicTableViewColumn<ClusterInformerStatsRow>.Create(
            "apiVersion",
            ClustersLanguageManager.Instance.ClusterInformerStatsView_ApiVersion.CurrentValue()!,
            static row => row.Kind.ApiVersion);
        var namespaceColumn = DynamicTableViewColumn<ClusterInformerStatsRow>.Create(
            "namespace",
            ClustersLanguageManager.Instance.ClusterInformerStatsView_Namespace.CurrentValue()!,
            static row => row.Namespace);
        var statusColumn = DynamicTableViewColumn<ClusterInformerStatsRow>.Create(
            "status",
            ClustersLanguageManager.Instance.ClusterInformerStatsView_Status.CurrentValue()!,
            static row => row.Status);
        var cacheColumn = DynamicTableViewColumn<ClusterInformerStatsRow>.Create(
            "cacheItemCount",
            ClustersLanguageManager.Instance.ClusterInformerStatsView_CachedResources.CurrentValue()!,
            static row => row.CacheItemCount);

        kindColumn.Width = new GridLength(1.4, GridUnitType.Star);
        apiGroupColumn.Width = new GridLength(1.5, GridUnitType.Star);
        return [kindColumn, apiGroupColumn, apiVersionColumn, namespaceColumn, cacheColumn, statusColumn];
    }

    private void OnResourceSeeded(IClusterRuntime runtime, GroupApiVersionKind kind)
    {
        _dispatcher.Invoke(() =>
        {
            if (ReferenceEquals(runtime, _runtime) && runtime.Objects.TryGetValue(kind, out var value))
            {
                AttachContainer(kind, value);
            }
        });
    }

    private void OnResourceContainerAdded(IClusterRuntime runtime, GroupApiVersionKind kind, object container)
    {
        _ = _dispatcher.Scheduler.Schedule(() =>
        {
            if (ReferenceEquals(runtime, _runtime)
                && runtime.Objects.TryGetValue(kind, out var current)
                && ReferenceEquals(current, container))
            {
                AttachContainer(kind, container);
            }
        });
    }

    private void OnResourceUnseeded(IClusterRuntime runtime, GroupApiVersionKind kind, object container)
    {
        _dispatcher.Invoke(() =>
        {
            if (ReferenceEquals(runtime, _runtime)
                && _containerSubscriptions.TryGetValue(kind, out var attached)
                && ReferenceEquals(attached.Container, container))
            {
                DetachContainer(kind);
            }
        });
    }

    private void AttachContainer(GroupApiVersionKind kind, object value)
    {
        if (_disposed || value is not IResourceContainer container)
        {
            return;
        }

        if (_containerSubscriptions.TryGetValue(kind, out var attached))
        {
            if (ReferenceEquals(attached.Container, container))
            {
                return;
            }

            DetachContainer(kind);
        }

        var subscription = container.Informers
            .Connect()
            .ObserveOn(_dispatcher.Scheduler)
            .AddKey(static informer => informer)
            .Transform(informer => new ClusterInformerStatsRow(
                informer,
                kind,
                GetNamespaceDisplay(kind, informer),
                container,
                _dispatcher))
            .OnItemRemoved(static row => row.Release())
            .PopulateInto(_rows);
        _containerSubscriptions.Add(kind, (container, subscription));
    }

    private string GetNamespaceDisplay(
        GroupApiVersionKind kind,
        IResourceInformer informer)
    {
        if (!_runtime!.IsResourceNamespaced(kind))
        {
            return ClustersLanguageManager.Instance.ClusterInformerStatsView_NotNamespaced.CurrentValue()!;
        }

        if (informer.Namespace is { } @namespace)
        {
            return @namespace;
        }

        return ClustersLanguageManager.Instance.ClusterInformerStatsView_AllNamespaces.CurrentValue()!;
    }

    private void DetachContainer(GroupApiVersionKind kind)
    {
        if (!_containerSubscriptions.Remove(kind, out var attached))
        {
            return;
        }

        attached.Subscription.Dispose();
        foreach (var row in _rows.Items.Where(row => ReferenceEquals(row.Container, attached.Container)).ToArray())
        {
            _rows.Remove(row.Informer);
            row.Release();
        }
    }

    private void DetachAllContainers()
    {
        foreach (var kind in _containerSubscriptions.Keys.ToArray())
        {
            DetachContainer(kind);
        }

        _rows.Clear();
    }
}

internal sealed partial class ClusterInformerStatsRow : ObservableObject
{
    private readonly IThreadDispatcher _dispatcher;
    private readonly IDisposable _countSubscription;
    private readonly INotifyPropertyChanged? _notifier;
    private bool _released;

    public ClusterInformerStatsRow(
        IResourceInformer informer,
        GroupApiVersionKind kind,
        string @namespace,
        IResourceContainer container,
        IThreadDispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        Informer = informer;
        Container = container;
        Kind = kind;
        Namespace = @namespace;
        _notifier = informer as INotifyPropertyChanged;
        if (_notifier is not null)
        {
            _notifier.PropertyChanged += OnInformerPropertyChanged;
        }

        _dispatcher.Invoke(() => Status = Informer.Status);
        _countSubscription = container.ConnectCount(informer.Namespace)
            .ObserveOn(_dispatcher.Scheduler)
            .Subscribe(count =>
            {
                if (!_released)
                {
                    CacheItemCount = count;
                }
            });
    }

    public IResourceInformer Informer { get; }

    public IResourceContainer Container { get; }

    public GroupApiVersionKind Kind { get; }

    public string Namespace { get; }

    [ObservableProperty]
    public partial ResourceInformerStatus Status { get; private set; }

    [ObservableProperty]
    public partial int CacheItemCount { get; private set; }

    public void Release()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        if (_notifier is not null)
        {
            _notifier.PropertyChanged -= OnInformerPropertyChanged;
        }

        _countSubscription.Dispose();
    }

    private void OnInformerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null
            || string.Equals(e.PropertyName, nameof(IResourceInformer.Status), StringComparison.Ordinal))
        {
            _dispatcher.Invoke(() =>
            {
                if (!_released)
                {
                    Status = Informer.Status;
                }
            });
        }
    }
}
