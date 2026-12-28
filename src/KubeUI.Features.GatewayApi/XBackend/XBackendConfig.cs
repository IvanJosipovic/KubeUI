using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class XBackendConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => ExperimentalGroup;

    public override string? KindName => "XBackend";

    protected override bool IncludeAdditionalPrinterColumns => true;

    protected override string Template => """
            kind: XBackend
            metadata:
              name: example
            spec:
              type: ExternalHostname
              port:
                port: 443
              externalHostname:
                hostname: example.com
            """;
}
