using k8s.Models;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

internal sealed class BackendTLSPolicyConfig : GatewayApiCustomResourceConfig
{
    public override string? ApiGroup => StableGroup;

    public override string? KindName => "BackendTLSPolicy";

    protected override string Template => """
            kind: BackendTLSPolicy
            metadata:
              name: example
            spec:
              targetRefs:
                - group: ''
                  kind: Service
                  name: example-service
              validation:
                hostname: example.com
                wellKnownCACertificates: System
            """;


    protected override IEnumerable<IResourceListColumn> CreateAdditionalColumns(V1CustomResourceDefinition crd)
    {
        return [
            GatewayApiColumns.Text("target-services", GatewayApiLanguageManager.Instance.GatewayApiColumns_TargetServices.CurrentValue()!, ".spec.targetRefs[*].name"),
            GatewayApiColumns.Text("validation", GatewayApiLanguageManager.Instance.GatewayApiColumns_Validation.CurrentValue()!, ".spec.validation.hostname"),
        ];
    }
}
