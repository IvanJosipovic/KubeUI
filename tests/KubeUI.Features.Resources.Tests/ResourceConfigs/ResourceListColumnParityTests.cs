using Avalonia.Headless.XUnit;
using KubeUI.Features.Resources;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace KubeUI.Features.Resources.Tests.ResourceConfigs;

public sealed class ResourceListColumnParityTests
{
    public static TheoryData<Type, string[]> ConfigColumns => new()
    {
        { typeof(V1ClusterRoleConfig), ["name", "age"] },
        { typeof(V1ClusterRoleBindingConfig), ["name", "bindings", "age"] },
        { typeof(V1RoleConfig), ["name", "namespace", "age"] },
        { typeof(V1RoleBindingConfig), ["name", "namespace", "bindings", "age"] },
        { typeof(V1ServiceAccountConfig), ["name", "namespace", "age"] },
        { typeof(V1ConfigMapConfig), ["name", "namespace", "keys", "age"] },
        { typeof(V1LeaseConfig), ["name", "namespace", "holder", "age"] },
        { typeof(V1LimitRangeConfig), ["name", "namespace", "age"] },
        { typeof(Configuration.v1.MutatingAdmissionPolicy.V1MutatingAdmissionPolicyConfig), ["name", "mutations", "reinvocation-policy", "failure-policy", "age"] },
        { typeof(Configuration.v1.MutatingAdmissionPolicyBinding.V1MutatingAdmissionPolicyBindingConfig), ["name", "policy", "age"] },
        { typeof(V1MutatingWebhookConfig), ["name", "webhooks", "age"] },
        { typeof(V1PodDisruptionBudgetConfig), ["name", "namespace", "min-available", "max-unavailable", "current-healthy", "desired-healthy", "age"] },
        { typeof(V1PriorityClassConfig), ["name", "value", "global-default", "age"] },
        { typeof(V1ResourceQuotaConfig), ["name", "namespace", "age"] },
        { typeof(V1RuntimeClassConfig), ["name", "handler", "age"] },
        { typeof(V1SecretConfig), ["name", "namespace", "labels", "keys", "type", "age"] },
        { typeof(Configuration.v1.ValidatingAdmissionPolicy.V1ValidatingAdmissionPolicyConfig), ["name", "validations", "failure-policy", "age"] },
        { typeof(Configuration.v1.ValidatingAdmissionPolicyBinding.V1ValidatingAdmissionPolicyBindingConfig), ["name", "policy", "validation-actions", "age"] },
        { typeof(V1ValidatingWebhookConfigurationConfig), ["name", "webhooks", "age"] },
        { typeof(Configuration.v2.HorizontalPodAutoscaler.V2HorizontalPodAutoscalerConfig), ["name", "namespace", "metrics", "min-pods", "max-pods", "replicas", "age", "status"] },
        { typeof(Core.v1.Endpoints.V1EndpointsConfig), ["name", "namespace", "endpoints", "age"] },
        { typeof(V1EventConfig), ["type", "message", "namespace", "involved-object", "source", "count", "age", "last-seen"] },
        { typeof(V1NamespaceConfig), ["name", "labels", "age", "status"] },
        { typeof(V1NodeConfig), ["name", "cpu", "memory", "disk", "taints", "roles", "version", "age", "conditions", "instance-type"] },
        { typeof(Core.v1.ReplicationController.V1ReplicationControllerConfig), ["name", "namespace", "replicas", "replicas-desired", "selector"] },
        { typeof(V1CustomResourceDefinitionConfig), ["name", "group", "version", "scope", "age"] },
        { typeof(V1EndpointSliceConfig), ["name", "namespace", "address-type", "endpoints", "ports", "age"] },
        { typeof(V1IngressConfig), ["name", "namespace", "load-balancers", "rules", "age"] },
        { typeof(V1IngressClassConfig), ["name", "controller", "api-group", "scope", "kind", "age"] },
        { typeof(V1NetworkPolicyConfig), ["name", "namespace", "policy-types", "age"] },
        { typeof(V1ServiceConfig), ["name", "namespace", "type", "cluster-ip", "ports", "external-ip", "selector", "age"] },
        { typeof(V1PersistentVolumeConfig), ["name", "storage-class", "capacity", "claim", "age", "status"] },
        { typeof(V1PersistentVolumeClaimConfig), ["name", "namespace", "storage-class", "size", "age", "status"] },
        { typeof(V1StorageClassConfig), ["name", "provisioner", "reclaim-policy", "default", "age"] },
        { typeof(V1CronJobConfig), ["name", "namespace", "schedule", "suspend", "active", "last-schedule", "time-zone", "age"] },
        { typeof(V1DaemonSetConfig), ["name", "namespace", "desired", "current", "ready", "up-to-date", "available", "node-selector", "age"] },
        { typeof(V1DeploymentConfig), ["name", "namespace", "pods", "replicas", "age", "status"] },
        { typeof(V1JobConfig), ["name", "namespace", "completions", "age", "conditions"] },
        { typeof(V1PodConfig), ["name", "namespace", "containers", "restarts", "controlled-by", "node", "qos", "status", "age"] },
        { typeof(V1ReplicaSetConfig), ["name", "namespace", "desired", "current", "ready", "age"] },
        { typeof(V1StatefulSetConfig), ["name", "namespace", "pods", "replicas", "age"] },
    };

    [AvaloniaTheory]
    [MemberData(nameof(ConfigColumns))]
    public void config_columns_match_expected_keys(Type configType, string[] expectedKeys)
    {
        var config = (IResourceConfig)Application.Current.GetTestServices().GetRequiredService(configType);

        config.Columns().Select(column => column.Key).ShouldBe(expectedKeys);
    }
}
