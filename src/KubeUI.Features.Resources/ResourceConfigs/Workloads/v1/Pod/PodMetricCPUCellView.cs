using k8s.Models;
using KubeUI.Controls.Threading;

namespace KubeUI.Features.Resources.Workloads.v1.Pod;

public sealed class PodMetricCPUCellView : PodMetricCellBase
{
    public PodMetricCPUCellView(IUiRefreshClock refreshClock)
        : base(refreshClock)
    {
    }

    protected override string FormatMetric(PodMetrics metric)
    {
        decimal cpuUsage = 0;
        var hasCpuUsage = false;
        foreach (var container in metric.Containers)
        {
            if (container.Usage is null
                || !container.Usage.TryGetValue("cpu", out var usage)
                || usage is null)
            {
                continue;
            }

            cpuUsage += usage.ToDecimal();
            hasCpuUsage = true;
        }

        return hasCpuUsage ? $"{cpuUsage:F3}c" : string.Empty;
    }
}
