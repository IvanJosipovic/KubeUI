using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DynamicData;
using k8s.Models;
using Shouldly;
using Ursa.Controls;

namespace KubeUI.Features.Resources.Tests.List;

public sealed class ResourceListNamespaceTabSwitchTests
{
    [AvaloniaFact]
    public async Task Clearing_linked_namespace_filter_in_one_tab_survives_switching_back_and_opening_dropdown()
    {
        using var cluster = await Application.Current.CreateClusterAsync(config =>
            config.InitialResources = [NamespaceResource("team-a"), NamespaceResource("team-b"),
                Pod("team-a", "api-a"), Pod("team-b", "api-b")]);
        await WaitForAsync(() => cluster.Runtime.Namespaces.Count(namespaceResource => namespaceResource.Name() is "team-a" or "team-b") == 2);
        var teamA = cluster.Runtime.Namespaces.Single(namespaceResource => namespaceResource.Name() == "team-a");

        using var firstViewModel = Application.Current.GetRequiredTestService<ResourceListViewModel<V1Pod>>();
        using var secondViewModel = Application.Current.GetRequiredTestService<ResourceListViewModel<V1Pod>>();
        firstViewModel.Initialize(cluster);
        secondViewModel.Initialize(cluster);
        firstViewModel.IsNamespaceSelectionLinked.ShouldBeTrue();
        secondViewModel.IsNamespaceSelectionLinked.ShouldBeTrue();

        var firstView = new ResourceListView { DataContext = firstViewModel };
        var secondView = new ResourceListView { DataContext = secondViewModel };
        using var window = Application.Current.CreateTestWindow();
        window.Show();

        // First tab: select a namespace filter through the rendered dropdown.
        window.Content = firstView;
        var firstPicker = await WaitForControlAsync<MultiComboBox>(firstView);
        firstPicker.IsDropDownOpen = true;
        await WaitForAsync(() => firstPicker.ContainerFromItem(teamA) is MultiComboBoxItem);
        var teamAItem = (MultiComboBoxItem)firstPicker.ContainerFromItem(teamA)!;
        teamAItem.IsSelected = true;
        await WaitForAsync(() => cluster.SelectedNamespaces.Contains(teamA));
        firstPicker.IsDropDownOpen = false;
        await WaitForAsync(() => firstViewModel.ItemCount == 1);

        // Switch to the second tab and clear the shared, linked filter there.
        window.Content = secondView;
        var secondPicker = await WaitForControlAsync<MultiComboBox>(secondView);
        secondPicker.Clear();
        await WaitForAsync(() => cluster.SelectedNamespaces.Count == 0);
        await WaitForAsync(() => secondViewModel.ItemCount == 2);

        // Switch back and open the first tab's dropdown again. The cleared filter must stay cleared.
        window.Content = firstView;
        firstPicker.IsDropDownOpen = true;
        await WaitForAsync(() => firstPicker.ContainerFromItem(teamA) is MultiComboBoxItem);
        TestScreenshot.CaptureIfEnabled(window, "NamespaceFilter_AfterSwitchBack");

        cluster.SelectedNamespaces.ShouldBeEmpty();
        firstViewModel.ItemCount.ShouldBe(2);
    }

    private static async Task<T> WaitForControlAsync<T>(Control view) where T : Control
        => await TestWait.UntilValueAsync(
               () => view.GetVisualDescendants().OfType<T>().FirstOrDefault(),
               TimeSpan.FromSeconds(5),
               cancellationToken: TestContext.Current.CancellationToken,
               beforePoll: () => Dispatcher.UIThread.RunJobs())
           ?? throw new TimeoutException($"{typeof(T).Name} did not attach.");

    private static V1Pod Pod(string ns, string name)
        => new()
        {
            ApiVersion = V1Pod.KubeApiVersion,
            Kind = V1Pod.KubeKind,
            Metadata = new V1ObjectMeta
            {
                NamespaceProperty = ns,
                Name = name,
                CreationTimestamp = DateTime.UtcNow
            }
        };

    private static V1Namespace NamespaceResource(string name)
        => new() { Metadata = new V1ObjectMeta { Name = name } };

    private static Task WaitForAsync(Func<bool> condition)
        => TestWait.UntilAsync(
            condition,
            5000,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());
}
