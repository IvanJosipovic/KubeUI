namespace KubeUI.Features.Resources;

public sealed class GitOpsNavigationSectionProvider : INavigationSectionProvider
{
    public const string SectionId = "gitops";

    private static readonly HashSet<string> ArgoCdKinds = new(StringComparer.Ordinal)
    {
        "Application",
        "ApplicationSet",
        "AppProject",
    };

    public GitOpsNavigationSectionProvider()
    {
        Section = new NavigationSection(
            SectionId,
            ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_SectionTitle.CurrentValue()!,
            NavigationSectionOrder.BeforeCustomResources,
            null);
    }

    public NavigationSection Section { get; }

    public IReadOnlyList<NavigationDocument> Documents => [];

    public NavigationPlacement? Place(IResourceConfig resource)
    {
        var group = resource.Kind.Group;
        if (string.Equals(group, "argoproj.io", StringComparison.Ordinal)
            && ArgoCdKinds.Contains(resource.Kind.Kind))
        {
            return NavigationPlacement.InSection(
                Section.Id,
                [
                    new NavigationGroup(
                        "argo-cd",
                        ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_ArgoCD.CurrentValue()!,
                        0,
                        null),
                ]);
        }

        if (TryGetFluxCategory(group, out var categoryId, out var categoryName, out var categoryOrder))
        {
            return NavigationPlacement.InSection(
                Section.Id,
                [
                    new NavigationGroup(
                        "flux-cd",
                        ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_FluxCD.CurrentValue()!,
                        10,
                        null),
                    new NavigationGroup(categoryId, categoryName, categoryOrder, null),
                ]);
        }

        return null;
    }

    private static bool TryGetFluxCategory(
        string? group,
        out string id,
        out string name,
        out int order)
    {
        (id, name, order) = group switch
        {
            "source.toolkit.fluxcd.io" =>
                ("sources", ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_FluxSources.CurrentValue()!, 0),
            "kustomize.toolkit.fluxcd.io" =>
                ("kustomize", ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_FluxKustomize.CurrentValue()!, 10),
            "helm.toolkit.fluxcd.io" =>
                ("helm", ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_FluxHelm.CurrentValue()!, 20),
            "image.toolkit.fluxcd.io" =>
                ("image-automation", ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_FluxImageAutomation.CurrentValue()!, 30),
            "notification.toolkit.fluxcd.io" =>
                ("notifications", ResourcesLanguageManager.Instance.GitOpsNavigationSectionProvider_FluxNotifications.CurrentValue()!, 40),
            _ => (string.Empty, string.Empty, 0),
        };

        return id.Length > 0;
    }
}
