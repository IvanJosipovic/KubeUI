using Avalonia;
using Avalonia.Headless.XUnit;
using k8s.Models;
using KubeUI.App.Tests.Infra;
using KubeUI.Controls.Threading;
using KubeUI.Features.Resources.Workloads.v1.Pod;
using Moq;
using Shouldly;

namespace KubeUI.Features.Resources.Tests.Workloads.v1.Pod;

public sealed class PodMetricCpuCellTests
{
    [AvaloniaFact]
    public async Task cpu_cell_is_empty_when_container_metrics_omit_cpu()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        var pod = new V1Pod { Metadata = new V1ObjectMeta { Name = "pod-a", NamespaceProperty = "default" } };
        workspace.Runtime.Metrics.KubernetesPodMetrics.Add(new PodMetrics
        {
            Metadata = new V1ObjectMeta { Name = pod.Name(), NamespaceProperty = pod.Namespace() },
            Containers =
            [
                new ContainerMetrics
                {
                    Name = "app",
                    Usage = new Dictionary<string, ResourceQuantity>(),
                },
            ],
        });
        var cell = new PodMetricCPUCellView(Mock.Of<IUiRefreshClock>())
        {
            DataContext = pod,
        };

        cell.Initialize(workspace);

        cell.Text.ShouldBeEmpty();
    }
}
