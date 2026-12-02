using Avalonia.Headless.XUnit;
using KubeUI.Features.Resources;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace KubeUI.Features.Resources.Tests.ResourceConfigs;

public sealed class ResourceListColumnParityTests
{
    public static TheoryData<Type, string[]> ConfigColumns => new()
    {
        { typeof(KubeUI.Features.Resources.AccessControl.v1.ClusterRole.V1ClusterRoleConfig), ["name", "age"] },
        { typeof(KubeUI.Features.Resources.AccessControl.v1.ClusterRoleBinding.V1ClusterRoleBindingConfig), ["name", "bindings", "age"] },
        { typeof(KubeUI.Features.Resources.AccessControl.v1.Role.V1RoleConfig), ["name", "namespace", "age"] },
        { typeof(KubeUI.Features.Resources.AccessControl.v1.RoleBinding.V1RoleBindingConfig), ["name", "namespace", "bindings", "age"] },
        { typeof(KubeUI.Features.Resources.AccessControl.v1.ServiceAccount.V1ServiceAccountConfig), ["name", "namespace", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.ConfigMap.V1ConfigMapConfig), ["name", "namespace", "keys", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.Lease.V1LeaseConfig), ["name", "namespace", "holder", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.LimitRange.V1LimitRangeConfig), ["name", "namespace", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.MutatingAdmissionPolicy.V1MutatingAdmissionPolicyConfig), ["name", "mutations", "reinvocation-policy", "failure-policy", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.MutatingAdmissionPolicyBinding.V1MutatingAdmissionPolicyBindingConfig), ["name", "policy", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.MutatingWebhookConfiguration.V1MutatingWebhookConfig), ["name", "webhooks", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.PodDisruptionBudget.V1PodDisruptionBudgetConfig), ["name", "namespace", "min-available", "max-unavailable", "current-healthy", "desired-healthy", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.PriorityClass.V1PriorityClassConfig), ["name", "value", "global-default", "pods", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.ResourceQuota.V1ResourceQuotaConfig), ["name", "namespace", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.RuntimeClass.V1RuntimeClassConfig), ["name", "handler", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.Secret.V1SecretConfig), ["name", "namespace", "labels", "keys", "type", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.ValidatingAdmissionPolicy.V1ValidatingAdmissionPolicyConfig), ["name", "validations", "failure-policy", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.ValidatingAdmissionPolicyBinding.V1ValidatingAdmissionPolicyBindingConfig), ["name", "policy", "validation-actions", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v1.ValidatingWebhookConfiguration.V1ValidatingWebhookConfigurationConfig), ["name", "webhooks", "age"] },
        { typeof(KubeUI.Features.Resources.Configuration.v2.HorizontalPodAutoscaler.V2HorizontalPodAutoscalerConfig), ["name", "namespace", "metrics", "min-pods", "max-pods", "replicas", "age", "status"] },
        { typeof(KubeUI.Features.Resources.Core.v1.Endpoints.V1EndpointsConfig), ["name", "namespace", "endpoints", "age"] },
        { typeof(KubeUI.Features.Resources.Core.v1.Event.V1EventConfig), ["type", "message", "namespace", "involved-object", "source", "count", "age", "last-seen"] },
        { typeof(KubeUI.Features.Resources.Core.v1.Namespace.V1NamespaceConfig), ["name", "labels", "age", "status"] },
        { typeof(KubeUI.Features.Resources.Core.v1.Node.V1NodeConfig), ["name", "cpu", "memory", "disk", "taints", "roles", "version", "age", "conditions", "instance-type"] },
        { typeof(KubeUI.Features.Resources.Core.v1.ReplicationController.V1ReplicationControllerConfig), ["name", "namespace", "replicas", "replicas-desired", "selector"] },
        { typeof(KubeUI.Features.Resources.CustomResourceDefinition.V1CustomResourceDefinitionConfig), ["name", "group", "version", "scope", "age"] },
        { typeof(KubeUI.Features.Resources.Network.v1.EndpointSlice.V1EndpointSliceConfig), ["name", "namespace", "address-type", "endpoints", "ports", "age"] },
        { typeof(KubeUI.Features.Resources.Network.v1.Ingress.V1IngressConfig), ["name", "namespace", "load-balancers", "rules", "age"] },
        { typeof(KubeUI.Features.Resources.Network.v1.IngressClass.V1IngressClassConfig), ["name", "controller", "api-group", "scope", "kind", "age"] },
        { typeof(KubeUI.Features.Resources.Network.v1.NetworkPolicy.V1NetworkPolicyConfig), ["name", "namespace", "policy-types", "age"] },
        { typeof(KubeUI.Features.Resources.Network.v1.Service.V1ServiceConfig), ["name", "namespace", "type", "cluster-ip", "ports", "external-ip", "selector", "age"] },
        { typeof(KubeUI.Features.Resources.Storage.v1.PersistentVolume.V1PersistentVolumeConfig), ["name", "storage-class", "capacity", "claim", "age", "status"] },
        { typeof(KubeUI.Features.Resources.Storage.v1.PersistentVolumeClaim.V1PersistentVolumeClaimConfig), ["name", "namespace", "storage-class", "size", "pods", "age", "status"] },
        { typeof(KubeUI.Features.Resources.Storage.v1.StorageClass.V1StorageClassConfig), ["name", "provisioner", "reclaim-policy", "default", "age"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.CronJob.V1CronJobConfig), ["name", "namespace", "schedule", "suspend", "active", "last-schedule", "time-zone", "age"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.DaemonSet.V1DaemonSetConfig), ["name", "namespace", "desired", "current", "ready", "up-to-date", "available", "node-selector", "age"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.Deployment.V1DeploymentConfig), ["name", "namespace", "pods", "replicas", "age", "status"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.Job.V1JobConfig), ["name", "namespace", "completions", "age", "conditions"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.Pod.V1PodConfig), ["name", "namespace", "cpu", "memory", "containers", "restarts", "controlled-by", "node", "qos", "status", "age"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.ReplicaSet.V1ReplicaSetConfig), ["name", "namespace", "desired", "current", "ready", "age"] },
        { typeof(KubeUI.Features.Resources.Workloads.v1.StatefulSet.V1StatefulSetConfig), ["name", "namespace", "pods", "replicas", "age"] },
    };

    [AvaloniaTheory]
    [MemberData(nameof(ConfigColumns))]
    public void config_columns_match_expected_keys(Type configType, string[] expectedKeys)
    {
        var config = (IResourceConfig)Application.Current.GetTestServices().GetRequiredService(configType);

        config.Columns().Select(column => column.Key).ShouldBe(expectedKeys);
    }
}
