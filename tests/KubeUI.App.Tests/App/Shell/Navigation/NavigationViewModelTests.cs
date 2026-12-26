using System.Collections;
using System.Diagnostics;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;
using FluentAvalonia.UI.Controls;
using k8s;
using k8s.Models;
using KubernetesClient.Informer.Client;
using KubeUI.App.Shell.Navigation;
using KubeUI.Features.Resources;
using KubeUI.Features.Resources.Contracts;
using KubeUI.Features.Resources.Visualization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KubeUI.App.Tests.App.Shell;

public class NavigationViewModelTests
{
    private static FakeCustomResourceConfig CreateConfiguredFakeCustomResourceConfig(Type resourceType, string name, bool canListAndWatch = true)
        => new(resourceType, name, canListAndWatch);

    private static string GetCanonicalLinkId(ClusterWorkspace workspace, GroupApiVersionKind kind)
        => $"{workspace.Runtime.Name}-resource-{(string.IsNullOrEmpty(kind.Group) ? "core" : kind.Group)}/{kind.Kind}";

    private NavigationViewModel CreateViewModel()
    {
        return Application.Current.GetTestServices().GetRequiredService<NavigationViewModel>();
    }

    private NavigationViewModel CreateViewModel(ILogger<NavigationViewModel> logger)
    {
        var services = Application.Current.GetTestServices();
        return new NavigationViewModel(
            logger,
            services.GetRequiredService<INotificationManager>(),
            services.GetRequiredService<HanumanInstitute.MvvmDialogs.IDialogService>(),
            services.GetRequiredService<ClusterWorkspaceCatalog>(),
            services,
            services.GetRequiredService<IResourceNavigationService>(),
            services.GetRequiredService<NavigationSectionCatalog>(),
            services.GetRequiredService<IPlatformServices>());
    }

    private static async Task<T?> WaitForValueAsync<T>(Func<T?> getValue, int timeoutMs = 3000, CancellationToken cancellationToken = default) where T : class
    {
        return await TestWait.UntilValueAsync(
            getValue,
            timeoutMs,
            cancellationToken == default ? TestContext.Current.CancellationToken : cancellationToken,
            () => Dispatcher.UIThread.RunJobs());
    }

    private static async Task WaitForAsync(Func<bool> predicate, int timeoutMs = 3000, CancellationToken cancellationToken = default)
    {
        await TestWait.UntilAsync(
            predicate,
            timeoutMs,
            cancellationToken == default ? TestContext.Current.CancellationToken : cancellationToken,
            () => Dispatcher.UIThread.RunJobs());
    }

    private static async Task<int?> WaitForCountAsync(IObservable<int>? count, int timeoutMs = 3000, CancellationToken cancellationToken = default)
    {
        cancellationToken = cancellationToken == default ? TestContext.Current.CancellationToken : cancellationToken;
        if (count == null)
        {
            return null;
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await TestApplicationExtensions.WaitForUiAsync(cancellationToken);

            var nextValue = await count
                .Take(1)
                .Timeout(TimeSpan.FromMilliseconds(150))
                .Catch<int, TimeoutException>(_ => Observable.Empty<int>())
                .DefaultIfEmpty(int.MinValue);

            if (nextValue != int.MinValue)
            {
                return nextValue;
            }

            await WaitForNextPollAsync(cancellationToken);
        }

        await TestApplicationExtensions.WaitForUiAsync(cancellationToken);
        return null;
    }

    [AvaloniaFact]
    public async Task navigation_commands_ignore_null_and_connected_selection_toggles_expansion()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        using var vm = CreateViewModel();
        var clusterNode = vm.Clusters.Single(node => node.Cluster == workspace);

        await vm.ActivateNavigationItemCommand.ExecuteAsync(null);
        await vm.ActivateNavigationItemCommand.ExecuteAsync(new NavigationItem());
        await vm.TreeViewSelectionChangedAsync(null);
        await vm.ToggleClusterConnectionCommand.ExecuteAsync(null);
        await vm.OpenClusterSettingsCommand.ExecuteAsync(null);
        await vm.OpenResourceNavigationCommand.ExecuteAsync(null);
        await vm.OpenResourceNavigationInNewTabCommand.ExecuteAsync(null);

        workspace.Runtime.Status = ClusterStatus.Connecting;
        await vm.ToggleClusterConnectionCommand.ExecuteAsync(clusterNode);
        workspace.Runtime.Status = ClusterStatus.None;

        await workspace.Connect();
        await WaitForAsync(() => workspace.Runtime.Connected);

        var wasExpanded = clusterNode.IsExpanded;
        await vm.TreeViewSelectionChangedAsync(clusterNode);
        clusterNode.IsExpanded.ShouldBe(!wasExpanded);

