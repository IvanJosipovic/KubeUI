using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Reactive.Linq;
using System.Text;
using DynamicData;
using DynamicData.Binding;
using k8s;
using k8s.KubeConfigModels;
using k8s.Models;
using KubernetesClient.Informer.Client;
using KubeUI.Kubernetes.Client;
using KubeUI.Kubernetes.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace KubeUI.Kubernetes;

public sealed partial class Cluster : ObservableObject, IClusterRuntime, IClusterAuthorization, IAsyncDisposable
{
    public IClusterAuthorization Permissions => this;

    /// <inheritdoc />
    public IClusterMetrics Metrics => _metricsService;

    private readonly IKubernetesJsonSerializer _jsonSerializer;
    private readonly IKubernetesYamlSerializer _yamlSerializer;

    private ILoggerFactory _loggerFactory;

    private ILogger<Cluster> _logger;

    private KubernetesOpenApiSchemaLoader _openApiSchemaLoader;
    private KubernetesApiDiscoveryClient? _discoveryClient;
    private ApiDiscoveryRefreshCoordinator? _apiDiscoveryRefreshCoordinator;
    private ApiDiscoverySnapshot? _apiDiscoverySnapshot;

    private IClusterSettingsStore _settings;

    private IServiceProvider _serviceProvider;

    private IThreadDispatcher _dispatcher;
    private readonly IMetricsService _metricsService;

    public event Action<WatchEventType, GroupApiVersionKind, IKubernetesObject<V1ObjectMeta>>? OnChange;
    public event Action<IClusterRuntime>? NamespaceSelectionRequired;
    public event Action<IClusterRuntime, GroupApiVersionKind>? ResourceSeeded;
    public event Action<IClusterRuntime, GroupApiVersionKind>? ResourceUnseeded;

    /// <inheritdoc />
    public event Action<IClusterRuntime, ApiDiscoverySnapshot>? ApiDiscoverySnapshotRefreshed;

    private readonly SemaphoreSlim _connectionLimiter = new(1, 1);
    private readonly SemaphoreSlim _connectionLifecycleLimiter = new(1, 1);
    private CancellationTokenSource? _metricsInitializationCancellation;
    private Task? _metricsInitializationTask;
    private int _disposeStarted;

    private CancellationTokenSource? _resourceInformerCancellationTokenSource = new();
    private readonly Lock _resourceInformerCancellationGate = new();
    private bool _resourceInformerStopping;
    private ConcurrentBag<Task> _resourceInformerTasks = [];
    private IDisposable? _namespaceSubscription;

    internal TimeSpan ResourceInformerShutdownTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public ConcurrentDictionary<GroupApiVersionKind, object> Objects { get; } = [];

    internal int ActiveResourceInformerTaskCount => _resourceInformerTasks.Count(static task => !task.IsCompleted);

    IReadOnlyDictionary<GroupApiVersionKind, object> IClusterRuntime.Objects => Objects;

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string KubeConfigPath { get; set; }

    [ObservableProperty]
    public partial K8SConfiguration KubeConfig { get; set; }

    [ObservableProperty]
    public partial ClusterStatus Status { get; set; }

    [ObservableProperty]
    public partial string? LastError { get; set; }

    [ObservableProperty]
    public partial bool Connected { get; set; }

    [ObservableProperty]
    public partial IKubernetes? Client { get; set; }

    /// <summary>
    /// Creates the Kubernetes client used by <see cref="Connect"/>.
    /// </summary>
    public Func<KubernetesClientConfiguration, IKubernetes>? KubernetesClientFactory { get; set; }

    /// <summary>
    /// Gets or sets the model catalog used to resolve registered and cluster-specific resource models.
    /// </summary>
    [ObservableProperty]
    public partial ClusterModelCatalog ModelCatalog { get; set; }

    /// <inheritdoc />
    public ApiDiscoverySnapshot? ApiDiscoverySnapshot => _apiDiscoverySnapshot;

    [ObservableProperty]
    public partial ReadOnlyObservableCollection<V1Namespace> Namespaces { get; set; }

    /// <summary>
    /// Initializes a cluster runtime and its model catalog.
    /// </summary>
    /// <param name="logger">Cluster logger.</param>
    /// <param name="loggerFactory">Logger factory used by resource informers.</param>
    /// <param name="modelCatalog">Model catalog owned by this cluster.</param>
    /// <param name="settings">Cluster settings store.</param>
    /// <param name="serviceProvider">Application service provider.</param>
    /// <param name="dispatcher">Dispatcher used for UI-bound observable updates.</param>
    /// <param name="jsonSerializer">Serializer used for Kubernetes JSON payloads.</param>
    /// <param name="yamlSerializer">Serializer used for Kubernetes YAML documents.</param>
    /// <param name="metricsService">Optional metrics service.</param>
    /// <param name="authorizationOptions">Authorization behavior options.</param>
    public Cluster(ILogger<Cluster> logger, ILoggerFactory loggerFactory, ClusterModelCatalog modelCatalog, IClusterSettingsStore settings, IServiceProvider serviceProvider, IThreadDispatcher dispatcher, IKubernetesJsonSerializer jsonSerializer, IKubernetesYamlSerializer yamlSerializer, IMetricsService? metricsService = null, IOptions<ClusterAuthorizationOptions>? authorizationOptions = null)
    {
        _loggerFactory = loggerFactory;
        _logger = logger;
        _portForwardSessionFactory = new KubernetesPortForwardSessionFactory(this);
        _jsonSerializer = jsonSerializer;
        _yamlSerializer = yamlSerializer;
        ModelCatalog = modelCatalog;
        _openApiSchemaLoader = new(
            ModelCatalog.OpenApiSchemas,
            loggerFactory.CreateLogger<KubernetesOpenApiSchemaLoader>());
        _settings = settings;
        _serviceProvider = serviceProvider;
        _metricsService = metricsService ?? serviceProvider.GetService<IMetricsService>() ?? new NullMetricsService();
        _dispatcher = dispatcher;
        _authorizationOptions = authorizationOptions?.Value ?? new ClusterAuthorizationOptions();
    }

