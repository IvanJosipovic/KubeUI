using k8s.Models;
using KubeUI.App.Infrastructure;
using Shouldly;

namespace KubeUI.App.Tests.App.Infrastructure;

public sealed class UtilitiesTests
{
    [Fact]
    public void FormatKubernetesStatusMessage_handles_empty_causes()
    {
        var status = new V1Status
        {
            Reason = "Invalid",
            Details = new V1StatusDetails { Causes = [] },
        };

        Utilities.FormatKubernetesStatusMessage(status, "fallback").ShouldBe("Invalid");
    }
}