        await vm.OpenClusterSettingsCommand.ExecuteAsync(clusterNode);
    }

    [AvaloniaFact]
    public async Task cluster_catalog_changes_update_navigation_nodes()
    {
        using var vm = CreateViewModel();
        var services = Application.Current.GetTestServices();
        var catalog = services.GetRequiredService<ClusterWorkspaceCatalog>();
        var firstWorkspace = catalog.Clusters.Single();
        firstWorkspace.Runtime.Name = "catalog-first";

        vm.ClusterCatalog.Clusters.Add(firstWorkspace);
        vm.Clusters.ShouldContain(node => ReferenceEquals(node.Cluster, firstWorkspace));

        vm.ClusterCatalog.Clusters.Remove(firstWorkspace);
        vm.Clusters.ShouldNotContain(node => ReferenceEquals(node.Cluster, firstWorkspace));

        vm.ClusterCatalog.Clusters.Add(firstWorkspace);
        var firstIndex = vm.ClusterCatalog.Clusters.IndexOf(firstWorkspace);
        firstIndex.ShouldBeGreaterThanOrEqualTo(0);
        vm.Clusters.ShouldContain(node => ReferenceEquals(node.Cluster, firstWorkspace));

        using var replacementWorkspace = await Application.Current.CreateClusterAsync(connect: false);
        vm.ClusterCatalog.Clusters[firstIndex] = replacementWorkspace;
        vm.Clusters.ShouldNotContain(node => ReferenceEquals(node.Cluster, firstWorkspace));
        vm.Clusters.ShouldContain(node => ReferenceEquals(node.Cluster, replacementWorkspace));

        var nodeCount = vm.Clusters.Count;
        vm.ClusterCatalog.Clusters.Add(replacementWorkspace);
        vm.Clusters.Count.ShouldBe(nodeCount);
        vm.ClusterCatalog.Clusters.Remove(firstWorkspace);
        vm.ClusterCatalog.Clusters.Remove(replacementWorkspace);
        vm.Clusters.ShouldBeEmpty();

        vm.ClusterCatalog.Clusters.Add(firstWorkspace);
        vm.Clusters.ShouldContain(node => ReferenceEquals(node.Cluster, firstWorkspace));

        vm.ClusterCatalog.Clusters.Clear();
        vm.Clusters.ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task resetting_cluster_catalog_disposes_removed_navigation_nodes()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);

        await workspace.Connect();
        var node = vm.Clusters.Single(x => x.Cluster == workspace);
        await WaitForAsync(() => node.NavigationItems.Count > 0);
        var originalId = node.NavigationItems[0].Id;

        vm.ClusterCatalog.Clusters.Clear();
        workspace.Runtime.Name = "renamed-after-reset";
        await TestApplicationExtensions.WaitForUiAsync();

        node.NavigationItems[0].Id.ShouldBe(originalId);
    }

    private static NavigationLink? FindResourceLink(ClusterNavigationNode root, string name)
    {
        return FindResourceLink(root.NavigationItems, name);
    }

    private static NavigationLink? FindResourceLink(ClusterNavigationNode root, GroupApiVersionKind resourceKind)
    {
        return FindResourceLink(root.NavigationItems, resourceKind);
    }

    private static NavigationLink? FindResourceLink(IEnumerable<NavigationItem> items, string name)
    {
        foreach (var child in items)
        {
            if (child is NavigationLink resourceLink && string.Equals(resourceLink.Name, name, StringComparison.Ordinal))
            {
                return resourceLink;
            }

            var nested = FindResourceLink(child.NavigationItems, name);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private static NavigationLink? FindResourceLink(IEnumerable<NavigationItem> items, GroupApiVersionKind resourceKind)
    {
        foreach (var child in items)
        {
            if (child is NavigationLink resourceLink && resourceLink.ResourceKind == resourceKind)
            {
                return resourceLink;
            }

            var nested = FindResourceLink(child.NavigationItems, resourceKind);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private static IReadOnlyList<NavigationLink> FindResourceLinks(
        IEnumerable<NavigationItem> items,
        GroupApiVersionKind resourceKind)
    {
        var links = new List<NavigationLink>();
        foreach (var item in items)
        {
            if (item is NavigationLink link && link.ResourceKind == resourceKind)
            {
                links.Add(link);
            }

            links.AddRange(FindResourceLinks(item.NavigationItems, resourceKind));
        }

        return links;
    }

    private static async Task<int?> WaitForObservedCountAsync(IObservable<int>? count, int expected, int timeoutMs = 3000, CancellationToken cancellationToken = default)
    {
        cancellationToken = cancellationToken == default ? TestContext.Current.CancellationToken : cancellationToken;
        if (count == null)
        {
            return null;
        }

        var latest = int.MinValue;
        using var subscription = count.Subscribe(value => latest = value);
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await TestApplicationExtensions.WaitForUiAsync(cancellationToken);

            if (latest == expected)
            {
                return latest;
            }

            await WaitForNextPollAsync(cancellationToken);
        }

        await TestApplicationExtensions.WaitForUiAsync(cancellationToken);
        return latest == int.MinValue ? null : latest;
    }

    private static async Task WaitForNextPollAsync(CancellationToken cancellationToken)
    {
        await TestWait.NextPollAsync(TimeSpan.FromMilliseconds(25), cancellationToken);
    }

    private static NavigationLink? FindNavigationLink(IEnumerable<NavigationItem> items, string viewModelKey)
    {
        foreach (var child in items)
        {
            if (child is NavigationLink navigationLink && string.Equals(navigationLink.ViewModelKey, viewModelKey, StringComparison.Ordinal))
            {
                return navigationLink;
            }

            var nested = FindNavigationLink(child.NavigationItems, viewModelKey);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }

    private static NavigationLink? FindNavigationLinkByName(
        IEnumerable<NavigationItem> items,
        string name)
    {
        foreach (var item in items)
        {
            if (item is NavigationLink link && link.Name == name)
            {
                return link;
            }

            var nested = FindNavigationLinkByName(item.NavigationItems, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static GroupApiVersionKind GetCustomResourceKind(V1CustomResourceDefinition crd)
    {
        var version = crd.Spec.Versions.First(x => x.Served && x.Storage).Name;
        return new GroupApiVersionKind(crd.Spec.Group, version, crd.Spec.Names.Kind, crd.Spec.Names.Plural);
    }

    private static V1CustomResourceDefinition CreateComplexManagedResourceDefinition()
    {
        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            "managedresourcedefinitions.crossplane.io",
            "managedresourcedefinitions",
            "providerConfigRef",
            "crossplane.io");
        crd.Spec.Names.Kind = "ManagedResourceDefinition";
        crd.Spec.Names.Singular = "managedresourcedefinition";
        crd.Spec.Versions[0].AdditionalPrinterColumns =
        [
            new() { Name = "Provider", JsonPath = ".spec.providerConfigRef.name", Type = "string" },
            new() { Name = "Ready", JsonPath = ".status.conditions[?(@.type==\"Ready\")].status", Type = "string" },
            new() { Name = "Synced", JsonPath = ".status.conditions[?(@.type==\"Synced\")].status", Type = "string" },
            new() { Name = "External Name", JsonPath = ".metadata.annotations['crossplane.io/external-name']", Type = "string" },
        ];
        return crd;
    }

    [AvaloniaFact]
    public async Task resource_navigation_items_populate_only_after_connect_completes()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        clusterNode.NavigationItems.Count.ShouldBe(0);

        await workspace.Connect();

        await WaitForAsync(() => clusterNode.NavigationItems.Count > 0);
    }

    [AvaloniaFact]
    public async Task initial_custom_resource_definitions_populate_navigation_after_connect()
    {
        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            "widgets.kubeui.com",
            "Widgets",
            "someString");
        var secondCrd = NavigationTestCustomResourceDefinitionFactory.Create(
            "gadgets.other.com",
            "Gadgets",
            "otherString",
            "other.com");
        using var workspace = await Application.Current.CreateClusterAsync(
            config => config.InitialResources = [crd, secondCrd],
            connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        clusterNode.NavigationItems.ShouldBeEmpty();
        await workspace.Connect();

        var crdRoot = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(x => x.Id == $"{workspace.Runtime.Name}-section-custom-resources"),
            timeoutMs: 10000);

        crdRoot.ShouldNotBeNull();
        (await WaitForValueAsync(
            () => FindResourceLink(crdRoot.NavigationItems, GetCustomResourceKind(crd)),
            timeoutMs: 10000)).ShouldNotBeNull();
        (await WaitForValueAsync(
            () => FindResourceLink(crdRoot.NavigationItems, GetCustomResourceKind(secondCrd)),
            timeoutMs: 10000)).ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task cilium_section_tracks_exact_group_crd_add_and_remove()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        var clusterNode = vm.Clusters.Single(node => node.Cluster == workspace);

        await workspace.Connect();
        await WaitForAsync(() => clusterNode.NavigationItems.Count > 0);
        clusterNode.NavigationItems.ShouldNotContain(item => item.Id == $"{workspace.Runtime.Name}-section-cilium");

        await workspace.Runtime.SeedResource<V1CustomResourceDefinition>(true, TestContext.Current.CancellationToken);
        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            "networkpolicies.cilium.io",
            "Network Policies",
            "someString",
            "cilium.io");
        var subgroupCrd = NavigationTestCustomResourceDefinitionFactory.Create(
            "networkpolicies.api.cilium.io",
            "API Network Policies",
            "someString",
            "api.cilium.io");
        await workspace.Runtime.AddOrUpdateResource(crd);
        await workspace.Runtime.AddOrUpdateResource(subgroupCrd);

        await TestWait.UntilAsync(
            () => workspace.Runtime.GetResourceList<V1CustomResourceDefinition>().Count >= 2
                && workspace.Runtime.GetResourceList<V1CustomResourceDefinition>()
                    .Any(definition => string.Equals(definition.Spec?.Group, "cilium.io", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken);
        var section = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(item => item.Id == $"{workspace.Runtime.Name}-section-cilium"),
            timeoutMs: 10000);
        section.ShouldNotBeNull();

        await workspace.Runtime.DeleteResource(crd);
        await TestWait.UntilAsync(
            () => workspace.Runtime.GetResourceList<V1CustomResourceDefinition>()
                .All(definition => !string.Equals(definition.Spec?.Group, "cilium.io", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken);
        workspace.Runtime.GetResourceList<V1CustomResourceDefinition>()
            .Any(definition => string.Equals(definition.Spec?.Group, "api.cilium.io", StringComparison.Ordinal))
            .ShouldBeTrue();
        await WaitForAsync(
            () => clusterNode.NavigationItems.All(item => item.Id != $"{workspace.Runtime.Name}-section-cilium"),
            timeoutMs: 10000);
    }

    [AvaloniaFact]
    public async Task cilium_section_appears_for_initial_exact_group_crd()
    {
        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            "networkpolicies.cilium.io",
            "Network Policies",
            "someString",
            "cilium.io");
        using var workspace = await Application.Current.CreateClusterAsync(
            config => config.InitialResources = [crd],
            connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        var clusterNode = vm.Clusters.Single(node => node.Cluster == workspace);

        await workspace.Connect();

        var section = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(item => item.Id == $"{workspace.Runtime.Name}-section-cilium"),
            timeoutMs: 10000);
        section.ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task cilium_section_appears_when_custom_resource_access_is_denied()
    {
        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            "networkpolicies.cilium.io",
            "Network Policies",
            "someString",
            "cilium.io");
        crd.Spec!.Scope = "Cluster";
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialYaml = KubernetesTestData.LimitedAccessWithNamespacePermissions;
            config.InitialResources = [crd];
        }, connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        var clusterNode = vm.Clusters.Single(node => node.Cluster == workspace);

        await workspace.Connect();

        var section = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(item => item.Id == $"{workspace.Runtime.Name}-section-cilium"),
            timeoutMs: 10000);
        section.ShouldNotBeNull();
        var customResourceConfig = workspace.GetResourceConfigs()
            .Single(config => config.IsCustomResource && config.Kind.Group == "cilium.io");
        customResourceConfig.CanListAndWatch.ShouldBeFalse();
        FindResourceLinks(clusterNode.NavigationItems, customResourceConfig.Kind).ShouldBeEmpty();
    }

    [AvaloniaFact]
    public async Task crossplane_crd_appears_in_canonical_and_section_trees_and_tracks_access_updates()
    {
        var rootCrd = NavigationTestCustomResourceDefinitionFactory.Create(
            "roots.crossplane.io",
            "Root Resources",
            "someString",
            "crossplane.io");
        using var workspace = await Application.Current.CreateClusterAsync(
            config => config.InitialResources = [rootCrd],
            connect: false);
        await workspace.Connect();
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));
        var providerKind = GroupApiVersionKind.From<TestCrossplaneManagedResourceDefinition>();
        var initialConfig = CreateConfiguredFakeCustomResourceConfig(typeof(TestCrossplaneManagedResourceDefinition), "Managed Resources");
        workspace.AddResourceConfigForTest(initialConfig);

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        var node = vm.Clusters.Single(cluster => cluster.Cluster == workspace);

        await WaitForAsync(() => FindResourceLinks(node.NavigationItems, providerKind).Count == 2);
        var initialLinks = FindResourceLinks(node.NavigationItems, providerKind);
        var canonical = initialLinks.Single(link => link.Id == GetCanonicalLinkId(workspace, providerKind));
        var sectionAlias = initialLinks.Single(link => link.Id.Contains("-section-resource-crossplane-", StringComparison.Ordinal));
        var section = node.NavigationItems.Single(item => item.Id == $"{workspace.Runtime.Name}-section-crossplane");
        var group = section.NavigationItems.Single();
        section.IsExpanded = true;
        group.IsExpanded = true;

        workspace.AddResourceConfigForTest(CreateConfiguredFakeCustomResourceConfig(typeof(TestCrossplaneManagedResourceDefinition), "Updated Managed Resources"));
        await WaitForAsync(() => sectionAlias.Name == "Updated Managed Resources");

        FindResourceLinks(node.NavigationItems, providerKind).ShouldContain(link => ReferenceEquals(link, canonical));
        FindResourceLinks(node.NavigationItems, providerKind).ShouldContain(link => ReferenceEquals(link, sectionAlias));
        section.IsExpanded.ShouldBeTrue();
        group.IsExpanded.ShouldBeTrue();

        workspace.AddResourceConfigForTest(CreateConfiguredFakeCustomResourceConfig(
            typeof(TestCrossplaneManagedResourceDefinition),
            "Denied Managed Resources",
            canListAndWatch: false));
        await WaitForAsync(() => FindResourceLinks(node.NavigationItems, providerKind).Count == 0);
        node.NavigationItems.ShouldContain(item => item.Id == $"{workspace.Runtime.Name}-section-crossplane");

        workspace.AddResourceConfigForTest(CreateConfiguredFakeCustomResourceConfig(typeof(TestCrossplaneManagedResourceDefinition), "Restored Managed Resources"));
        await WaitForAsync(() => FindResourceLinks(node.NavigationItems, providerKind).Count == 2);
        FindResourceLinks(node.NavigationItems, providerKind).ShouldContain(link => link.Name == "Restored Managed Resources");
    }

    /// <summary>Verifies canonical and alias links retain shared counts and open the same resource document.</summary>
    [AvaloniaFact]
    public async Task crossplane_aliases_share_zero_counts_and_open_same_resource_document()
    {
        using var workspace = await Application.Current.CreateClusterAsync(connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1CustomResourceDefinition>(true);

        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            "tests.crossplane.io",
            "Tests",
            "someString",
            "crossplane.io");
        var kind = GetCustomResourceKind(crd);
        await workspace.Runtime.AddOrUpdateResource(crd);
        var descriptor = await WaitForValueAsync(
            () => workspace.GetResourceConfigs().SingleOrDefault(config =>
                config.IsCustomResource && config.Kind == kind),
            timeoutMs: 10000);
        descriptor.ShouldNotBeNull();
        descriptor.CustomResourceDefinition.ShouldBeNull();

        var node = vm.Clusters.Single(cluster => cluster.Cluster == workspace);
        await WaitForAsync(() => FindResourceLinks(node.NavigationItems, kind).Count == 2, timeoutMs: 10000);
        var links = FindResourceLinks(node.NavigationItems, kind);
        var canonical = links.Single(link => link.Id == GetCanonicalLinkId(workspace, kind));
        var alias = links.Single(link => link.Id.Contains("-section-resource-crossplane-", StringComparison.Ordinal));
        alias.OpenCommand.ShouldBe(canonical.OpenCommand);
        alias.OpenInNewTabCommand.ShouldBe(canonical.OpenInNewTabCommand);

        await workspace.Runtime.SeedResource(kind, false, TestContext.Current.CancellationToken);
        await WaitForAsync(() => links.All(link => link.Count is not null), timeoutMs: 10000);
        foreach (var link in links)
        {
            (await WaitForCountAsync(link.Count, timeoutMs: 5000)).ShouldBe(0);
        }

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents").ShouldNotBeNull();
        try
        {
            await vm.OpenResourceNavigationCommand.ExecuteAsync(alias).WaitAsync(TestContext.Current.CancellationToken);
            await WaitForAsync(
                () => documents.VisibleDockables?.OfType<IResourceListViewModel>().Count(document => document.Kind == kind) == 1,
                timeoutMs: 10000);
            var sharedDocument = documents.VisibleDockables!
                .OfType<IResourceListViewModel>()
                .Single(document => document.Kind == kind);

            await vm.OpenResourceNavigationCommand.ExecuteAsync(canonical).WaitAsync(TestContext.Current.CancellationToken);
            documents.VisibleDockables!.OfType<IResourceListViewModel>()
                .Single(document => document.Kind == kind)
                .ShouldBeSameAs(sharedDocument);

            await vm.OpenResourceNavigationInNewTabCommand.ExecuteAsync(alias).WaitAsync(TestContext.Current.CancellationToken);
            await WaitForAsync(
                () => documents.VisibleDockables?.OfType<IResourceListViewModel>().Count(document => document.Kind == kind) == 2,
                timeoutMs: 10000);
        }
        finally
        {
            foreach (var document in documents.VisibleDockables?.OfType<IResourceListViewModel>()
                         .Where(document => document.Kind == kind)
                         .Cast<IDockable>()
                         .ToArray() ?? [])
            {
                vm.Factory.RemoveDockable(document, collapse: false);
            }
        }
    }

    [AvaloniaFact]
    public async Task opening_custom_resource_list_does_not_run_custom_resource_informer_on_ui_thread()
    {
        var crd = CreateComplexManagedResourceDefinition();
        var resources = Enumerable.Range(0, 128)
            .Select(index => new TestCrossplaneManagedResourceDefinition
            {
                Metadata = new V1ObjectMeta
                {
                    Name = $"managed-resource-{index}",
                    NamespaceProperty = "default",
                },
            })
            .Cast<IKubernetesObject<V1ObjectMeta>>()
            .ToArray();
        using var workspace = await Application.Current.CreateClusterAsync(
            config => config.InitialResources = [crd, .. resources],
            connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);

        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1CustomResourceDefinition>(true);

        var resourceKind = GetCustomResourceKind(crd);
        await WaitForAsync(() => workspace.Runtime.ModelCatalog.IsCustomResource(resourceKind), timeoutMs: 10000);
        var resourceLink = await WaitForValueAsync(
            () => FindResourceLink(vm.Clusters.Single(x => x.Cluster == workspace), resourceKind),
            timeoutMs: 10000);
        resourceLink.ShouldNotBeNull();

        var resourceSeededOnUiThread = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnResourceSeeded(IClusterRuntime _, GroupApiVersionKind kind)
        {
            if (kind == resourceKind)
            {
                resourceSeededOnUiThread.TrySetResult(Dispatcher.UIThread.CheckAccess());
            }
        }

        workspace.Runtime.ResourceSeeded += OnResourceSeeded;
        try
        {
            var openCompletion = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await vm.TreeViewSelectionChangedAsync(resourceLink);
                    openCompletion.TrySetResult(null);
                }
                catch (Exception ex)
                {
                    openCompletion.TrySetResult(ex);
                }
            });

            var cancellationToken = TestContext.Current.CancellationToken;
            var timeout = TestWait.NextPollAsync(TimeSpan.FromSeconds(5), cancellationToken);
            if (await Task.WhenAny(openCompletion.Task, timeout).ConfigureAwait(false) != openCompletion.Task)
            {
                await workspace.Disconnect().ConfigureAwait(false);
            }

            var openError = await openCompletion.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            openError.ShouldBeNull();

            var resourceSeededWasOnUiThread = await resourceSeededOnUiThread.Task
                .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)
                .ConfigureAwait(false);
            resourceSeededWasOnUiThread.ShouldBeFalse();
        }
        finally
        {
            workspace.Runtime.ResourceSeeded -= OnResourceSeeded;
        }
    }

    [AvaloniaFact]
    public async Task opening_typed_resource_list_does_not_run_typed_resource_informer_on_ui_thread()
    {
        var resources = Enumerable.Range(0, 128)
            .Select(index => new V1Pod
            {
                Metadata = new V1ObjectMeta
                {
                    Name = $"managed-pod-{index}",
                    NamespaceProperty = "default",
                },
                Spec = new V1PodSpec
                {
                    Containers =
                    [
                        new V1Container
                        {
                            Name = "provider",
                            Image = "crossplane/provider-aws:v1.0.0",
                        },
                    ],
                },
            })
            .Cast<IKubernetesObject<V1ObjectMeta>>()
            .ToArray();
        using var workspace = await Application.Current.CreateClusterAsync(
            config => config.InitialResources = resources,
            connect: false);
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);

        await workspace.Connect();
        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var resourceLink = await WaitForValueAsync(
            () => FindResourceLink(clusterNode, GroupApiVersionKind.From<V1Pod>()),
            timeoutMs: 10000);
        resourceLink.ShouldNotBeNull();

        var resourceSeededOnUiThread = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnResourceSeeded(IClusterRuntime _, GroupApiVersionKind kind)
        {
            if (kind == GroupApiVersionKind.From<V1Pod>())
            {
                resourceSeededOnUiThread.TrySetResult(Dispatcher.UIThread.CheckAccess());
            }
        }

        workspace.Runtime.ResourceSeeded += OnResourceSeeded;
        try
        {
            var openCompletion = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await vm.TreeViewSelectionChangedAsync(resourceLink);
                    openCompletion.TrySetResult(null);
                }
                catch (Exception ex)
                {
                    openCompletion.TrySetResult(ex);
                }
            });

            var cancellationToken = TestContext.Current.CancellationToken;
            var openError = await openCompletion.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            openError.ShouldBeNull();

            var resourceSeededWasOnUiThread = await resourceSeededOnUiThread.Task
                .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken)
                .ConfigureAwait(false);
            resourceSeededWasOnUiThread.ShouldBeFalse();
        }
        finally
        {
            workspace.Runtime.ResourceSeeded -= OnResourceSeeded;
        }
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_does_not_crash_when_connect_fails()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        config.ThrowOnConnect = true;
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();


        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() => clusterNode.Cluster.Runtime.Status == ClusterStatus.Errored);
        clusterNode.NavigationItems.Count.ShouldBe(0);
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_does_not_block_on_slow_client_connection()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        config.ResponseLatency = TimeSpan.FromMilliseconds(500);
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        await vm.TreeViewSelectionChangedAsync(clusterNode);

        // With a 500 ms response latency the selection cannot have waited for the connection.
        workspace.Runtime.Status.ShouldNotBe(ClusterStatus.Connected);
        clusterNode.IsExpanded.ShouldBeFalse();

        await WaitForAsync(() => workspace.Runtime.Status is ClusterStatus.Connected or ClusterStatus.Errored, timeoutMs: 5000);
        await TestWait.NextPollAsync(TimeSpan.FromMilliseconds(25), TestContext.Current.CancellationToken);
        await TestApplicationExtensions.WaitForUiAsync();
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_opens_cluster_error_document_when_connect_fails()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        config.ThrowOnConnect = true;
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() =>
            documents.VisibleDockables?.OfType<ClusterErrorViewModel>().Any(x => x.Id == "cluster-error") == true);

        var errorDocument = documents.VisibleDockables?
            .OfType<ClusterErrorViewModel>()
            .SingleOrDefault(x => x.Id == "cluster-error");

        errorDocument.ShouldNotBeNull();
        errorDocument.Error.ShouldNotBeNull();
        errorDocument.Error.ShouldContain("simulated connection failure");
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_without_namespace_list_permission_opens_settings_and_prompt()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);
        await workspace.Connect();
        workspace.Runtime.ListNamespaces.ShouldBeFalse();

        await WaitForAsync(() => workspace.Runtime.Status == ClusterStatus.Errored);
        workspace.Runtime.LastError.ShouldNotBeNull();
        workspace.Runtime.LastError.ShouldContain("cannot list namespaces");
        await WaitForAsync(() =>
            documents.VisibleDockables?.OfType<ClusterSettingsViewModel>().Any(x => x.Id == nameof(ClusterSettingsViewModel) + workspace.Runtime.Name) == true);

        var settingsDocument = documents.VisibleDockables!
            .OfType<ClusterSettingsViewModel>()
            .Single(x => x.Id == nameof(ClusterSettingsViewModel) + workspace.Runtime.Name);

        settingsDocument.Cluster.ShouldBe(workspace);
        workspace.Runtime.Status.ShouldBe(ClusterStatus.Errored);

        var dialogSettings = (Application.Current as TestApp)?.ContentDialogSettings;
        dialogSettings.ShouldNotBeNull();
        dialogSettings.Title.ShouldBe(ClustersLanguageManager.Instance.ClusterSettingsViewModel_Missing_Namespace_Permission_Title.CurrentValue());
        dialogSettings.Content.ShouldBe(ClustersLanguageManager.Instance.ClusterSettingsViewModel_Missing_Namespace_Permission_Content.CurrentValue());
        dialogSettings.PrimaryButtonText.ShouldBe(ClustersLanguageManager.Instance.ClusterSettingsViewModel_Missing_Namespace_Permission_Primary.CurrentValue());
        dialogSettings.DefaultButton.ShouldBe(FAContentDialogButton.Primary);
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_without_namespace_list_permission_reuses_existing_settings_document()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var existingSettings = Application.Current.GetTestServices().GetRequiredService<ClusterSettingsViewModel>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        existingSettings.Initialize(workspace);
        vm.Factory.AddToDocuments(existingSettings);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        await WaitForAsync(() =>
            documents.VisibleDockables?.OfType<ClusterSettingsViewModel>().Count(x => x.Id == existingSettings.Id) == 1,
            10000);

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() =>
        {
            var visibleSettings = documents.VisibleDockables?.OfType<ClusterSettingsViewModel>().ToList();
            return visibleSettings?.Count(x => x.Id == existingSettings.Id) == 1;
        }, 10000);

        var visibleDockables = documents.VisibleDockables!.OfType<ClusterSettingsViewModel>().ToList();
        var matchingDockables = visibleDockables.Where(x => x.Id == existingSettings.Id).ToList();
        matchingDockables.Count.ShouldBe(1, $"visibleIds={string.Join(",", visibleDockables.Select(x => x.Id))}");
    }

    [AvaloniaFact]
    public async Task cluster_context_menu_disconnect_clears_navigation_and_updates_menu()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        clusterNode.NavigationItems.Count.ShouldBeGreaterThan(0);
        clusterNode.ConnectionMenuHeader.ShouldBe(AppLanguageManager.Instance.NavigationView_ContextMenu_Disconnect.CurrentValue()!);
        var changedProperties = new List<string?>();
        clusterNode.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        await vm.ToggleClusterConnectionCommand.ExecuteAsync(clusterNode).WaitAsync(TestContext.Current.CancellationToken);
        await TestApplicationExtensions.WaitForUiAsync();

        await WaitForAsync(() => !workspace.Runtime.Connected && workspace.Runtime.Status == ClusterStatus.None);
        clusterNode.NavigationItems.Count.ShouldBe(0);
        clusterNode.ConnectionMenuHeader.ShouldBe(AppLanguageManager.Instance.NavigationView_ContextMenu_Connect.CurrentValue()!);
        changedProperties.ShouldContain(nameof(ClusterNavigationNode.ConnectionMenuHeader));
        changedProperties.ShouldContain(nameof(ClusterNavigationNode.ConnectionMenuIcon));
    }

    [AvaloniaFact]
    public async Task resource_config_published_while_runtime_status_is_not_connected_is_replayed()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        workspace.Runtime.Status = ClusterStatus.None;
        workspace.Runtime.Connected.ShouldBeTrue();

        var config = new FakeResourceConfig(typeof(TestPermissionResourceAlpha), "Replayed Resource");
        workspace.AddResourceConfigForTest(config);
        FindResourceLink(clusterNode, config.Name).ShouldBeNull();

        workspace.Runtime.Status = ClusterStatus.Connected;

        await WaitForAsync(() => FindResourceLink(clusterNode, config.Name) != null);
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_with_namespace_fallback_does_not_open_settings_or_prompt()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialYaml = KubernetesTestData.LimitedAccessWithNamespaceFallback;
        }, connect: false);
        var settingsService = Application.Current.GetTestServices().GetRequiredService<ISettingsService>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        settingsService.Settings.GetClusterSettings(workspace.Runtime).Namespaces!.Add("my-app");
        await workspace.Connect();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.Runtime.LastError.ShouldBeNull();
        workspace.Runtime.Status.ShouldBe(ClusterStatus.Connected);
        documents.VisibleDockables!
            .OfType<ClusterSettingsViewModel>()
            .Any(x => x.Cluster == workspace)
            .ShouldBeFalse();
        (Application.Current as TestApp)?.ContentDialogSettings.ShouldBeNull();
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_with_namespace_fallback_shows_namespaced_resources_in_navigation()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialYaml = KubernetesTestData.LimitedAccessWithNamespaceFallback;
        }, connect: false);
        var settingsService = Application.Current.GetTestServices().GetRequiredService<ISettingsService>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        settingsService.Settings.GetClusterSettings(workspace.Runtime).Namespaces!.Add("my-app");
        await workspace.Connect();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() =>
            FindResourceLink(clusterNode, "Pods") != null
            && FindResourceLink(clusterNode, "Deployments") != null,
            timeoutMs: 10000);

        var podsLink = FindResourceLink(clusterNode, "Pods");
        podsLink.ShouldNotBeNull();
        var deploymentsLink = FindResourceLink(clusterNode, "Deployments");
        deploymentsLink.ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task resource_context_menu_open_new_tab_creates_distinct_document_id()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var podsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, "Pods"));
        podsLink.ShouldNotBeNull();
        podsLink.OpenCommand.ShouldNotBeNull();
        podsLink.OpenInNewTabCommand.ShouldNotBeNull();

        await vm.OpenResourceNavigationCommand.ExecuteAsync(podsLink).WaitAsync(TestContext.Current.CancellationToken);
        await vm.OpenResourceNavigationCommand.ExecuteAsync(podsLink).WaitAsync(TestContext.Current.CancellationToken);
        await TestApplicationExtensions.WaitForUiAsync();

        documents.VisibleDockables!
            .OfType<ResourceListViewModel<V1Pod>>()
            .Count()
            .ShouldBe(1);

        await vm.OpenResourceNavigationInNewTabCommand.ExecuteAsync(podsLink).WaitAsync(TestContext.Current.CancellationToken);
        await TestApplicationExtensions.WaitForUiAsync();

        await WaitForAsync(() =>
            documents.VisibleDockables?.OfType<ResourceListViewModel<V1Pod>>().Count() == 2);

        var podDocuments = documents.VisibleDockables!
            .OfType<ResourceListViewModel<V1Pod>>()
            .OrderBy(x => x.Id, StringComparer.Ordinal)
            .ToList();

        podDocuments.Count.ShouldBe(2);
        podDocuments[0].Id.ShouldBe($"{workspace.Runtime.Name}-{GroupApiVersionKind.From<V1Pod>()}");
        podDocuments[1].Id.ShouldBe($"{workspace.Runtime.Name}-{GroupApiVersionKind.From<V1Pod>()}#2");
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_with_settings_only_namespace_fallback_shows_namespaced_resources_in_navigation()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialYaml = KubernetesTestData.LimitedAccessWithNamespacePermissions;
        }, connect: false);
        var settingsService = Application.Current.GetTestServices().GetRequiredService<ISettingsService>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        settingsService.Settings.GetClusterSettings(workspace.Runtime).Namespaces!.Add("my-app");
        await workspace.Connect();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() =>
            FindResourceLink(clusterNode, "Pods") != null
            && FindResourceLink(clusterNode, "Deployments") != null);

        workspace.Runtime.Namespaces.Select(x => x.Name()).ShouldContain("my-app");
        FindResourceLink(clusterNode, "Pods").ShouldNotBeNull();
        FindResourceLink(clusterNode, "Deployments").ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task namespaced_resource_link_stays_hidden_when_cached_config_flag_is_false()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.InitialResources = [
                new V1Namespace { Metadata = new V1ObjectMeta { Name = "my-app" } },
            ];
        }, connect: false);

        var settingsService = Application.Current.GetTestServices().GetRequiredService<ISettingsService>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        settingsService.Settings.GetClusterSettings(workspace.Runtime).Namespaces!.Add("my-app");
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(
            typeof(TestPermissionResourceAlpha),
            "Alpha Permission Resource",
            canListAndWatch: false));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        FindResourceLink(clusterNode, "Alpha Permission Resource").ShouldBeNull();
    }

    [AvaloniaFact]
    public async Task configured_namespaced_resource_link_is_visible_without_namespace_listing_access()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.InitialResources = [
                    new V1Namespace { Metadata = new V1ObjectMeta { Name = "my-app" } },
                ];
        }, connect: true);

        var settingsService = Application.Current.GetTestServices().GetRequiredService<ISettingsService>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        settingsService.Settings.GetClusterSettings(workspace.Runtime).Namespaces!.Add("my-app");
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(TestPermissionResourceAlpha), "Alpha Permission Resource"));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        FindResourceLink(clusterNode, "Alpha Permission Resource").ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task selecting_pods_in_limited_access_cluster_opens_populated_resource_list()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
        config.InitialYaml = KubernetesTestData.LimitedAccessWithNamespacePermissions;
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        var settingsService = Application.Current.GetTestServices().GetRequiredService<ISettingsService>()
            ?? throw new InvalidOperationException("Test services are not initialized.");
        settingsService.Settings.GetClusterSettings(workspace.Runtime).Namespaces!.Add("my-app");
        await workspace.Connect();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() => workspace.Runtime.Namespaces.Any(x => x.Name() == "my-app"));
        await WaitForAsync(() => workspace.GetResourceConfigs().Any(x => x.Kind == GroupApiVersionKind.From<V1Pod>() && x.PermissionsLoaded));

        var podConfig = workspace.GetResourceConfig(GroupApiVersionKind.From<V1Pod>());
        podConfig.CanListAndWatch.ShouldBeTrue();

        await WaitForAsync(() => FindResourceLink(clusterNode, "Pods") != null);

        var podsLink = FindResourceLink(clusterNode, "Pods");
        podsLink.ShouldNotBeNull();

        await vm.TreeViewSelectionChangedAsync(podsLink);

        await WaitForAsync(() =>
            documents.VisibleDockables?.OfType<ResourceListViewModel<V1Pod>>().Any(x => x.Id == $"{workspace.Runtime.Name}-{GroupApiVersionKind.From<V1Pod>()}") == true);

        var podsDocument = documents.VisibleDockables!
            .OfType<ResourceListViewModel<V1Pod>>()
            .Single(x => x.Id == $"{workspace.Runtime.Name}-{GroupApiVersionKind.From<V1Pod>()}");

        podsDocument.LoadError.ShouldBeNull();
        await workspace.Runtime.AddOrUpdateResource(new V1Pod
        {
            Metadata = new V1ObjectMeta { Name = "pod-1", NamespaceProperty = "my-app" },
            Spec = new V1PodSpec
            {
                Containers = [new V1Container { Name = "app", Image = "busybox" }],
            },
            Status = new V1PodStatus
            {
                Phase = "Running",
                Conditions = [new V1PodCondition { Type = "Ready", Status = "True" }],
            },
        });
        await TestWait.UntilAsync(
            () => workspace.Runtime.GetResource<V1Pod>("my-app", "pod-1") != null,
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken);
        workspace.Runtime.GetResource<V1Pod>("my-app", "pod-1").ShouldNotBeNull();
        await WaitForAsync(() => podsDocument.ItemCount > 0);
        podsDocument.ItemCount.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task cluster_node_expands_after_successful_connect()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        clusterNode.IsExpanded.ShouldBeFalse();

        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() => clusterNode.Cluster.Runtime.Connected && clusterNode.IsExpanded);
    }

    [AvaloniaFact]
    public async Task selecting_disconnected_cluster_initializes_navigation_on_demand()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        workspace.GetResourceConfigs().ShouldBeEmpty();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() => workspace.GetResourceConfigs().Any());
        workspace.GetResourceConfigs().ShouldNotBeEmpty();
    }

    [AvaloniaFact]
    public async Task cluster_navigation_waits_for_permission_refresh_before_showing_resources()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        var permissionRefreshRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.AddResourceConfigForTest(new SlowPermissionResourceConfig(typeof(TestPermissionResourceGamma), "Gamma Permission Resource", permissionRefreshRelease.Task));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        await vm.TreeViewSelectionChangedAsync(clusterNode);

        FindResourceLink(clusterNode, "Gamma Permission Resource").ShouldBeNull();

        permissionRefreshRelease.TrySetResult(null);

        await WaitForAsync(() => FindResourceLink(clusterNode, "Gamma Permission Resource") != null);
    }

    [AvaloniaFact]
    public async Task cluster_navigation_expands_when_runtime_connection_completes()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        var permissionRefreshRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.AddResourceConfigForTest(new SlowPermissionResourceConfig(
            typeof(TestPermissionResourceGamma),
            "Gamma Permission Resource",
            permissionRefreshRelease.Task));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await WaitForAsync(() => workspace.Runtime.Connected);
        await TestApplicationExtensions.WaitForUiAsync();
        permissionRefreshRelease.Task.IsCompleted.ShouldBeFalse();
        clusterNode.IsExpanded.ShouldBeTrue();

        permissionRefreshRelease.TrySetResult(null);
        await WaitForAsync(() => workspace.Runtime.Status == ClusterStatus.Connected);
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_while_connection_is_in_progress_expands_after_connection_completes()
    {
        using var workspace = await Application.Current.CreateClusterAsync(
            config =>
            {
                config.Type = KubernetesBackend.Fake;
                config.InitialResources = [];
                config.InitialYaml = null;
                config.HttpHandlers = [];
                config.ResponseLatency = TimeSpan.FromMilliseconds(10);
                config.ThrowOnConnect = false;
                config.AuthenticatedUser = "system:admin";
            },
            connect: false);

        var connectTask = workspace.Connect();
        await WaitForAsync(() => workspace.Runtime.Status == ClusterStatus.Connecting);

        using var vm = CreateViewModel();
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        clusterNode.IsExpanded.ShouldBeFalse();

        await connectTask;

        await WaitForAsync(() => clusterNode.IsExpanded);
    }

    [AvaloniaFact]
    public async Task selecting_cluster_node_with_slow_http_connection_expands_after_connection_completes()
    {
        using var workspace = await Application.Current.CreateClusterAsync(
            config =>
            {
                config.Type = KubernetesBackend.Fake;
                config.InitialResources = [];
                config.InitialYaml = null;
                config.HttpHandlers = [];
                config.ResponseLatency = TimeSpan.FromMilliseconds(200);
                config.ThrowOnConnect = false;
                config.AuthenticatedUser = "system:admin";
            },
            connect: false);

        using var vm = CreateViewModel();
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        clusterNode.IsExpanded.ShouldBeFalse();

        await WaitForAsync(() => workspace.Runtime.Connected);

        await WaitForAsync(() => clusterNode.IsExpanded, timeoutMs: 30_000);
    }

    [AvaloniaFact]
    public async Task cluster_navigation_does_not_expand_after_disconnect_before_connected_event_is_dispatched()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        var permissionRefreshRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.AddResourceConfigForTest(new SlowPermissionResourceConfig(
            typeof(TestPermissionResourceGamma),
            "Gamma Permission Resource",
            permissionRefreshRelease.Task));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var dispatcherProcessing = Dispatcher.UIThread.DisableProcessing();
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await TestWait.UntilAsync(
            () => workspace.Runtime.Connected,
            3000,
            TestContext.Current.CancellationToken);

        await workspace.Disconnect();
        permissionRefreshRelease.TrySetResult(null);

        dispatcherProcessing.Dispose();
        await WaitForAsync(() => !workspace.Runtime.Connected);
        clusterNode.IsExpanded.ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task connect_path_publishes_ready_resources_without_waiting_for_unrelated_slow_permission_refresh()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        var slowPermissionRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var alphaPermissionCompleted = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.AddResourceConfigForTest(new DeferredPermissionResourceConfig(
            typeof(TestPermissionResourceAlpha),
            "Alpha Permission Resource",
            alphaPermissionCompleted));
        workspace.AddResourceConfigForTest(new SlowPermissionResourceConfig(typeof(TestPermissionResourceGamma), "Gamma Permission Resource", slowPermissionRelease.Task));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);

        await alphaPermissionCompleted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await WaitForAsync(() => FindResourceLink(clusterNode, "Alpha Permission Resource") != null);
        FindResourceLink(clusterNode, "Gamma Permission Resource").ShouldBeNull();

        slowPermissionRelease.TrySetResult(null);

        await WaitForAsync(() => FindResourceLink(clusterNode, "Gamma Permission Resource") != null);
    }

    [AvaloniaFact]
    public async Task navigation_items_rebuild_after_resource_config_batch_publish()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var originalRoot = clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions");
        var subtreeChanges = 0;
        originalRoot.NavigationItems.CollectionChanged += (_, _) => subtreeChanges++;

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceAlpha), "Alpha Resources"));
        await WaitForAsync(() => subtreeChanges > 0);

        var updatedRoot = clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions");
        ReferenceEquals(originalRoot, updatedRoot).ShouldBeTrue();
        subtreeChanges.ShouldBeGreaterThan(0);
    }

    [AvaloniaFact]
    public async Task resource_config_burst_preserves_existing_navigation_nodes()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var originalNamespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());
        var alphaConfig = new FakeResourceConfig(typeof(TestPermissionResourceAlpha), "Alpha Permission Resource");
        var betaConfig = new FakeResourceConfig(typeof(TestPermissionResourceBeta), "Beta Permission Resource");

        workspace.AddResourceConfigForTest(alphaConfig);
        workspace.AddResourceConfigForTest(betaConfig);

        await WaitForAsync(() =>
            FindResourceLink(clusterNode, alphaConfig.Name) != null
            && FindResourceLink(clusterNode, betaConfig.Name) != null);

        clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>())
            .ShouldBeSameAs(originalNamespaceLink);
    }

    [AvaloniaFact]
    public async Task resource_navigation_items_appear_incrementally_as_permissions_complete()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var alphaConfig = new FakeResourceConfig(typeof(TestPermissionResourceAlpha), "Alpha Permission Resource");
        var betaConfig = new FakeResourceConfig(typeof(TestPermissionResourceBeta), "Beta Permission Resource");

        workspace.AddResourceConfigForTest(alphaConfig);

        var alphaObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var betaConfigAdded = Task.Run(async () =>
        {
            await alphaObserved.Task;
            workspace.AddResourceConfigForTest(betaConfig);
        }, TestContext.Current.CancellationToken);

        var alphaLink = await WaitForValueAsync(
            () =>
            {
                var link = FindResourceLink(clusterNode, alphaConfig.Name);
                if (link != null)
                {
                    alphaObserved.TrySetResult();
                }

                return link;
            },
            timeoutMs: 5000);

        alphaLink.ShouldNotBeNull();
        FindResourceLink(clusterNode, betaConfig.Name).ShouldBeNull();
        await betaConfigAdded;

        var betaLink = await WaitForValueAsync(
            () => FindResourceLink(clusterNode, betaConfig.Name),
            timeoutMs: 1000);

        betaLink.ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task permission_driven_resource_add_keeps_existing_navigation_nodes()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var originalNamespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(TestPermissionResourceAlpha), "Alpha Permission Resource"));
        await WaitForAsync(
            () => FindResourceLink(clusterNode, "Alpha Permission Resource") != null,
            timeoutMs: 1000);

        var updatedNamespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        ReferenceEquals(originalNamespaceLink, updatedNamespaceLink).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task renaming_connected_cluster_preserves_resource_navigation()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        workspace.Runtime.Name = "old-name";
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(
            typeof(TestPermissionResourceAlpha),
            "Alpha Permission Resource"));

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var resourceLink = await WaitForValueAsync(
            () => FindResourceLink(clusterNode, "Alpha Permission Resource"),
            timeoutMs: 1000);
        resourceLink.ShouldNotBeNull();

        workspace.Runtime.Name = "new-name";

        FindResourceLink(clusterNode, "Alpha Permission Resource").ShouldBeSameAs(resourceLink);
        resourceLink!.Id.ShouldStartWith("new-name-");
        clusterNode.NavigationItems.ShouldNotBeEmpty();
    }

    [AvaloniaFact]
    public async Task resource_config_navigation_is_applied_immediately_on_ui_thread()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();
        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        workspace.AddResourceConfigForTest(new FakeResourceConfig(
            typeof(TestPermissionResourceAlpha),
            "Alpha Permission Resource"));

        FindResourceLink(clusterNode, "Alpha Permission Resource").ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task background_resource_config_burst_coalesces_reconciliation()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        var logger = new ReconciliationCountingLogger();
        using var vm = CreateViewModel(logger);
        await TestApplicationExtensions.WaitForUiAsync();
        logger.Reset();

        // A raw thread keeps the burst off the dispatcher thread; Task.Run can be inlined
        // into a blocked pool-backed dispatcher thread, turning the burst into inline reconciles.
        var burst = new Thread(() =>
        {
            for (var index = 0; index < 50; index++)
            {
                workspace.AddResourceConfigForTest(new FakeResourceConfig(
                    typeof(TestPermissionResourceAlpha),
                    "Alpha Permission Resource"));
            }
        });
        burst.Start();
        burst.Join(TimeSpan.FromSeconds(30)).ShouldBeTrue();

        await TestApplicationExtensions.WaitForUiAsync();

        logger.ReconciliationCount.ShouldBe(1);
        var clusterNode = vm.Clusters.Single(node => node.Cluster == workspace);
        FindResourceLink(clusterNode, "Alpha Permission Resource").ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task port_forwarders_is_under_network_category_not_top_level()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        var networkCategory = clusterNode.NavigationItems.Single(x => x.Name == "Network");
        var portForwardersInNetwork = networkCategory.NavigationItems
            .OfType<NavigationLink>()
            .SingleOrDefault(x => x.ViewModelKey == NavigationTargets.PortForwarders);

        portForwardersInNetwork.ShouldNotBeNull();

        var topLevelPortForwarders = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .SingleOrDefault(x => x.ViewModelKey == NavigationTargets.PortForwarders);

        topLevelPortForwarders.ShouldBeNull();
    }

    [AvaloniaFact]
    public async Task port_forwarders_is_hidden_when_pod_portforward_is_not_allowed()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
        config.InitialResources = KubernetesRbac.ClusterWide(
                    new RbacRule("namespaces", "list"),
                    new RbacRule("namespaces", "watch"));
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestWait.UntilAsync(
            () => !workspace.Runtime.Permissions.CanIAnyNamespace<V1Pod>(Verb.Create, "portforward"),
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken);
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var networkCategory = clusterNode.NavigationItems.SingleOrDefault(x => x.Name == "Network");
        if (networkCategory is not null)
        {
            networkCategory.NavigationItems
                .OfType<NavigationLink>()
                .SingleOrDefault(x => x.ViewModelKey == NavigationTargets.PortForwarders)
                .ShouldBeNull();
        }

        FindNavigationLink(clusterNode.NavigationItems, NavigationTargets.PortForwarders).ShouldBeNull();
    }

    [AvaloniaFact]
    public async Task initial_navigation_build_does_not_check_port_forward_until_pod_permissions_are_loaded()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1Pod), "Pods")
        {
            PermissionsLoaded = false,
            CanListAndWatch = false,
        });

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        FindNavigationLink(clusterNode.NavigationItems, NavigationTargets.PortForwarders).ShouldBeNull();
    }

    [AvaloniaFact]
    public async Task resource_navigation_updates_incrementally_and_port_forward_waits_for_pod_permissions()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialResources = KubernetesRbac.ClusterWide(
                    new RbacRule("namespaces", "list"),
                    new RbacRule("namespaces", "watch"),
                    new RbacRule("pods", "create", Subresource: "portforward"));
        }, connect: false);
        await workspace.Connect();
        await workspace.Runtime.Permissions.UpdatePermissionsAllNamespaceAsync<V1Pod>(Verb.Create, "portforward");

        var podRelease = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fastRefreshCompleted = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var podConfig = new BlockingPodPermissionResourceConfig(podRelease.Task);
        var fastConfig = new ImmediatePermissionResourceConfig(
            typeof(TestPermissionResourceAlpha),
            "Alpha Permission Resource",
            fastRefreshCompleted);

        workspace.AddResourceConfigForTest(podConfig);
        var podPermissionTask = podConfig.EvaluateListWatchAccessAsync();
        await fastConfig.EvaluateListWatchAccessAsync();
        workspace.AddResourceConfigForTest(fastConfig);

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);

        await WaitForAsync(() => fastRefreshCompleted.Task.IsCompleted);
        await WaitForAsync(() => FindResourceLink(clusterNode, "Alpha Permission Resource") != null);
        FindResourceLink(clusterNode, "Alpha Permission Resource").ShouldNotBeNull();
        FindNavigationLink(clusterNode.NavigationItems, NavigationTargets.PortForwarders).ShouldBeNull();

        podRelease.TrySetResult(null);

        await podPermissionTask;
        workspace.AddResourceConfigForTest(podConfig);
        await WaitForAsync(() => FindNavigationLink(clusterNode.NavigationItems, NavigationTargets.PortForwarders) != null);
    }

    [AvaloniaFact]
    public async Task connect_preloads_pod_default_and_custom_permissions()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialResources = new[]
                    {
                        (IKubernetesObject<V1ObjectMeta>)new V1Namespace { Metadata = new V1ObjectMeta { Name = "my-app" } },
                    }
                    .Concat(KubernetesRbac.ClusterWide(
                        new RbacRule("namespaces", "list"),
                        new RbacRule("namespaces", "watch")))
                    .Concat(KubernetesRbac.InNamespace("my-app",
                        new RbacRule("pods", "list"),
                        new RbacRule("pods", "watch"),
                        new RbacRule("pods", "create", Subresource: "portforward")))
                    .ToArray();
        }, connect: false);

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        await TestWait.UntilAsync(
            () => workspace.Runtime.Permissions.CanI<V1Pod>(Verb.Create, "my-app", "portforward"),
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken);
        workspace.Runtime.Permissions.CanI<V1Pod>(Verb.Create, "my-app", "portforward").ShouldBeTrue();
        workspace.Runtime.Permissions.CanI<V1Pod>(Verb.Create, subresource: "portforward").ShouldBeFalse();
        workspace.Runtime.Permissions.CanI<V1Pod>(Verb.Get, "my-app", "log").ShouldBeFalse();
        workspace.Runtime.Permissions.CanI<V1Pod>(Verb.Create, "my-app", "exec").ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task custom_resource_definitions_link_is_sorted_to_bottom()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var customResources = clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions");
        // Provider sections are independent of built-in resource ordering and may follow custom resources.
        var builtInResourceSections = new[] { "Workloads", "Configuration", "Network", "Storage", "Access Control" };
        clusterNode.NavigationItems
            .Where(x => builtInResourceSections.Contains(x.Name, StringComparer.Ordinal))
            .ShouldAllBe(x => x.Order < customResources.Order);
        clusterNode.NavigationItems.ShouldContain(x => x.Name == "Helm");
    }

    [AvaloniaFact]
    public async Task category_nav_items_follow_alpha_ordering()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var categoriesByName = clusterNode.NavigationItems
            .ToDictionary(x => x.Name, x => x.Order, StringComparer.Ordinal);

        categoriesByName["Workloads"].ShouldBeLessThan(categoriesByName["Configuration"]);
        categoriesByName["Configuration"].ShouldBeLessThan(categoriesByName["Network"]);
        categoriesByName["Network"].ShouldBeLessThan(categoriesByName["Storage"]);
        categoriesByName["Storage"].ShouldBeLessThan(categoriesByName["Access Control"]);
    }

    [AvaloniaFact]
    public async Task custom_resource_items_grouped_under_crd_link()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceAlpha), "Alpha Resources"));
        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceBeta), "Beta Resources"));
        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceNested), "Nested Resources"));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var crdRoot = clusterNode.NavigationItems
            .Single(x => x.Name == "Custom Resource Definitions");

        var rootNames = crdRoot.NavigationItems
            .OfType<NavigationItem>()
            .Select(x => x.Name)
            .ToList();

        rootNames.ShouldContain("Definitions");
        rootNames.ShouldContain("kubeui.com");

        var definitionsLink = crdRoot.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1CustomResourceDefinition>());

        definitionsLink.Name.ShouldBe("Definitions");

        var rootGroup = crdRoot.NavigationItems
            .OfType<NavigationItem>()
            .Single(x => x.Name == "kubeui.com");

        var alphaGroup = rootGroup.NavigationItems
            .OfType<NavigationItem>()
            .Single(x => x.Name == "alpha.kubeui.com");

        alphaGroup.NavigationItems
            .OfType<NavigationLink>()
            .Single()
            .ResourceKind
            .ShouldBe(GroupApiVersionKind.From<TestCustomResourceAlpha>());

        var testGroup = rootGroup.NavigationItems
            .OfType<NavigationItem>()
            .Single(x => x.Name == "test.kubeui.com");

        var nestedGroup = testGroup.NavigationItems
            .OfType<NavigationItem>()
            .Single(x => x.Name == "mygroup.test.kubeui.com");

        nestedGroup.NavigationItems
            .OfType<NavigationLink>()
            .Single()
            .ResourceKind
            .ShouldBe(GroupApiVersionKind.From<TestCustomResourceNested>());

        clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Any(x => x.ResourceKind == GroupApiVersionKind.From<TestCustomResourceAlpha>())
            .ShouldBeFalse();
    }

    [AvaloniaFact]
    public async Task custom_resource_definitions_root_preserves_expansion_on_rebuild()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();
        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceAlpha), "Alpha Resources"));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var crdRoot = clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions");
        crdRoot.IsExpanded = true;

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceBeta), "Beta Resources"));
        await WaitForAsync(() => clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions").IsExpanded);

        var rebuiltRoot = clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions");
        rebuiltRoot.IsExpanded.ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task resource_navigation_links_keep_counts_after_rebuild()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var resourceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .FirstOrDefault(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        resourceLink.ShouldNotBeNull();
        (resourceLink.Count is not null).ShouldBeTrue();

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceAlpha), "Alpha Resources"));
        await WaitForAsync(() => clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Any(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>() && x.Count is not null));

        var rebuiltResourceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .FirstOrDefault(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        rebuiltResourceLink.ShouldNotBeNull();
        (rebuiltResourceLink.Count is not null).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task stale_crd_navigation_link_opens_current_generic_resource()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1CustomResourceDefinition>(true);
        await TestApplicationExtensions.WaitForUiAsync();

        var originalCrd = TestCustomResourceDefinitionFactory.Create("tests.kubeui.com", "tests", "someString");
        await workspace.Runtime.AddOrUpdateResource(originalCrd);

        var originalKind = GetCustomResourceKind(originalCrd);
        await WaitForAsync(() => workspace.Runtime.ModelCatalog.IsCustomResource(originalKind));
        await workspace.Runtime.Permissions.UpdateCanI(GetCustomResourceKind(originalCrd), Verb.List);
        await workspace.Runtime.Permissions.UpdateCanI(GetCustomResourceKind(originalCrd), Verb.Watch);
        await workspace.Runtime.Permissions.UpdatePermissionsAllNamespaceAsync(GetCustomResourceKind(originalCrd), true, Verb.List);
        await workspace.Runtime.Permissions.UpdatePermissionsAllNamespaceAsync(GetCustomResourceKind(originalCrd), true, Verb.Watch);
        await workspace.Runtime.SeedResource(originalKind, true);

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var staleLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, "Tests"));
        staleLink.ShouldNotBeNull();
        staleLink.ResourceKind.ShouldBe(originalKind);

        var updatedCrd = TestCustomResourceDefinitionFactory.Create("tests.kubeui.com", "tests", "otherString");
        var currentCrd = workspace.Runtime.GetResource<V1CustomResourceDefinition>(null, originalCrd.Name()).ShouldNotBeNull();
        updatedCrd.Metadata.Uid = currentCrd.Metadata.Uid;
        updatedCrd.Metadata.ResourceVersion = currentCrd.Metadata.ResourceVersion;
        await workspace.Runtime.AddOrUpdateResource(updatedCrd);

        var updatedKind = GetCustomResourceKind(updatedCrd);
        await WaitForAsync(() => workspace.Runtime.ModelCatalog.IsCustomResource(updatedKind));
        await workspace.Runtime.Permissions.UpdateCanI(GetCustomResourceKind(updatedCrd), Verb.List);
        await workspace.Runtime.Permissions.UpdateCanI(GetCustomResourceKind(updatedCrd), Verb.Watch);
        await workspace.Runtime.Permissions.UpdatePermissionsAllNamespaceAsync(GetCustomResourceKind(updatedCrd), true, Verb.List);
        await workspace.Runtime.Permissions.UpdatePermissionsAllNamespaceAsync(GetCustomResourceKind(updatedCrd), true, Verb.Watch);
        await vm.OpenResourceNavigationCommand.ExecuteAsync(staleLink).WaitAsync(TestContext.Current.CancellationToken);
        await TestApplicationExtensions.WaitForUiAsync();

        var documents = vm.Factory.GetDockable<IDocumentDock>("Documents");
        documents.ShouldNotBeNull();

        await WaitForAsync(() =>
            documents.VisibleDockables?.OfType<IResourceListViewModel>().Any(x =>
                ReferenceEquals(x.Cluster, workspace)
                && x.Kind == updatedKind
                && x.ResourceConfig.IsCustomResource) == true,
            timeoutMs: 10000);

        var openedDocument = documents.VisibleDockables!
            .OfType<IResourceListViewModel>()
            .Single(x => ReferenceEquals(x.Cluster, workspace) && x.Kind == updatedKind);

        openedDocument.ShouldBeOfType<ResourceListViewModel<GenericKubernetesObject>>();
        openedDocument.ResourceConfig.IsCustomResource.ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task selecting_unseeded_resource_navigation_link_keeps_count_blank()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var podsLink = FindResourceLink(clusterNode, "Pods");

        podsLink.ShouldNotBeNull();
        podsLink.Count.ShouldBeNull();
        await vm.TreeViewSelectionChangedAsync(podsLink);

        await WaitForAsync(() => podsLink.Count is not null, timeoutMs: 10000);
        var countTask = WaitForCountAsync(podsLink.Count!, timeoutMs: 10000);
        var count = await countTask;
        count.ShouldBe(0);
    }

    [AvaloniaFact]
    public async Task first_click_on_resource_navigation_link_shows_count()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1Namespace>(true);

        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var podsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, "Pods"));

        podsLink.ShouldNotBeNull();
        podsLink.Count.ShouldBeNull();
        await vm.TreeViewSelectionChangedAsync(podsLink);
        await WaitForAsync(() => podsLink.Count is not null, timeoutMs: 10000);
        var countTask = WaitForCountAsync(podsLink.Count!, timeoutMs: 10000);
        var count = await countTask;
        count.ShouldBe(0);
    }

    [AvaloniaFact]
    public async Task selecting_seeded_resource_navigation_link_shows_source_cache_count()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1Namespace>(true);

        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var podsLink = FindResourceLink(clusterNode, "Pods");

        podsLink.ShouldNotBeNull();
        podsLink.Count.ShouldBeNull();
        await workspace.Runtime.SeedResource<V1Pod>();
        await WaitForAsync(() => podsLink.Count is not null, timeoutMs: 10000);
        var countTask = WaitForObservedCountAsync(podsLink.Count!, expected: 1, timeoutMs: 10000);
        await workspace.Runtime.AddOrUpdateResource(new V1Pod
        {
            Metadata = new()
            {
                Name = "pod-one",
                NamespaceProperty = "default"
            },
            Spec = new V1PodSpec
            {
                Containers = [new V1Container { Name = "app", Image = "busybox:1.36" }],
            },
        });

        await vm.TreeViewSelectionChangedAsync(podsLink);

        var count = await countTask;
        count.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task visualization_seeded_resource_attaches_navigation_count()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1Namespace>(true);

        using var navigation = CreateViewModel();
        navigation.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = navigation.Clusters.Single(x => x.Cluster == workspace);
        var podsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, GroupApiVersionKind.From<V1Pod>()));
        podsLink.ShouldNotBeNull();
        podsLink.Count.ShouldBeNull();

        using var visualization = services.GetRequiredService<VisualizationViewModel>();
        visualization.Initialize(workspace);
        await workspace.Runtime.SeedResource<V1Pod>();

        await WaitForAsync(() => podsLink.Count is not null, timeoutMs: 10000);
        var count = await WaitForObservedCountAsync(podsLink.Count, expected: 0, timeoutMs: 10000);

        count.ShouldBe(0);
    }

    [AvaloniaFact]
    public async Task resource_navigation_count_updates_when_events_arrive_after_initial_zero()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var eventsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, GroupApiVersionKind.From<Corev1Event>()));

        eventsLink.ShouldNotBeNull();
        (eventsLink.Count is not null).ShouldBeTrue();

        var directCountTask = WaitForObservedCountAsync(workspace.Runtime.GetResourceCount<Corev1Event>(), expected: 1, timeoutMs: 10000);
        var zeroCount = await WaitForObservedCountAsync(eventsLink.Count, expected: 0, timeoutMs: 10000);
        zeroCount.ShouldBe(0);

        var countTask = WaitForObservedCountAsync(eventsLink.Count, expected: 1, timeoutMs: 10000);

        await workspace.Runtime.AddOrUpdateResource(new Corev1Event
        {
            Metadata = new()
            {
                Name = "event-after-zero",
                NamespaceProperty = "default"
            },
            InvolvedObject = new()
            {
                Name = "pod-one",
                NamespaceProperty = "default",
                Kind = "Pod"
            },
            LastTimestamp = DateTime.UtcNow,
            Count = 1
        });

        var directCount = await directCountTask;
        directCount.ShouldBe(1);

        var count = await countTask;
        count.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task resource_navigation_count_updates_while_resource_events_continue()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var eventsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, GroupApiVersionKind.From<Corev1Event>()));
        eventsLink.ShouldNotBeNull();
        if (eventsLink.Count is null)
        {
            throw new InvalidOperationException("The Events navigation count was not attached.");
        }

        var positiveCount = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = eventsLink.Count.Subscribe(count =>
        {
            if (count > 0)
            {
                positiveCount.TrySetResult(count);
            }
        });

        var pendingAdds = Task.Run(async () =>
        {
            for (var i = 0; i < 100; i++)
            {
                await workspace.Runtime.AddOrUpdateResource(new Corev1Event
                {
                    Metadata = new()
                    {
                        Name = $"event-{i}",
                        NamespaceProperty = "default",
                    },
                    InvolvedObject = new()
                    {
                        Name = "pod-one",
                        NamespaceProperty = "default",
                        Kind = "Pod",
                    },
                    LastTimestamp = DateTime.UtcNow,
                    Count = 1,
                });

                if (positiveCount.Task.IsCompleted)
                {
                    return;
                }
            }
        }, TestContext.Current.CancellationToken);

        await positiveCount.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await pendingAdds;
    }

    [AvaloniaFact]
    public async Task resource_navigation_count_updates_from_real_runtime()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var eventsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, GroupApiVersionKind.From<Corev1Event>()));
        eventsLink.ShouldNotBeNull();
        if (eventsLink.Count is null)
        {
            throw new InvalidOperationException("The Events navigation count was not attached.");
        }

        var countTask = WaitForObservedCountAsync(eventsLink.Count, expected: 1, timeoutMs: 10000);
        await workspace.Runtime.AddOrUpdateResource(new Corev1Event
        {
            Metadata = new()
            {
                Name = "event-from-decorated-workspace-runtime",
                NamespaceProperty = "default",
            },
            InvolvedObject = new()
            {
                Name = "pod-one",
                NamespaceProperty = "default",
                Kind = "Pod",
            },
            LastTimestamp = DateTime.UtcNow,
            Count = 1,
        });

        (await countTask).ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task resource_navigation_count_updates_for_events_after_connecting_from_navigation()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        await vm.TreeViewSelectionChangedAsync(clusterNode);
        await workspace.Connect();
        await WaitForAsync(() => workspace.GetResourceConfigs().Any(x => x.Kind == GroupApiVersionKind.From<Corev1Event>() && x.PermissionsLoaded));
        var eventsLink = await WaitForValueAsync(
            () => FindResourceLink(clusterNode, GroupApiVersionKind.From<Corev1Event>()),
            timeoutMs: 10000);
        eventsLink.ShouldNotBeNull();

        eventsLink = await WaitForValueAsync(
            () => eventsLink.Count is not null ? eventsLink : null,
            timeoutMs: 10000);
        eventsLink.ShouldNotBeNull();

        var zeroCount = await WaitForObservedCountAsync(eventsLink.Count, expected: 0, timeoutMs: 10000);
        zeroCount.ShouldBe(0);

        var countTask = WaitForObservedCountAsync(eventsLink.Count, expected: 1, timeoutMs: 10000);

        await workspace.Runtime.AddOrUpdateResource(new Corev1Event
        {
            Metadata = new()
            {
                Name = "event-after-connect",
                NamespaceProperty = "default"
            },
            InvolvedObject = new()
            {
                Name = "pod-one",
                NamespaceProperty = "default",
                Kind = "Pod"
            },
            LastTimestamp = DateTime.UtcNow,
            Count = 1
        });

        var count = await countTask;
        count.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task resource_navigation_count_is_preserved_until_resource_is_seeded()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();
        var config = new FakeResourceConfig(typeof(Corev1Event), "Events");
        workspace.AddResourceConfigForTest(config);
        using var node = new ClusterNavigationNode(workspace);

        var current = new NavigationLink
        {
            Cluster = workspace,
            Id = GetCanonicalLinkId(workspace, GroupApiVersionKind.From<Corev1Event>()),
            Name = "Events",
            ResourceKind = GroupApiVersionKind.From<Corev1Event>(),
            Order = 1,
            Count = Observable.Return(1),
            OpenCommand = new RelayCommand(() => { }),
            OpenInNewTabCommand = new RelayCommand(() => { }),
        };
        node.NavigationItems.Add(current);

        var originalCount = current.Count;
        var builder = new NavigationTreeBuilder(
            new NavigationSectionCatalog([]),
            services.GetRequiredService<IResourceIconService>(),
            openCommand: null,
            openInNewTabCommand: null,
            NullLogger.Instance);
        builder.Reconcile(node);

        node.NavigationItems.OfType<NavigationLink>()
            .Single(item => item.ResourceKind == GroupApiVersionKind.From<Corev1Event>()).ShouldBeSameAs(current);
        current.Count.ShouldBeSameAs(originalCount);

        var count = await WaitForCountAsync(current.Count, timeoutMs: 1000);
        count.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task event_navigation_count_recovers_when_event_seed_happened_before_namespace_permission()
    {
        using var workspace = await Application.Current.CreateClusterAsync(config =>
        {
            config.AuthenticatedUser = KubernetesRbac.ServiceAccountUser;
            config.InitialResources = KubernetesRbac.ClusterWide(
                    new RbacRule("namespaces", "list"),
                    new RbacRule("namespaces", "watch"),
                    new RbacRule("namespaces", "create"),
                    new RbacRule("events", "list"),
                    new RbacRule("events", "watch"),
                    new RbacRule("events", "create"));
        }, connect: false);

        await workspace.Runtime.SeedResource<Corev1Event>();
        workspace.Runtime.Objects[GroupApiVersionKind.From<Corev1Event>()].ShouldBeOfType<ContainerClass<Corev1Event>>()
            .Informers.Count.ShouldBe(0);

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.Runtime.Objects[GroupApiVersionKind.From<Corev1Event>()].ShouldBeOfType<ContainerClass<Corev1Event>>()
            .Informers.Count.ShouldBe(1);

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var eventsLink = await WaitForValueAsync(() => FindResourceLink(clusterNode, GroupApiVersionKind.From<Corev1Event>()));

        eventsLink.ShouldNotBeNull();
        (eventsLink.Count is not null).ShouldBeTrue();

        var countTask = WaitForObservedCountAsync(eventsLink.Count, expected: 1, timeoutMs: 10000);

        await workspace.Runtime.AddOrUpdateResource(new Corev1Event
        {
            Metadata = new()
            {
                Name = "event-after-retry",
                NamespaceProperty = "default"
            },
            InvolvedObject = new()
            {
                Name = "pod-one",
                NamespaceProperty = "default",
                Kind = "Pod"
            },
            LastTimestamp = DateTime.UtcNow,
            Count = 1
        });

        var count = await countTask;
        count.ShouldBe(1);
    }

    [AvaloniaFact]
    public async Task crd_delta_does_not_rebuild_unrelated_resource_nodes()
    {
        var services = Application.Current.GetTestServices();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await workspace.Runtime.SeedResource<V1Namespace>(true);

        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var namespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceAlpha), "Alpha Resources"));
        await WaitForAsync(() => clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Any(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>()));

        var rebuiltNamespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        ReferenceEquals(namespaceLink, rebuiltNamespaceLink).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task namespace_addition_does_not_replace_namespace_navigation_link()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();
        await workspace.Connect();

        await workspace.Runtime.SeedResource<V1Namespace>(true);

        await TestApplicationExtensions.WaitForUiAsync();

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var namespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());
        var initialNamespaceCount = workspace.Runtime.Namespaces.Count;

        await workspace.Runtime.AddOrUpdateResource(new V1Namespace
        {
            Metadata = new V1ObjectMeta
            {
                Name = "team-b"
            }
        });

        await WaitForAsync(() => workspace.Runtime.Namespaces.Count == initialNamespaceCount + 1);

        var updatedNamespaceLink = clusterNode.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1Namespace>());

        ReferenceEquals(namespaceLink, updatedNamespaceLink).ShouldBeTrue();
        (updatedNamespaceLink.Count is not null).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task custom_resource_definition_added_after_navigation_build_adds_custom_resource_entry()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceKubeUi), "Tests"));
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var testsLink = await WaitForValueAsync(
            () => clusterNode.NavigationItems
                .OfType<NavigationItem>()
                .Where(x => x.Name == "Custom Resource Definitions")
                .SelectMany(x => x.NavigationItems.OfType<NavigationItem>())
                .Where(x => x.Name == "kubeui.com")
                .SelectMany(x => x.NavigationItems.OfType<NavigationLink>())
                .SingleOrDefault(x => x.Name == "Tests"),
            timeoutMs: 10000);

        testsLink.ShouldNotBeNull();
        testsLink.ResourceKind
            .ShouldNotBe(GroupApiVersionKind.From<V1CustomResourceDefinition>());
    }

    [AvaloniaFact]
    public async Task coalesced_custom_resource_updates_add_each_navigation_entry()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));

        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceAlpha), "Alpha"));
        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceBeta), "Beta"));

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var alphaLink = await WaitForValueAsync(
            () => FindResourceLink(clusterNode, GroupApiVersionKind.From<TestCustomResourceAlpha>()),
            timeoutMs: 10000);
        var betaLink = await WaitForValueAsync(
            () => FindResourceLink(clusterNode, GroupApiVersionKind.From<TestCustomResourceBeta>()),
            timeoutMs: 10000);

        alphaLink.ShouldNotBeNull();
        betaLink.ShouldNotBeNull();
    }

    [AvaloniaFact]
    public async Task custom_resource_definition_update_updates_existing_navigation_entry_without_replacing_group()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceKubeUi), "Tests"));
        await TestApplicationExtensions.WaitForUiAsync();

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var crdRoot = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(x => x.Name == "Custom Resource Definitions"),
            timeoutMs: 10000);
        crdRoot.ShouldNotBeNull();

        var rootGroup = await WaitForValueAsync(
            () => crdRoot.NavigationItems.OfType<NavigationItem>().SingleOrDefault(x => x.Name == "kubeui.com"),
            timeoutMs: 10000);
        rootGroup.ShouldNotBeNull();
        var originalRootGroup = rootGroup;

        var originalLink = await WaitForValueAsync(
            () => rootGroup.NavigationItems.OfType<NavigationLink>().SingleOrDefault(x => x.Name == "Tests"),
            timeoutMs: 10000);
        originalLink.ShouldNotBeNull();
        var originalCount = originalLink.Count;

        workspace.AddResourceConfigForTest(new FakeCustomResourceConfig(typeof(TestCustomResourceKubeUi), "Tests"));
        await WaitForAsync(() => crdRoot.NavigationItems.OfType<NavigationItem>().Any(x => x.Name == "kubeui.com"));

        var updatedRootGroup = await WaitForValueAsync(
            () => crdRoot.NavigationItems.OfType<NavigationItem>().SingleOrDefault(x => x.Name == "kubeui.com"),
            timeoutMs: 10000);
        updatedRootGroup.ShouldNotBeNull();
        ReferenceEquals(originalRootGroup, updatedRootGroup).ShouldBeTrue();

        var updatedLink = await WaitForValueAsync(
            () => updatedRootGroup.NavigationItems.OfType<NavigationLink>().SingleOrDefault(x => x.Name == "Tests"),
            timeoutMs: 10000);
        updatedLink.ShouldNotBeNull();
        ReferenceEquals(originalLink, updatedLink).ShouldBeTrue();
        ReferenceEquals(originalCount, updatedLink.Count).ShouldBeTrue();
    }

    [AvaloniaFact]
    public async Task custom_resource_definition_delete_removes_navigation_entry_without_rebuilding_remaining_groups()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions"));
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var crdA = NavigationTestCustomResourceDefinitionFactory.Create("tests.kubeui.com", "Tests", "someString");
        var crdB = NavigationTestCustomResourceDefinitionFactory.Create(
            "others.kubeui.com",
            "Others",
            "otherString",
            kind: "Other");

        await workspace.Runtime.AddOrUpdateResource(crdA);
        await workspace.Runtime.AddOrUpdateResource(crdB);

        await TestWait.UntilAsync(
            () => workspace.Runtime.GetResourceList<V1CustomResourceDefinition>().Count >= 2,
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken);

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var crdRoot = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(x => x.Name == "Custom Resource Definitions"),
            timeoutMs: 10000);
        crdRoot.ShouldNotBeNull();

        var survivingGroup = await WaitForValueAsync(
            () => crdRoot.NavigationItems.OfType<NavigationItem>().SingleOrDefault(x => x.Name == "kubeui.com"),
            timeoutMs: 10000);
        survivingGroup.ShouldNotBeNull();
        await WaitForValueAsync(
            () => FindNavigationLinkByName(crdRoot.NavigationItems, "Tests"),
            timeoutMs: 10000);
        await WaitForValueAsync(
            () => FindNavigationLinkByName(survivingGroup.NavigationItems, "Others"),
            timeoutMs: 10000);
        await workspace.Runtime.DeleteResource(crdA);
        await TestWait.UntilAsync(
            () => workspace.Runtime.GetResource<V1CustomResourceDefinition>(null, crdA.Name()!) == null,
            TimeSpan.FromSeconds(5),
            cancellationToken: TestContext.Current.CancellationToken);
        await WaitForAsync(
            () => FindNavigationLinkByName(crdRoot.NavigationItems, "Tests") is null,
            timeoutMs: 10000);

        await WaitForValueAsync(
            () => FindNavigationLinkByName(survivingGroup.NavigationItems, "Others"),
            timeoutMs: 10000);
    }

    [AvaloniaFact]
    public async Task custom_resource_definition_delete_prunes_empty_group_branch_without_replacing_root()
    {
        var services = Application.Current.GetTestServices();
        var config = services.GetRequiredService<TestClusterConfig>();
        var workspace = services.GetRequiredService<ClusterWorkspaceCatalog>().Clusters.Single();

        await workspace.Connect();
        await TestApplicationExtensions.WaitForUiAsync();
        workspace.AddResourceConfigForTest(new FakeResourceConfig(typeof(V1CustomResourceDefinition), "Definitions")
        {
            Navigation = NavigationPlacement.InSection(
                NavigationSections.CustomResourcesId,
                name: "Definitions",
                order: -1),
        });
        using var vm = CreateViewModel();
        vm.ClusterCatalog.Clusters.Add(workspace);
        await TestApplicationExtensions.WaitForUiAsync();

        var crd = NavigationTestCustomResourceDefinitionFactory.Create(
            name: "widgets.alpha.kubeui.com",
            plural: "Widgets",
            schemaProperty: "someString",
            group: "alpha.kubeui.com");

        await workspace.Runtime.AddOrUpdateResource(crd);

        var clusterNode = vm.Clusters.Single(x => x.Cluster == workspace);
        var crdRoot = await WaitForValueAsync(
            () => clusterNode.NavigationItems.SingleOrDefault(x => x.Name == "Custom Resource Definitions"),
            timeoutMs: 10000);
        crdRoot.ShouldNotBeNull();
        var originalRoot = crdRoot;

        var groupBranch = await WaitForValueAsync(
            () => crdRoot.NavigationItems.OfType<NavigationItem>().SingleOrDefault(x => x.Name == "kubeui.com"),
            timeoutMs: 10000);
        groupBranch.ShouldNotBeNull();

        await workspace.Runtime.DeleteResource(crd);

        await TestWait.UntilAsync(
            () => workspace.GetResourceConfigs().All(config => config.Kind != GetCustomResourceKind(crd)),
            TimeSpan.FromSeconds(10),
            cancellationToken: TestContext.Current.CancellationToken,
            beforePoll: () => Dispatcher.UIThread.RunJobs());
        await WaitForAsync(
            () => FindResourceLink(clusterNode, GetCustomResourceKind(crd)) is null,
            timeoutMs: 10000);

        crdRoot.NavigationItems
            .Where(item => item is not NavigationLink)
            .Select(item => item.Name)
            .ShouldBeEmpty();

        var updatedRoot = clusterNode.NavigationItems.Single(x => x.Name == "Custom Resource Definitions");
        ReferenceEquals(originalRoot, updatedRoot).ShouldBeTrue();
        updatedRoot.NavigationItems
            .OfType<NavigationLink>()
            .Single(x => x.ResourceKind == GroupApiVersionKind.From<V1CustomResourceDefinition>());
        updatedRoot.NavigationItems
            .Where(x => x is not NavigationLink)
            .Any()
            .ShouldBeFalse();
    }
    private sealed class ReconciliationCountingLogger : ILogger<NavigationViewModel>
    {
        private int _reconciliationCount;

        public int ReconciliationCount => Volatile.Read(ref _reconciliationCount);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (formatter(state, exception).StartsWith("Navigation reconciled for ", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _reconciliationCount);
            }
        }

        public void Reset() => Interlocked.Exchange(ref _reconciliationCount, 0);
    }
}