    private ClusterAuthorizationOptions _authorizationOptions;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            return;
        }

        await _connectionLifecycleLimiter.WaitAsync().ConfigureAwait(false);
        try
        {
            StopNamespaceSubscription();
            await StopMetricsInitializationAsync().ConfigureAwait(false);
            if (_metricsService is IDisposable metricsDisposable)
            {
                metricsDisposable.Dispose();
            }
            await StopResourceInformersAsync().ConfigureAwait(false);
            _openApiSchemaLoader.Dispose();
            _connectionLimiter.Dispose();
        }
        finally
        {
            _connectionLifecycleLimiter.Release();
        }
    }

    private Activity? StartClusterActivity(string activityName, ActivityKind activityKind = ActivityKind.Internal)
    {
        var activity = KubeInstrumentation.Source.StartActivity(activityName, activityKind);
        activity?.SetTag("kubernetes.cluster.name", Name);
        return activity;
    }

    public async Task Connect()
    {
        using var activity = StartClusterActivity(nameof(Connect));

        await _connectionLifecycleLimiter.WaitAsync();
        try
        {
            if (Volatile.Read(ref _disposeStarted) != 0)
            {
                return;
            }

            await _connectionLimiter.WaitAsync();
            // Avoid allocating the logging args array when information logging is disabled.
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Connecting to {Name}", Name);
            }

            var wasConnected = Connected;

            try
            {
                if (!Connected)
                {
                    try
                    {
                        Status = ClusterStatus.Connecting;
                        LastError = null;
                        ResetAuthorizationIndex();
                        KubernetesClientConfiguration config;

                        if (string.IsNullOrEmpty(KubeConfigPath))
                        {
                            config = KubernetesClientConfiguration.BuildConfigFromConfigObject(KubeConfig, Name);
                        }
                        else
                        {
                            config = KubernetesClientConfiguration.BuildConfigFromConfigFile(KubeConfigPath, Name);
                        }

                        if (KubernetesClientFactory is null)
                        {
                            // build a custom pipeline for HTTP calls
                            var pipe = new ResiliencePipelineBuilder<HttpResponseMessage>()
                            {
                                Name = "Cluster",
                                InstanceName = Name
                            }
                            .AddRetry(ClusterHttpResilience.CreateRetryOptions())
                            .ConfigureTelemetry(_loggerFactory);

                            var handler = new OperationKeyHandler(InvalidatePermissionsAfterForbiddenResponse, _authorizationOptions.ForbiddenCoalesceWindow)
                            {
                                InnerHandler = new ResilienceHandler(pipe.Build())
                            };

                            _jsonSerializer.ConfigureClient(config);
                            Client = new k8s.Kubernetes(config, handler);
                        }
                        else
                        {
                            _jsonSerializer.ConfigureClient(config);
                            Client = KubernetesClientFactory(config);
                        }

                        StartResourceInformerLifetime();
                        _apiDiscoveryRefreshCoordinator ??= new ApiDiscoveryRefreshCoordinator(
                            RefreshApiGroupDiscoveryListCoreAsync,
                            _resourceInformerCancellationTokenSource!.Token);

                        await UpdateNamespacePermission().ConfigureAwait(true);

                        // Establish the coarse capability snapshot before background
                        // consumers (metrics, informers) start asking for permissions.
                        await RefreshAuthorizationSnapshotAsync().ConfigureAwait(true);

                        await SeedResource<V1Namespace>(true).ConfigureAwait(true);
                        var namespaceCache = GetResourceSourceCache<V1Namespace>();

                        // Cant list Namespaces
                        if (!ListNamespaces)
                        {
                            var namespaces = _settings.GetClusterNamespaces(this);

                            if (namespaces.Count == 0)
                            {
                                Connected = false;
                                Status = ClusterStatus.Errored;
                                LastError = "Unable to connect because the cluster cannot list namespaces and no fallback namespaces are configured.";
                                await CleanupFailedConnectionAsync().ConfigureAwait(false);
                                NamespaceSelectionRequired?.Invoke(this);
                                _logger.LogWarning(
                                    "Cluster {Name} cannot list namespaces and has no configured namespace fallback.",
                                    Name);
                                return;
                            }

                            foreach (var item in namespaces)
                            {
                                namespaceCache.AddOrUpdate(new V1Namespace() { Metadata = new() { Name = item, Uid = item } });
                            }
                        }

                        StopNamespaceSubscription();
                        _namespaceSubscription = namespaceCache
                            .Connect()
                            .ObserveOn(_dispatcher.Scheduler)
                            .SortAndBind(out var filteredObjects, SortExpressionComparer<V1Namespace>.Ascending(p => p.Name()))
                            .Subscribe((_) => { }, (y) => _logger.LogError(y, "Error Namespace Observable"));

                        Namespaces = filteredObjects;

                        Connected = true;
                        Status = ClusterStatus.Connected;
                        LastError = null;

                        _ = RefreshApiGroupDiscoveryListAsync();
                        _ = EnsureOpenApiSchemasAsync();
                    }
                    catch (Exception ex)
                    {
                        activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                        _logger.LogError(ex, "Error connecting to {Name}", Name);

                        Connected = false;

                        Status = ClusterStatus.Errored;
                        LastError = ex.Message;
                        await CleanupFailedConnectionAsync().ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                _connectionLimiter.Release();
                // Avoid allocating the logging args array when information logging is disabled.
                if (_logger.IsEnabled(LogLevel.Information))
                {
                    _logger.LogInformation("Connected to {Name}", Name);
                }
            }

            if (Connected)
            {
                if (!wasConnected)
                {
                    _ = StartMetricsInitialization();
                }
            }
        }
        finally
        {
            _connectionLifecycleLimiter.Release();
        }

    }

    private async Task CleanupFailedConnectionAsync()
    {
        StopPortForwarders();
        StopNamespaceSubscription();
        await StopResourceInformersAsync().ConfigureAwait(false);
        ClearDynamicCustomResourceDefinitions();
        ClearSeededResources();
        Client = null;
        _openApiSchemaLoader.Reset();
        _discoveryClient = null;
        _apiDiscoverySnapshot = null;
        ResetAuthorizationIndex();
    }

    public async Task Disconnect()
    {
        if (Volatile.Read(ref _disposeStarted) != 0)
        {
            return;
        }

        await _connectionLifecycleLimiter.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopMetricsInitializationAsync().ConfigureAwait(false);
            await _connectionLimiter.WaitAsync().ConfigureAwait(false);
            // Avoid allocating the logging args array when information logging is disabled.
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Disconnecting from {Name}", Name);
            }

            try
            {
                StopPortForwarders();
                StopNamespaceSubscription();

                await StopResourceInformersAsync().ConfigureAwait(false);
                ClearDynamicCustomResourceDefinitions();
                ClearSeededResources();

                if (Client is IDisposable disposableClient)
                {
                    disposableClient.Dispose();
                }

                Client = null;
                Connected = false;
                _openApiSchemaLoader.Reset();
                _discoveryClient = null;
                _apiDiscoverySnapshot = null;

                Status = ClusterStatus.None;
                LastError = null;
                ResetAuthorizationIndex();
            }
            finally
            {
                _connectionLimiter.Release();
            }

            // Avoid allocating the logging args array when information logging is disabled.
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Disconnected from {Name}", Name);
            }
        }
        finally
        {
            _connectionLifecycleLimiter.Release();
        }
    }

    /// <summary>Reapplies the configured metrics backend without disconnecting the Kubernetes client.</summary>
    public async Task ReinitializeMetricsAsync()
    {
        if (_metricsService is NullMetricsService || !Connected || Volatile.Read(ref _disposeStarted) != 0)
        {
            return;
        }

        Task? metricsInitializationTask = null;
        await _connectionLifecycleLimiter.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Connected || Volatile.Read(ref _disposeStarted) != 0)
            {
                return;
            }

            await StopMetricsInitializationAsync().ConfigureAwait(false);
            if (!Connected || Volatile.Read(ref _disposeStarted) != 0)
            {
                return;
            }

            metricsInitializationTask = StartMetricsInitialization();
        }
        finally
        {
            _connectionLifecycleLimiter.Release();
        }

        if (metricsInitializationTask is not null)
        {
            await metricsInitializationTask.ConfigureAwait(false);
        }
    }

    private Task StartMetricsInitialization()
    {
        var cancellation = new CancellationTokenSource();
        _metricsInitializationCancellation = cancellation;
        _metricsInitializationTask = Task.Run(() => InitializeMetricsAsync(cancellation.Token));
        return _metricsInitializationTask;
    }

    private async Task InitializeMetricsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _metricsService.InitializeAsync(this, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize metrics for cluster {Name}.", Name);
        }
    }

    private async Task StopMetricsInitializationAsync()
    {
        var cancellation = _metricsInitializationCancellation;
        var initializationTask = _metricsInitializationTask;
        _metricsInitializationCancellation = null;
        _metricsInitializationTask = null;

        cancellation?.Cancel();
        if (initializationTask is not null)
        {
            await initializationTask.ConfigureAwait(false);
        }

        cancellation?.Dispose();
        await _metricsService.StopAsync().ConfigureAwait(false);
    }

    public Task SeedResource<T>(bool waitForReady = false) where T : class, IKubernetesObject<V1ObjectMeta>, new()
        => SeedResource<T>(waitForReady, CancellationToken.None);

    public async Task SeedResource<T>(bool waitForReady, CancellationToken cancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        using var activity = StartClusterActivity(nameof(SeedResource) + "<" + typeof(T).Name + ">");

        var kind = GroupApiVersionKind.From<T>();
        ModelCatalog.RegisterResource(
            kind,
            typeof(T),
            (waitForReady, token) => SeedResource<T>(waitForReady, token));
        var container = (ContainerClass<T>)Objects.GetOrAdd(kind, _ => new ContainerClass<T>());
        var informerCancellationToken = GetResourceInformerCancellationToken();
        var seedTask = container.GetOrCreateSeedTask(() =>
            Task.Run(() => SeedResourceCoreAsync<T>(informerCancellationToken)));

        // Avoid allocating the logging args array when debug logging is disabled.
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Seed requested for {Kind}.", kind);
        }

        try
        {
            await seedTask.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (informerCancellationToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            container.RemoveSeedTask(seedTask);
            return;
        }
        catch
        {
            container.RemoveSeedTask(seedTask);

            throw;
        }

        if (waitForReady)
        {
            // Avoid allocating the logging args array when debug logging is disabled.
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Waiting for resource readiness for {Type}.", typeof(T));
            }

            using var readinessCancellation = CreateReadinessToken(informerCancellationToken, cancellationToken);
            await IsResourceReady<T>(readinessCancellation?.Token ?? informerCancellationToken).ConfigureAwait(false);

            // Avoid allocating the logging args array when debug logging is disabled.
            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Resource readiness reached for {Type}.", typeof(T));
            }
        }

        if (!container.IsSeeded)
        {
            container.RemoveSeedTask(seedTask);
        }
    }

    public Task SeedResource(GroupApiVersionKind kind, bool waitForReady = false)
        => SeedResource(kind, waitForReady, CancellationToken.None);

    public async Task SeedResource(GroupApiVersionKind kind, bool waitForReady, CancellationToken cancellationToken)
    {
        if (!ModelCatalog.IsCustomResource(kind))
        {
            if (!ModelCatalog.TryGetResourceSeeder(kind, out var seeder))
            {
                throw new ArgumentException($"Unknown resource kind {kind}.", nameof(kind));
            }

            await seeder(waitForReady, cancellationToken).ConfigureAwait(false);
            return;
        }

        var container = (ContainerClass<GenericKubernetesObject>)Objects.GetOrAdd(
            kind,
            _ => new ContainerClass<GenericKubernetesObject>());
        var informerCancellationToken = GetResourceInformerCancellationToken();
        if (informerCancellationToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var seedTask = container.GetOrCreateSeedTask(async () =>
        {
            var informers = new List<ResourceInformer<GenericKubernetesObject>>();
            if (CanI(kind, Verb.List) && CanI(kind, Verb.Watch))
            {
                informers.Add(CreateGenericResourceInformer(kind, container, null, informerCancellationToken));
            }
            else
            {
                if (!TryFindDiscoveryResource(kind))
                {
                    await RefreshApiGroupDiscoveryListAsync().WaitAsync(informerCancellationToken).ConfigureAwait(false);
                }

                if (!TryFindDiscoveryResource(kind) || !IsResourceNamespaced(kind))
                {
                    return;
                }

                foreach (var namespaceResource in GetResourceList<V1Namespace>())
                {
                    var @namespace = namespaceResource.Name();
                    if (string.IsNullOrWhiteSpace(@namespace)
                        || !CanI(kind, Verb.List, @namespace)
                        || !CanI(kind, Verb.Watch, @namespace))
                    {
                        continue;
                    }

                    informers.Add(CreateGenericResourceInformer(kind, container, @namespace, informerCancellationToken));
                }
            }

            using var readinessCancellation = CreateReadinessToken(informerCancellationToken, cancellationToken);
            await Task.WhenAll(informers.Select(informer => informer.ReadyAsync(
                readinessCancellation?.Token ?? informerCancellationToken))).ConfigureAwait(false);

            if (container.IsSeeded)
            {
                ResourceSeeded?.Invoke(this, kind);
            }
        });

        try
        {
            await seedTask.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (informerCancellationToken.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            container.RemoveSeedTask(seedTask);
            return;
        }
        catch
        {
            container.RemoveSeedTask(seedTask);
            throw;
        }

        if (waitForReady)
        {
            using var readinessCancellation = CreateReadinessToken(informerCancellationToken, cancellationToken);
            await IsResourceReady<GenericKubernetesObject>(kind, readinessCancellation?.Token ?? informerCancellationToken).ConfigureAwait(false);
        }

        if (!container.IsSeeded)
        {
            container.RemoveSeedTask(seedTask);
        }
    }

    private ResourceInformer<GenericKubernetesObject> CreateGenericResourceInformer(
        GroupApiVersionKind kind,
        ContainerClass<GenericKubernetesObject> container,
        string? @namespace,
        CancellationToken informerCancellationToken)
    {
        var informer = new ResourceInformer<GenericKubernetesObject>(
            Client ?? throw new InvalidOperationException("Cluster is not connected."),
            _serviceProvider.GetRequiredService<IHostApplicationLifetime>(),
            _loggerFactory.CreateLogger<ResourceInformer<GenericKubernetesObject>>(),
            @namespace: @namespace,
            resourceListLimit: 10000,
            groupApiVersionKind: kind);

        container.Informers.Add(informer);
        container.InformerRegistrations.Add(informer.Register(GetGenericResourceInformerCallback(kind)));
        informer.StartWatching();
        TrackResourceInformerTask(Task.Run(() => informer.RunInfinite(informerCancellationToken), CancellationToken.None));
        return informer;
    }

    private ResourceInformerCallback<IKubernetesObject<V1ObjectMeta>> GetGenericResourceInformerCallback(GroupApiVersionKind kind)
    {
        return new ResourceInformerCallback<IKubernetesObject<V1ObjectMeta>>((eventType, item) =>
        {
            if (item is not GenericKubernetesObject generic)
            {
                return;
            }

            ResourceInformerCallbackGuard.Execute(_logger, eventType, kind, generic, () =>
            {
                if (!Objects.TryGetValue(kind, out var objectContainer)
                    || objectContainer is not ContainerClass<GenericKubernetesObject> container)
                {
                    return;
                }

                switch (eventType)
                {
                    case WatchEventType.Added:
                    case WatchEventType.Modified:
                        container.Items.AddOrUpdate(generic);
                        break;
                    case WatchEventType.Deleted:
                        container.Items.Remove(generic);
                        break;
                }

                OnChange?.Invoke(eventType, kind, generic);
            });
        });
    }

    private async Task SeedResourceCoreAsync<T>(CancellationToken informerCancellationToken) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        // Avoid allocating the logging args array when debug logging is disabled.
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Starting seed initialization for {Type}.", typeof(T));
        }

        // Seeding before connect is valid; informer creation is guarded by permissions and happens after connect.
        var client = Client!;

        var kind = GroupApiVersionKind.From<T>();

        var container = (ContainerClass<T>)Objects.GetOrAdd(kind, _ => new ContainerClass<T>());

        if (CanI(kind, Verb.List, null, null, skipIncompleteRulesFallback: true)
            && CanI(kind, Verb.Watch, null, null, skipIncompleteRulesFallback: true))
        {
            var informer = new ResourceInformer<T>(client, _serviceProvider.GetRequiredService<IHostApplicationLifetime>(), _loggerFactory.CreateLogger<ResourceInformer<T>>(), resourceListLimit: 10000);
            container.Informers.Add(informer);
            container.InformerRegistrations.Add(informer.Register(GetResourceInformerCallback<T>()));
            informer.StartWatching();

            // RunInfinite handles cancellation internally; passing the token to Task.Run would skip the task and its cleanup.
            TrackResourceInformerTask(Task.Run(() => informer.RunInfinite(informerCancellationToken), CancellationToken.None));
        }
        else
        {
            if (!IsResourceNamespaced<T>())
            {
                if (!TryFindDiscoveryResource(kind))
                {
                    await RefreshApiGroupDiscoveryListAsync().WaitAsync(informerCancellationToken).ConfigureAwait(false);
                }

                if (!IsResourceNamespaced<T>())
                {
                    return;
                }
            }

            foreach (var item in GetResourceList<V1Namespace>())
            {
                var ns = item.Name();

                if (CanI(kind, Verb.List, ns, null, skipIncompleteRulesFallback: true)
                    && CanI(kind, Verb.Watch, ns, null, skipIncompleteRulesFallback: true))
                {
                    var informer = new ResourceInformer<T>(client, _serviceProvider.GetRequiredService<IHostApplicationLifetime>(), _loggerFactory.CreateLogger<ResourceInformer<T>>(), @namespace: ns, resourceListLimit: 10000);
                    container.Informers.Add(informer);
                    container.InformerRegistrations.Add(informer.Register(GetResourceInformerCallback<T>()));
                    informer.StartWatching();

                    // RunInfinite handles cancellation internally; passing the token to Task.Run would skip the task and its cleanup.
                    TrackResourceInformerTask(Task.Run(() => informer.RunInfinite(informerCancellationToken), CancellationToken.None));
                }
            }
        }

        // Avoid allocating the logging args array when debug logging is disabled.
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Finished seed initialization for {Type}.", typeof(T));
        }

        if (container.IsSeeded)
        {
            ResourceSeeded?.Invoke(this, kind);
        }
    }

    private ResourceInformerCallback<T> GetResourceInformerCallback<T>() where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        return new ResourceInformerCallback<T>((eventType, item) =>
        {
            var kind = GroupApiVersionKind.From<T>();
            ResourceInformerCallbackGuard.Execute(_logger, eventType, kind, item, () =>
            {
                var items = GetResourceSourceCache<T>();
                switch (eventType)
                {
                    case WatchEventType.Added:
                        RegisterCustomResourceDefinition(item as V1CustomResourceDefinition);
                        items.AddOrUpdate(item);
                        break;
                    case WatchEventType.Modified:
                        RegisterCustomResourceDefinition(item as V1CustomResourceDefinition);
                        items.AddOrUpdate(item);
                        break;
                    case WatchEventType.Deleted:
                        items.Remove(item);
                        if (item is V1CustomResourceDefinition crd2)
                        {
                            RemoveCustomResourceDefinitionArtifacts(crd2);
                        }
                        break;
                }

                if (item is V1CustomResourceDefinition definition)
                {
                    _apiDiscoveryRefreshCoordinator?.ObserveCustomResourceDefinitionEvent(eventType, definition);
                }

                OnChange?.Invoke(eventType, kind, item);
            });
        });
    }

    private Task RefreshApiGroupDiscoveryListAsync()
        => _apiDiscoveryRefreshCoordinator?.RefreshImmediatelyAsync() ?? Task.CompletedTask;

    private async Task<ApiDiscoverySnapshot?> RefreshApiGroupDiscoveryListCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!TryGetKubernetesClient(out var kubernetesClient))
            {
                // Avoid allocating the logging args array when debug logging is disabled.
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("Skipping API discovery refresh for disconnected cluster {Name}.", Name);
                }

                return null;
            }

            _discoveryClient ??= new KubernetesApiDiscoveryClient(kubernetesClient);
            await _discoveryClient.RefreshAsync(cancellationToken).ConfigureAwait(false);
            var snapshot = _discoveryClient.Snapshot
                ?? throw new InvalidOperationException("API discovery completed without a snapshot.");
            var removedKinds = ModelCatalog.ReplaceDiscoveredCustomResources(snapshot.Resources);
            foreach (var removedKind in removedKinds)
            {
                InvalidateSeededResource(removedKind);
            }

            _apiDiscoverySnapshot = snapshot;
            ApiDiscoverySnapshotRefreshed?.Invoke(this, snapshot);
            return snapshot;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
            _logger.LogError(ex, "Unable to refresh API discovery for cluster {Name}", Name);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task RefreshApiDiscoveryAsync()
    {
        var shutdownToken = GetResourceInformerCancellationToken();
        try
        {
            await RefreshApiGroupDiscoveryListAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
        }
    }

    private bool TryGetKubernetesClient([NotNullWhen(true)] out k8s.Kubernetes? client)
    {
        client = Client as k8s.Kubernetes;
        return client is not null;
    }

    /// <inheritdoc />
    public async Task<bool> EnsureOpenApiSchemasAsync()
    {
        if (Client is not k8s.Kubernetes kubernetesClient)
        {
            // No client means no schemas are available. Reporting false keeps hover from
            // caching a success across a later Connect.
            return false;
        }

        try
        {
            return await _openApiSchemaLoader.EnsureAsync(
                kubernetesClient,
                Name,
                _resourceInformerCancellationTokenSource?.Token ?? CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
            _logger.LogError(ex, "Unable to load OpenAPI schemas for cluster {Name}", Name);
            return false;
        }
    }

    private void RegisterCustomResourceDefinition(V1CustomResourceDefinition? crd)
    {
        if (crd is null || !crd.TryGetResourceKind(out var kind))
        {
            return;
        }

        var previousKind = ModelCatalog.RegisterCustomResourceDefinition(crd.Name(), kind);
        if (previousKind is { } previous && previous != kind)
        {
            InvalidateSeededResource(previous);
        }

    }

    private void RemoveCustomResourceDefinitionArtifacts(V1CustomResourceDefinition crd)
    {
        var kind = ModelCatalog.RemoveCustomResourceDefinition(crd.Name());
        if (kind is null && crd.TryGetResourceKind(out var currentKind))
        {
            ModelCatalog.RemoveCustomResourceDefinition(currentKind);
            kind = currentKind;
        }

        if (kind is { } removedKind)
        {
            InvalidateSeededResource(removedKind);
        }
    }

    private bool InvalidateSeededResource(GroupApiVersionKind kind)
    {
        if (!Objects.TryRemove(kind, out var existingContainer))
        {
            return false;
        }

        ResourceUnseeded?.Invoke(this, kind);

        if (existingContainer is IClearableResourceContainer resourceContainer)
        {
            ClearResourceContainer(resourceContainer);
        }

        return true;
    }

    public async Task DeleteResource<T>(T item) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        var kind = item.GetResourceKind(ModelCatalog);
        using var client = (Client ?? throw new InvalidOperationException("The cluster is not connected.")).GetGenericClient(kind);

        if (string.IsNullOrEmpty(item.Namespace()))
        {
            await client.DeleteAsync<T>(item.Name());
        }
        else
        {
            await client.DeleteNamespacedAsync<T>(item.Namespace(), item.Name());
        }
    }

    public T? GetResource<T>(string? @namespace, string name) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        return GetResourceSourceCache<T>().Items.FirstOrDefault(item =>
            string.Equals(item.Namespace(), @namespace, StringComparison.Ordinal)
            && string.Equals(item.Name(), name, StringComparison.Ordinal));
    }

    public IReadOnlyList<T> GetResourceList<T>() where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        return GetResourceSourceCache<T>().Items;
    }

    public ISourceCache<T, ResourceCacheKey> GetResourceSourceCache<T>() where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        return GetResourceSourceCache<T>(GroupApiVersionKind.From<T>());
    }

    public ISourceCache<T, ResourceCacheKey> GetResourceSourceCache<T>(GroupApiVersionKind kind) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        if (Objects.TryGetValue(kind, out var obj) && obj is ContainerClass<T> container)
        {
            return container.Items;
        }

        throw new InvalidOperationException("Resource has not been Seeded " + kind);
    }

    public IObservable<int> GetResourceCount<T>() where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        return GetResourceCount(GroupApiVersionKind.From<T>());
    }

    public IObservable<int> GetResourceCount(GroupApiVersionKind kind)
    {
        if (Objects.TryGetValue(kind, out var obj) && obj is IResourceContainer container)
        {
            return container.ConnectCount();
        }

        throw new InvalidOperationException($"Resource has not been seeded {kind}.");
    }

    public async Task AddOrUpdateResource<T>(T item) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        var kind = item.GetResourceKind(ModelCatalog);
        using var client = (Client ?? throw new InvalidOperationException("The cluster is not connected.")).GetGenericClient(kind);
        var isNamespaced = IsResourceNamespaced(kind);

        if (isNamespaced && string.IsNullOrEmpty(item.Namespace()))
        {
            item.Metadata.NamespaceProperty = "default";
        }

        if (string.IsNullOrEmpty(item.Namespace()))
        {
            if (item.Metadata.Uid != null)
            {
                // update
                var updated = await client.ReplaceAsync(item, item.Name());
                item.Metadata = updated.Metadata;
            }
            else
            {
                // add
                var created = await client.CreateAsync(item);
                item.Metadata = created.Metadata;
            }
        }
        else
        {
            if (item.Metadata.Uid != null)
            {
                // update namespaced
                var updated = await client.ReplaceNamespacedAsync(item, item.Namespace(), item.Name());
                item.Metadata = updated.Metadata;
            }
            else
            {
                // add namespaced
                var created = await client.CreateNamespacedAsync(item, item.Namespace());
                item.Metadata = created.Metadata;
            }
        }
    }

    public async Task DryRunYaml(Stream stream)
        => await ProcessYamlResourcesAsync(
            stream,
            DryRunResourceAsync,
            "Error dry running Yaml").ConfigureAwait(false);

    public async Task ImportYaml(Stream stream)
        => await ProcessYamlResourcesAsync(
            stream,
            AddOrUpdateResource,
            "Error importing Yaml").ConfigureAwait(false);

    private async Task ProcessYamlResourcesAsync(
        Stream stream,
        Func<GenericKubernetesObject, Task> operation,
        string aggregateMessage)
    {
        var exceptions = new List<Exception>();
        var resources = LoadGenericResources(stream);
        foreach (var generic in resources)
        {
            try
            {
                if (!ModelCatalog.TryGetResourceKind(generic.ApiVersion ?? string.Empty, generic.Kind ?? string.Empty, out var resourceKind))
                {
                    exceptions.Add(new InvalidOperationException($"Unable to find resource model for {generic.ApiVersion + "/" + generic.Kind}"));
                    continue;
                }

                await operation(generic).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                exceptions.Add(ex);
            }
        }

        if (exceptions.Count > 0)
        {
            throw new AggregateException(aggregateMessage, exceptions);
        }
    }

    private List<GenericKubernetesObject> LoadGenericResources(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
        var parser = new Parser(reader);
        parser.Consume<StreamStart>();
        var resources = new List<GenericKubernetesObject>();

        while (parser.Accept<DocumentStart>(out _))
        {
            resources.Add((GenericKubernetesObject)_yamlSerializer.Deserialize(
                parser,
                typeof(GenericKubernetesObject))!);
        }

        return resources;
    }

    public async Task ImportFolder(string path)
    {
        if (Directory.Exists(path))
        {
            var files = new DirectoryInfo(path)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(fi => fi.Extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase) || fi.Extension.Equals(".yml", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var exceptions = new List<Exception>();

            foreach (var file in files)
            {
                try
                {
                    await using var stream = file.OpenRead();
                    await ImportYaml(stream);
                }
                catch (Exception ex)
                {
                    exceptions.Add(ex);
                }
            }

            if (exceptions.Count > 0)
            {
                throw new AggregateException("Error importing Folder", exceptions);
            }
        }
    }

    private async Task DryRunResourceAsync<T>(T item) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        if (Client == null)
        {
            throw new InvalidOperationException("Cluster client is not connected.");
        }

        var api = item.GetResourceKind(ModelCatalog);
        var isNamespaced = IsResourceNamespaced(api);

        if (isNamespaced && string.IsNullOrEmpty(item.Namespace()))
        {
            item.Metadata.NamespaceProperty = "default";
        }

        const string dryRun = "All";

        if (string.IsNullOrEmpty(item.Namespace()))
        {
            if (item.Metadata.Uid != null)
            {
                await Client.CustomObjects.ReplaceClusterCustomObjectWithHttpMessagesAsync<T>(
                    item,
                    api.Group,
                    api.ApiVersion,
                    api.PluralName,
                    item.Name(),
                    dryRun: dryRun);
            }
            else
            {
                await Client.CustomObjects.CreateClusterCustomObjectWithHttpMessagesAsync<T>(
                    item,
                    api.Group,
                    api.ApiVersion,
                    api.PluralName,
                    dryRun: dryRun);
            }
        }
        else
        {
            if (item.Metadata.Uid != null)
            {
                await Client.CustomObjects.ReplaceNamespacedCustomObjectWithHttpMessagesAsync<T>(
                    item,
                    api.Group,
                    api.ApiVersion,
                    item.Namespace(),
                    api.PluralName,
                    item.Name(),
                    dryRun: dryRun);
            }
            else
            {
                await Client.CustomObjects.CreateNamespacedCustomObjectWithHttpMessagesAsync<T>(
                    item,
                    api.Group,
                    api.ApiVersion,
                    item.Namespace(),
                    api.PluralName,
                    dryRun: dryRun);
            }
        }
    }

    private bool TryFindDiscoveryResource(GroupApiVersionKind kind)
    {
        if (_discoveryClient is null)
        {
            return false;
        }

        return GetAPIGroupDiscoveryListItem(kind, true) is not null
            || GetAPIGroupDiscoveryListItem(kind) is not null;
    }

    public bool IsResourceNamespaced(GroupApiVersionKind kind)
    {
        if (string.IsNullOrEmpty(kind.Group))
        {
            var native = GetAPIGroupDiscoveryListItem(kind, true);

            if (native != null)
            {
                return native.scope == "Namespaced";
            }
        }

        return GetAPIGroupDiscoveryListItem(kind)?.scope == "Namespaced";
    }

    public V2beta1APIGroupDiscoveryListItemVersionResource? GetAPIGroupDiscoveryListItem(GroupApiVersionKind api, bool isNative = false)
    {
        var list = isNative ? _discoveryClient?.Core : _discoveryClient?.Groups;

        if (list == null || list.items == null)
            return null;

        var groupName = string.IsNullOrEmpty(api.Group) ? string.Empty : api.Group;

        var group = list.items.FirstOrDefault(x =>
            string.Equals(x.metadata?.name ?? string.Empty, groupName, StringComparison.Ordinal));
        if (group == null || group.versions == null)
            return null;

        var versions = group.versions
            .Where(x => x.version == api.ApiVersion)
            .OrderByDescending(x => string.Equals(x.freshness, "Current", StringComparison.Ordinal));

        var version = versions.FirstOrDefault(x => x.resources != null);
        if (version == null || version.resources == null)
            return null;

        return version.resources.FirstOrDefault(z =>
            z.resource == api.PluralName &&
            (z.responseKind == null || string.IsNullOrEmpty(z.responseKind.kind) || z.responseKind.kind == api.Kind)
        );
    }

    public bool IsResourceNamespaced<T>()
    {
        return IsResourceNamespaced(GroupApiVersionKind.From<T>());
    }

    public async Task<bool> IsResourceReady<T>(CancellationToken? token = null) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        token ??= CancellationToken.None;

        return await IsResourceReady<T>(GroupApiVersionKind.From<T>(), token).ConfigureAwait(false);
    }

    private async Task<bool> IsResourceReady<T>(GroupApiVersionKind kind, CancellationToken? token = null)
        where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        token ??= CancellationToken.None;

        if (Objects.TryGetValue(kind, out var obj) && obj is ContainerClass<T> container)
        {
            var tasks = container.Informers.Select(x => x.ReadyAsync(token.Value));
            await Task.WhenAll(tasks).WaitAsync(token.Value).ConfigureAwait(false);
        }

        return true;
    }

    private void StopPortForwarders()
    {
        foreach (var portForwarder in PortForwarders.ToList())
        {
            RemovePortForward(portForwarder);
        }
    }

    private void StopNamespaceSubscription()
    {
        Interlocked.Exchange(ref _namespaceSubscription, null)?.Dispose();
    }

    internal void TrackResourceInformerTask(Task informerTask)
        => _resourceInformerTasks.Add(informerTask);

    private async Task StopResourceInformersAsync()
    {
        CancellationTokenSource? cancellationTokenSource;
        lock (_resourceInformerCancellationGate)
        {
            _resourceInformerStopping = true;
            cancellationTokenSource = _resourceInformerCancellationTokenSource;
            _resourceInformerCancellationTokenSource = null;
        }

        cancellationTokenSource?.Cancel();

        var apiDiscoveryRefreshCoordinator = Interlocked.Exchange(ref _apiDiscoveryRefreshCoordinator, null);
        if (apiDiscoveryRefreshCoordinator is not null)
        {
            await apiDiscoveryRefreshCoordinator.DisposeAsync().ConfigureAwait(false);
        }

        // Detach the client immediately so no new informers can be created against it,
        // but keep it alive until the running informers have stopped. The client owns
        // the HttpClient pipeline, so disposing it first makes in-flight or retrying
        // watch requests fail with ObjectDisposedException.
        var clientToDispose = Client;
        Client = null;

        var informerTasks = Interlocked.Exchange(ref _resourceInformerTasks, []).ToArray();
        try
        {
            using var shutdownTimeout = new CancellationTokenSource(ResourceInformerShutdownTimeout);
            await Task.WhenAll(informerTasks).WaitAsync(shutdownTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationTokenSource?.IsCancellationRequested == true)
        {
        }
        catch (Exception ex)
        {
            // A faulted informer or a shutdown timeout must not escape into the disconnect
            // command or application teardown. The transport is still released below.
            _logger.LogError(ex, "Error waiting for informers to stop on {Name}", Name);
        }
        finally
        {
            // Informers may still be reconnecting while they unwind, so dispose their
            // transport only after the informer tasks have completed.
            (clientToDispose as IDisposable)?.Dispose();
        }

        foreach (var container in Objects.Values.OfType<IClearableResourceContainer>())
        {
            container.Clear();
        }

        cancellationTokenSource?.Dispose();
    }

    private void ClearDynamicCustomResourceDefinitions()
    {
        if (Objects.TryGetValue(GroupApiVersionKind.From<V1CustomResourceDefinition>(), out var existing)
            && existing is ContainerClass<V1CustomResourceDefinition> container)
        {
            foreach (var crd in container.Items.Items.ToList())
            {
                RemoveCustomResourceDefinitionArtifacts(crd);
            }
        }

        ModelCatalog.RemoveAllCustomResourceDefinitions();
        _apiDiscoverySnapshot = null;
    }

    private void ClearSeededResources()
    {
        foreach (var pair in Objects)
        {
            ResourceUnseeded?.Invoke(this, pair.Key);

            if (pair.Value is IClearableResourceContainer resourceContainer)
            {
                ClearResourceContainer(resourceContainer);
            }
        }

        Objects.Clear();
    }

    private static void ClearResourceContainer(IClearableResourceContainer container)
    {
        container.Clear();
    }

    private CancellationToken GetResourceInformerCancellationToken()
    {
        lock (_resourceInformerCancellationGate)
        {
            if (_resourceInformerStopping)
            {
                return new CancellationToken(canceled: true);
            }

            EnsureResourceInformerCancellationTokenSourceCore();
            return _resourceInformerCancellationTokenSource!.Token;
        }
    }

    private static CancellationTokenSource? CreateReadinessToken(
        CancellationToken informerCancellationToken,
        CancellationToken requestCancellationToken)
    {
        return requestCancellationToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(informerCancellationToken, requestCancellationToken)
            : null;
    }

    private void StartResourceInformerLifetime()
    {
        lock (_resourceInformerCancellationGate)
        {
            _resourceInformerStopping = false;
            EnsureResourceInformerCancellationTokenSourceCore();
        }
    }

    private void EnsureResourceInformerCancellationTokenSourceCore()
    {
        if (_resourceInformerCancellationTokenSource is null || _resourceInformerCancellationTokenSource.IsCancellationRequested)
        {
            _resourceInformerCancellationTokenSource?.Dispose();
            _resourceInformerCancellationTokenSource = new CancellationTokenSource();
        }
    }

}

