using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Input.Platform;
using k8s;
using k8s.Models;
using KubeUI.Controls.Platform;
using KubeUI.Controls.Presentation;
using KubeUI.Features.Clusters.Workspace;
using KubeUI.Features.Resources.Settings;
using SvcSystems.UI.Terminal;

namespace KubeUI.Features.Resources.Workloads.v1.Pod;

public sealed partial class PodConsoleViewModel : ViewModelBase, IClusterWorkspaceContext, IDisposable
{
    private readonly ILogger<PodConsoleViewModel> _logger;

    internal IResourceAppearanceSettings SettingsService { get; }

    public PodConsoleViewModel(
        ILogger<PodConsoleViewModel> logger,
        IResourceAppearanceSettings settingsService)
    {
        _logger = logger;
        SettingsService = settingsService;
        Title = ResourcesLanguageManager.Instance.PodConsoleView_Title.CurrentValue()!;

        Model.UserInput += Input;
        Model.SizeChanged += Terminal_SizeChanged;
    }

    [ObservableProperty]
    public partial ClusterWorkspace Cluster { get; set; }

    [ObservableProperty]
    public partial V1Pod Object { get; set; }

    [ObservableProperty]
    public partial string ContainerName { get; set; }

    [ObservableProperty]
    internal partial bool UseAttach { get; set; }

    [ObservableProperty]
    public partial double Width { get; set; }

    [ObservableProperty]
    public partial double Height { get; set; }

    [ObservableProperty]
    public partial TerminalControlModel Model { get; set; } = new();

    private WebSocket? _webSocket;
    private StreamDemuxer? _streamDemuxer;
    private Stream? _stream;
    private Stream? _refreshStream;
    private Task? _runner;
    private Task? _connectionTask;
    private CancellationTokenSource? _readerCancellation;
    private bool _disconnected;

    internal bool IsDisconnected => _disconnected;

    public Task ConnectAsync()
    {
        if (_webSocket != null || _disconnected)
        {
            return Task.CompletedTask;
        }

        if (_connectionTask != null)
        {
            return _connectionTask;
        }

        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _connectionTask = completion.Task;
        _ = CompleteConnectionAsync(completion);
        return completion.Task;
    }

    private async Task CompleteConnectionAsync(TaskCompletionSource completion)
    {
        try
        {
            var webSocket = await OpenConnectionAsync().ConfigureAwait(false);

            if (_disconnected)
            {
                webSocket.Dispose();
                completion.TrySetResult();
                return;
            }

            _webSocket = webSocket;

            _streamDemuxer = new StreamDemuxer(webSocket);
            _streamDemuxer.Start();

            _stream = _streamDemuxer.GetStream(ChannelIndex.StdOut, ChannelIndex.StdIn);
            _refreshStream = _streamDemuxer.GetStream(null, ChannelIndex.Resize);

            SendResize(Model.Terminal.Cols, Model.Terminal.Rows);

            _readerCancellation = new CancellationTokenSource();
            _runner = Task.Run(() => ReadConsoleOutputAsync(_stream, _readerCancellation.Token));
            completion.TrySetResult();
        }
        catch (Exception ex)
        {
            _connectionTask = null;
            completion.TrySetException(ex);
        }
    }

    internal void SetStreamsForTesting(Stream? stream = null, Stream? refreshStream = null)
    {
        _stream = stream;
        _refreshStream = refreshStream;
    }