internal static class NavigationTestCustomResourceDefinitionFactory
{
    public static V1CustomResourceDefinition Create(
        string name,
        string plural,
        string schemaProperty,
        string group = "kubeui.com",
        string kind = "Test")
    {
        return new V1CustomResourceDefinition
        {
            Metadata = new()
            {
                Name = name
            },
            Spec = new()
            {
                Group = group,
                Scope = "Namespaced",
                Names = new()
                {
                    Plural = plural.ToLowerInvariant().Replace(' ', '-'),
                    Singular = kind.ToLowerInvariant(),
                    Kind = kind,
                    ListKind = kind + "List"
                },
                Versions =
                [
                    new()
                    {
                        Name = "v1beta1",
                        Served = true,
                        Storage = true,
                        Schema = new()
                        {
                            OpenAPIV3Schema = new()
                            {
                                Type = "object",
                                Properties = new Dictionary<string, V1JSONSchemaProps>
                                {
                                    ["apiVersion"] = new() { Type = "string" },
                                    ["kind"] = new() { Type = "string" },
                                    ["metadata"] = new() { Type = "object" },
                                    ["spec"] = new()
                                    {
                                        Type = "object",
                                        Properties = new Dictionary<string, V1JSONSchemaProps>
                                        {
                                            [schemaProperty] = new() { Type = "string" }
                                        }
                                    }
                                }
                            }
                        }
                    }
                ]
            }
        };
    }
}

