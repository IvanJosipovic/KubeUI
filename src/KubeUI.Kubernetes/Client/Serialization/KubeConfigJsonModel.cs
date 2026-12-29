using System.Collections;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using k8s.KubeConfigModels;
using KubeConfigCluster = k8s.KubeConfigModels.Cluster;

namespace KubeUI.Kubernetes.Serialization;

[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(KubeConfigJsonModel))]
[JsonSerializable(typeof(NamedExtensionJsonModel))]
internal partial class KubeConfigJsonStaticContext : JsonSerializerContext
{
}

internal sealed class KubeConfigJsonModel
{
    [JsonPropertyName("apiVersion")]
    public string? ApiVersion { get; set; }

    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("current-context")]
    public string? CurrentContext { get; set; }

    [JsonPropertyName("preferences")]
    public JsonElement? Preferences { get; set; }

    [JsonPropertyName("clusters")]
    public List<KubeConfigClusterJsonModel>? Clusters { get; set; }

    [JsonPropertyName("contexts")]
    public List<KubeConfigContextJsonModel>? Contexts { get; set; }

    [JsonPropertyName("users")]
    public List<KubeConfigUserJsonModel>? Users { get; set; }

    [JsonPropertyName("extensions")]
    public List<NamedExtensionJsonModel>? Extensions { get; set; }

    public static KubeConfigJsonModel From(K8SConfiguration config) => new()
    {
        ApiVersion = config.ApiVersion,
        Kind = config.Kind,
        CurrentContext = config.CurrentContext,
        Preferences = KubeConfigJsonModelConversion.ToJsonElement(config.Preferences),
        Clusters = config.Clusters?.Select(KubeConfigClusterJsonModel.From).ToList(),
        Contexts = config.Contexts?.Select(KubeConfigContextJsonModel.From).ToList(),
        Users = config.Users?.Select(KubeConfigUserJsonModel.From).ToList(),
        Extensions = config.Extensions?.Select(NamedExtensionJsonModel.From).ToList(),
    };

    public K8SConfiguration ToKubeConfig() => new()
    {
        ApiVersion = ApiVersion,
        Kind = Kind,
        CurrentContext = CurrentContext,
        Preferences = KubeConfigJsonModelConversion.ToDictionary(Preferences),
        Clusters = Clusters?.Select(model => model.ToCluster()).ToList(),
        Contexts = Contexts?.Select(model => model.ToContext()).ToList(),
        Users = Users?.Select(model => model.ToUser()).ToList(),
        Extensions = Extensions?.Select(model => model.ToNamedExtension()).ToList(),
    };
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
internal sealed class NamedExtensionJsonModel
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("extension")]
    public JsonElement? Extension { get; set; }

    public static NamedExtensionJsonModel From(NamedExtension extension) => new()
    {
        Name = extension.Name,
        Extension = KubeConfigJsonModelConversion.ToJsonElement((object)extension.Extension),
    };

    public NamedExtension ToNamedExtension()
    {
        var extension = new NamedExtension { Name = Name };
        GetExtension(extension) = KubeConfigJsonModelConversion.FromJsonElement(Extension);
        return extension;
    }

    // KubernetesClient exposes Extension as dynamic; direct field access avoids the runtime binder and preserves AOT safety.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Extension>k__BackingField")]
    private static extern ref object? GetExtension(NamedExtension extension);
}

internal sealed class KubeConfigClusterJsonModel
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("cluster")]
    public KubeConfigClusterEndpointJsonModel? Cluster { get; set; }

    public static KubeConfigClusterJsonModel From(KubeConfigCluster cluster) => new()
    {
        Name = cluster.Name,
        Cluster = cluster.ClusterEndpoint is null ? null : KubeConfigClusterEndpointJsonModel.From(cluster.ClusterEndpoint),
    };

    public KubeConfigCluster ToCluster() => new()
    {
        Name = Name,
        ClusterEndpoint = Cluster?.ToClusterEndpoint(),
    };
}

internal sealed class KubeConfigClusterEndpointJsonModel
{
    [JsonPropertyName("certificate-authority")]
    public string? CertificateAuthority { get; set; }

    [JsonPropertyName("certificate-authority-data")]
    public string? CertificateAuthorityData { get; set; }

    [JsonPropertyName("server")]
    public string? Server { get; set; }

    [JsonPropertyName("tls-server-name")]
    public string? TlsServerName { get; set; }

    [JsonPropertyName("insecure-skip-tls-verify")]
    public bool SkipTlsVerify { get; set; }

    [JsonPropertyName("extensions")]
    public List<NamedExtensionJsonModel>? Extensions { get; set; }

    public static KubeConfigClusterEndpointJsonModel From(ClusterEndpoint endpoint) => new()
    {
        CertificateAuthority = endpoint.CertificateAuthority,
        CertificateAuthorityData = endpoint.CertificateAuthorityData,
        Server = endpoint.Server,
        TlsServerName = endpoint.TlsServerName,
        SkipTlsVerify = endpoint.SkipTlsVerify,
        Extensions = endpoint.Extensions?.Select(NamedExtensionJsonModel.From).ToList(),
    };

