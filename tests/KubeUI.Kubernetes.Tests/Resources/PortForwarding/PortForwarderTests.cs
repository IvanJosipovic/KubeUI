using System.Net;
using System.Net.Sockets;
using System.Text;
using k8s.Models;
using KubeUI.Kubernetes.Tests.Clusters.Runtime;
using Moq;
using Shouldly;

namespace KubeUI.Kubernetes.Tests.Resources.PortForwarding;

public sealed class PortForwarderTests
{
    [Fact]
    public async Task Start_activates_listener_and_assigns_local_port()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        using var sut = new PortForwarder(cluster, "default");
        sut.SetPod("pod-1", 8080);

        sut.Start();

        sut.Status.ShouldBe("Active");
        sut.LocalPort.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Start_with_busy_port_sets_busy_status()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        using var busyListener = new TcpListener(IPAddress.Loopback, 0);
        busyListener.Start();
        var busyPort = ((IPEndPoint)busyListener.LocalEndpoint).Port;

        using var sut = new PortForwarder(cluster, "default", busyPort);
        sut.SetPod("pod-1", 8080);

        sut.Start();

        sut.Status.ShouldBe("Local port is busy");
        sut.LocalPort.ShouldBe(busyPort);
    }

    [Fact]
    public async Task equal_forwarders_have_equal_hash_codes()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        using var first = new PortForwarder(cluster, "default", 8080);
        using var second = new PortForwarder(cluster, "default", 8080);
        first.SetPod("pod-1", 8080);
        second.SetPod("pod-1", 8080);

        first.Equals(second).ShouldBeTrue();
        first.GetHashCode().ShouldBe(second.GetHashCode());
        HashSet<PortForwarder> set = [first, second];
        set.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Stop_marks_inactive_and_stops_accepting_connections()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        using var sut = new PortForwarder(cluster, "default");
        sut.SetPod("pod-1", 8080);
        sut.Start();
        var localPort = sut.LocalPort;

        sut.Stop();

        sut.Status.ShouldBe("Inactive");
        await Should.ThrowAsync<SocketException>(async () =>
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, localPort, TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public async Task Dispose_marks_inactive_and_stops_accepting_connections()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        var sut = new PortForwarder(cluster, "default");
        sut.SetPod("pod-1", 8080);
        sut.Start();
        var localPort = sut.LocalPort;

        sut.Dispose();

        sut.Status.ShouldBe("Inactive");
        await Should.ThrowAsync<SocketException>(async () =>
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, localPort, TestContext.Current.CancellationToken);
        });
    }

    [Fact]
    public async Task Equals_returns_true_for_same_target()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        using var left = new PortForwarder(cluster, "default");
        using var right = new PortForwarder(cluster, "default");
        left.SetService("prometheus", 9090);
        right.SetService("prometheus", 9090);

        left.Equals(right).ShouldBeTrue();
    }

    [Fact]
    public async Task Equals_returns_false_for_different_target()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        using var left = new PortForwarder(cluster, "default");
        using var right = new PortForwarder(cluster, "default");
        left.SetService("prometheus", 9090);
        right.SetService("grafana", 9090);

        left.Equals(right).ShouldBeFalse();
    }

    [Fact]
    public async Task AddPodPortForward_returns_existing_instance_for_same_target()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();

        using var left = cluster.AddPodPortForward("default", "pod-1", 8080);
        using var right = cluster.AddPodPortForward("default", "pod-1", 8080);

        ReferenceEquals(left, right).ShouldBeTrue();
        left.Status.ShouldBe("Active");
        cluster.PortForwarders.Count.ShouldBe(1);
    }

    [Fact]
    public async Task AddServicePortForward_returns_existing_instance_for_same_target()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();

        using var left = cluster.AddServicePortForward("default", "prometheus", 9090);
        using var right = cluster.AddServicePortForward("default", "prometheus", 9090);

        ReferenceEquals(left, right).ShouldBeTrue();
        left.Status.ShouldBe("Active");
        cluster.PortForwarders.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Port_forward_uses_mocked_transport_and_copies_client_bytes()
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(new TestClusterConfig(), TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        await cluster.SeedResource<V1Pod>(true, TestContext.Current.CancellationToken);
        cluster.GetResourceSourceCache<V1Pod>().Edit(updater => updater.AddOrUpdate(new V1Pod
        {
            Metadata = new V1ObjectMeta
            {
                Name = "pod-1",
                NamespaceProperty = "default",
            },
        }));
        using var stream = new CaptureStream();
        var session = new Mock<IPortForwardSession>(MockBehavior.Strict);
        session.SetupGet(x => x.Stream).Returns(stream);
        session.Setup(x => x.Dispose());

        var factory = new Mock<IPortForwardSessionFactory>(MockBehavior.Strict);
        factory.Setup(x => x.CreateAsync("pod-1", "default", 8080)).ReturnsAsync(session.Object);

        using var sut = new PortForwarder(cluster, "default", localPort: 0, sessionFactory: factory.Object);
        sut.SetPod("pod-1", 8080);
        sut.Start();

        var payload = Encoding.UTF8.GetBytes("ping");

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, sut.LocalPort, TestContext.Current.CancellationToken);
            await client.GetStream().WriteAsync(payload, TestContext.Current.CancellationToken);
            client.Client.Shutdown(SocketShutdown.Send);
        }

        await WaitForAsync(() => stream.WrittenBytes.SequenceEqual(payload), cancellationToken: TestContext.Current.CancellationToken);
        await WaitForAsync(() => sut.Connections == 0, cancellationToken: TestContext.Current.CancellationToken);

        factory.Verify(x => x.CreateAsync("pod-1", "default", 8080), Times.Once);
        session.VerifyGet(x => x.Stream, Times.AtLeastOnce);
        stream.WrittenBytes.ShouldBe(payload);
    }

    [Theory, KubernetesBackendData]
    [Trait("Category", "Kind")]
    public async Task Service_forward_without_endpoint_slice_sets_expected_status(KubernetesBackend backend)
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(
            new TestClusterConfig { Type = backend },
            TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.Watch);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.Watch);
        await cluster.SeedResource<V1Service>(true, TestContext.Current.CancellationToken);
        await cluster.AddOrUpdateResource(CreateService());
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1Service>(
            cluster,
            "default",
            "prometheus",
            cancellationToken: TestContext.Current.CancellationToken);
        using var sut = new PortForwarder(cluster, "default");
        sut.SetService("prometheus", 9090);
        sut.Start();

        await ConnectAsync(sut.LocalPort, TestContext.Current.CancellationToken);

        await WaitForAsync(() => sut.Status == "No endpoint slices found for Service", cancellationToken: TestContext.Current.CancellationToken);
        await WaitForAsync(() => sut.Connections == 0, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Theory, KubernetesBackendData]
    [Trait("Category", "Kind")]
    public async Task Service_forward_resolves_single_unnamed_target_port(KubernetesBackend backend)
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(
            new TestClusterConfig { Type = backend },
            TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.Watch);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.Watch);
        await cluster.SeedResource<V1Service>(true, TestContext.Current.CancellationToken);
        await cluster.SeedResource<V1EndpointSlice>(true, TestContext.Current.CancellationToken);

        var service = CreateService();
        service.Spec!.Ports![0].Name = null;
        service.Spec.Ports[0].Port = 80;
        service.Spec.Ports[0].TargetPort = "grpc";
        await cluster.AddOrUpdateResource(service);
        await cluster.AddOrUpdateResource(new V1EndpointSlice
        {
            AddressType = "IPv4",
            Metadata = new V1ObjectMeta
            {
                Name = "prometheus-slice",
                NamespaceProperty = "default",
                Labels = new Dictionary<string, string>
                {
                    ["kubernetes.io/service-name"] = "prometheus",
                },
            },
            Ports = [new Discoveryv1EndpointPort { Port = 4245 }],
            Endpoints =
            [
                new V1Endpoint
                {
                    Addresses = ["192.0.2.1"],
                    Conditions = new V1EndpointConditions { Ready = true, Serving = true },
                    TargetRef = new V1ObjectReference
                    {
                        Kind = "Pod",
                        Name = "prometheus-0",
                        NamespaceProperty = "default",
                    },
                },
            ],
        });
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1EndpointSlice>(
            cluster,
            "default",
            "prometheus-slice",
            cancellationToken: TestContext.Current.CancellationToken);

        using var stream = new CaptureStream();
        var session = new Mock<IPortForwardSession>(MockBehavior.Strict);
        session.SetupGet(x => x.Stream).Returns(stream);
        session.Setup(x => x.Dispose());
        var factory = new Mock<IPortForwardSessionFactory>(MockBehavior.Strict);
        factory.Setup(x => x.CreateAsync("prometheus-0", "default", 4245)).ReturnsAsync(session.Object);

        using var sut = new PortForwarder(cluster, "default", localPort: 0, sessionFactory: factory.Object);
        sut.SetService("prometheus", 80);
        sut.Start();
        await ConnectAsync(sut.LocalPort, TestContext.Current.CancellationToken);

        await WaitForAsync(
            () => factory.Invocations.Any(invocation => invocation.Method.Name == nameof(IPortForwardSessionFactory.CreateAsync)),
            cancellationToken: TestContext.Current.CancellationToken);
        factory.Verify(x => x.CreateAsync("prometheus-0", "default", 4245), Times.Once);
    }

    [Theory, KubernetesBackendData]
    [Trait("Category", "Kind")]
    public async Task Service_forward_without_matching_port_sets_expected_status(KubernetesBackend backend)
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(
            new TestClusterConfig { Type = backend },
            TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.Watch);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.Watch);
        await cluster.SeedResource<V1Service>(true, TestContext.Current.CancellationToken);
        await cluster.SeedResource<V1EndpointSlice>(true, TestContext.Current.CancellationToken);
        await cluster.AddOrUpdateResource(CreateService());
        await cluster.AddOrUpdateResource(new V1EndpointSlice
        {
            AddressType = "IPv4",
            Metadata = new V1ObjectMeta
            {
                Name = "prometheus-slice",
                NamespaceProperty = "default",
                Labels = new Dictionary<string, string>
                {
                    ["kubernetes.io/service-name"] = "prometheus",
                },
            },
            Ports =
            [
                new Discoveryv1EndpointPort
                {
                    Name = "metrics",
                    Port = 9090,
                },
            ],
        });
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1Service>(
            cluster,
            "default",
            "prometheus",
            cancellationToken: TestContext.Current.CancellationToken);
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1EndpointSlice>(
            cluster,
            "default",
            "prometheus-slice",
            cancellationToken: TestContext.Current.CancellationToken);
        using var sut = new PortForwarder(cluster, "default");
        sut.SetService("prometheus", 9090);
        sut.Start();

        await ConnectAsync(sut.LocalPort, TestContext.Current.CancellationToken);

        await WaitForAsync(
            () => sut.Status == "No port found for Service",
            timeoutMs: 10000,
            cancellationToken: TestContext.Current.CancellationToken);
        await WaitForAsync(
            () => sut.Connections == 0,
            timeoutMs: 10000,
            cancellationToken: TestContext.Current.CancellationToken);
    }

    [Theory, KubernetesBackendData]
    [Trait("Category", "Kind")]
    public async Task Service_forward_without_ready_pod_sets_expected_status(KubernetesBackend backend)
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(
            new TestClusterConfig { Type = backend },
            TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.Watch);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.Watch);
        await cluster.SeedResource<V1Service>(true, TestContext.Current.CancellationToken);
        await cluster.SeedResource<V1EndpointSlice>(true, TestContext.Current.CancellationToken);
        await cluster.AddOrUpdateResource(CreateService());
        await cluster.AddOrUpdateResource(new V1EndpointSlice
        {
            AddressType = "IPv4",
            Metadata = new V1ObjectMeta
            {
                Name = "prometheus-slice",
                NamespaceProperty = "default",
                Labels = new Dictionary<string, string>
                {
                    ["kubernetes.io/service-name"] = "prometheus",
                },
            },
            Ports =
            [
                new Discoveryv1EndpointPort
                {
                    Name = "http",
                    Port = 9090,
                },
            ],
            Endpoints =
            [
                new V1Endpoint
                {
                    Addresses = ["192.0.2.1"],
                    Conditions = new V1EndpointConditions
                    {
                        Ready = false,
                        Serving = false,
                    },
                    TargetRef = new V1ObjectReference
                    {
                        Kind = "Pod",
                        Name = "prometheus-0",
                    },
                },
            ],
        });
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1Service>(
            cluster,
            "default",
            "prometheus",
            cancellationToken: TestContext.Current.CancellationToken);
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1EndpointSlice>(
            cluster,
            "default",
            "prometheus-slice",
            cancellationToken: TestContext.Current.CancellationToken);
        using var sut = new PortForwarder(cluster, "default");
        sut.SetService("prometheus", 9090);
        sut.Start();

        await ConnectAsync(sut.LocalPort, TestContext.Current.CancellationToken);

        await WaitForAsync(() => sut.Status == "No pods found for Service", timeoutMs: 10000, cancellationToken: TestContext.Current.CancellationToken);
        await WaitForAsync(() => sut.Connections == 0, cancellationToken: TestContext.Current.CancellationToken);
    }

    [Theory, KubernetesBackendData]
    [Trait("Category", "Kind")]
    public async Task Service_forward_uses_ready_endpoint_pod_without_pod_cache(KubernetesBackend backend)
    {
        await using var harness = await new TestClusterGenerator().CreateAsync(
            new TestClusterConfig { Type = backend },
            TestContext.Current.CancellationToken);
        var cluster = harness.Cluster;
        await cluster.Connect();
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1Service>(Verb.Watch);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.List);
        await cluster.Permissions.UpdatePermissionsAllNamespaceAsync<V1EndpointSlice>(Verb.Watch);
        await cluster.SeedResource<V1Service>(true, TestContext.Current.CancellationToken);
        await cluster.SeedResource<V1EndpointSlice>(true, TestContext.Current.CancellationToken);
        await cluster.AddOrUpdateResource(CreateService());
        await cluster.AddOrUpdateResource(new V1EndpointSlice
        {
            AddressType = "IPv4",
            Metadata = new V1ObjectMeta
            {
                Name = "prometheus-slice",
                NamespaceProperty = "default",
                Labels = new Dictionary<string, string>
                {
                    ["kubernetes.io/service-name"] = "prometheus",
                },
            },
            Ports =
            [
                new Discoveryv1EndpointPort
                {
                    Name = "http",
                    Port = 9090,
                },
            ],
            Endpoints =
            [
                new V1Endpoint
                {
                    Addresses = ["192.0.2.1"],
                    Conditions = new V1EndpointConditions
                    {
                        Ready = true,
                        Serving = true,
                    },
                    TargetRef = new V1ObjectReference
                    {
                        Kind = "Pod",
                        Name = "prometheus-0",
                        NamespaceProperty = "default",
                    },
                },
            ],
        });
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1Service>(
            cluster,
            "default",
            "prometheus",
            cancellationToken: TestContext.Current.CancellationToken);
        await ClusterRuntimeAssertions.WaitForResourceAsync<V1EndpointSlice>(
            cluster,
            "default",
            "prometheus-slice",
            cancellationToken: TestContext.Current.CancellationToken);

        using var stream = new CaptureStream();
        var session = new Mock<IPortForwardSession>(MockBehavior.Strict);
        session.SetupGet(x => x.Stream).Returns(stream);
        session.Setup(x => x.Dispose());

        var factory = new Mock<IPortForwardSessionFactory>(MockBehavior.Strict);
        factory.Setup(x => x.CreateAsync("prometheus-0", "default", 9090)).ReturnsAsync(session.Object);

        using var sut = new PortForwarder(cluster, "default", localPort: 0, sessionFactory: factory.Object);
        sut.SetService("prometheus", 9090);
        sut.Start();

        await ConnectAsync(sut.LocalPort, TestContext.Current.CancellationToken);

        await WaitForAsync(
            () => factory.Invocations.Any(invocation => invocation.Method.Name == nameof(IPortForwardSessionFactory.CreateAsync)),
            cancellationToken: TestContext.Current.CancellationToken);
        factory.Verify(x => x.CreateAsync("prometheus-0", "default", 9090), Times.Once);
    }

    private static V1Service CreateService()
    {
        return new V1Service
        {
            Metadata = new V1ObjectMeta
            {
                Name = "prometheus",
                NamespaceProperty = "default",
            },
            Spec = new V1ServiceSpec
            {
                Ports =
                [
                    new V1ServicePort
                    {
                        Name = "http",
                        Port = 9090,
                    },
                ],
            },
        };
    }

    private static async Task ConnectAsync(int port, CancellationToken cancellationToken = default)
    {
        using var client = new TcpClient();
        cancellationToken = cancellationToken == default ? TestContext.Current.CancellationToken : cancellationToken;
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
    }

    private static async Task WaitForAsync(Func<bool> predicate, int timeoutMs = 3000, CancellationToken cancellationToken = default)
    {
        await TestWait.UntilAsync(
            predicate,
            timeoutMs,
            cancellationToken == default ? TestContext.Current.CancellationToken : cancellationToken);
    }

    private sealed class CaptureStream : Stream
    {
        private readonly MemoryStream _written = new();

        public byte[] WrittenBytes => _written.ToArray();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return 0;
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
            _written.Write(buffer, offset, count);
        }
    }
}
