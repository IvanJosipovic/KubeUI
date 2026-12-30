using System.Text.Json;
using KubeUI.Kubernetes.Serialization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace KubeUI.Features.Helm;

internal static class HelmValuesYaml
{
    public static string Serialize(JsonElement values, IKubernetesYamlSerializer serializer)
    {
        if (values.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Helm release values must be a JSON object.");
        }

        return serializer.Serialize(values);
    }

    public static JsonElement Parse(string yaml, IKubernetesYamlSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        if (string.IsNullOrWhiteSpace(yaml))
        {
            using var empty = JsonDocument.Parse("{}");
            return empty.RootElement.Clone();
        }

        // Load the document tree first so duplicate explicit keys are rejected on the raw structure. The
        // merging parser resolves `<<` keys before the deserializer's duplicate check runs, which would
        // report legitimate explicit overrides of merged keys as duplicates.
        var stream = new YamlStream();
        using (var reader = new StringReader(yaml))
        {
            stream.Load(reader);
        }

        var values = serializer.Deserialize<JsonElement>(yaml);
        if (values.ValueKind != JsonValueKind.Object)
        {
            throw new YamlException(HelmLanguageManager.Instance.HelmReleaseEditorView_ValuesMustBeObject.CurrentValue()!);
        }

        return values.Clone();
    }
}
