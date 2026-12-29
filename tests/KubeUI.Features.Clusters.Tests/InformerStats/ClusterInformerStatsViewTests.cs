using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using k8s.Models;
using KubeUI.App.Tests.Infra;
using KubeUI.Features.Clusters.InformerStats;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using SvcSystems.Avalonia.DynamicTableView;

namespace KubeUI.Features.Clusters.Tests.InformerStats;

public sealed class ClusterInformerStatsViewTests
{
    [AvaloniaFact]
    public async Task populated_view_renders_live_informer_status()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        workspace.Runtime.Objects.Values
            .OfType<IResourceContainer>()
            .SelectMany(static container => container.Informers)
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
