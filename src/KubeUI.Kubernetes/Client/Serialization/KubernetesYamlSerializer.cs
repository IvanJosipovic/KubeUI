using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using k8s.KubeConfigModels;
using SVCSystems.Text.Json.Yaml;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using SvcYamlSerializer = SVCSystems.Text.Json.Yaml.YamlSerializer;

namespace KubeUI.Kubernetes.Serialization;

internal sealed class KubernetesYamlSerializer : IKubernetesYamlSerializer
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly JsonSerializerOptions _strictJsonOptions;
    private readonly JsonTypeInfo<JsonElement> _jsonElementTypeInfo;
    private readonly JsonTypeInfo<JsonElement> _strictJsonElementTypeInfo;
    private readonly YamlSerializerOptions _yamlOptions;
    private readonly YamlSerializerOptions _strictYamlOptions;

    public KubernetesYamlSerializer(JsonSerializerOptions jsonOptions)
    {
        ArgumentNullException.ThrowIfNull(jsonOptions);
        _jsonOptions = CreateOrderedJsonOptions(jsonOptions);
        _strictJsonOptions = new JsonSerializerOptions(_jsonOptions)
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        };
        _jsonElementTypeInfo = (JsonTypeInfo<JsonElement>)GetJsonTypeInfo(_jsonOptions, typeof(JsonElement));
        _strictJsonElementTypeInfo = (JsonTypeInfo<JsonElement>)GetJsonTypeInfo(_strictJsonOptions, typeof(JsonElement));
        _yamlOptions = new YamlSerializerOptions
        {
            Compatibility = YamlCompatibility.Kubernetes,
            DuplicateKeyHandling = YamlDuplicateKeyHandling.LastWins,
        };
        _strictYamlOptions = new YamlSerializerOptions
        {
            Compatibility = YamlCompatibility.Kubernetes,
            DuplicateKeyHandling = YamlDuplicateKeyHandling.Reject,
        };
    }

    public string Serialize(object value)
    {
        try
        {
            var json = SerializeToElement(value);
            return SvcYamlSerializer.Serialize(
                json,
                _jsonElementTypeInfo,
                _yamlOptions);
        }
        catch (JsonException exception)
        {
            throw new YamlException($"Invalid YAML representation for {value.GetType().Name}: {exception.Message}", exception);
        }
        catch (YamlSerializationException exception)
        {
            throw ConvertYamlException(exception);
        }
    }

    public void Serialize(object value, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(Serialize(value));
    }

    public T Deserialize<T>(string yaml, bool strict = false)
    {
        try
        {
            return Deserialize<T>(ReadDocument(yaml, strict), strict);
        }
        catch (YamlException exception) when (exception.InnerException is JsonException)
        {
            throw AnnotateJsonException(yaml, exception);
        }
    }

    public object? Deserialize(string yaml, Type type, bool strict = false)
    {
        try
        {
            return Deserialize(ReadDocument(yaml, strict), type, strict);
        }
        catch (YamlException exception) when (exception.InnerException is JsonException)
        {
            throw AnnotateJsonException(yaml, exception);
        }
    }

    public object? Deserialize(IParser parser, Type type, bool strict = false) =>
        Deserialize(ParseDocument(parser, strict), type, strict);

    public List<object> LoadAllFromString(string yaml, Func<string, Type> resolveType, bool strict = false)
    {
        ArgumentNullException.ThrowIfNull(resolveType);

        List<object> resources = [];
        var documents = ReadDocuments(yaml, strict);
        for (var documentIndex = 0; documentIndex < documents.Count; documentIndex++)
        {
            var document = documents[documentIndex];
            if (document.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                continue;
            }

            if (document.ValueKind != JsonValueKind.Object)
            {
                throw new YamlException("A Kubernetes document must be a mapping.");
            }

            if (!document.TryGetProperty("apiVersion", out var apiVersionElement)
                || apiVersionElement.ValueKind != JsonValueKind.String
                || !document.TryGetProperty("kind", out var kindElement)
                || kindElement.ValueKind != JsonValueKind.String)
            {
                throw new YamlException("A Kubernetes document must include apiVersion and kind.");
            }

            var type = resolveType($"{apiVersionElement.GetString()}/{kindElement.GetString()}");
            try
            {
                var resource = Deserialize(document, type, strict)
                    ?? throw new YamlException($"YAML document for {apiVersionElement.GetString()}/{kindElement.GetString()} produced null.");
                resources.Add(resource);
            }
            catch (YamlException exception) when (exception.InnerException is JsonException)
            {
                throw AnnotateJsonException(yaml, exception, documentIndex);
            }
        }

        return resources;
    }

    private T Deserialize<T>(JsonElement json, bool strict) =>
        (T)(Deserialize(json, typeof(T), strict)
            ?? throw new YamlException($"YAML representation for {typeof(T).Name} produced null."))!;

    private object? Deserialize(JsonElement json, Type type, bool strict)
    {
        try
        {
            if (type == typeof(K8SConfiguration))
            {
                return json.Deserialize((JsonTypeInfo<KubeConfigJsonModel>)GetJsonTypeInfo(
                    GetJsonOptions(strict), typeof(KubeConfigJsonModel)))?.ToKubeConfig();
            }

            if (type == typeof(NamedExtension))
            {
                return json.Deserialize((JsonTypeInfo<NamedExtensionJsonModel>)GetJsonTypeInfo(
                    GetJsonOptions(strict), typeof(NamedExtensionJsonModel)))?.ToNamedExtension();
            }

            return json.Deserialize(GetJsonTypeInfo(GetJsonOptions(strict), type));
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        {
            var formatPrefix = exception is JsonException jsonException
                && jsonException.Message.Contains("could not be converted", StringComparison.Ordinal)
                ? "The value is not in the correct format. "
                : string.Empty;
            throw new YamlException($"Invalid YAML representation for {type.Name}: {formatPrefix}{exception.Message}", exception);
        }
    }

    private JsonElement ReadDocument(string yaml, bool strict)
    {
        try
        {
            return SvcYamlSerializer.Deserialize(
                yaml,
                strict ? _strictJsonElementTypeInfo : _jsonElementTypeInfo,
                strict ? _strictYamlOptions : _yamlOptions);
        }
        catch (YamlSerializationException exception)
        {
            throw ConvertYamlException(exception);
        }
    }

    private List<JsonElement> ReadDocuments(string yaml, bool strict)
    {
        try
        {
            return SvcYamlSerializer.DeserializeDocuments(
                yaml,
                strict ? _strictJsonElementTypeInfo : _jsonElementTypeInfo,
                strict ? _strictYamlOptions : _yamlOptions);
        }
        catch (YamlSerializationException exception)
        {
            throw ConvertYamlException(exception);
        }
    }

    private JsonElement ParseDocument(IParser parser, bool strict)
    {
        using var writer = new StringWriter();
        IEmitter emitter = new Emitter(writer);
        var hasStreamStart = false;

        while (parser.Current is not null || parser.MoveNext())
        {
            var current = parser.Current!;
            if (current is StreamStart)
            {
                hasStreamStart = true;
            }

            if (!hasStreamStart)
            {
                emitter.Emit(new StreamStart());
                hasStreamStart = true;
            }

            emitter.Emit(current);
            if (current is DocumentEnd)
            {
                emitter.Emit(new StreamEnd());
                parser.MoveNext();
                break;
            }

            parser.MoveNext();
        }

        return ReadDocument(writer.ToString(), strict);
    }

    private JsonElement SerializeToElement(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is K8SConfiguration config)
        {
            var typeInfo = (JsonTypeInfo<KubeConfigJsonModel>)GetJsonTypeInfo(
                _jsonOptions, typeof(KubeConfigJsonModel));
            return JsonSerializer.SerializeToElement(KubeConfigJsonModel.From(config), typeInfo);
        }

        if (value is NamedExtension extension)
        {
            var typeInfo = (JsonTypeInfo<NamedExtensionJsonModel>)GetJsonTypeInfo(
                _jsonOptions, typeof(NamedExtensionJsonModel));
            return JsonSerializer.SerializeToElement(NamedExtensionJsonModel.From(extension), typeInfo);
        }

        var rootTypeInfo = GetJsonTypeInfo(_jsonOptions, value.GetType());
        return JsonSerializer.SerializeToElement(value, rootTypeInfo);
    }

    private static JsonTypeInfo GetJsonTypeInfo(JsonSerializerOptions options, Type type) =>
        options.GetTypeInfo(type)
        ?? throw new NotSupportedException($"JSON metadata is not available for YAML type {type.FullName}.");

    private JsonSerializerOptions GetJsonOptions(bool strict) => strict ? _strictJsonOptions : _jsonOptions;

    private static JsonSerializerOptions CreateOrderedJsonOptions(JsonSerializerOptions source)
    {
        if (source.TypeInfoResolver is null)
        {
            throw new InvalidOperationException("Kubernetes YAML serialization requires an explicit JSON type-info resolver.");
        }

        var options = new JsonSerializerOptions(source)
        {
            TypeInfoResolver = source.TypeInfoResolver.WithAddedModifier(static typeInfo =>
            {
                if (typeInfo.Kind != JsonTypeInfoKind.Object)
                {
                    return;
                }

                var index = 0;
                foreach (var property in typeInfo.Properties
                    .OrderBy(GetPropertyPriority)
                    .ThenBy(static property => property.Name, StringComparer.Ordinal))
                {
                    property.Order = index++;
                }
            }),
        };
        options.MakeReadOnly();
        return options;
    }

    private static int GetPropertyPriority(JsonPropertyInfo property) =>
        property.Name switch
        {
            "apiVersion" => 0,
            "kind" => 1,
            _ => 2,
        };

    private static YamlException AnnotateJsonException(
        string yaml,
        YamlException exception,
        int documentIndex = 0)
    {
        if (exception.InnerException is not JsonException jsonException
            || !TryFindScalar(yaml, jsonException.Path, documentIndex, out var scalar))
        {
            return exception;
        }

        return new YamlException(scalar.Start, scalar.End, exception.Message, jsonException);
    }

    private static bool TryFindScalar(
        string yaml,
        string? path,
        int documentIndex,
        out YamlScalarNode scalar)
    {
        scalar = default!;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        try
        {
            stream.Load(reader);
        }
        catch (YamlException)
        {
            return false;
        }

        if (documentIndex < 0 || documentIndex >= stream.Documents.Count)
        {
            return false;
        }

        var normalizedPath = path[1..]
            .Replace("['", ".", StringComparison.Ordinal)
            .Replace("']", string.Empty, StringComparison.Ordinal)
            .TrimStart('.');
        var node = stream.Documents[documentIndex].RootNode;
        foreach (var segment in normalizedPath.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var indexStart = segment.IndexOf('[');
            var propertyName = indexStart < 0 ? segment : segment[..indexStart];
            if (!string.IsNullOrEmpty(propertyName))
            {
                if (node is not YamlMappingNode mapping
                    || !mapping.Children.TryGetValue(new YamlScalarNode(propertyName), out var child))
                {
                    return false;
                }

                node = child;
            }

            if (indexStart >= 0
                && int.TryParse(segment[(indexStart + 1)..^1], out var index)
                && node is YamlSequenceNode sequence
                && index >= 0
                && index < sequence.Children.Count)
            {
                node = sequence.Children[index];
            }
        }

        if (node is not YamlScalarNode result)
        {
            return false;
        }

        scalar = result;
        return true;
    }

    private static YamlException ConvertYamlException(YamlSerializationException exception)
    {
        var message = exception.Message;
        if (message.Contains("duplicate mapping key", StringComparison.OrdinalIgnoreCase))
        {
            var quoteStart = message.IndexOf('\'');
            var quoteEnd = quoteStart >= 0 ? message.IndexOf('\'', quoteStart + 1) : -1;
            if (quoteEnd > quoteStart)
            {
                message = $"Duplicate key '{message[(quoteStart + 1)..quoteEnd]}'.";
            }
        }

        var start = new Mark(
            0,
            exception.Line.GetValueOrDefault() + 1,
            exception.Column.GetValueOrDefault() + 1);
        var end = new Mark(
            0,
            exception.EndLine.GetValueOrDefault(exception.Line.GetValueOrDefault()) + 1,
            exception.EndColumn.GetValueOrDefault(exception.Column.GetValueOrDefault()) + 1);
        return new YamlException(start, end, message, exception);
    }

}
