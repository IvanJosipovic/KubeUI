using KubeUI.App.Options;
using Shouldly;

namespace KubeUI.App.Tests.App.Services;

public sealed class SettingsPersistenceLoaderTests
{
    [Fact]
    public void load_reads_settings_from_file()
    {
        var path = CreateSettingsFile("{\"Settings\":{\"LoggingEnabled\":true,\"TelemetryEnabled\":false}}");

        try
        {
            var result = SettingsPersistenceLoader.Load(path);

            result.Settings.LoggingEnabled.ShouldBeTrue();
            result.Settings.TelemetryEnabled.ShouldBeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void load_reads_preview_feature_flags_from_file()
    {
        // A legacy "Helm" value is intentionally present: removed flags must load without error.
        var path = CreateSettingsFile(
            "{\"Settings\":{\"PreviewFeatures\":{\"Helm\":true,\"Hubble\":false,\"DisableJsonSerializationReflection\":true,\"DisableYamlSerializationReflection\":false}}}");

        try
        {
            var result = SettingsPersistenceLoader.Load(path);

            result.Settings.PreviewFeatures.Hubble.ShouldBeFalse();
            result.Settings.PreviewFeatures.DisableJsonSerializationReflection.ShouldBeTrue();
            result.Settings.PreviewFeatures.DisableYamlSerializationReflection.ShouldBeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void save_uses_preview_features_json_key()
    {
        var settings = new SettingsPersistenceData();
        settings.Settings.PreviewFeatures.Hubble = true;

        var json = System.Text.Json.JsonSerializer.Serialize(
            settings,
            SettingsPersistenceSourceGenerationContext.Default.SettingsPersistenceData);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var savedSettings = document.RootElement.GetProperty("Settings");

        savedSettings.GetProperty("PreviewFeatures").GetProperty("Hubble").GetBoolean().ShouldBeTrue();
        savedSettings.TryGetProperty("Features", out _).ShouldBeFalse();
    }

    [Fact]
    public void save_omits_null_settings_properties()
    {
        var settings = new SettingsPersistenceData
        {
            Settings = new Settings { SelectedAgentId = null },
        };

        var json = System.Text.Json.JsonSerializer.Serialize(
            settings,
            SettingsPersistenceSourceGenerationContext.Default.SettingsPersistenceData);
        using var document = System.Text.Json.JsonDocument.Parse(json);

        document.RootElement
            .GetProperty("Settings")
            .TryGetProperty("SelectedAgentId", out _)
            .ShouldBeFalse();
    }

    [Fact]
    public void load_defaults_preview_feature_flags_to_disabled_when_settings_omit_them()
    {
        var path = CreateSettingsFile("{\"Settings\":{\"LoggingEnabled\":true}}");

        try
        {
            var result = SettingsPersistenceLoader.Load(path);

            result.Settings.PreviewFeatures.Hubble.ShouldBeFalse();
            result.Settings.PreviewFeatures.DisableJsonSerializationReflection.ShouldBeFalse();
            result.Settings.PreviewFeatures.DisableYamlSerializationReflection.ShouldBeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void load_returns_defaults_when_file_is_missing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"kubeui-settings-{Guid.NewGuid():N}.json");

        var result = SettingsPersistenceLoader.Load(path);

        result.Settings.TelemetryEnabled.ShouldBeTrue();
        result.Settings.LoggingEnabled.ShouldBeFalse();
        result.Settings.PreviewFeatures.Hubble.ShouldBeFalse();
        result.Settings.PreviewFeatures.DisableJsonSerializationReflection.ShouldBeFalse();
        result.Settings.PreviewFeatures.DisableYamlSerializationReflection.ShouldBeFalse();
    }

    [Fact]
    public void load_returns_defaults_when_file_is_invalid()
    {
        var path = CreateSettingsFile("not-json");

        try
        {
            var result = SettingsPersistenceLoader.Load(path);

            result.Settings.TelemetryEnabled.ShouldBeTrue();
            result.Settings.LoggingEnabled.ShouldBeFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void load_restricts_settings_file_permissions_on_unix()
    {
        if (OperatingSystem.IsWindows())
            return;
        var path = CreateSettingsFile("{}");

        try
        {
            _ = SettingsPersistenceLoader.Load(path);

            File.GetUnixFileMode(path).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string CreateSettingsFile(string contents)
    {
        var path = Path.Combine(Path.GetTempPath(), $"kubeui-settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, contents);
        return path;
    }
}
