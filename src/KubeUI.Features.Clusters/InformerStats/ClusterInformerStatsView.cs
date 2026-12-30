using Avalonia.Data.Converters;

namespace KubeUI.Features.Clusters.InformerStats;

public sealed class ClusterInformerStatsView : KubeUIView<ClusterInformerStatsViewModel>
{
    protected override object Build(ClusterInformerStatsViewModel vm)
    {
        ArgumentNullException.ThrowIfNull(vm);

        return new Grid()
            .Children(
                new DynamicTableView()
                    .GridLinesVisibility(DynamicTableViewGridLinesVisibility.All)
                    .Source(vm.TableSource),
                new TextBlock()
                    .HorizontalAlignment(HorizontalAlignment.Center)
                    .VerticalAlignment(VerticalAlignment.Center)
                    .Text(ClustersLanguageManager.Instance.ClusterInformerStatsView_Empty.ToBinding())
                    .IsVisible(
                        vm,
                        static viewModel => viewModel.InformerCount,
                        BindingMode.OneWay,
                        new FuncValueConverter<int, bool>(static count => count == 0)));
    }
}
