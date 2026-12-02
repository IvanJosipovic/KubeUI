using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class GRPCRouteConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "GRPCRoute";

    protected override string Template => """
            kind: GRPCRoute
            metadata:
              name: example
            spec:
              parentRefs:
                - name: example-gateway
              rules:
                - backendRefs:
                    - name: example-service
                      port: 50051
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("hostnames", GatewayApiLanguageManager.Instance.GatewayApiColumns_Hostnames.CurrentValue()!, ".spec.hostnames"),
            GatewayApiColumns.Text("parent-gateways", GatewayApiLanguageManager.Instance.GatewayApiColumns_ParentGateways.CurrentValue()!, ".status.parents[*].parentRef.name"),
            GatewayApiColumns.Count("rules", GatewayApiLanguageManager.Instance.GatewayApiColumns_Rules.CurrentValue()!, ".spec.rules"),
        ];
    }
}