    public ClusterEndpoint ToClusterEndpoint() => new()
    {
        CertificateAuthority = CertificateAuthority,
        CertificateAuthorityData = CertificateAuthorityData,
        Server = Server,
        TlsServerName = TlsServerName,
        SkipTlsVerify = SkipTlsVerify,
        Extensions = Extensions?.Select(model => model.ToNamedExtension()).ToList(),
    };
}

internal sealed class KubeConfigContextJsonModel
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("namespace")]
    public string? Namespace { get; set; }

    [JsonPropertyName("context")]
    public KubeConfigContextDetailsJsonModel? Context { get; set; }

    [JsonPropertyName("extensions")]
    public List<NamedExtensionJsonModel>? Extensions { get; set; }

    public static KubeConfigContextJsonModel From(Context context) => new()
    {
        Name = context.Name,
        Namespace = context.Namespace,
        Context = context.ContextDetails is null ? null : KubeConfigContextDetailsJsonModel.From(context.ContextDetails),
        Extensions = context.Extensions?.Select(NamedExtensionJsonModel.From).ToList(),
    };

    public Context ToContext() => new()
    {
        Name = Name,
        Namespace = Namespace,
        ContextDetails = Context?.ToContextDetails(),
        Extensions = Extensions?.Select(model => model.ToNamedExtension()).ToList(),
    };
}

internal sealed class KubeConfigContextDetailsJsonModel
{
    [JsonPropertyName("cluster")]
    public string? Cluster { get; set; }

    [JsonPropertyName("user")]
    public string? User { get; set; }

    [JsonPropertyName("namespace")]
    public string? Namespace { get; set; }

    [JsonPropertyName("extensions")]
    public List<NamedExtensionJsonModel>? Extensions { get; set; }

    public static KubeConfigContextDetailsJsonModel From(ContextDetails details) => new()
    {
        Cluster = details.Cluster,
        User = details.User,
        Namespace = details.Namespace,
        Extensions = details.Extensions?.Select(NamedExtensionJsonModel.From).ToList(),
    };

    public ContextDetails ToContextDetails() => new()
    {
        Cluster = Cluster,
        User = User,
        Namespace = Namespace,
        Extensions = Extensions?.Select(model => model.ToNamedExtension()).ToList(),
    };
}

internal sealed class KubeConfigUserJsonModel
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("user")]
    public KubeConfigUserCredentialsJsonModel? User { get; set; }

    public static KubeConfigUserJsonModel From(User user) => new()
    {
        Name = user.Name,
        User = user.UserCredentials is null ? null : KubeConfigUserCredentialsJsonModel.From(user.UserCredentials),
    };

    public User ToUser() => new()
    {
        Name = Name,
        UserCredentials = User?.ToUserCredentials(),
    };
}

internal sealed class KubeConfigUserCredentialsJsonModel
{
    [JsonPropertyName("client-certificate-data")]
    public string? ClientCertificateData { get; set; }

    [JsonPropertyName("client-certificate")]
    public string? ClientCertificate { get; set; }

    [JsonPropertyName("client-key-data")]
    public string? ClientKeyData { get; set; }

    [JsonPropertyName("client-key")]
    public string? ClientKey { get; set; }

    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("as")]
    public string? Impersonate { get; set; }

    [JsonPropertyName("as-groups")]
    public List<string>? ImpersonateGroups { get; set; }

    [JsonPropertyName("as-user-extra")]
    public Dictionary<string, string>? ImpersonateUserExtra { get; set; }

    [JsonPropertyName("username")]
    public string? UserName { get; set; }

    [JsonPropertyName("password")]
    public string? Password { get; set; }

    [JsonPropertyName("auth-provider")]
    public KubeConfigAuthProviderJsonModel? AuthProvider { get; set; }

    [JsonPropertyName("extensions")]
    public List<NamedExtensionJsonModel>? Extensions { get; set; }

    [JsonPropertyName("exec")]
    public KubeConfigExternalExecutionJsonModel? ExternalExecution { get; set; }

    public static KubeConfigUserCredentialsJsonModel From(UserCredentials credentials) => new()
    {
        ClientCertificateData = credentials.ClientCertificateData,
        ClientCertificate = credentials.ClientCertificate,
        ClientKeyData = credentials.ClientKeyData,
        ClientKey = credentials.ClientKey,
        Token = credentials.Token,
        Impersonate = credentials.Impersonate,
        ImpersonateGroups = credentials.ImpersonateGroups?.ToList(),
        ImpersonateUserExtra = credentials.ImpersonateUserExtra,
        UserName = credentials.UserName,
        Password = credentials.Password,
        AuthProvider = credentials.AuthProvider is null ? null : KubeConfigAuthProviderJsonModel.From(credentials.AuthProvider),
        Extensions = credentials.Extensions?.Select(NamedExtensionJsonModel.From).ToList(),
        ExternalExecution = credentials.ExternalExecution is null ? null : KubeConfigExternalExecutionJsonModel.From(credentials.ExternalExecution),
    };

    public UserCredentials ToUserCredentials() => new()
    {
        ClientCertificateData = ClientCertificateData,
        ClientCertificate = ClientCertificate,
        ClientKeyData = ClientKeyData,
        ClientKey = ClientKey,
        Token = Token,
        Impersonate = Impersonate,
        ImpersonateGroups = ImpersonateGroups,
        ImpersonateUserExtra = ImpersonateUserExtra,
        UserName = UserName,
        Password = Password,
        AuthProvider = AuthProvider?.ToAuthProvider(),
        Extensions = Extensions?.Select(model => model.ToNamedExtension()).ToList(),
        ExternalExecution = ExternalExecution?.ToExternalExecution(),
    };
}