[KubernetesEntity(Group = "alpha.kubeui.com", ApiVersion = "v1", Kind = "TestCustomResourceAlpha")]
internal class TestCustomResourceAlpha : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "alpha.kubeui.com/v1";
    public string Kind { get; set; } = "TestCustomResourceAlpha";
    public V1ObjectMeta Metadata { get; set; } = new();
}

[KubernetesEntity(Group = "beta.kubeui.com", ApiVersion = "v1", Kind = "TestCustomResourceBeta")]
internal class TestCustomResourceBeta : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "beta.kubeui.com/v1";
    public string Kind { get; set; } = "TestCustomResourceBeta";
    public V1ObjectMeta Metadata { get; set; } = new();
}

[KubernetesEntity(Group = "kubeui.com", ApiVersion = "v1", Kind = "TestCustomResourceKubeUi")]
internal class TestCustomResourceKubeUi : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "kubeui.com/v1";
    public string Kind { get; set; } = "TestCustomResourceKubeUi";
    public V1ObjectMeta Metadata { get; set; } = new();
}

[KubernetesEntity(Group = "mygroup.test.kubeui.com", ApiVersion = "v1", Kind = "TestCustomResourceNested")]
internal class TestCustomResourceNested : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "mygroup.test.kubeui.com/v1";
    public string Kind { get; set; } = "TestCustomResourceNested";
    public V1ObjectMeta Metadata { get; set; } = new();
}

