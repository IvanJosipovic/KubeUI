using Dock.Model.Controls;
using Dock.Model.Core;
using KubeUI.App.Shell.Navigation;
using KubeUI.Features.Resources.List;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;

namespace KubeUI.App.Tests.App.Shell.Navigation;

public sealed class NavigationDocumentServiceTests
{
    [Fact]
    public async Task OpenResourceListAsync_returns_false_when_documents_dock_is_not_initialized()
    {
        var factory = new Mock<IFactory>();
        factory.Setup(item => item.GetDockable<IDocumentDock>("Documents")).Returns((IDocumentDock?)null);
        var service = new NavigationDocumentService(
            Mock.Of<IResourceListDocumentFactory>(),
            NullLogger<NavigationDocumentService>.Instance,
            null!,
            () => factory.Object);

        var opened = await service.OpenResourceListAsync("dev", "apps/v1", "Deployment");

        opened.ShouldBeFalse();
        factory.Verify(item => item.GetDockable<IDocumentDock>("Documents"), Times.Once);
    }
}
