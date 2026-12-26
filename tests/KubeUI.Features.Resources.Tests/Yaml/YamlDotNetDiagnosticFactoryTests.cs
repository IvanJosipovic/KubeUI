using System.Text.Json;
using KubeUI.Features.Resources.Yaml;
using Shouldly;

namespace KubeUI.Features.Resources.Tests.Yaml;

public sealed class YamlDotNetDiagnosticFactoryTests
{
    [Fact]
    public void Create_maps_a_json_error_path_through_yaml_mappings_and_sequences()
    {
        const string yaml = """
            apiVersion: v1
            kind: Pod
            spec:
              containers:
                - name: app
                  image: 17
            """;
        JsonException exception = new(
            "Invalid value",
            "$.spec.containers[0].image",
            lineNumber: null,
            bytePositionInLine: null);

        var diagnostic = YamlDotNetDiagnosticFactory.Create(yaml, exception).ShouldHaveSingleItem();

        diagnostic.StartLine.ShouldBe(6);
        diagnostic.Message.ShouldBe("Value for image is not in the correct format.");
        diagnostic.Severity.ShouldBe(YamlDiagnosticSeverity.Error);
    }

    [Fact]
    public void Create_falls_back_to_the_document_start_for_an_incomplete_json_path()
    {
        JsonException exception = new(
            "Invalid value",
            "$.spec.",
            lineNumber: null,
            bytePositionInLine: null);

        var diagnostic = YamlDotNetDiagnosticFactory.Create("spec: value", exception).ShouldHaveSingleItem();

        diagnostic.StartLine.ShouldBe(1);
        diagnostic.StartColumn.ShouldBe(1);
        diagnostic.Severity.ShouldBe(YamlDiagnosticSeverity.Error);
    }
}