[KubernetesEntity(Group = "crossplane.io", ApiVersion = "v1beta1", Kind = "ManagedResourceDefinition")]
internal sealed class TestCrossplaneManagedResourceDefinition : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "crossplane.io/v1beta1";
    public string Kind { get; set; } = "ManagedResourceDefinition";
    public V1ObjectMeta Metadata { get; set; } = new();
}

internal class FakeCustomResourceConfig : IResourceConfig
{
    public FakeCustomResourceConfig(Type resourceType, string name, bool canListAndWatch = true)
    {
        Type = resourceType;
        Name = name;
        CanListAndWatch = canListAndWatch;
        var kind = GroupApiVersionKind.From(resourceType);
        Definition = new V1CustomResourceDefinition
        {
            Metadata = new V1ObjectMeta { Name = $"{kind.PluralName}.{kind.Group}" },
            Spec = new V1CustomResourceDefinitionSpec
            {
                Group = kind.Group,
                Names = new V1CustomResourceDefinitionNames { Kind = kind.Kind, Plural = kind.PluralName },
                Scope = "Namespaced",
            }
        };
        Navigation = NavigationPlacement.InSection(
            NavigationSections.CustomResourcesId,
            NavigationTreeEditor.ConstructCustomResourceGroups(kind.Group));
    }

