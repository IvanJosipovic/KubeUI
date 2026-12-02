using System.Globalization;
using FluentAvalonia.UI.Controls;
using FluentIcons.Common;
using HanumanInstitute.MvvmDialogs;
using HanumanInstitute.MvvmDialogs.Avalonia.Fluent;
using k8s;
using k8s.Models;
using KubeUI.Features.Resources.Common;
using KubeUI.Features.Resources.Infrastructure;
using KubeUI.Features.Resources.ResourceConfigs.Core.v1.Node;
using KubeUI.Kubernetes;

namespace KubeUI.Features.Resources.Core.v1.Node;

public sealed partial class V1NodeConfig : ResourceConfig<V1Node>
{
    public V1NodeConfig(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
    }
    public override int Order => 5;

    protected override IList<IResourceListColumn> CreateDefaultColumns()
    {
        return [
            NameColumn(SortDirection.Ascending),
            new ResourceListColumn<V1Node, decimal>()
            {
                Key = "cpu",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_CPU.CurrentValue()!,
                CustomControl = typeof(MetricsHistoryCPUCellView),
                Field = x => x?.Status ?.Capacity ?.TryGetValue("cpu", out var value) == true && value != null ? value.ToDecimal() : 0,
                Display = x => x?.Status?.Capacity?.TryGetValue("cpu", out var value) == true && value != null ? value.ToDecimal().ToString("0.##", CultureInfo.CurrentCulture) + "c" : "0c",
            },
            new ResourceListColumn<V1Node, decimal>()
            {
                Key = "memory",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Memory.CurrentValue()!,
                CustomControl = typeof(MetricsHistoryMemoryCellView),
                Field = x => x?.Status ?.Capacity ?.TryGetValue("memory", out var value) == true && value != null ? value.ToDecimal() : 0,
                Display = x => x?.Status?.Capacity?.TryGetValue("memory", out var value) == true && value != null ? (value.ToDecimal() / 1048576 / 1024).ToString("0.##", CultureInfo.CurrentCulture) + "Gi" : "0Gi",
            },
            new ResourceListColumn<V1Node, decimal>()
            {
                Key = "disk",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Disk.CurrentValue()!,
                Field = x => x?.Status ?.Capacity ?.TryGetValue("ephemeral-storage", out var value) == true && value != null ? value.ToDecimal() : 0,
                Display = x => x?.Status?.Capacity?.TryGetValue("ephemeral-storage", out var value) == true && value != null ? (value.ToDecimal() / 1048576 / 1024).ToString("0.##", CultureInfo.CurrentCulture) + "Gi" : "0Gi",
            },
            new ResourceListColumn<V1Node, string>()
            {
                Key = "taints",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Taints.CurrentValue()!,
                Field = x => x?.Spec?.Taints is { Count: > 0 } taints ? string.Join(", ", taints.Select(x => $"{x.Key}={x.Effect}")) : "",
            },
            new ResourceListColumn<V1Node, string>()
            {
                Key = "roles",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Roles.CurrentValue()!,
                Field = x => x?.Metadata?.Labels is { Count: > 0 } labels
                    ? string.Join(", ", labels.Where(label => label.Key.StartsWith("node-role.kubernetes.io/", StringComparison.Ordinal)).Select(label => label.Key["node-role.kubernetes.io/".Length..]))
                    : "",
            },
            new ResourceListColumn<V1Node, string>()
            {
                Key = "version",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Version.CurrentValue()!,
                Field = x => x?.Status?.NodeInfo?.KubeletVersion ?? string.Empty,
            },
            AgeColumn(),
            new ResourceListColumn<V1Node, string>()
            {
                Key = "conditions",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Conditions.CurrentValue()!,
                Field = x => x?.Status?.Conditions is { Count: > 0 } conditions ? string.Join(", ", conditions.Select(condition => condition.Type + "=" + condition.Status)) : "",
            },
            new ResourceListColumn<V1Node, string>()
            {
                Key = "instance-type",
                Name = ResourcesLanguageManager.Instance.V1NodeConfig_Instance_Type.CurrentValue()!,
                Field = x => x?.Metadata?.Labels?.TryGetValue("node.kubernetes.io/instance-type", out var value) == true ? value : string.Empty,
            },
        ];
    }

