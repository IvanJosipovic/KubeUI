using System.ComponentModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DynamicData;
using k8s.Models;
using KubeUI.App.Tests.Infra;
using KubeUI.Features.Clusters.InformerStats;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using SvcSystems.Avalonia.DynamicTableView;

namespace KubeUI.Features.Clusters.Tests.InformerStats;

public sealed class ClusterInformerStatsViewTests
{
    [Fact]
    public void informer_status_is_read_after_subscribing()
    {
        var status = ResourceInformerStatus.Starting;
        var informer = new Mock<IResourceInformer>();
        informer.SetupGet(value => value.Status).Returns(() => status);
        informer.As<INotifyPropertyChanged>()
            .SetupAdd(value => value.PropertyChanged += It.IsAny<PropertyChangedEventHandler>())
            .Callback(() => status = ResourceInformerStatus.Running);
        var container = new ContainerClass<V1Pod>();
        var row = new ClusterInformerStatsRow(
            informer.Object,
            GroupApiVersionKind.From<V1Pod>(),
            "all",
            container,
            new ImmediateThreadDispatcher());
        try
        {
            row.Status.ShouldBe(ResourceInformerStatus.Running);
        }
        finally
        {
            row.Release();
            container.Clear();
        }
    }

    [AvaloniaFact]
    public async Task informer_added_during_initial_attachment_is_displayed()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        var runtime = (Cluster)workspace.Runtime;
        var container = new ContainerClass<V1Pod>();
        var first = new Mock<IResourceInformer>();
        var second = new Mock<IResourceInformer>();
        var added = false;
        first.SetupGet(informer => informer.Status).Returns(() =>
        {
            if (!added)
            {
                added = true;
                container.Informers.Add(second.Object);
            }

            return ResourceInformerStatus.Starting;
        });
        container.Informers.Add(first.Object);
        runtime.Objects[GroupApiVersionKind.From<V1Pod>()] = container;
        using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();

        viewModel.Initialize(workspace);
        Dispatcher.UIThread.RunJobs();

