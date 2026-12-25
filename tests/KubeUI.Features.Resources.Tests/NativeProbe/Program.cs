using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DynamicData;
using k8s.Models;
using KubeUI.App.Services.Settings;
using KubeUI.App.Tests.Infra;
using KubeUI.Desktop;
using KubeUI.Features.Clusters.Workspace;
using KubeUI.Features.Resources.List;
using KubeUI.Testing.Utilities;
using Microsoft.Extensions.DependencyInjection;
using SvcSystems.Avalonia.DynamicTableView;

namespace KubeUI.Features.Resources.NativeProbe;

internal static class Program
{
    private const uint MouseMove = 0x0200;
    private const uint RightButtonDown = 0x0204;
    private const uint RightButtonUp = 0x0205;
    private static int s_result = 1;

    [STAThread]
    private static int Main()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("This native typography probe requires Windows.");
            return 1;
        }

        Environment.SetEnvironmentVariable("KUBEUI_RUN_KIND_TESTS", "0");
        Environment.SetEnvironmentVariable("KUBEUI_LIVE_CONTEXT", null);
        Environment.SetEnvironmentVariable("KUBECONFIG", Path.Combine(Path.GetTempPath(), $"kubeui-native-probe-{Guid.NewGuid():N}"));
        if (!EnableMouseInPointer(false))
            throw new InvalidOperationException("Could not enable native mouse-message input.");

        using var host = new TestApp();
        var builder = KubeUI.Desktop.Program.CreateAppBuilder(host.Services, enableDevelopmentTools: false, registerAvaloniaShutdown: false);
        builder.AfterSetup(_ => Dispatcher.UIThread.Post(Run));
        builder.StartWithClassicDesktopLifetime([]);
        return s_result;
    }

    private static async void Run()
    {
        var app = Application.Current ?? throw new InvalidOperationException("Application was not initialized.");
        var lifetime = app.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime
            ?? throw new InvalidOperationException("Classic desktop lifetime missing.");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var services = ((KubeUI.App.App)app).Services;
            var settings = services.GetRequiredService<ISettingsService>();
            settings.Appearance.FontSize = 13m;
            settings.ApplySettings();
            var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
            await workspace.Connect().WaitAsync(timeout.Token);
            using var viewModel = services.GetRequiredService<ResourceListViewModel<V1Pod>>();
            viewModel.Initialize(workspace);
            viewModel.Objects.AddOrUpdate([new V1Pod
            {
                ApiVersion = "v1",
                Kind = "Pod",
                Metadata = new V1ObjectMeta { NamespaceProperty = "team-a", Name = "native-font-probe" }
            }]);
            var view = services.GetRequiredService<ResourceListView>();
            view.DataContext = viewModel;
            var window = lifetime.MainWindow ?? throw new InvalidOperationException("Production main window missing.");
            window.Width = 1200;
            window.Height = 800;
            window.Content = view;
            await WaitFor(() => view.FindControl<DynamicTableView>("PART_Grid") is { } table &&
                table.GetVisualDescendants().OfType<TableViewRow>().Any(row => row.DataContext is V1Pod), "resource row", timeout.Token);
            var table = view.FindControl<DynamicTableView>("PART_Grid")!;
            var row = FindRow(table);
            var menu = table.ContextMenu ?? throw new InvalidOperationException("Resource context menu missing.");
            window.Activate();
            await WaitFor(() => window.IsActive && row.IsEffectivelyVisible, "active resource row", timeout.Token);
            await OpenContextMenu(window, row, menu, timeout.Token);
            if (!viewModel.SelectionModel.SelectedItems.Cast<V1Pod>().Any(pod => pod.Metadata.Name == "native-font-probe"))
                throw new InvalidOperationException("Right-click did not select the resource.");
            Verify(table, menu, 13);

            settings.Appearance.FontSize = 18m;
            settings.ApplySettings();
            await WaitFor(() => FindRow(table).GetVisualDescendants().OfType<TextBlock>()
                .Any(text => text.Text == "native-font-probe" && text.FontSize == 18), "row font-size update", timeout.Token);
            if (!menu.IsOpen)
                throw new InvalidOperationException("Menu closed during the font-size update.");
            await WaitFor(() => menu.IsOpen && Labels(menu).Length > 0 && Labels(menu).All(text => text.FontSize == 18),
                "open menu font-size update", timeout.Token);
            Verify(table, menu, 18);
            Console.WriteLine("PASS: native resource-menu labels and row resolve to Inter at 13 and 18 DIP.");
            menu.Close();
            window.Content = null;
            s_result = 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
        }
        finally
        {
            lifetime.Shutdown();
        }
    }

    private static TableViewRow FindRow(DynamicTableView table) =>
        table.GetVisualDescendants().OfType<TableViewRow>()
            .Single(row => row.DataContext is V1Pod pod && pod.Metadata.Name == "native-font-probe");

    private static TextBlock[] Labels(ContextMenu menu) =>
        menu.GetVisualDescendants().OfType<MenuItem>()
            .Where(item => item.IsVisible && item.Header is string)
            .SelectMany(item => item.GetVisualDescendants().OfType<TextBlock>())
            .Where(text => text.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(text.Text)).ToArray();

    private static void Verify(DynamicTableView table, ContextMenu menu, double size)
    {
        var row = FindRow(table).GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "native-font-probe");
        var labels = Labels(menu);
        if (labels.Length == 0)
            throw new InvalidOperationException("Native menu has no visible text.");
        foreach (var text in labels.Prepend(row))
        {
            if (!FontManager.Current.TryGetGlyphTypeface(new Typeface(text.FontFamily), out var face) ||
                face.FamilyName != "Inter" || text.FontSize != size)
                throw new InvalidOperationException($"Unexpected typography for '{text.Text}': {text.FontFamily}, {text.FontSize}.");
        }
    }

    private static async Task OpenContextMenu(Window window, TableViewRow row, ContextMenu menu, CancellationToken token)
    {
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            RightClick(window, row);
            try
            {
                await TestWait.UntilAsync(
                    () => menu.IsOpen && Labels(menu).Length > 0,
                    TimeSpan.FromSeconds(2),
                    cancellationToken: token);
                return;
            }
            catch (TimeoutException) when (attempt < 5)
            {
            }
        }

        throw new TimeoutException("Timed out waiting for native context menu after five right-click attempts.");
    }

    private static void RightClick(Window window, TableViewRow row)
    {
        var position = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("Resource row has no window position.");
        var x = (int)Math.Round(position.X * window.RenderScaling);
        var y = (int)Math.Round(position.Y * window.RenderScaling);
        var coordinates = (nint)((y << 16) | (x & 0xffff));
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? throw new InvalidOperationException("Native window handle missing.");
        _ = SendMessage(hwnd, MouseMove, 0, coordinates);
        _ = SendMessage(hwnd, RightButtonDown, 2, coordinates);
        _ = SendMessage(hwnd, RightButtonUp, 0, coordinates);
    }

    private static async Task WaitFor(Func<bool> condition, string description, CancellationToken token)
    {
        try
        {
            await TestWait.UntilAsync(condition, TimeSpan.FromSeconds(10), cancellationToken: token);
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException($"Timed out waiting for {description}.", exception);
        }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableMouseInPointer([MarshalAs(UnmanagedType.Bool)] bool enable);
}