    private async Task ReadConsoleOutputAsync(Stream consoleOutput, CancellationToken cancellationToken)
    {
        const int bufferSize = 4096;
        var buffer = new byte[bufferSize];

        while (!cancellationToken.IsCancellationRequested && consoleOutput.CanRead)
        {
            try
            {
                var bytesRead = await consoleOutput.ReadAsync(buffer.AsMemory(0, bufferSize), cancellationToken).ConfigureAwait(false);

                if (bytesRead <= 0)
                {
                    Disconnect();
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    Model.Feed(buffer, bytesRead);
                });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Disconnect(ex, "reading console output");
                return;
            }
        }
    }

    internal Task<WebSocket> OpenConnectionAsync()
    {
        if (UseAttach)
        {
            return Cluster.Runtime.Client!.WebSocketNamespacedPodAttachAsync(
                Object.Name(),
                Object.Namespace(),
                ContainerName,
                stderr: true,
                stdin: true,
                stdout: true,
                tty: true);
        }

        string[] command =
        [
            "sh",
            "-c",
            "clear; (bash || ash || sh || echo 'No Shell Found!')",
        ];

        return Cluster.Runtime.Client!.WebSocketNamespacedPodExecAsync(Object.Name(), Object.Namespace(), command, ContainerName);
    }

    private void Input(object? sender, TerminalUserInputEventArgs args)
    {
        WriteInput(args.Data);
    }

    internal void WriteInput(ReadOnlyMemory<byte> data)
    {
        TryWrite(_stream, data.Span, "sending terminal input");
    }

    private void Terminal_SizeChanged(object? sender, TerminalSizeChangedEventArgs args)
    {
        SendResize(args.Cols, args.Rows);
    }

    public void SendResize(int cols, int rows)
    {
        var size = new TerminalSize((ushort)cols, (ushort)rows);

        TryWrite(
            _refreshStream,
            JsonSerializer.SerializeToUtf8Bytes(size, TerminalSizeJsonContext.Default.TerminalSize),
            "sending terminal resize");
    }

    [RelayCommand]
    public async Task Paste()
    {
        var clipboard = TopLevelAccessor.GetRequired().Clipboard;
        if (clipboard is null)
        {
            return;
        }

        var text = await clipboard.TryGetTextAsync();

        if (!string.IsNullOrEmpty(text))
        {
            TryWrite(_stream, Encoding.UTF8.GetBytes(text), "pasting text to console");
        }
    }

    private void TryWrite(Stream? stream, ReadOnlySpan<byte> data, string operation)
    {
        if (_disconnected || stream?.CanWrite != true)
        {
            return;
        }

        try
        {
            stream.Write(data);
        }
        catch (Exception ex) when (IsTerminalStreamClosed(ex))
        {
            Disconnect(ex, operation);
        }
    }

    private void Disconnect(Exception? ex = null, string? operation = null)
    {
        if (_disconnected)
        {
            return;
        }

        _disconnected = true;
        _readerCancellation?.Cancel();
        Model.UserInput -= Input;
        Model.SizeChanged -= Terminal_SizeChanged;

        var stream = _stream;
        var refreshStream = _refreshStream;
        var streamDemuxer = _streamDemuxer;
        var webSocket = _webSocket;
        var readerCancellation = _readerCancellation;
        var runner = _runner;

        _stream = null;
        _refreshStream = null;
        _streamDemuxer = null;
        _webSocket = null;
        _readerCancellation = null;
        _runner = null;

        stream?.Dispose();
        refreshStream?.Dispose();
        streamDemuxer?.Dispose();
        webSocket?.Dispose();
        DisposeWhenReaderCompletes(readerCancellation, runner);

        if (ex == null)
        {
            _logger.LogInformation("Pod console disconnected.");
            return;
        }

        _logger.LogWarning(ex, "Pod console disconnected while {Operation}.", operation ?? "processing console IO");
    }

    private static bool IsTerminalStreamClosed(Exception ex)
    {
        return ex is WebSocketException or IOException or ObjectDisposedException;
    }

    private static void DisposeWhenReaderCompletes(CancellationTokenSource? readerCancellation, Task? runner)
    {
        if (readerCancellation == null)
        {
            return;
        }

        if (runner?.IsCompleted != false)
        {
            readerCancellation.Dispose();
            return;
        }

        _ = runner.ContinueWith(
            static (_, state) => ((CancellationTokenSource)state!).Dispose(),
            readerCancellation,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public void Dispose()
    {
        Disconnect();
    }
}

public readonly record struct TerminalSize(ushort Width, ushort Height);

[JsonSerializable(typeof(TerminalSize))]
internal partial class TerminalSizeJsonContext : JsonSerializerContext;
