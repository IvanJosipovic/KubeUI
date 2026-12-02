using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class ListenerSetConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "ListenerSet";

    protected override string Template => """
            kind: ListenerSet
            metadata:
              name: example
            spec:
              parentRef:
                name: example-gateway
              listeners:
                - name: http
                  protocol: HTTP
                  port: 80
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("parent-gateway", GatewayApiLanguageManager.Instance.GatewayApiColumns_ParentGateway.CurrentValue()!, ".status.parents[*].parentRef.name"),
            GatewayApiColumns.Count("listener-count", GatewayApiLanguageManager.Instance.GatewayApiColumns_ListenerCount.CurrentValue()!, ".spec.listeners"),
            GatewayApiColumns.Sum("attached-routes", GatewayApiLanguageManager.Instance.GatewayApiColumns_AttachedRoutes.CurrentValue()!, ".status.listeners[*].attachedRoutes"),
        ];
    }
}
