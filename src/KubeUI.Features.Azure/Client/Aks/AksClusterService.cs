using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Azure.ResourceManager.ContainerService;
using Azure.ResourceManager.ContainerService.Models;
using k8s.KubeConfigModels;
using KubeUI.Kubernetes.Serialization;

namespace KubeUI.Features.Azure;

/// <summary>
/// Azure SDK backed AKS discovery and credential service.
/// </summary>
public sealed class AksClusterService : IAksClusterService
{
    private const string AzureManagementScope = "https://management.azure.com/.default";
    private readonly AzureCliCredential _azureCliCredential;
    private readonly IKubernetesYamlSerializer _yamlSerializer;

    /// <summary>Creates the AKS integration service using Azure CLI credentials.</summary>
    /// <param name="yamlSerializer">Serializer used to parse kubeconfig responses.</param>
    public AksClusterService(IKubernetesYamlSerializer yamlSerializer)
        : this(new AzureCliCredential(), yamlSerializer)
    {
    }

    private AksClusterService(AzureCliCredential azureCliCredential, IKubernetesYamlSerializer yamlSerializer)
    {
        _azureCliCredential = azureCliCredential;
        _yamlSerializer = yamlSerializer;
    }

    /// <inheritdoc />
    public async Task<AksAuthenticationStatus> GetAuthenticationStatusAsync(CancellationToken cancellationToken = default)
    {
        var azureCliToken = await TryGetTokenAsync(_azureCliCredential, cancellationToken).ConfigureAwait(false);

        return new AksAuthenticationStatus
        {
            AzureCliSignedIn = azureCliToken.HasValue,
            AzureCliUsername = azureCliToken.HasValue ? TryGetPreferredUsername(azureCliToken.Value.Token) : null,
            AzureCliTenantId = azureCliToken.HasValue ? TryGetTenantId(azureCliToken.Value.Token) : null
        };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AksSubscriptionInfo>> GetSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        return TranslateCredentialUnavailableAsync<IReadOnlyList<AksSubscriptionInfo>>(async () =>
        {
            var armClient = CreateArmClient();
            List<AksSubscriptionInfo> result = [];

            var subscriptions = armClient.GetSubscriptions();

            await foreach (var subscription in subscriptions.GetAllAsync(cancellationToken).ConfigureAwait(false))
            {
                result.Add(new AksSubscriptionInfo
                {
                    SubscriptionId = subscription.Data.SubscriptionId,
                    DisplayName = subscription.Data.DisplayName ?? subscription.Data.SubscriptionId
                });
            }

            return result;
        });
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AksClusterInfo>> GetClustersAsync(
        string subscriptionId,
        CancellationToken cancellationToken = default)
    {
        return TranslateCredentialUnavailableAsync<IReadOnlyList<AksClusterInfo>>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
            var armClient = CreateArmClient();
            var subscription = armClient.GetSubscriptionResource(new ResourceIdentifier($"/subscriptions/{subscriptionId}"));

            List<AksClusterInfo> result = [];

            await foreach (var resourceGroup in subscription.GetResourceGroups().GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var clusters = resourceGroup.GetContainerServiceManagedClusters();

                await foreach (var cluster in clusters.GetAllAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    result.Add(new AksClusterInfo
                    {
                        SubscriptionId = subscriptionId,
                        ResourceGroupName = resourceGroup.Data.Name,
                        Name = cluster.Data.Name,
                        Location = cluster.Data.Location.ToString(),
                        KubernetesVersion = cluster.Data.KubernetesVersion,
                        Fqdn = cluster.Data.Fqdn
                    });
                }
            }

            return result;
        });
    }

    /// <inheritdoc />
    public Task<AksClusterCredentials> GetCredentialsAsync(
        AksClusterInfo cluster,
        AksCredentialKind credentialKind = AksCredentialKind.User,
        CancellationToken cancellationToken = default)
    {
        return TranslateCredentialUnavailableAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(cluster);
            var armClient = CreateArmClient();
            ResourceIdentifier clusterId = new($"/subscriptions/{cluster.SubscriptionId}/resourceGroups/{cluster.ResourceGroupName}/providers/Microsoft.ContainerService/managedClusters/{cluster.Name}");
            var clusterResource = armClient.GetContainerServiceManagedClusterResource(clusterId);

            var response = credentialKind == AksCredentialKind.Admin
                ? await clusterResource.GetClusterAdminCredentialsAsync(cluster.Fqdn, cancellationToken).ConfigureAwait(false)
                : await clusterResource.GetClusterUserCredentialsAsync(cluster.Fqdn, KubeConfigFormat.Exec, cancellationToken).ConfigureAwait(false);

            var firstKubeConfig = response.Value.Kubeconfigs.FirstOrDefault();
            if (firstKubeConfig?.Value == null)
            {
                throw new InvalidOperationException("AKS did not return any kubeconfig data.");
            }

            var decodedConfig = Encoding.UTF8.GetString(firstKubeConfig.Value);
            var kubeConfig = DeserializeKubeConfig(
                decodedConfig,
                text => _yamlSerializer.Deserialize<K8SConfiguration>(text));
            kubeConfig.FileName = string.Empty;
            NormalizeKubeConfigNames(kubeConfig, cluster.Name);

            return new AksClusterCredentials
            {
                Cluster = cluster,
                CredentialKind = credentialKind,
                KubeConfig = kubeConfig,
                RequiresKubelogin = credentialKind == AksCredentialKind.User
            };
        });
    }

    internal static K8SConfiguration DeserializeKubeConfig(
        string decodedConfig,
        Func<string, K8SConfiguration?> deserialize)
    {
        return deserialize(decodedConfig)
            ?? throw new InvalidOperationException("AKS returned a kubeconfig that could not be parsed.");
    }

    internal static async Task<T> TranslateCredentialUnavailableAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (CredentialUnavailableException exception)
        {
            throw new AzureAuthenticationUnavailableException(exception);
        }
    }

    internal static void NormalizeKubeConfigNames(K8SConfiguration kubeConfig, string clusterName)
    {
        if (string.IsNullOrWhiteSpace(clusterName))
        {
            return;
        }

        foreach (var context in kubeConfig.Contexts)
        {
            context.Name = clusterName;

            if (context.ContextDetails is not null)
            {
                context.ContextDetails.Cluster = clusterName;
            }
        }

        foreach (var configuredCluster in kubeConfig.Clusters)
        {
            configuredCluster.Name = clusterName;
        }

        kubeConfig.CurrentContext = clusterName;
    }

    private static async Task<AccessToken?> TryGetTokenAsync(TokenCredential credential, CancellationToken cancellationToken)
    {
        try
        {
            return await credential.GetTokenAsync(new TokenRequestContext([AzureManagementScope]), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? TryGetPreferredUsername(string jwt)
    {
        return TryGetJwtClaim(jwt, "preferred_username")
            ?? TryGetJwtClaim(jwt, "upn")
            ?? TryGetJwtClaim(jwt, "unique_name")
            ?? TryGetJwtClaim(jwt, "email")
            ?? TryGetJwtClaim(jwt, "appid");
    }

    private static string? TryGetTenantId(string jwt)
    {
        return TryGetJwtClaim(jwt, "tid");
    }

    private static string? TryGetJwtClaim(string jwt, string claimName)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1];
            payload = payload.Replace('-', '+').Replace('_', '/');
            var padding = (4 - payload.Length % 4) % 4;
            if (padding > 0)
            {
                payload = payload + new string('=', padding);
            }

            var bytes = Convert.FromBase64String(payload);
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.TryGetProperty(claimName, out var claim))
            {
                return claim.GetString();
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private ArmClient CreateArmClient()
    {
        return new ArmClient(_azureCliCredential);
    }
}