internal sealed class KubeConfigAuthProviderJsonModel
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("config")]
    public Dictionary<string, string>? Config { get; set; }

    public static KubeConfigAuthProviderJsonModel From(AuthProvider provider) => new()
    {
        Name = provider.Name,
        Config = provider.Config,
    };

    public AuthProvider ToAuthProvider() => new()
    {
        Name = Name,
        Config = Config,
    };
}

internal sealed class KubeConfigExternalExecutionJsonModel
{
    [JsonPropertyName("apiVersion")]
    public string? ApiVersion { get; set; }

    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("env")]
    public List<Dictionary<string, string>>? EnvironmentVariables { get; set; }

    [JsonPropertyName("args")]
    public List<string>? Arguments { get; set; }

    [JsonPropertyName("installHint")]
    public string? InstallHint { get; set; }

    [JsonPropertyName("provideClusterInfo")]
    public bool ProvideClusterInfo { get; set; }

    public static KubeConfigExternalExecutionJsonModel From(ExternalExecution execution) => new()
    {
        ApiVersion = execution.ApiVersion,
        Command = execution.Command,
        EnvironmentVariables = execution.EnvironmentVariables?.ToList(),
        Arguments = execution.Arguments?.ToList(),
        InstallHint = execution.InstallHint,
        ProvideClusterInfo = execution.ProvideClusterInfo,
    };

    public ExternalExecution ToExternalExecution() => new()
    {
        ApiVersion = ApiVersion,
        Command = Command,
        EnvironmentVariables = EnvironmentVariables,
        Arguments = Arguments,
        InstallHint = InstallHint,
        ProvideClusterInfo = ProvideClusterInfo,
    };
}

internal static class KubeConfigJsonModelConversion
{
    public static IDictionary<string, object>? ToDictionary(JsonElement? element)
    {
        if (element is not { } value)
        {
            return null;
        }

        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Kubeconfig preferences must be a JSON object.");
        }

        var dictionary = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            dictionary.Add(property.Name, FromJsonElement(property.Value)!);
        }

        return dictionary;
    }

    public static JsonElement? ToJsonElement(object? value)
    {
        if (value is null)
        {
            return null;
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteJson(writer, value);
        }

        return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
    }

    public static object? FromJsonElement(JsonElement? element) =>
        element.HasValue ? FromJsonElement(element.Value) : null;

    public static object? FromJsonElement(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => (object)property.Name, property => FromJsonElement(property.Value)),
            JsonValueKind.Array => element.EnumerateArray().Select(FromJsonElement).ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number when element.TryGetInt64(out var integer) => integer,
            JsonValueKind.Number when element.TryGetUInt64(out var unsignedInteger) => unsignedInteger,
            JsonValueKind.Number => element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => throw new JsonException($"Unsupported kubeconfig extension JSON value kind {element.ValueKind}."),
        };
    }

    private static void WriteJson(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case JsonElement element:
                element.WriteTo(writer);
                break;
            case JsonDocument document:
                document.RootElement.WriteTo(writer);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool boolean:
                writer.WriteBooleanValue(boolean);
                break;
            case char character:
                writer.WriteStringValue(character.ToString());
                break;
            case IDictionary dictionary:
                writer.WriteStartObject();
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is not string key)
                    {
                        throw new JsonException("Kubeconfig extension map keys must be strings.");
                    }

                    writer.WritePropertyName(key);
                    WriteJsonValue(writer, entry.Value);
                }

                writer.WriteEndObject();
                break;
            case IEnumerable values:
                writer.WriteStartArray();
                foreach (var item in values)
                {
                    WriteJsonValue(writer, item);
                }

                writer.WriteEndArray();
                break;
            case byte integer:
                writer.WriteNumberValue(integer);
                break;
            case sbyte integer:
                writer.WriteNumberValue(integer);
                break;
            case short integer:
                writer.WriteNumberValue(integer);
                break;
            case ushort integer:
                writer.WriteNumberValue(integer);
                break;
            case int integer:
                writer.WriteNumberValue(integer);
                break;
            case uint integer:
                writer.WriteNumberValue(integer);
                break;
            case long integer:
                writer.WriteNumberValue(integer);
                break;
            case ulong integer:
                writer.WriteNumberValue(integer);
                break;
            case float number:
                writer.WriteNumberValue(number);
                break;
            case double number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            default:
                throw new JsonException($"Unsupported kubeconfig extension value type {value.GetType().FullName}.");
        }
    }

    private static void WriteJsonValue(Utf8JsonWriter writer, object? value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        WriteJson(writer, value);
    }
}
