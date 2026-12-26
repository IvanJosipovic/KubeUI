using KubeUI.Kubernetes;

namespace KubeUI.Features.Resources.Metrics.Controls;

internal sealed record MetricHistoryData(IReadOnlyList<MetricPoint> Cpu, IReadOnlyList<MetricPoint> Memory)
{
    public static MetricHistoryData Empty { get; } = new([], []);
}

internal enum MetricsLimitState
{
    Normal,
    Warning,
    Exceeded,
}

internal sealed record MetricsBarData(
    DateTimeOffset Start,
    DateTimeOffset End,
    double Value,
    double Height,
    double? Limit,
    MetricsLimitState LimitState);

internal static class MetricsHistoryBuckets
{
    public const int BucketCount = 12;
    public static readonly TimeSpan BucketSize = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan History = TimeSpan.FromHours(1);

    public static IReadOnlyList<MetricsBarData> CreateBars(
        IReadOnlyList<MetricPoint> points,
        DateTimeOffset end,
        double? limit,
        double chartHeight)
    {
        // The window is anchored to fixed five-minute boundaries, and both the start and the exclusive
        // end of the window use the same aligned boundary so the reported bucket range always matches
        // the samples that were considered.
        var utcEndTicks = end.ToUniversalTime().Ticks;
        var alignedEndTicks = ((utcEndTicks + BucketSize.Ticks - 1) / BucketSize.Ticks) * BucketSize.Ticks;
        var windowEnd = new DateTimeOffset(alignedEndTicks, TimeSpan.Zero);
        var start = windowEnd - History;
        var values = new double[BucketCount];
        var hasValues = new bool[BucketCount];

        foreach (var point in points)
        {
            if (!double.IsFinite(point.Value) || point.Timestamp < start || point.Timestamp >= windowEnd)
            {
                continue;
            }

            var bucket = (int)((point.Timestamp - start).Ticks / BucketSize.Ticks);
            if (bucket is < 0 or >= BucketCount)
            {
                continue;
            }

            if (!hasValues[bucket] || point.Value > values[bucket])
            {
                values[bucket] = point.Value;
                hasValues[bucket] = true;
            }
        }

        var maximum = Math.Max(limit.GetValueOrDefault(), values.Max());
        if (maximum <= 0)
        {
            maximum = 1;
        }

        var bars = new MetricsBarData[BucketCount];
        for (var index = 0; index < BucketCount; index++)
        {
            var value = hasValues[index] ? values[index] : 0;
            var utilization = limit is > 0 ? value / limit.Value : 0;
            var state = limit is not > 0 || !hasValues[index]
                ? MetricsLimitState.Normal
                : utilization >= 1
                    ? MetricsLimitState.Exceeded
                    : utilization >= 0.8
                        ? MetricsLimitState.Warning
                        : MetricsLimitState.Normal;
            var height = hasValues[index] && chartHeight > 0
                ? Math.Min(chartHeight, Math.Max(1, value / maximum * chartHeight))
                : 0;
            var bucketStart = start + TimeSpan.FromTicks(BucketSize.Ticks * index);
            bars[index] = new MetricsBarData(
                bucketStart,
                bucketStart + BucketSize,
                value,
                height,
                limit is > 0 ? limit : null,
                state);
        }

        return bars;
    }
}
