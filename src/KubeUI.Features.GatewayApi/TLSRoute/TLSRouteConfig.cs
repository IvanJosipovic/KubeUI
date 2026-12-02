using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class TLSRouteConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "TLSRoute";

    protected override string Template => """
            kind: TLSRoute
            metadata:
              name: example
            spec:
              parentRefs:
                - name: example-gateway
              hostnames:
                - example.com
              rules:
                - backendRefs:
                    - name: example-service
                      port: 443
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("hostnames", GatewayApiLanguageManager.Instance.GatewayApiColumns_Hostnames.CurrentValue()!, ".spec.hostnames"),
            GatewayApiColumns.Text("parent-gateways", GatewayApiLanguageManager.Instance.GatewayApiColumns_ParentGateways.CurrentValue()!, ".status.parents[*].parentRef.name"),
        ];
    }
}