public interface IResourceContainer
{
    int InformerCount { get; }
    bool IsSeeded { get; }
    IObservable<ResourceChange> ConnectChanges(GroupApiVersionKind kind);
    IObservable<int> ConnectCount();
    IReadOnlyList<IKubernetesObject<V1ObjectMeta>> Snapshot();

    /// <summary>
    /// Returns the first <paramref name="limit"/> matching resources in the requested order,
    /// retaining at most <paramref name="limit"/> resources while scanning the cache.
    /// </summary>
    /// <param name="predicate">Returns whether a resource should be considered.</param>
    /// <param name="comparer">Defines ascending result order.</param>
    /// <param name="limit">Maximum number of resources to return; must be positive.</param>
    /// <param name="cancellationToken">Cancels the cache scan.</param>
    /// <returns>The matching resources in ascending order.</returns>
    IReadOnlyList<IKubernetesObject<V1ObjectMeta>> QueryTop(
        Func<IKubernetesObject<V1ObjectMeta>, bool> predicate,
        IComparer<IKubernetesObject<V1ObjectMeta>> comparer,
        int limit,
        CancellationToken cancellationToken = default);
}

public interface IClearableResourceContainer : IResourceContainer
{
    void Clear();
}

public partial class ContainerClass<T> : ObservableObject, IClearableResourceContainer where T : class, IKubernetesObject<V1ObjectMeta>, new()
{
    private Lazy<Task>? _seedTask;
    private readonly ConcurrentDictionary<ResourceCacheKey, T> _queryItems = new();
    private IDisposable _queryIndexSubscription;

