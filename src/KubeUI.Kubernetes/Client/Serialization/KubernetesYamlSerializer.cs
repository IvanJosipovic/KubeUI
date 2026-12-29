using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using k8s.KubeConfigModels;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.ObjectFactories;
using YamlDotNet.Serialization.TypeInspectors;
using YamlDotNet.Serialization.TypeResolvers;
using YamlDotNet.System.Text.Json;

namespace KubeUI.Kubernetes.Serialization;

internal sealed class KubernetesYamlSerializer : IKubernetesYamlSerializer, IDisposable
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly JsonSerializerOptions _strictJsonOptions;
    private readonly ThreadLocal<IDeserializer> _deserializer;
    private readonly ThreadLocal<IValueSerializer> _serializer;

    public KubernetesYamlSerializer(JsonSerializerOptions jsonOptions)
    {
        ArgumentNullException.ThrowIfNull(jsonOptions);
        _jsonOptions = jsonOptions;
        _strictJsonOptions = new JsonSerializerOptions(jsonOptions)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        _deserializer = new(CreateDeserializer);
        _serializer = new(CreateSerializer);
    }

    public string Serialize(object value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var writer = new StringWriter();
        Serialize(value, writer);
        return writer.ToString();
    }

    public void Serialize(object value, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(writer);

        JsonElement json;
        JsonTypeInfo typeInfo;
        try
        {
            (json, typeInfo) = SerializeToElement(value);
        }
        catch (JsonException exception)
        {
            throw new YamlException($"Invalid YAML representation for {value.GetType().Name}: {exception.Message}", exception);
        }

        json = SortJsonElement(json, typeInfo);
        IEmitter emitter = new JsonElementDoubleQuotingEmitter(new Emitter(writer));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart());
        var currentCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            _serializer.Value!.SerializeValue(emitter, json, typeof(JsonElement));
        }
        finally
        {
            CultureInfo.CurrentCulture = currentCulture;
        }

        emitter.Emit(new DocumentEnd(true));
        emitter.Emit(new StreamEnd());
    }

    public T Deserialize<T>(string yaml, bool strict = false)
    {
        ValidateDuplicateKeys(yaml, strict);
        using var reader = new StringReader(yaml);
        try
        {
            return Deserialize<T>(new Parser(reader), strict, validateParserDuplicates: false);
        }
        catch (YamlException exception) when (exception.InnerException is JsonException)
        {
            throw AnnotateJsonException(yaml, exception);
        }
    }

    public object? Deserialize(string yaml, Type type, bool strict = false)
    {
        ValidateDuplicateKeys(yaml, strict);
        using var reader = new StringReader(yaml);
        try
        {
            return Deserialize(new Parser(reader), type, strict, validateParserDuplicates: false);
        }
        catch (YamlException exception) when (exception.InnerException is JsonException)
        {
            throw AnnotateJsonException(yaml, exception);
        }
    }

    public object? Deserialize(IParser parser, Type type, bool strict = false) =>
        Deserialize(parser, type, strict, validateParserDuplicates: strict);

    private object? Deserialize(IParser parser, Type type, bool strict, bool validateParserDuplicates)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(type);

        var checkedParser = validateParserDuplicates ? new DuplicateCheckingParser(parser) : parser;
        var json = DeserializeToJsonElement(new MergingParser(checkedParser));
        return Deserialize(json, type, strict);
    }

    public T Deserialize<T>(IParser parser, bool strict = false) =>
        Deserialize<T>(parser, strict, validateParserDuplicates: strict);

    private T Deserialize<T>(IParser parser, bool strict, bool validateParserDuplicates)
    {
        ArgumentNullException.ThrowIfNull(parser);

        var checkedParser = validateParserDuplicates ? new DuplicateCheckingParser(parser) : parser;
        var json = DeserializeToJsonElement(new MergingParser(checkedParser));
        return (T)(Deserialize(json, typeof(T), strict)
            ?? throw new YamlException($"YAML representation for {typeof(T).Name} produced null."))!;
    }

    public List<object> LoadAllFromString(string yaml, Func<string, Type> resolveType, bool strict = false)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentNullException.ThrowIfNull(resolveType);
        ValidateDuplicateKeys(yaml, strict);

        using var reader = new StringReader(yaml);
        var parser = new MergingParser(new Parser(reader));
        parser.Consume<StreamStart>();

        List<object> resources = [];
        while (parser.Accept<DocumentStart>(out _))
        {
            var json = DeserializeToJsonElement(parser);
            if (json.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || json.ValueKind == JsonValueKind.String && string.IsNullOrEmpty(json.GetString()))
            {
                continue;
            }

            if (json.ValueKind != JsonValueKind.Object)
            {
                throw new YamlException("A Kubernetes document must be a mapping.");
            }

            if (!json.TryGetProperty("apiVersion", out var apiVersionElement)
                || apiVersionElement.ValueKind != JsonValueKind.String
                || !json.TryGetProperty("kind", out var kindElement)
                || kindElement.ValueKind != JsonValueKind.String)
            {
                throw new YamlException("A Kubernetes document must include apiVersion and kind.");
            }

            var type = resolveType($"{apiVersionElement.GetString()}/{kindElement.GetString()}");
            try
            {
                var resource = Deserialize(json, type, strict)
                    ?? throw new YamlException($"YAML document for {apiVersionElement.GetString()}/{kindElement.GetString()} produced null.");
                resources.Add(resource);
            }
            catch (YamlException exception) when (exception.InnerException is JsonException)
            {
                throw AnnotateJsonException(yaml, exception);
            }
        }

        return resources;
    }

    public void Dispose()
    {
        _deserializer.Dispose();
        _serializer.Dispose();
    }

    private object? Deserialize(JsonElement json, Type type, bool strict)
    {
        try
        {
            if (type == typeof(K8SConfiguration))
            {
                return json.Deserialize((JsonTypeInfo<KubeConfigJsonModel>)GetJsonTypeInfo(typeof(KubeConfigJsonModel), strict))
                    ?.ToKubeConfig();
            }

            if (type == typeof(NamedExtension))
            {
                return json.Deserialize((JsonTypeInfo<NamedExtensionJsonModel>)GetJsonTypeInfo(typeof(NamedExtensionJsonModel), strict))
                    ?.ToNamedExtension();
            }

            return json.Deserialize(GetJsonTypeInfo(type, strict));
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

    private (JsonElement Json, JsonTypeInfo TypeInfo) SerializeToElement(object value)
    {
        if (value is K8SConfiguration config)
        {
            var typeInfo = (JsonTypeInfo<KubeConfigJsonModel>)GetJsonTypeInfo(typeof(KubeConfigJsonModel), strict: false);
            return (JsonSerializer.SerializeToElement(
                KubeConfigJsonModel.From(config),
                typeInfo), typeInfo);
        }

        if (value is NamedExtension extension)
        {
            var typeInfo = (JsonTypeInfo<NamedExtensionJsonModel>)GetJsonTypeInfo(typeof(NamedExtensionJsonModel), strict: false);
            return (JsonSerializer.SerializeToElement(
                NamedExtensionJsonModel.From(extension),
                typeInfo), typeInfo);
        }

        var rootTypeInfo = GetJsonTypeInfo(value.GetType(), strict: false);
        return (JsonSerializer.SerializeToElement(value, rootTypeInfo), rootTypeInfo);
    }

    private JsonElement SortJsonElement(JsonElement value, JsonTypeInfo typeInfo)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteSortedJson(writer, value, typeInfo);
        }

        return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
    }

    private void WriteSortedJson(Utf8JsonWriter writer, JsonElement value, JsonTypeInfo? typeInfo)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var properties = value.EnumerateObject().ToArray();
                if (typeInfo?.Kind == JsonTypeInfoKind.Object)
                {
                    properties = properties
                        .OrderBy(property => property.Name, StringComparer.Ordinal)
                        .ToArray();
                }

                foreach (var property in properties)
                {
                    writer.WritePropertyName(property.Name);
                    var propertyInfo = typeInfo?.Properties.FirstOrDefault(
                        candidate => string.Equals(candidate.Name, property.Name, StringComparison.Ordinal));
                    var propertyTypeInfo = propertyInfo is null
                        ? null
                        : GetJsonTypeInfo(propertyInfo.PropertyType, strict: false);
                    WriteSortedJson(writer, property.Value, propertyTypeInfo);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                {
                    var elementTypeInfo = typeInfo?.ElementType is null
                        ? null
                        : GetJsonTypeInfo(typeInfo.ElementType, strict: false);
                    WriteSortedJson(writer, item, elementTypeInfo);
                }

                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }

    private JsonTypeInfo GetJsonTypeInfo(Type type, bool strict) =>
        GetJsonOptions(strict).GetTypeInfo(type)
        ?? throw new NotSupportedException($"JSON metadata is not available for YAML type {type.FullName}.");

    private JsonSerializerOptions GetJsonOptions(bool strict) => strict ? _strictJsonOptions : _jsonOptions;

    private JsonElement DeserializeToJsonElement(IParser parser)
    {
        var currentCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return _deserializer.Value!.Deserialize<JsonElement>(new JsonScalarNormalizingParser(parser));
        }
        finally
        {
            CultureInfo.CurrentCulture = currentCulture;
        }
    }

    private static void ValidateDuplicateKeys(string yaml, bool strict)
    {
        if (!strict)
        {
            return;
        }

        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        try
        {
            stream.Load(reader);
        }
        catch (YamlException exception) when (exception.Message.StartsWith("Duplicate key ", StringComparison.Ordinal))
        {
            var key = exception.Message["Duplicate key ".Length..].Trim();
            throw new YamlException($"Duplicate key '{key}'.", exception);
        }
    }

    private static YamlException AnnotateJsonException(string yaml, YamlException exception)
    {
        if (exception.InnerException is not JsonException jsonException
            || !TryFindScalar(yaml, jsonException.Path, out var scalar))
        {
            return exception;
        }

        return new YamlException(scalar.Start, scalar.End, exception.Message, exception);
    }

    private static bool TryFindScalar(string yaml, string? path, out YamlScalarNode scalar)
    {
        scalar = default!;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        stream.Load(reader);
        if (stream.Documents.Count != 1)
        {
            return false;
        }

        var node = stream.Documents[0].RootNode;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries).Skip(1))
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

    private static IDeserializer CreateDeserializer() =>
        new StaticDeserializerBuilder(new JsonElementYamlStaticContext())
            .AddSystemTextJson()
            .WithAttemptingUnquotedStringTypeDeserialization()
            .Build();

    private static IValueSerializer CreateSerializer() =>
        new StaticSerializerBuilder(new JsonElementYamlStaticContext())
            .AddSystemTextJson(ignoreOrder: true)
            .DisableAliases()
            .WithEventEmitter(emitter => new FloatEmitter(emitter))
            .BuildValueSerializer();

    private sealed class JsonElementYamlStaticContext : StaticContext
    {
        private static readonly StaticObjectFactory s_factory = new JsonElementObjectFactory();
        private static readonly ITypeInspector s_typeInspector = new JsonElementTypeInspector();

        public override bool IsKnownType(Type type) => type == typeof(JsonElement);

        public override ITypeResolver GetTypeResolver() => new StaticTypeResolver();

        public override StaticObjectFactory GetFactory() => s_factory;

        public override ITypeInspector GetTypeInspector() => s_typeInspector;
    }

    private sealed class JsonElementObjectFactory : StaticObjectFactory
    {
        public override object Create(Type type) =>
            throw new NotSupportedException($"JsonElement YAML static context cannot create {type.FullName}.");

        public override Array CreateArray(Type type, int count) =>
            throw new NotSupportedException($"JsonElement YAML static context cannot create {type.FullName} arrays.");

        public override bool IsDictionary(Type type) => false;

        public override bool IsArray(Type type) => false;

        public override bool IsList(Type type) => false;

        public override Type GetKeyType(Type type) => typeof(object);

        public override Type GetValueType(Type type) => typeof(object);

        public override void ExecuteOnDeserializing(object value)
        {
        }

        public override void ExecuteOnDeserialized(object value)
        {
        }

        public override void ExecuteOnSerializing(object value)
        {
        }

        public override void ExecuteOnSerialized(object value)
        {
        }
    }

    private sealed class JsonElementTypeInspector : TypeInspectorSkeleton
    {
        public override string GetEnumName(Type enumType, string name) => name;

        public override string GetEnumValue(object enumValue) => enumValue.ToString()!;

        public override IEnumerable<IPropertyDescriptor> GetProperties(Type type, object? container) => [];

        public override bool HasParseMethod(Type type) => false;

        public override object Parse(string value, Type expectedType) =>
            throw new NotSupportedException($"JsonElement YAML static context cannot parse {expectedType.FullName}.");
    }

    private sealed class JsonElementDoubleQuotingEmitter(IEmitter inner) : IEmitter
    {
        public void Emit(ParsingEvent @event)
        {
            if (@event is Scalar scalar
                && (scalar.Style == ScalarStyle.SingleQuoted || IsAmbiguousPlainString(scalar)))
            {
                inner.Emit(new Scalar(
                    scalar.Anchor,
                    scalar.Tag,
                    scalar.Value,
                    ScalarStyle.DoubleQuoted,
                    scalar.IsPlainImplicit,
                    scalar.IsQuotedImplicit,
                    scalar.Start,
                    scalar.End,
                    scalar.IsCanonical));
                return;
            }

            inner.Emit(@event);
        }

        private static bool IsAmbiguousPlainString(Scalar scalar) =>
            scalar.Value is "~" or "Null" or "NULL"
                || scalar.Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                || scalar.Value.StartsWith("0o", StringComparison.OrdinalIgnoreCase)
                || scalar.Value.StartsWith("0b", StringComparison.OrdinalIgnoreCase)
                || scalar.Value.Equals(".inf", StringComparison.OrdinalIgnoreCase)
                || scalar.Value.Equals(".nan", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class JsonScalarNormalizingParser(IParser inner) : IParser
    {
        public ParsingEvent? Current { get; private set; } = inner.Current;

        public bool MoveNext()
        {
            if (!inner.MoveNext())
            {
                Current = null;
                return false;
            }

            Current = inner.Current is Scalar
            {
                Style: ScalarStyle.Plain,
                Value: "~" or "null" or "Null" or "NULL",
            } scalar
                ? new Scalar(
                    scalar.Anchor,
                    scalar.Tag,
                    "null",
                    scalar.Style,
                    scalar.IsPlainImplicit,
                    scalar.IsQuotedImplicit,
                    scalar.Start,
                    scalar.End,
                    scalar.IsCanonical)
                : inner.Current;
            return true;
        }
    }

    private sealed class DuplicateCheckingParser(IParser inner) : IParser
    {
        private readonly Stack<Container> _containers = [];

        public ParsingEvent? Current { get; private set; } = inner.Current;

        public bool MoveNext()
        {
            if (!inner.MoveNext())
            {
                Current = null;
                return false;
            }

            Current = inner.Current;
            switch (Current)
            {
                case MappingStart:
                    _containers.Push(new Container(isMapping: true));
                    break;
                case SequenceStart:
                    _containers.Push(new Container(isMapping: false));
                    break;
                case MappingEnd:
                case SequenceEnd:
                    _containers.Pop();
                    CompleteParentValue();
                    break;
                case Scalar scalar:
                    if (_containers.TryPeek(out var mapping) && mapping.IsMapping)
                    {
                        if (mapping.ExpectingKey)
                        {
                            if (!mapping.Keys.Add(scalar.Value))
                            {
                                throw new YamlException(scalar.Start, scalar.End, $"Duplicate key '{scalar.Value}'.");
                            }

                            mapping.ExpectingKey = false;
                        }
                        else
                        {
                            CompleteParentValue();
                        }
                    }

                    break;
                case AnchorAlias:
                    CompleteParentValue();
                    break;
            }

            return true;
        }

        private void CompleteParentValue()
        {
            if (_containers.TryPeek(out var parent) && parent.IsMapping)
            {
                parent.ExpectingKey = true;
            }
        }

        private sealed class Container(bool isMapping)
        {
            public bool IsMapping { get; } = isMapping;

            public bool ExpectingKey { get; set; } = isMapping;

            public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);
        }
    }
}