    public ClusterWorkspace? Cluster { get; private set; }
    public bool IsNamespaced => true;
    public bool CanListAndWatch { get; set; }
    public bool PermissionsLoaded { get; set; } = true;
    public bool ShowNewResource => true;
    public V1CustomResourceDefinition Definition { get; }
    public V1CustomResourceDefinition? CustomResourceDefinition => Definition;
    public ResourceOrigin Origin => ResourceOrigin.CustomResourceDefinition;
    public GroupApiVersionKind Kind => GroupApiVersionKind.From(Type);
    public NavigationPlacement Navigation { get; set; } = NavigationPlacement.Root;
    public IList<IResourceListColumn> Columns() => Array.Empty<IResourceListColumn>();
    public IEnumerable<MenuItemViewModel> GetDefaultMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public IEnumerable<MenuItemViewModel> GetCustomMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public int Order { get; set; }
    public string Name { get; }
    public Style[] ListStyle() => [];
    public IEnumerable<(Verb verb, string? subresource)> Permissions() => [];
    public Task EvaluateListWatchAccessAsync() => Task.CompletedTask;
    public Task SeedResource(bool waitForReady = false) => Task.CompletedTask;
    public Task SeedResource(bool waitForReady, CancellationToken cancellationToken) => SeedResource(waitForReady);
    public Type Type { get; }

