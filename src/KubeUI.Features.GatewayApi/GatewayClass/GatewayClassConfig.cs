using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class GatewayClassConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "GatewayClass";

    protected override string Template => """
            kind: GatewayClass
            metadata:
              name: example
            spec:
              controllerName: example.com/gateway-controller
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("class", GatewayApiLanguageManager.Instance.GatewayApiColumns_Class.CurrentValue()!, ".metadata.name"),
            GatewayApiColumns.Text("controller", GatewayApiLanguageManager.Instance.GatewayApiColumns_Controller.CurrentValue()!, ".spec.controllerName"),
            GatewayApiColumns.Condition("accepted", GatewayApiLanguageManager.Instance.GatewayApiColumns_Accepted.CurrentValue()!, "Accepted"),
        ];
    }
}