    protected override IEnumerable<MenuItemViewModel> CreateCustomMenuItems(IEnumerable<V1Node>? selectedItems)
    {
        return [
            new()
            {
                Title = ResourcesLanguageManager.Instance.V1NodeConfig_MenuItem_Cordon.CurrentValue()!,
                FluentIcon = Icon.Stop,
                Command = CordonNodeCommand,
                CommandParameter = selectedItems?.ToList(),
            },
            new()
            {
                Title = ResourcesLanguageManager.Instance.V1NodeConfig_MenuItem_UnCordon.CurrentValue()!,
                FluentIcon = Icon.Play,
                Command = UnCordonNodeCommand,
                CommandParameter = selectedItems?.ToList(),
            },
            new()
            {
                Title = ResourcesLanguageManager.Instance.V1NodeConfig_MenuItem_Drain.CurrentValue()!,
                FluentIcon = Icon.ArrowSync,
                Command = DrainNodeCommand,
                CommandParameter = selectedItems?.ToList(),
            },
        ];
    }

    [RelayCommand(CanExecute = nameof(CanCordonNode))]
    private async Task CordonNode(IList items)
    {
        ContentDialogSettings settings = new()
        {
            Title = ResourcesLanguageManager.Instance.ResourceListView_CordonNode_Title.CurrentValue()!,
            Content = string.Format(CultureInfo.CurrentCulture, ResourcesLanguageManager.Instance.ResourceListView_CordonNode_Content.CurrentValue()!, items.Count),
            PrimaryButtonText = ResourcesLanguageManager.Instance.ResourceListView_CordonNode_Primary.CurrentValue()!,
            SecondaryButtonText = ResourcesLanguageManager.Instance.ResourceListView_CordonNode_Secondary.CurrentValue()!,
            DefaultButton = FAContentDialogButton.Secondary
        };

        var result = await _dialogService.ShowContentDialogAsync(this, settings);

        const string patch = /*lang=json*/ """
        {
            "spec": {
                "unschedulable": true
            }
        }
        """;

        if (result == FAContentDialogResult.Primary)
        {
            foreach (var item in items.Cast<V1Node>().ToList())
            {
                try
                {
                    // Client is live while this command is executable (CanExecute checks runtime permissions).
                    await Cluster.Runtime.Client!.CoreV1.PatchNodeAsync(new V1Patch(patch, V1Patch.PatchType.MergePatch), item.Name(), item.Namespace());
                }
                catch (Exception ex)
                {
                    ResourceUtilities.HandleException(_logger, _notificationManager, ex, "Error Cordoning Node", sendNotification: true);
                }
            }
        }
    }

    private bool CanCordonNode(IList? items)
    {
        return items?.Count > 0 && Cluster.Runtime.Permissions.CanI<V1Node>(Verb.Patch);
    }

    [RelayCommand(CanExecute = nameof(CanUnCordonNode))]
    private async Task UnCordonNode(IList items)
    {
        ContentDialogSettings settings = new()
        {
            Title = ResourcesLanguageManager.Instance.ResourceListView_UnCordonNode_Title.CurrentValue()!,
            Content = string.Format(CultureInfo.CurrentCulture, ResourcesLanguageManager.Instance.ResourceListView_UnCordonNode_Content.CurrentValue()!, items.Count),
            PrimaryButtonText = ResourcesLanguageManager.Instance.ResourceListView_UnCordonNode_Primary.CurrentValue()!,
            SecondaryButtonText = ResourcesLanguageManager.Instance.ResourceListView_UnCordonNode_Secondary.CurrentValue()!,
            DefaultButton = FAContentDialogButton.Secondary
        };

        var result = await _dialogService.ShowContentDialogAsync(this, settings);

        const string patch = /*lang=json*/ """
        {
            "spec": {
                "unschedulable": false
            }
        }
        """;

        if (result == FAContentDialogResult.Primary)
        {
            foreach (var item in items.Cast<V1Node>().ToList())
            {
                try
                {
                    // Client is live while this command is executable (CanExecute checks runtime permissions).
                    await Cluster.Runtime.Client!.CoreV1.PatchNodeAsync(new V1Patch(patch, V1Patch.PatchType.MergePatch), item.Name(), item.Namespace());
                }
                catch (Exception ex)
                {
                    ResourceUtilities.HandleException(_logger, _notificationManager, ex, "Error UnCordoning Node", sendNotification: true);
                }
            }
        }
    }

