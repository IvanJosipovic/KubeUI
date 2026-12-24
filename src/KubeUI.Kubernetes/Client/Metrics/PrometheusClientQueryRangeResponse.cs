using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KubeUI.Kubernetes;

public sealed class PrometheusClientQueryRangeResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("errorType")]
    public string? ErrorType { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("data")]
    public DataObject Data { get; set; } = new();

    public sealed class DataObject
    {
        [JsonPropertyName("resultType")]
        public string ResultType { get; set; } = string.Empty;

        [JsonPropertyName("result")]
        public ResultObject[] Result { get; set; } = [];
    }

    public sealed class ResultObject
    {
        [JsonPropertyName("metric")]
        public IDictionary<string, string> Metric { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        [JsonPropertyName("values")]
        [JsonConverter(typeof(TupleConverter))]
        public IList<(DateTimeOffset Timestamp, double Value)> Values { get; set; } = [];
    }

    internal sealed class TupleConverter : JsonConverter<IList<(DateTimeOffset Timestamp, double Value)>>
    {
        public override IList<(DateTimeOffset Timestamp, double Value)> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var values = new List<(DateTimeOffset Timestamp, double Value)>();

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("Prometheus values payload must be an array.");
            }

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return values;
                }

                if (reader.TokenType != JsonTokenType.StartArray)
                {
                    throw new JsonException("Prometheus value entry must be an array.");
                }

                reader.Read();
                var timestamp = ReadTimestamp(ref reader);

                reader.Read();
                if (reader.TokenType is not JsonTokenType.String and not JsonTokenType.Null)
                {
                    throw new JsonException("Prometheus sample value must be a string or null.");
                }
                var rawValue = reader.GetString();

                reader.Read();
                if (reader.TokenType != JsonTokenType.EndArray)
                {
                    throw new JsonException("Prometheus value entry must contain exactly two items.");
                }

                var value = rawValue switch
                {
                    "+Inf" => double.PositiveInfinity,
                    "-Inf" => double.NegativeInfinity,
                    null => 0d,
                    _ when double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedValue) => parsedValue,
                    _ => throw new JsonException("Prometheus sample value is not a valid floating-point value."),
                };
                values.Add((timestamp, value));
            }

            throw new JsonException("Unexpected end of Prometheus values payload.");
        }

        public override void Write(Utf8JsonWriter writer, IList<(DateTimeOffset Timestamp, double Value)> value, JsonSerializerOptions options)
        {
            throw new NotSupportedException();
        }

        private static DateTimeOffset ReadTimestamp(ref Utf8JsonReader reader)
        {
            if (reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException("Prometheus value timestamp must be a number.");
            }

            if (reader.TryGetInt64(out var seconds))
            {
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
            }

            var milliseconds = checked((long)Math.Round(reader.GetDouble() * 1000, MidpointRounding.AwayFromZero));
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        }
    }
}