        viewModel.InformerCount.ShouldBe(2);
    }

    [AvaloniaFact]
    public async Task invalidated_resource_detaches_its_informer_subscription()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        await workspace.Runtime.SeedResource<V1CustomResourceDefinition>(true, TestContext.Current.CancellationToken);
        var crd = TestCustomResourceDefinitionFactory.Create("stats.kubeui.com", "stats", "value");
        await workspace.Runtime.CreateAsync(crd, TestContext.Current.CancellationToken);
        var kind = new GroupApiVersionKind(
            crd.Spec.Group,
            crd.Spec.Versions.First(version => version.Served && version.Storage).Name,
            crd.Spec.Names.Kind,
            crd.Spec.Names.Plural);
        await TestWait.UntilAsync(
            () => workspace.Runtime.ModelCatalog.IsCustomResource(kind),
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken,
            beforePoll: () => Dispatcher.UIThread.RunJobs());

        var activeSubscriptions = 0;
        var informers = new Mock<IObservableList<IResourceInformer>>();
        informers.Setup(list => list.Connect(It.IsAny<Func<IResourceInformer, bool>>()))
            .Returns(Observable.Create<IChangeSet<IResourceInformer>>(_ =>
            {
                Interlocked.Increment(ref activeSubscriptions);
                return Disposable.Create(() => Interlocked.Decrement(ref activeSubscriptions));
            }));
        var container = new Mock<IResourceContainer>();
        container.SetupGet(value => value.Informers).Returns(informers.Object);
        ((Cluster)workspace.Runtime).Objects[kind] = container.Object;
        using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
        viewModel.Initialize(workspace);
        activeSubscriptions.ShouldBe(1);

        await workspace.Runtime.DeleteResource(crd);
        await TestWait.UntilAsync(
            () => !workspace.Runtime.Objects.ContainsKey(kind)
                && Volatile.Read(ref activeSubscriptions) == 0,
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken,
            beforePoll: () => Dispatcher.UIThread.RunJobs());
        Volatile.Read(ref activeSubscriptions).ShouldBe(0);
    }

    [AvaloniaFact]
    public async Task stale_resource_container_added_notification_does_not_replace_current_container()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        var originalRuntime = workspace.Runtime;
        var kind = GroupApiVersionKind.From<V1Pod>();
        var stale = new ContainerClass<V1Pod>();
        var current = new ContainerClass<V1Pod>();
        stale.Informers.Add(new Mock<IResourceInformer>().Object);
        current.Informers.Add(new Mock<IResourceInformer>().Object);
        var objects = new Dictionary<GroupApiVersionKind, object> { [kind] = stale };
        var runtime = new Mock<IClusterRuntime>();
        runtime.SetupGet(value => value.Objects).Returns(objects);
        runtime.SetupGet(value => value.Name).Returns("test");
        workspace.Runtime = runtime.Object;
        try
        {
            using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
            viewModel.Initialize(workspace);
            Dispatcher.UIThread.RunJobs();
            viewModel.InformerCount.ShouldBe(1);

            objects[kind] = current;
            runtime.Raise(value => value.ResourceContainerAdded += null, runtime.Object, kind, current);
            Dispatcher.UIThread.RunJobs();
            viewModel.InformerCount.ShouldBe(1);

            runtime.Raise(value => value.ResourceContainerAdded += null, runtime.Object, kind, stale);
            Dispatcher.UIThread.RunJobs();
            viewModel.InformerCount.ShouldBe(1);

            stale.Informers.Clear();
            Dispatcher.UIThread.RunJobs();
            viewModel.InformerCount.ShouldBe(1);
        }
        finally
        {
            workspace.Runtime = originalRuntime;
            stale.Clear();
            current.Clear();
        }
    }

    [AvaloniaFact]
    public async Task late_unseed_notification_does_not_detach_replacement_container()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        var originalRuntime = workspace.Runtime;
        var kind = GroupApiVersionKind.From<V1Pod>();
        var first = new ContainerClass<V1Pod>();
        var replacement = new ContainerClass<V1Pod>();
        first.Informers.Add(new Mock<IResourceInformer>().Object);
        replacement.Informers.Add(new Mock<IResourceInformer>().Object);
        var objects = new Dictionary<GroupApiVersionKind, object> { [kind] = first };
        var runtime = new Mock<IClusterRuntime>();
        runtime.SetupGet(value => value.Objects).Returns(objects);
        runtime.SetupGet(value => value.Name).Returns("test");
        workspace.Runtime = runtime.Object;
        try
        {
            using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
            viewModel.Initialize(workspace);
            Dispatcher.UIThread.RunJobs();
            viewModel.InformerCount.ShouldBe(1);

            objects[kind] = replacement;
            runtime.Raise(value => value.ResourceSeeded += null, runtime.Object, kind);
            runtime.Raise(value => value.ResourceUnseeded += null, runtime.Object, kind, first);
            Dispatcher.UIThread.RunJobs();

            viewModel.InformerCount.ShouldBe(1);
            replacement.Informers.Clear();
            Dispatcher.UIThread.RunJobs();
            viewModel.InformerCount.ShouldBe(0);
        }
        finally
        {
            workspace.Runtime = originalRuntime;
            first.Clear();
            replacement.Clear();
        }
    }

    [Fact]
    public void informer_rows_count_only_resources_in_their_namespace()
    {
        var container = new ContainerClass<V1Pod>();
        container.Items.AddOrUpdate([
            new V1Pod { Metadata = new V1ObjectMeta { Name = "one", NamespaceProperty = "alpha" } },
            new V1Pod { Metadata = new V1ObjectMeta { Name = "two", NamespaceProperty = "alpha" } },
            new V1Pod { Metadata = new V1ObjectMeta { Name = "three", NamespaceProperty = "beta" } },
        ]);
        var alpha = new Mock<IResourceInformer>();
        alpha.SetupGet(informer => informer.Namespace).Returns("alpha");
        var beta = new Mock<IResourceInformer>();
        beta.SetupGet(informer => informer.Namespace).Returns("beta");
        var all = new Mock<IResourceInformer>();
        var kind = GroupApiVersionKind.From<V1Pod>();
        var dispatcher = new ImmediateThreadDispatcher();
        var alphaRow = new ClusterInformerStatsRow(alpha.Object, kind, "alpha", container, dispatcher);
        var betaRow = new ClusterInformerStatsRow(beta.Object, kind, "beta", container, dispatcher);
        var allRow = new ClusterInformerStatsRow(all.Object, kind, "all", container, dispatcher);

        try
        {
            alphaRow.CacheItemCount.ShouldBe(2);
            betaRow.CacheItemCount.ShouldBe(1);
            allRow.CacheItemCount.ShouldBe(3);

            container.Items.AddOrUpdate(new V1Pod { Metadata = new V1ObjectMeta { Name = "four", NamespaceProperty = "beta" } });
            alphaRow.CacheItemCount.ShouldBe(2);
            betaRow.CacheItemCount.ShouldBe(2);
            allRow.CacheItemCount.ShouldBe(4);

            container.Items.AddOrUpdate(new V1Pod { Metadata = new V1ObjectMeta { Name = "two", NamespaceProperty = "alpha" } });
            container.Items.Remove(new ResourceCacheKey("alpha", "one"));
            alphaRow.CacheItemCount.ShouldBe(1);
            betaRow.CacheItemCount.ShouldBe(2);
            allRow.CacheItemCount.ShouldBe(3);

            container.Items.Clear();
            alphaRow.CacheItemCount.ShouldBe(0);
            betaRow.CacheItemCount.ShouldBe(0);
            allRow.CacheItemCount.ShouldBe(0);
        }
        finally
        {
            alphaRow.Release();
            betaRow.Release();
            allRow.Release();
            container.Clear();
        }
    }

    [AvaloniaFact]
    public async Task populated_view_renders_live_informer_status()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        workspace.Runtime.Objects.Values
            .OfType<IResourceContainer>()
            .SelectMany(static container => container.Informers.Items)
            .ShouldNotBeEmpty();
        using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
        viewModel.Initialize(workspace);

        await TestWait.UntilAsync(
            () => viewModel.InformerCount > 0,
            5000,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());

        var view = new ClusterInformerStatsView { DataContext = viewModel };
        using var window = Application.Current.CreateTestWindow(width: 1400, height: 520, content: view);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        view.GetVisualDescendants().OfType<DynamicTableView>().ShouldHaveSingleItem();
        view.GetVisualDescendants().OfType<TextBlock>()
            .ShouldContain(text => text.Text == ResourceInformerStatus.Running.ToString());
        view.GetVisualDescendants().OfType<TextBlock>()
            .ShouldContain(text => text.Text == ClustersLanguageManager.Instance.ClusterInformerStatsView_Namespace.CurrentValue());
        view.GetVisualDescendants().OfType<TextBlock>()
            .ShouldContain(text => text.Text == ClustersLanguageManager.Instance.ClusterInformerStatsView_NotNamespaced.CurrentValue());
        TestScreenshot.CaptureIfEnabled(window, "InformerStats_After_PopulatedView");
    }

    [AvaloniaFact]
    public async Task disconnected_view_renders_empty_state()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
        viewModel.Initialize(workspace);
        Dispatcher.UIThread.RunJobs();

        var view = new ClusterInformerStatsView { DataContext = viewModel };
        using var window = Application.Current.CreateTestWindow(width: 1000, height: 420, content: view);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        viewModel.InformerCount.ShouldBe(0);
        view.GetVisualDescendants().OfType<TextBlock>()
            .ShouldContain(text => text.Text == ClustersLanguageManager.Instance.ClusterInformerStatsView_Empty.CurrentValue());
        TestScreenshot.CaptureIfEnabled(window, "InformerStats_After_EmptyView");
    }

    [AvaloniaFact]
    public async Task view_tracks_informers_added_after_open()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        using var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
        viewModel.Initialize(workspace);
        await TestWait.UntilAsync(
            () => viewModel.InformerCount > 0,
            5000,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());
        var initialCount = viewModel.InformerCount;

        await workspace.Runtime.SeedResource<V1Pod>(waitForReady: true, TestContext.Current.CancellationToken);
        await TestWait.UntilAsync(
            () => viewModel.InformerCount > initialCount,
            5000,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());
    }

    [AvaloniaFact]
    public async Task view_tracks_disconnect_and_reinitialization()
    {
        using var first = await Application.Current.CreateClusterAsync();
        using var second = await Application.Current.CreateClusterAsync(connect: false);
        var viewModel = Application.Current.GetTestServices().GetRequiredService<ClusterInformerStatsViewModel>();
        viewModel.Initialize(first);
        await TestWait.UntilAsync(
            () => viewModel.InformerCount > 0,
            5000,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());

        await first.Runtime.Disconnect();
        await TestWait.UntilAsync(
            () => viewModel.InformerCount == 0,
            5000,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());

        viewModel.Initialize(second);
        viewModel.InformerCount.ShouldBe(0);
        viewModel.Dispose();
        viewModel.Dispose();
        Should.Throw<ObjectDisposedException>(() => viewModel.Initialize(first));
    }
}
