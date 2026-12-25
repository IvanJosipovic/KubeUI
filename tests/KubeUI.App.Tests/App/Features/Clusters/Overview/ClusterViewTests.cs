using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using k8s.Models;
using KubeUI.App.Features.Clusters.Overview;
using KubeUI.Features.Resources.List;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView.Avalonia;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace KubeUI.App.Tests.App.Features.Clusters.Overview;

public sealed class ClusterViewTests
{
    [AvaloniaFact]
    public async Task cluster_overview_refresh_skips_overlaps_and_logs_failures()
    {
        var services = Application.Current.GetTestServices();
        var logger = new CapturingLogger<ClusterViewModel>();
        var viewModel = new ClusterViewModel(
            services.GetRequiredService<ResourceListViewModel<Corev1Event>>(),
            logger);
        var refreshStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRefresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exception = new InvalidOperationException("overview refresh failed");
        var refreshCount = 0;

        var refresh = viewModel.RunRefreshAsync(async () =>
        {
            Interlocked.Increment(ref refreshCount);
            refreshStarted.TrySetResult();
            await releaseRefresh.Task.WaitAsync(TestContext.Current.CancellationToken);
            throw exception;
        });

        try
        {
            await refreshStarted.Task.WaitAsync(TestContext.Current.CancellationToken);
            await viewModel.RunRefreshAsync(() =>
            {
                Interlocked.Increment(ref refreshCount);
                return Task.CompletedTask;
            });

            refreshCount.ShouldBe(1);
        }
        finally
        {
            releaseRefresh.TrySetResult();
        }

        await refresh.WaitAsync(TestContext.Current.CancellationToken);
        logger.Records.ShouldContain(record =>
            record.Level == LogLevel.Error
            && ReferenceEquals(record.Exception, exception)
            && record.Message.Contains("Failed to refresh cluster overview", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task cluster_view_restarts_refresh_timer_after_recycling()
    {
        var cluster = await Application.Current.CreateClusterAsync();
        var viewModel = Application.Current.GetRequiredTestService<ClusterViewModel>();
        viewModel.Initialize(cluster);

        var view = new ClusterView { ViewModel = viewModel };
        var window = new Window { Content = view };
        try
        {
            window.Show();
            await TestApplicationExtensions.WaitForUiAsync();

            GetRefreshTimer(view).IsEnabled.ShouldBeTrue();

            window.Content = null;
            await TestApplicationExtensions.WaitForUiAsync();
            GetRefreshTimer(view).IsEnabled.ShouldBeFalse();

            view.DataContext = null;
            view.DataContext = viewModel;
            await TestApplicationExtensions.WaitForUiAsync();
            GetRefreshTimer(view).IsEnabled.ShouldBeFalse();

            window.Content = view;
            await TestApplicationExtensions.WaitForUiAsync();

            GetRefreshTimer(view).IsEnabled.ShouldBeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task cluster_gauges_use_flat_arc_ends()
    {
        var cluster = await Application.Current.CreateClusterAsync();
        var viewModel = Application.Current.GetRequiredTestService<ClusterViewModel>();
        viewModel.Initialize(cluster);

        var view = new ClusterView { ViewModel = viewModel };
        var window = new Window { Content = view };
        try
        {
            window.Show();
            await TestApplicationExtensions.WaitForUiAsync();

            var charts = view.GetVisualDescendants().OfType<PieChart>().ToList();
            charts.Count.ShouldBe(3);
            foreach (var chart in charts)
            {
                var series = chart.Series.OfType<IPieSeries>().ToList();
                series.ShouldNotBeEmpty();
                series.ShouldAllBe(x => x.CornerRadius == 0);
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static DispatcherTimer GetRefreshTimer(ClusterView view)
    {
        return ((DispatcherTimer?)typeof(ClusterView)
            .GetField("_timer", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(view)).ShouldNotBeNull();
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogRecord> Records { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Records.Add(new LogRecord(logLevel, exception, formatter(state, exception)));
        }
    }

    private sealed record LogRecord(LogLevel Level, Exception? Exception, string Message);
}