    public ContainerClass()
    {
        _queryIndexSubscription = SubscribeToQueryIndex();
    }

    public int InformerCount => Informers.Count;

    public bool IsSeeded => InformerCount > 0;

    public ISourceCache<T, ResourceCacheKey> Items { get; } = new SourceCache<T, ResourceCacheKey>(ResourceCacheKey.From);

    public IObservable<ResourceChange> ConnectChanges(GroupApiVersionKind kind)
    {
        return Items.Connect()
            .SelectMany(changes => changes)
            .Select(change => new ResourceChange(
                change.Reason switch
                {
                    ChangeReason.Add => WatchEventType.Added,
                    ChangeReason.Remove => WatchEventType.Deleted,
                    _ => WatchEventType.Modified,
                },
                kind,
                change.Current));
    }

    public IObservable<int> ConnectCount()
    {
        return Observable.Defer(() => Items.Connect()
            .Select(_ => Items.Items.Count)
            .StartWith(Items.Items.Count)
            .DistinctUntilChanged());
    }

    public IReadOnlyList<IKubernetesObject<V1ObjectMeta>> Snapshot()
        => Items.Items.Cast<IKubernetesObject<V1ObjectMeta>>().ToArray();

    /// <inheritdoc />
    public IReadOnlyList<IKubernetesObject<V1ObjectMeta>> QueryTop(
        Func<IKubernetesObject<V1ObjectMeta>, bool> predicate,
        IComparer<IKubernetesObject<V1ObjectMeta>> comparer,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentNullException.ThrowIfNull(comparer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        cancellationToken.ThrowIfCancellationRequested();

        var reverseComparer = Comparer<IKubernetesObject<V1ObjectMeta>>.Create(
            (left, right) => comparer.Compare(right, left));
        var best = new PriorityQueue<IKubernetesObject<V1ObjectMeta>, IKubernetesObject<V1ObjectMeta>>(reverseComparer);
        foreach (var item in _queryItems)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var resource = (IKubernetesObject<V1ObjectMeta>)item.Value;
            if (!predicate(resource))
                continue;

            if (best.Count < limit)
            {
                best.Enqueue(resource, resource);
                continue;
            }

            if (best.TryPeek(out _, out var currentWorst)
                && comparer.Compare(resource, currentWorst) < 0)
            {
                best.Dequeue();
                best.Enqueue(resource, resource);
            }
        }

        var results = new List<IKubernetesObject<V1ObjectMeta>>(best.Count);
        foreach (var item in best.UnorderedItems)
            results.Add(item.Element);
        results.Sort(comparer);
        return results;
    }