    public IRelayCommand NewResourceCommand => throw new NotImplementedException();

    public IRelayCommand<IList> ViewCommand => throw new NotImplementedException();
    public IAsyncRelayCommand<IList> DeleteCommand => throw new NotImplementedException();

    public void Initialize(ClusterWorkspace cluster)
    {
        Cluster = cluster;
    }
}

internal class FakeResourceConfig : IResourceConfig
{
    public FakeResourceConfig(Type resourceType, string name, bool canListAndWatch = true)
    {
        Type = resourceType;
        Name = name;
        CanListAndWatch = canListAndWatch;
    }

    public NavigationPlacement Navigation { get; set; } = NavigationPlacement.Root;

    public ClusterWorkspace? Cluster { get; private set; }
    public bool IsNamespaced => true;
    public bool CanListAndWatch { get; set; }
    public bool PermissionsLoaded { get; set; } = true;
    public bool ShowNewResource => true;
    public GroupApiVersionKind Kind => GroupApiVersionKind.From(Type);
    public ResourceOrigin Origin => ResourceOrigin.BuiltIn;
    public IList<IResourceListColumn> Columns() => Array.Empty<IResourceListColumn>();
    public IEnumerable<MenuItemViewModel> GetDefaultMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public IEnumerable<MenuItemViewModel> GetCustomMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public int Order { get; set; }
    public string Name { get; }
    public Style[] ListStyle() => [];
    public IEnumerable<(Verb verb, string? subresource)> Permissions() => [];
    public Task EvaluateListWatchAccessAsync() => Task.CompletedTask;
    public Task SeedResource(bool waitForReady = false) => Task.CompletedTask;
    public Task SeedResource(bool waitForReady, CancellationToken cancellationToken) => SeedResource(waitForReady);
    public Type Type { get; }

