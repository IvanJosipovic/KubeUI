using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Core;

namespace KubeUI.Kubernetes.Serialization;

public sealed class KubernetesTestYamlSerializer : IKubernetesYamlSerializer, IDisposable
{
    private readonly ServiceProvider _services;
    private readonly IKubernetesYamlSerializer _serializer;

    public KubernetesTestYamlSerializer(bool jsonAllowReflection)
    {
        _services = new ServiceCollection()
            .AddKubeUIKubernetesServices(
                jsonAllowReflection: jsonAllowReflection && JsonSerializer.IsReflectionEnabledByDefault)
            .BuildServiceProvider();
        _serializer = _services.GetRequiredService<IKubernetesYamlSerializer>();
    }

    public string Serialize(object value) => _serializer.Serialize(value);

    public void Serialize(object value, TextWriter writer) => _serializer.Serialize(value, writer);

    public T Deserialize<T>(string yaml, bool strict = false) => _serializer.Deserialize<T>(yaml, strict);

    public object? Deserialize(string yaml, Type type, bool strict = false) => _serializer.Deserialize(yaml, type, strict);

    public object? Deserialize(IParser parser, Type type, bool strict = false) => _serializer.Deserialize(parser, type, strict);

    public List<object> LoadAllFromString(string yaml, Func<string, Type> resolveType, bool strict = false) =>
        _serializer.LoadAllFromString(yaml, resolveType, strict);

    public void Dispose() => _services.Dispose();
}
