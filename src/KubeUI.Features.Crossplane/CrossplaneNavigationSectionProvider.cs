using FluentIcons.Common;
using k8s.Models;
using KubeUI.Features.Clusters.Workspace;
using KubeUI.Features.Crossplane.MRDiffDetection;
using KubeUI.Features.Resources;
using Microsoft.Extensions.DependencyInjection;

namespace KubeUI.Features.Crossplane;

internal sealed class CrossplaneNavigationSectionProvider : INavigationSectionProvider
{
    public const string FeatureId = "crossplane-mr-diff-detection";
    public const string IconAssetPath = "avares://KubeUI.Features.Crossplane/Assets/crossplane/crossplane-light.svg";
    public const string IconDarkAssetPath = "avares://KubeUI.Features.Crossplane/Assets/crossplane/crossplane-dark.svg";

    public CrossplaneNavigationSectionProvider()
    {
        Section = NavigationSections.Integrations;

        Documents =
        [
            new NavigationDocument(
                FeatureId,
                CrossplaneLanguageManager.Instance.MRDiffDetectionView_Title.CurrentValue()!,
                100,
                Icon.DataUsage,
                MRDiffDetectionViewModel.IsAvailable,
                static (services, cluster) =>
                {
                    var viewModel = services.GetRequiredService<MRDiffDetectionViewModel>();
                    viewModel.Initialize(cluster);
                    return viewModel;
                })
        ];
    }

    public NavigationSection Section { get; }

    /// <inheritdoc />
    public bool IsSectionAvailable(ClusterWorkspace cluster)
    {
        try
        {
            return cluster.Runtime.GetResourceList<V1CustomResourceDefinition>()
                .Any(definition => IsCrossplaneApiGroup(definition.Spec?.Group));
        }
        catch
        {
            return false;
        }
    }

    private static bool IsCrossplaneApiGroup(string? group)
        => IsGroupOrSubgroup(group, "crossplane.io")
           || IsGroupOrSubgroup(group, "upbound.io");

    private static bool IsGroupOrSubgroup(string? group, string root)
        => string.Equals(group, root, StringComparison.Ordinal)
           || group?.EndsWith("." + root, StringComparison.Ordinal) == true;

    public IReadOnlyList<NavigationDocument> Documents { get; }

    public NavigationPlacement DocumentPlacement => NavigationPlacement.InSection(
        Section.Id,
        [CreateCrossplaneGroup()]);

    public NavigationPlacement? Place(IResourceConfig resource)
    {
        var group = resource.Kind.Group ?? string.Empty;
        if (!IsCrossplaneApiGroup(group))
        {
            return null;
        }

        return NavigationPlacement.InSection(
            Section.Id,
            [CreateCrossplaneGroup(), .. NavigationGroupPath.CreateCustomResourceGroups(group)]);
    }

    private static NavigationGroup CreateCrossplaneGroup()
        => new(
            "crossplane",
            CrossplaneLanguageManager.Instance.CrossplaneNavigationSectionProvider_SectionTitle.CurrentValue()!,
            0,
            null,
            IconAssetPath,
            IconDarkAssetPath);
}
