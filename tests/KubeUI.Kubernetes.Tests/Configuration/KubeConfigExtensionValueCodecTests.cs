using System.Text.Json;
using KubeUI.Kubernetes.Serialization;
using Shouldly;

namespace KubeUI.Kubernetes.Tests.Configuration;

public sealed class KubeConfigExtensionValueCodecTests
{
    [Fact]
    public void SerializeToElement_writes_supported_scalar_values()
    {
        KubeConfigExtensionValueCodec.SerializeToElement(null).ValueKind.ShouldBe(JsonValueKind.Null);
        KubeConfigExtensionValueCodec.SerializeToElement("text").GetString().ShouldBe("text");
        KubeConfigExtensionValueCodec.SerializeToElement(true).GetBoolean().ShouldBeTrue();
        KubeConfigExtensionValueCodec.SerializeToElement((byte)2).GetByte().ShouldBe((byte)2);
        KubeConfigExtensionValueCodec.SerializeToElement((short)3).GetInt16().ShouldBe((short)3);
        KubeConfigExtensionValueCodec.SerializeToElement(4).GetInt32().ShouldBe(4);
        KubeConfigExtensionValueCodec.SerializeToElement(5L).GetInt64().ShouldBe(5L);
        KubeConfigExtensionValueCodec.SerializeToElement(6.5f).GetSingle().ShouldBe(6.5f);
        KubeConfigExtensionValueCodec.SerializeToElement(7.5d).GetDouble().ShouldBe(7.5d);
        KubeConfigExtensionValueCodec.SerializeToElement(8.5m).GetDecimal().ShouldBe(8.5m);
    }

    [Fact]
    public void SerializeToElement_writes_json_elements_and_nested_collections()
    {
        using var document = JsonDocument.Parse("{\"raw\":true}");
        var value = new Dictionary<string, object?>
        {
            ["element"] = document.RootElement,
            ["sequence"] = new object?[] { "item", null, 9 },
        };

        var result = KubeConfigExtensionValueCodec.SerializeToElement(value);

        result.GetProperty("element").GetProperty("raw").GetBoolean().ShouldBeTrue();
        result.GetProperty("sequence")[0].GetString().ShouldBe("item");
        result.GetProperty("sequence")[1].ValueKind.ShouldBe(JsonValueKind.Null);
        result.GetProperty("sequence")[2].GetInt32().ShouldBe(9);
    }

    [Fact]
    public void SerializeToElement_uses_an_empty_property_name_when_a_dictionary_key_has_no_text()
    {
        var value = new Dictionary<object, object?> { [new KeyWithoutText()] = "value" };

        var result = KubeConfigExtensionValueCodec.SerializeToElement(value);

        result.GetProperty(string.Empty).GetString().ShouldBe("value");
    }

    [Fact]
    public void SerializeToElement_rejects_unsupported_values()
    {
        Should.Throw<JsonException>(() => KubeConfigExtensionValueCodec.SerializeToElement(DateTime.UnixEpoch));
    }

    [Fact]
    public void Read_converts_json_scalars_and_nested_collections()
    {
        using var document = JsonDocument.Parse("{\"text\":\"value\",\"integer\":7,\"decimal\":1.5,\"true\":true,\"false\":false,\"null\":null,\"array\":[\"item\",2]}");

        var result = KubeConfigExtensionValueCodec.Read(document.RootElement)
            .ShouldBeOfType<Dictionary<object, object>>();

        result["text"].ShouldBe("value");
        result["integer"].ShouldBe(7L);
        result["decimal"].ShouldBe(1.5d);
        result["true"].ShouldBe(true);
        result["false"].ShouldBe(false);
        result["null"].ShouldBeNull();
        result["array"].ShouldBeOfType<List<object>>().ShouldBe(new object[] { "item", 2L });
    }

    [Fact]
    public void Read_returns_null_for_undefined_json_elements()
    {
        KubeConfigExtensionValueCodec.Read(default).ShouldBeNull();
    }

    private sealed class KeyWithoutText
    {
        public override string? ToString() => null;
    }
}
