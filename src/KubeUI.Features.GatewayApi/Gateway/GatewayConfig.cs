using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class GatewayConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "Gateway";

    protected override string Template => """
            kind: Gateway
            metadata:
              name: example
            spec:
              gatewayClassName: example
              listeners:
                - name: http
                  protocol: HTTP
                  port: 80
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("addresses", GatewayApiLanguageManager.Instance.GatewayApiColumns_Addresses.CurrentValue()!, ".status.addresses[*].address"),
            GatewayApiColumns.Condition("programmed", GatewayApiLanguageManager.Instance.GatewayApiColumns_Programmed.CurrentValue()!, "Programmed"),
            GatewayApiColumns.Count("listeners", GatewayApiLanguageManager.Instance.GatewayApiColumns_Listeners.CurrentValue()!, ".spec.listeners"),
        ];
    }
}
