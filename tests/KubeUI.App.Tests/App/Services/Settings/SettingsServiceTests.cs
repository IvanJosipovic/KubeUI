using KubeUI.App.Options;
using KubeUI.App.Services.Settings;
using KubeUI.Features.AI.Mcp;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;
using AppSettings = KubeUI.App.Options.Settings;

namespace KubeUI.App.Tests.App.Services;

public sealed class SettingsServiceTests
{
    [Fact]
    public void changing_nested_preview_feature_flag_saves_settings()
    {
        var settings = new AppSettings();
        var service = CreateService(settings);
        _ = service.Settings;

        settings.PreviewFeatures.Hubble = true;

        service.SaveCount.ShouldBe(1);
    }

    [Fact]
    public void changing_nested_source_generation_flags_saves_settings()
    {
        var settings = new AppSettings();
        var service = CreateService(settings);
        _ = service.Settings;

        settings.PreviewFeatures.DisableJsonSerializationReflection = true;
        settings.PreviewFeatures.DisableYamlSerializationReflection = true;

        service.SaveCount.ShouldBe(2);
    }

    [Fact]
    public void replacing_preview_features_hooks_the_new_instance()
    {
        var settings = new AppSettings();
        var service = CreateService(settings);
        _ = service.Settings;
        var original = settings.PreviewFeatures;
        var replacement = new FeatureSettings();

        settings.PreviewFeatures = replacement;
        replacement.Hubble = true;
        original.DisableJsonSerializationReflection = true;

        service.SaveCount.ShouldBe(2);
    }

    [Fact]
    public void replacing_settings_hooks_the_new_feature_instance()
    {
        var originalSettings = new AppSettings();
        var service = CreateService(originalSettings);
        _ = service.Settings;
        var replacementSettings = new AppSettings();

        service.Settings = replacementSettings;
        replacementSettings.PreviewFeatures.DisableYamlSerializationReflection = true;
        originalSettings.PreviewFeatures.Hubble = true;

        service.SaveCount.ShouldBe(2);
    }

    [Fact]
    public void explicit_null_settings_and_appearance_fall_back_to_defaults()
    {
        var persistence = new Mock<ISettingsPersistence>();
        persistence.Setup(value => value.Load())
            .Returns(() => new SettingsPersistenceData { Settings = null!, Appearance = null! });
        var service = new RecordingSettingsService(persistence.Object);

        service.Settings.ShouldNotBeNull();
        service.Appearance.ShouldNotBeNull();
    }

    [Fact]
    public void settings_service_uses_default_preview_features_when_persisted_value_is_null()
    {
        var service = CreateService(new AppSettings { PreviewFeatures = null! });

        service.Settings.PreviewFeatures.ShouldNotBeNull();
        service.Settings.PreviewFeatures.Hubble.ShouldBeFalse();
    }

    [Fact]
    public void settings_loader_clamps_invalid_appearance_font_sizes()
    {
        var appearance = new AppearanceSettings
        {
            FontSize = 0,
            ConsoleFontSize = -1,
        };
        var service = CreateService(new AppSettings(), appearance);

        service.Appearance.FontSize.ShouldBe(8m);
        service.Appearance.ConsoleFontSize.ShouldBe(8m);
    }

    [Fact]
    public void malformed_persisted_mcp_grants_are_removed_instead_of_becoming_all_cluster_grants()
    {
        var settings = new AppSettings
        {
            McpExternalClientGrants =
            [
                new McpExternalClientGrant(
                    "invalid",
                    "broken grant",
                    new string('0', 64),
                    DateTimeOffset.UtcNow,
                    null!),
            ],
        };
        var service = CreateService(settings);

        service.Settings.McpExternalClientGrants.ShouldBeEmpty();
    }

    private static RecordingSettingsService CreateService(AppSettings settings, AppearanceSettings? appearance = null)
    {
        var persistence = new Mock<ISettingsPersistence>();
        persistence
            .Setup(value => value.Load())
            .Returns(() => new SettingsPersistenceData { Settings = settings, Appearance = appearance ?? new() });
        return new RecordingSettingsService(persistence.Object);
    }

    private sealed class RecordingSettingsService : SettingsService
    {
        public RecordingSettingsService(ISettingsPersistence persistence)
            : base(NullLogger<SettingsService>.Instance, persistence)
        {
        }

        public int SaveCount { get; private set; }

        public override void SaveSettings()
        {
            SaveCount++;
        }
    }
}
