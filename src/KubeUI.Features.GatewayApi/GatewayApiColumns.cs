using System.Collections;
using System.Text.Json;
using JsonPathLINQ;
using KubeUI.Features.Resources;
using KubeUI.Kubernetes;

namespace KubeUI.Features.GatewayApi;

/// <summary>
/// Column helpers for Gateway API custom resources. Values are read with compiled JSONPath
/// getters over the dynamic object, so no reflection or per-row API calls are involved.
/// </summary>
internal static class GatewayApiColumns
{
    public static Func<GenericKubernetesObject, object?> Getter(string path)
        => JsonPath.GetExpression<GenericKubernetesObject, object?>(path, addNullChecks: true).Compile();

    public static ResourceListColumn<GenericKubernetesObject, string> Text(string key, string name, string path)
    {
        var getter = Getter(path);
        return new ResourceListColumn<GenericKubernetesObject, string>()
        {
            Key = key,
            Name = name,
            Field = resource => FormatText(getter(resource)),
        };
    }

    public static ResourceListColumn<GenericKubernetesObject, int> Count(string key, string name, string path)
    {
        var getter = Getter(path);
        return new ResourceListColumn<GenericKubernetesObject, int>()
        {
            Key = key,
            Name = name,
            Field = resource => CountValue(getter(resource)),
        };
    }

    public static ResourceListColumn<GenericKubernetesObject, int> Sum(string key, string name, string path)
    {
        var getter = Getter(path);
        return new ResourceListColumn<GenericKubernetesObject, int>()
        {
            Key = key,
            Name = name,
            Field = resource => SumValue(getter(resource)),
        };
    }

    public static ResourceListColumn<GenericKubernetesObject, string> Condition(string key, string name, string conditionType)
    {
        var getter = Getter(".status.conditions");
        return new ResourceListColumn<GenericKubernetesObject, string>()
        {
            Key = key,
            Name = name,
            Field = resource => ConditionStatus(getter(resource), conditionType),
        };
    }

    private static string FormatText(object? value)
        => value switch
        {
            JsonElement element when element.ValueKind == JsonValueKind.Array
                => string.Join(", ", element.EnumerateArray().Select(item => FormatText(item)).Where(text => text.Length > 0)),
            JsonElement element => element.ToString() ?? string.Empty,
            string text => text,
            null => string.Empty,
            _ => value.ToString() ?? string.Empty,
        };

    private static int CountValue(object? value)
        => value switch
        {
            JsonElement element when element.ValueKind == JsonValueKind.Array => element.GetArrayLength(),
            ICollection collection => collection.Count,
            _ => 0,
        };

    private static int SumValue(object? value)
    {
        if (value is not JsonElement { ValueKind: JsonValueKind.Array } element)
        {
            return 0;
        }

        var total = 0;
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number))
            {
                total += number;
            }
        }

        return total;
    }

    private static string ConditionStatus(object? value, string conditionType)
    {
        if (value is not JsonElement { ValueKind: JsonValueKind.Array } element)
        {
            return string.Empty;
        }

        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("type", out var type)
                || !string.Equals(type.GetString(), conditionType, StringComparison.Ordinal))
            {
                continue;
            }

            return item.TryGetProperty("status", out var status) ? status.ToString() ?? string.Empty : string.Empty;
        }

        return string.Empty;
    }
}