    [ObservableProperty]
    public partial List<IResourceInformer> Informers { get; set; } = [];

    [ObservableProperty]
    public partial List<IResourceInformerRegistration> InformerRegistrations { get; set; } = [];

    [ObservableProperty]
    public partial bool Initialized { get; set; }

    internal Lazy<Task> GetOrCreateSeedTask(Func<Task> seedFactory)
    {
        var newSeedTask = new Lazy<Task>(seedFactory, LazyThreadSafetyMode.ExecutionAndPublication);
        var seedTask = Interlocked.CompareExchange(ref _seedTask, newSeedTask, null) ?? newSeedTask;
        Initialized = true;
        return seedTask;
    }

    internal void RemoveSeedTask(Lazy<Task> seedTask)
    {
        if (ReferenceEquals(Interlocked.CompareExchange(ref _seedTask, null, seedTask), seedTask))
        {
            Initialized = false;
        }
    }

    public void Clear()
    {
        foreach (var registration in InformerRegistrations)
        {
            registration.Dispose();
        }

        InformerRegistrations.Clear();

        foreach (var informer in Informers.OfType<IDisposable>())
        {
            informer.Dispose();
        }

        Informers.Clear();
        Items.Clear();
        _queryItems.Clear();
        _queryIndexSubscription.Dispose();
        _queryIndexSubscription = SubscribeToQueryIndex();
        Interlocked.Exchange(ref _seedTask, null);
        Initialized = false;
    }