    public IRelayCommand NewResourceCommand => throw new NotImplementedException();

    public IRelayCommand<IList> ViewCommand => throw new NotImplementedException();
    public IAsyncRelayCommand<IList> DeleteCommand => throw new NotImplementedException();

    public void Initialize(ClusterWorkspace cluster)
    {
        Cluster = cluster;
    }
}

internal sealed class DeferredPermissionResourceConfig : IResourceConfig
{
    private readonly TaskCompletionSource<object?>? _permissionCompleted;

    public DeferredPermissionResourceConfig(Type resourceType, string name, TaskCompletionSource<object?>? permissionCompleted = null)
    {
        Type = resourceType;
        Name = name;
        _permissionCompleted = permissionCompleted;
    }

    public ClusterWorkspace? Cluster { get; private set; }
    public bool IsNamespaced => true;
    public bool CanListAndWatch { get; set; }
    public bool PermissionsLoaded { get; set; }
    public bool ShowNewResource => true;
    public GroupApiVersionKind Kind => GroupApiVersionKind.From(Type);
    public ResourceOrigin Origin => ResourceOrigin.BuiltIn;
    public NavigationPlacement Navigation => NavigationPlacement.Root;
    public IList<IResourceListColumn> Columns() => Array.Empty<IResourceListColumn>();
    public IEnumerable<MenuItemViewModel> GetDefaultMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public IEnumerable<MenuItemViewModel> GetCustomMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public int Order { get; set; }
    public string Name { get; }
    public Style[] ListStyle() => [];
    public IEnumerable<(Verb verb, string? subresource)> Permissions() => [];
    public Type Type { get; }

    public Task EvaluateListWatchAccessAsync()
    {
        CanListAndWatch = true;
        PermissionsLoaded = true;
        _permissionCompleted?.TrySetResult(null);
        return Task.CompletedTask;
    }

    public Task SeedResource(bool waitForReady = false) => Task.CompletedTask;
    public Task SeedResource(bool waitForReady, CancellationToken cancellationToken) => SeedResource(waitForReady);

    public IRelayCommand NewResourceCommand => throw new NotImplementedException();

    public IRelayCommand<IList> ViewCommand => throw new NotImplementedException();
    public IAsyncRelayCommand<IList> DeleteCommand => throw new NotImplementedException();

    public void Initialize(ClusterWorkspace cluster)
    {
        Cluster = cluster;
    }
}

[KubernetesEntity(Group = "permissions.alpha.kubeui.com", ApiVersion = "v1", Kind = "TestPermissionResourceAlpha")]
internal class TestPermissionResourceAlpha : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "permissions.alpha.kubeui.com/v1";
    public string Kind { get; set; } = "TestPermissionResourceAlpha";
    public V1ObjectMeta Metadata { get; set; } = new();
}

[KubernetesEntity(Group = "permissions.beta.kubeui.com", ApiVersion = "v1", Kind = "TestPermissionResourceBeta")]
internal class TestPermissionResourceBeta : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "permissions.beta.kubeui.com/v1";
    public string Kind { get; set; } = "TestPermissionResourceBeta";
    public V1ObjectMeta Metadata { get; set; } = new();
}

[KubernetesEntity(Group = "permissions.gamma.kubeui.com", ApiVersion = "v1", Kind = "TestPermissionResourceGamma")]
internal class TestPermissionResourceGamma : IKubernetesObject<V1ObjectMeta>
{
    public string ApiVersion { get; set; } = "permissions.gamma.kubeui.com/v1";
    public string Kind { get; set; } = "TestPermissionResourceGamma";
    public V1ObjectMeta Metadata { get; set; } = new();
}

internal sealed class SlowPermissionResourceConfig : IResourceConfig
{
    private readonly Task _permissionRefreshTask;

    public SlowPermissionResourceConfig(Type resourceType, string name, Task permissionRefreshTask)
    {
        Type = resourceType;
        Name = name;
        _permissionRefreshTask = permissionRefreshTask;
    }

    public ClusterWorkspace? Cluster { get; private set; }
    public bool IsNamespaced => true;
    public bool CanListAndWatch { get; set; }
    public bool PermissionsLoaded { get; set; }
    public bool ShowNewResource => true;
    public GroupApiVersionKind Kind => GroupApiVersionKind.From(Type);
    public ResourceOrigin Origin => ResourceOrigin.BuiltIn;
    public NavigationPlacement Navigation => NavigationPlacement.Root;
    public IList<IResourceListColumn> Columns() => Array.Empty<IResourceListColumn>();
    public IEnumerable<MenuItemViewModel> GetDefaultMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public IEnumerable<MenuItemViewModel> GetCustomMenuItems(IEnumerable? selectedItems) => Array.Empty<MenuItemViewModel>();
    public int Order { get; set; }
    public string Name { get; }
    public Style[] ListStyle() => [];
    public IEnumerable<(Verb verb, string? subresource)> Permissions() => [];
    public Type Type { get; }

    public async Task EvaluateListWatchAccessAsync()
    {
        await _permissionRefreshTask;
        CanListAndWatch = true;
        PermissionsLoaded = true;
    }

    public Task SeedResource(bool waitForReady = false) => Task.CompletedTask;
    public Task SeedResource(bool waitForReady, CancellationToken cancellationToken) => SeedResource(waitForReady);

    public IRelayCommand NewResourceCommand => throw new NotImplementedException();

    public IRelayCommand<IList> ViewCommand => throw new NotImplementedException();
    public IAsyncRelayCommand<IList> DeleteCommand => throw new NotImplementedException();

    public void Initialize(ClusterWorkspace cluster)
    {
        Cluster = cluster;
    }
}