    private bool CanUnCordonNode(IList? items)
    {
        return items?.Count > 0 && Cluster.Runtime.Permissions.CanI<V1Node>(Verb.Patch);
    }

    [RelayCommand(CanExecute = nameof(CanDrainNode))]
    private async Task DrainNode(IList items)
    {
        ContentDialogSettings settings = new()
        {
            Title = ResourcesLanguageManager.Instance.ResourceListView_DrainNode_Title.CurrentValue()!,
            Content = string.Format(CultureInfo.CurrentCulture, ResourcesLanguageManager.Instance.ResourceListView_DrainNode_Content.CurrentValue()!, items.Count),
            PrimaryButtonText = ResourcesLanguageManager.Instance.ResourceListView_DrainNode_Primary.CurrentValue()!,
            SecondaryButtonText = ResourcesLanguageManager.Instance.ResourceListView_DrainNode_Secondary.CurrentValue()!,
            DefaultButton = FAContentDialogButton.Secondary
        };

        var result = await _dialogService.ShowContentDialogAsync(this, settings);

        const string patch = /*lang=json*/ """
        {
            "spec": {
                "unschedulable": true
            }
        }
        """;

        if (result == FAContentDialogResult.Primary)
        {
            foreach (var item in items.Cast<V1Node>().ToList())
            {
                try
                {
                    // Client is live while this command is executable (CanExecute checks runtime permissions).
                    await Cluster.Runtime.Client!.CoreV1.PatchNodeAsync(new V1Patch(patch, V1Patch.PatchType.MergePatch), item.Name(), item.Namespace());

                    await Cluster.Runtime.SeedResource<V1Pod>(true);
                    var pods = Cluster.Runtime.GetResourceList<V1Pod>();

                    foreach (var pod in pods)
                    {
                        if (pod.Spec.NodeName == item.Metadata.Name)
                        {
                            if (pod.Metadata.OwnerReferences.Any(x => x.ApiVersion == V1DaemonSet.KubeGroup + "/" + V1DaemonSet.KubeApiVersion &&
                                                                            x.Kind == V1DaemonSet.KubeKind &&
                                                                            x.Controller == true &&
                                                                            x.BlockOwnerDeletion == true))
                            {
                                continue;
                            }

                            V1Eviction evict = new()
                            {
                                ApiVersion = V1Eviction.KubeGroup + "/" + V1Eviction.KubeApiVersion,
                                Kind = V1Eviction.KubeKind,
                                Metadata = new()
                                {
                                    Name = pod.Metadata.Name,
                                    NamespaceProperty = pod.Metadata.NamespaceProperty
                                }
                            };

                            try
                            {
                                await Cluster.Runtime.Client.CoreV1.CreateNamespacedPodEvictionAsync(evict, pod.Metadata.Name, pod.Metadata.NamespaceProperty);
                            }
                            catch (Exception ex)
                            {
                                ResourceUtilities.HandleException(_logger, _notificationManager, ex, "Error Evicting Pod", sendNotification: true);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ResourceUtilities.HandleException(_logger, _notificationManager, ex, "Error Draining Node", sendNotification: true);
                }
            }
        }
    }

    private bool CanDrainNode(IList? items)
    {
        return items?.Count > 0 && Cluster.Runtime.Permissions.CanI<V1Node>(Verb.Patch);
    }

    public override Control[] Properties(V1Node resource) => [new PropertiesView()];
}
