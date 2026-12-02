using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class ReferenceGrantConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "ReferenceGrant";

    protected override string Template => """
            kind: ReferenceGrant
            metadata:
              name: example
            spec:
              from:
                - group: gateway.networking.k8s.io
                  kind: HTTPRoute
                  namespace: default
              to:
                - group: ''
                  kind: Service
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("from", GatewayApiLanguageManager.Instance.GatewayApiColumns_From.CurrentValue()!, ".spec.from"),
            GatewayApiColumns.Text("to", GatewayApiLanguageManager.Instance.GatewayApiColumns_To.CurrentValue()!, ".spec.to"),
        ];
    }
}