    private IDisposable SubscribeToQueryIndex()
        => Items.Connect().Subscribe(changes =>
        {
            foreach (var change in changes)
            {
                if (change.Reason == ChangeReason.Remove)
                    _queryItems.TryRemove(change.Key, out _);
                else
                    _queryItems[change.Key] = change.Current;
            }
        });
}

public sealed class OperationKeyHandler : DelegatingHandler
{
    private readonly TimeSpan _forbiddenCoalesceWindow;
    private readonly Action? _onForbidden;
    private long _lastForbiddenNotificationTicks;

    public OperationKeyHandler()
        : this(null, TimeSpan.FromSeconds(5))
    {
    }

    public OperationKeyHandler(Action onForbidden)
        : this(onForbidden, TimeSpan.FromSeconds(5))
    {
    }

    public OperationKeyHandler(Action? onForbidden, TimeSpan forbiddenCoalesceWindow)
    {
        _onForbidden = onForbidden;
        _forbiddenCoalesceWindow = forbiddenCoalesceWindow;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var key = $"{request.Method}:{request.RequestUri?.PathAndQuery}";
        var ctx = ResilienceContextPool.Shared.Get(key, cancellationToken);

        request.SetResilienceContext(ctx);

        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                NotifyForbidden(request);
            }

            return response;
        }
        finally
        {
            ResilienceContextPool.Shared.Return(ctx);
        }
    }

    /// <summary>
    /// Reports a forbidden response to the permission cache.
    /// </summary>
    private void NotifyForbidden(HttpRequestMessage request)
    {
        // A rules review reports the caller's own permissions, so a forbidden review cannot
        // mean the caller's permissions changed. Reporting it would make the refresh loop
        // retrigger itself.
        if (_onForbidden is null || IsSelfSubjectReviewRequest(request))
        {
            return;
        }

        // A forbidden response is usually a legitimate, permanent denial for the requested
        // resource. Reporting every one of them would wipe the permission cache and re-run
        // every authorization review, which reproduces the same denial and repeats the cycle.
        // Coalesce a burst of forbidden responses into a single invalidation.
        var now = DateTime.UtcNow.Ticks;
        var previous = Interlocked.Read(ref _lastForbiddenNotificationTicks);
        if (previous != 0
            && now - previous < _forbiddenCoalesceWindow.Ticks)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastForbiddenNotificationTicks, now, previous) != previous)
        {
            return;
        }

        try
        {
            _onForbidden();
        }
        catch (Exception ex)
        {
            // Authorization refresh is best-effort and must never break the original response.
            Debug.WriteLine(ex);
        }
    }

    private static bool IsSelfSubjectReviewRequest(HttpRequestMessage request)
    {
        var path = request.RequestUri?.AbsolutePath;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        // Compare the trailing path segments so a configured API path prefix does not
        // change the outcome.
        return path.EndsWith("/selfsubjectaccessreviews", StringComparison.Ordinal)
            || path.EndsWith("/selfsubjectrulesreviews", StringComparison.Ordinal);
    }
}
