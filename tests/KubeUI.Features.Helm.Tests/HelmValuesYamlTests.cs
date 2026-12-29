using System.Globalization;
using System.Text.Json;
using KubeUI.Features.Helm;
using KubeUI.Kubernetes.Serialization;
using Shouldly;
using YamlDotNet.Core;

namespace KubeUI.Features.Helm.Tests;

public sealed class HelmValuesYamlTests : IDisposable
{
    private readonly KubernetesTestYamlSerializer _yamlSerializer = new(jsonAllowReflection: true);

    public void Dispose() => _yamlSerializer.Dispose();

    [Fact]
    public void Values_roundtrip_preserves_nested_json_types_and_quoted_strings()
    {
        using var source = JsonDocument.Parse("""
            {"replicas":3,"enabled":true,"server":{"name":"true","number":"123","ports":[80,443],"unset":null},"ratio":1.25}
            """);
        var yaml = HelmValuesYaml.Serialize(source.RootElement, _yamlSerializer);
        var parsed = HelmValuesYaml.Parse(yaml, _yamlSerializer);

        parsed.GetProperty("replicas").GetInt32().ShouldBe(3);
        parsed.GetProperty("enabled").GetBoolean().ShouldBeTrue();
        parsed.GetProperty("ratio").GetDouble().ShouldBe(1.25);
        var server = parsed.GetProperty("server");
        server.GetProperty("name").GetString().ShouldBe("true");
        server.GetProperty("number").GetString().ShouldBe("123");
        server.GetProperty("ports").EnumerateArray().Select(item => item.GetInt32()).ShouldBe([80, 443]);
        server.GetProperty("unset").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void Values_resolve_anchors_and_merge_keys_with_explicit_overrides()
    {
        var parsed = HelmValuesYaml.Parse("""
            defaults: &defaults
              replicas: 2
              image: nginx
            server:
              <<: *defaults
              image: apache
            """, _yamlSerializer);

        var server = parsed.GetProperty("server");
        server.GetProperty("replicas").GetInt32().ShouldBe(2);
        server.GetProperty("image").GetString().ShouldBe("apache");
    }

    [Fact]
    public void Values_reject_duplicate_keys()
    {
        var exception = Should.Throw<YamlException>(() => HelmValuesYaml.Parse("""
            replicas: 1
            replicas: 2
            """, _yamlSerializer));

        exception.Message.ShouldContain("replicas");
    }

    [Fact]
    public void Values_reject_non_mapping_documents()
        => Should.Throw<YamlException>(() => HelmValuesYaml.Parse("- one\n- two", _yamlSerializer));

    [Fact]
    public void Blank_values_parse_as_empty_mapping()
    {
        var values = HelmValuesYaml.Parse(string.Empty, _yamlSerializer);
        values.ValueKind.ShouldBe(JsonValueKind.Object);
        values.EnumerateObject().ShouldBeEmpty();
    }

    [Fact]
    public void Values_parse_numbers_with_invariant_yaml_syntax()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var values = HelmValuesYaml.Parse("ratio: 1.25\n", _yamlSerializer);

            values.GetProperty("ratio").GetDouble().ShouldBe(1.25);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData("~")]
    [InlineData("Null")]
    [InlineData("NULL")]
    public void Values_parse_yaml_null_spellings(string yamlNull)
    {
        var values = HelmValuesYaml.Parse($"optional: {yamlNull}\n", _yamlSerializer);

        values.GetProperty("optional").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void Values_roundtrip_ambiguous_yaml_strings()
    {
        var values = JsonDocument.Parse("""{"tilde":"~","null":"Null","hex":"0xFF","boolean":"true","number":"1.25"}""");

        var yaml = HelmValuesYaml.Serialize(values.RootElement, _yamlSerializer);
        var parsed = HelmValuesYaml.Parse(yaml, _yamlSerializer);

        parsed.GetProperty("tilde").GetString().ShouldBe("~");
        parsed.GetProperty("null").GetString().ShouldBe("Null");
        parsed.GetProperty("hex").GetString().ShouldBe("0xFF");
        parsed.GetProperty("boolean").GetString().ShouldBe("true");
        parsed.GetProperty("number").GetString().ShouldBe("1.25");
    }
}
