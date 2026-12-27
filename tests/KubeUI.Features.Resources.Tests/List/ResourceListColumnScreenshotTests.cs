using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using k8s;
using k8s.Models;
using SvcSystems.Avalonia.DynamicTableView;

namespace KubeUI.Features.Resources.Tests.List;

/// <summary>Programmatic before/after captures for resource-list column parity.</summary>
public sealed class ResourceListColumnScreenshotTests
{
    [AvaloniaFact]
    public async Task Captures_pod_list_columns()
        => await CaptureAsync<V1Pod>("ResourceListColumns_Pod");

    [AvaloniaFact]
    public async Task Captures_service_list_columns()
        => await CaptureAsync<V1Service>("ResourceListColumns_Service");

    [AvaloniaFact]
    public async Task Captures_deployment_list_columns()
        => await CaptureAsync<V1Deployment>("ResourceListColumns_Deployment");

    [AvaloniaFact]
    public async Task Captures_daemonset_list_columns()
        => await CaptureAsync<V1DaemonSet>("ResourceListColumns_DaemonSet");

    private static async Task CaptureAsync<T>(string name) where T : class, IKubernetesObject<V1ObjectMeta>, new()
    {
        using var cluster = await Application.Current.CreateClusterAsync();
        using var viewModel = Application.Current.GetRequiredTestService<ResourceListViewModel<T>>();
        viewModel.Initialize(cluster);
        var view = new ResourceListView { DataContext = viewModel };
        using var window = Application.Current.CreateTestWindow(width: 1400, height: 420, content: view);
        window.Show();

        var table = await TestWait.UntilValueAsync(
            () => view.FindControl<DynamicTableView>("PART_Grid"),
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken,
            beforePoll: () => Dispatcher.UIThread.RunJobs())
            ?? throw new TimeoutException("Resource list table did not attach.");

        await TestWait.UntilAsync(
            () => table.GetVisualDescendants().OfType<TableViewColumnHeader>().Count() > 1,
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken,
            beforePoll: () => Dispatcher.UIThread.RunJobs());
        await TestWait.UntilAsync(
            () => table.GetVisualDescendants().OfType<TextBlock>().Any(label => label.IsVisible && label.Bounds.Width > 0),
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken,
            beforePoll: () => Dispatcher.UIThread.RunJobs());

        var suffix = Environment.GetEnvironmentVariable("KUBEUI_SCREENSHOT_SUFFIX") ?? "After";
        var platform = OperatingSystem.IsWindows() ? "Windows"
            : OperatingSystem.IsMacOS() ? "macOS"
            : OperatingSystem.IsLinux() ? "Linux"
            : "Unknown";
        TestScreenshot.CaptureIfEnabled(window, $"{name}_{platform}_{suffix}");
    }
}
