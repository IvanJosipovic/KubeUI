using System.Net.WebSockets;
using Avalonia.Headless.XUnit;
using k8s;
using k8s.Models;
using KubeUI.Features.Resources.Settings;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace KubeUI.Features.Resources.Tests.Workloads.v1.Pod;

public sealed class PodAttachTests
{
    [AvaloniaFact]
    public void pod_config_exposes_attach_menu_for_running_containers()
    {
        var config = Application.Current.GetTestServices().GetRequiredService<V1PodConfig>();
        config.CustomPermissions().ShouldContain((Verb.Create, "attach"));

        var pod = new V1Pod
        {
            Spec = new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app"
                    }
                ],
                EphemeralContainers =
                [
                    new V1EphemeralContainer
                    {
                        Name = "debug"
                    }
                ]
            }
        };

        var items = config.GetCustomMenuItems(new[] { pod }).ToList();
        var attachMenu = items.Single(x => x.Title?.Equals("Attach", StringComparison.Ordinal) == true);

        attachMenu.Items.ShouldNotBeNull();

        var attachGroups = attachMenu.Items.Cast<MenuItemViewModel>().ToList();
        attachGroups.Select(x => x.Title).ShouldContain("Init");
        attachGroups.Select(x => x.Title).ShouldContain("Normal");
        attachGroups.Select(x => x.Title).ShouldContain("Ephemeral");
    }

    [AvaloniaFact]
    public void pod_config_exposes_init_ephemeral_groups_for_debug_and_port_forwarding()
    {
        var config = Application.Current.GetTestServices().GetRequiredService<V1PodConfig>();

        var pod = new V1Pod
        {
            Spec = new V1PodSpec
            {
                InitContainers =
                [
                    new V1Container
                    {
                        Name = "init",
                        Ports =
                        [
                            new V1ContainerPort
                            {
                                Name = "metrics",
                                ContainerPort = 9000,
                                Protocol = "TCP",
                            }
                        ],
                    }
                ],
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                        Ports =
                        [
                            new V1ContainerPort
                            {
                                Name = "http",
                                ContainerPort = 8080,
                                Protocol = "TCP",
                            }
                        ],
                    }
                ],
                EphemeralContainers =
                [
                    new V1EphemeralContainer
                    {
                        Name = "debug",
                        Ports =
                        [
                            new V1ContainerPort
                            {
                                Name = "probe",
                                ContainerPort = 7777,
                                Protocol = "TCP",
                            }
                        ],
                    }
                ]
            }
        };

        var items = config.GetCustomMenuItems(new[] { pod }).ToList();

        var debugMenu = items.Single(x => x.Title == ResourcesLanguageManager.Instance.V1PodConfig_DebugContainer.CurrentValue()!);
        var debugGroups = debugMenu.Items!.Cast<MenuItemViewModel>().ToList();
        debugGroups.Select(x => x.Title).ShouldContain("Init");
        debugGroups.Select(x => x.Title).ShouldContain("Normal");
        debugGroups.Select(x => x.Title).ShouldContain("Ephemeral");

        var portForwardMenu = items.Single(x => x.Title == "Port Forwarding");
        var portForwardGroups = portForwardMenu.Items!.Cast<MenuItemViewModel>().ToList();
        portForwardGroups.Select(x => x.Title).ShouldContain("Init");
        portForwardGroups.Select(x => x.Title).ShouldContain("Normal");
        portForwardGroups.Select(x => x.Title).ShouldContain("Ephemeral");

        var initContainer = portForwardGroups.Single(x => x.Title == "Init").Items!.Cast<MenuItemViewModel>().Single(x => x.Title == "init");
        initContainer.Items!.Cast<MenuItemViewModel>().Select(x => x.Title).ShouldContain("metrics - 9000");

        var normalContainer = portForwardGroups.Single(x => x.Title == "Normal").Items!.Cast<MenuItemViewModel>().Single(x => x.Title == "app");
        normalContainer.Items!.Cast<MenuItemViewModel>().Select(x => x.Title).ShouldContain("http - 8080");

        var ephemeralContainer = portForwardGroups.Single(x => x.Title == "Ephemeral").Items!.Cast<MenuItemViewModel>().Single(x => x.Title == "debug");
        ephemeralContainer.Items!.Cast<MenuItemViewModel>().Select(x => x.Title).ShouldContain("probe - 7777");
    }

    [AvaloniaFact]
    public async Task exec_mode_uses_pod_exec_websocket()
    {
        await AssertConnectionModeAsync(useAttach: false, expectedMethod: ConnectionMethod.Exec);
    }

    [AvaloniaFact]
    public async Task attach_mode_uses_pod_attach_websocket()
    {
        await AssertConnectionModeAsync(useAttach: true, expectedMethod: ConnectionMethod.Attach);
    }

    [AvaloniaFact]
    public async Task concurrent_console_connections_open_only_one_websocket()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        workspace.Runtime.Name = "pod-console-race-test";
        workspace.Runtime.Connected = true;
        workspace.Runtime.Status = ClusterStatus.Connected;
        var logger = services.GetRequiredService<ILogger<PodConsoleViewModel>>();
        var settingsService = services.GetRequiredService<IResourceAppearanceSettings>();

        V1Pod pod = new()
        {
            Metadata = new V1ObjectMeta
            {
                Name = "pod-1",
                NamespaceProperty = "default",
            },
            Spec = new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                    },
                ],
            },
        };

        var webSocketBuilder = new GatedWebSocketBuilder();
        using var client = new k8s.Kubernetes(new KubernetesClientConfiguration { Host = "http://pod-console-race-test" })
        {
            CreateWebSocketBuilder = () => webSocketBuilder,
        };

        workspace.Runtime.Client = client;

        using PodConsoleViewModel viewModel = new(logger, settingsService)
        {
            Cluster = workspace,
            Object = pod,
            ContainerName = "app",
        };

        var firstConnection = viewModel.ConnectAsync();
        await webSocketBuilder.ConnectionAttempted.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var secondConnection = viewModel.ConnectAsync();

        try
        {
            webSocketBuilder.ConnectionCount.ShouldBe(1);
        }
        finally
        {
            webSocketBuilder.CompleteConnections();
            await Task.WhenAll(firstConnection, secondConnection)
                .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [AvaloniaFact]
    public async Task console_disposal_during_connection_disposes_websocket_without_writing_to_it()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        workspace.Runtime.Name = "pod-console-disconnect-test";
        workspace.Runtime.Connected = true;
        workspace.Runtime.Status = ClusterStatus.Connected;
        var logger = services.GetRequiredService<ILogger<PodConsoleViewModel>>();
        var settingsService = services.GetRequiredService<IResourceAppearanceSettings>();

        V1Pod pod = new()
        {
            Metadata = new V1ObjectMeta
            {
                Name = "pod-1",
                NamespaceProperty = "default",
            },
            Spec = new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                    },
                ],
            },
        };

        using var webSocket = new TrackingWebSocket();
        var webSocketBuilder = new GatedWebSocketBuilder(() => webSocket);
        using var client = new k8s.Kubernetes(new KubernetesClientConfiguration { Host = "http://pod-console-disconnect-test" })
        {
            CreateWebSocketBuilder = () => webSocketBuilder,
        };

        workspace.Runtime.Client = client;

        using PodConsoleViewModel viewModel = new(logger, settingsService)
        {
            Cluster = workspace,
            Object = pod,
            ContainerName = "app",
        };

        var connection = viewModel.ConnectAsync();

        try
        {
            await webSocketBuilder.ConnectionAttempted.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            viewModel.Dispose();
            webSocketBuilder.CompleteConnections();
            await connection.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            webSocket.SendCallCount.ShouldBe(0);
            webSocket.IsDisposed.ShouldBeTrue();
        }
        finally
        {
            webSocketBuilder.CompleteConnections();
            await connection.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }

    [AvaloniaFact]
    public void console_input_stops_after_stream_write_aborts()
    {
        var services = Application.Current.GetTestServices();
        var logger = services.GetRequiredService<ILogger<PodConsoleViewModel>>();
        var settingsService = services.GetRequiredService<IResourceAppearanceSettings>();
        using var stream = new ThrowingWriteStream(new WebSocketException(WebSocketError.InvalidState));

        using PodConsoleViewModel viewModel = new(logger, settingsService);
        viewModel.SetStreamsForTesting(stream: stream);

        viewModel.WriteInput("ls"u8.ToArray());
        viewModel.IsDisconnected.ShouldBeTrue();
        stream.WriteCallCount.ShouldBe(1);

        viewModel.WriteInput("pwd"u8.ToArray());
        stream.WriteCallCount.ShouldBe(1);
    }

    [AvaloniaFact]
    public void console_resize_stops_after_stream_write_aborts()
    {
        var services = Application.Current.GetTestServices();
        var logger = services.GetRequiredService<ILogger<PodConsoleViewModel>>();
        var settingsService = services.GetRequiredService<IResourceAppearanceSettings>();
        using var stream = new ThrowingWriteStream(new IOException());

        using PodConsoleViewModel viewModel = new(logger, settingsService);
        viewModel.SetStreamsForTesting(refreshStream: stream);

        viewModel.SendResize(80, 24);
        viewModel.IsDisconnected.ShouldBeTrue();
        stream.WriteCallCount.ShouldBe(1);

        viewModel.SendResize(120, 32);
        stream.WriteCallCount.ShouldBe(1);
    }

    private static async Task AssertConnectionModeAsync(bool useAttach, ConnectionMethod expectedMethod)
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        workspace.Runtime.Name = "pod-attach-test";
        workspace.Runtime.Connected = true;
        workspace.Runtime.Status = ClusterStatus.Connected;
        var logger = services.GetRequiredService<ILogger<PodConsoleViewModel>>();
        var settingsService = services.GetRequiredService<IResourceAppearanceSettings>();

        V1Pod pod = new()
        {
            Metadata = new V1ObjectMeta
            {
                Name = "pod-1",
                NamespaceProperty = "default",
            },
            Spec = new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                    },
                ],
            },
        };

        using var webSocket = new FakeKubernetesWebSocket();
        var webSocketBuilder = new FakeKubernetesWebSocketBuilder(_ => webSocket);
        using var client = new k8s.Kubernetes(new KubernetesClientConfiguration { Host = "http://pod-attach-test" })
        {
            CreateWebSocketBuilder = () => webSocketBuilder,
        };

        workspace.Runtime.Client = client;

        using PodConsoleViewModel viewModel = new(logger, settingsService)
        {
            Cluster = workspace,
            Object = pod,
            ContainerName = "app",
            UseAttach = useAttach,
        };

        var result = await viewModel.OpenConnectionAsync();
        result.ShouldBe(webSocket);

        if (expectedMethod == ConnectionMethod.Attach)
        {
            webSocketBuilder.ConnectedUris.Count.ShouldBe(1);
            webSocketBuilder.ConnectedUris[0].AbsolutePath.ShouldBe("/api/v1/namespaces/default/pods/pod-1/attach");
            webSocketBuilder.ConnectedUris[0].Query.ShouldContain("container=app");
            return;
        }

        webSocketBuilder.ConnectedUris.Count.ShouldBe(1);
        webSocketBuilder.ConnectedUris[0].AbsolutePath.ShouldBe("/api/v1/namespaces/default/pods/pod-1/exec");
        webSocketBuilder.ConnectedUris[0].Query.ShouldContain("command=sh");
        webSocketBuilder.ConnectedUris[0].Query.ShouldContain("command=-c");
        webSocketBuilder.ConnectedUris[0].Query.ShouldContain("command=clear%3B");
    }

    private enum ConnectionMethod
    {
        Exec,
        Attach,
    }

    private sealed class GatedWebSocketBuilder : WebSocketBuilder
    {
        private readonly TaskCompletionSource _connectionGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _connectionAttempted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Func<WebSocket> _socketFactory;

        public GatedWebSocketBuilder(Func<WebSocket>? socketFactory = null)
        {
            _socketFactory = socketFactory ?? (() => new FakeKubernetesWebSocket());
        }

        public int ConnectionCount { get; private set; }

        public Task ConnectionAttempted => _connectionAttempted.Task;

        public override async Task<WebSocket> BuildAndConnectAsync(Uri uri, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectionCount++;
            _connectionAttempted.TrySetResult();

            await _connectionGate.Task.WaitAsync(cancellationToken);
            return _socketFactory();
        }

        public void CompleteConnections()
        {
            _connectionGate.TrySetResult();
        }
    }

    private sealed class TrackingWebSocket : WebSocket
    {
        public bool IsDisposed { get; private set; }

        public int SendCallCount { get; private set; }

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => IsDisposed ? WebSocketState.Closed : WebSocketState.Open;

        public override string? SubProtocol => null;

        public override void Abort()
        {
            IsDisposed = true;
        }

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public override void Dispose()
        {
            IsDisposed = true;
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
        }

        public override ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            return ValueTask.FromResult(new ValueWebSocketReceiveResult(0, WebSocketMessageType.Close, true));
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            SendCallCount++;
            return Task.CompletedTask;
        }

        public override ValueTask SendAsync(ReadOnlyMemory<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            SendCallCount++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowingWriteStream(Exception exception)
        : Stream
    {
        private readonly Exception _exception = exception;

        public int WriteCallCount { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => 0;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            WriteCallCount++;
            throw _exception;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            WriteCallCount++;
            throw _exception;
        }
    }
}
