using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class HTTPRouteConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "HTTPRoute";

    protected override string Template => """
            kind: HTTPRoute
            metadata:
              name: example
            spec:
              parentRefs:
                - name: example-gateway
              hostnames:
                - example.com
              rules:
                - matches:
                    - path:
                        type: PathPrefix
                        value: /
                  backendRefs:
                    - name: example-service
                      port: 80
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
