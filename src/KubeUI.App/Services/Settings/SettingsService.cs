using KubeUI.App.Options;
using KubeUI.App.Styles;
using KubeUI.Features.AI.Mcp;
using KubeUI.Features.Clusters.Settings;
using KubeUI.Features.Clusters.Workspace;
using KubeUI.Features.Resources.Settings;
using KubeUI.Kubernetes;
using AppAppearanceSettings = KubeUI.App.Options.AppearanceSettings;
using AppSettings = KubeUI.App.Options.Settings;

namespace KubeUI.App.Services.Settings;

public class SettingsService : ObservableObject, ISettingsService, IClusterSettingsStore, IClusterPreferenceStore, IResourceAppearanceSettings
{
    private readonly ILogger<SettingsService> _logger;
    private readonly ISettingsPersistence _persistence;
    private AppSettings? _settings;
    private AppSettings? _hookedSettings;
    private FeatureSettings? _hookedFeatures;
    private AppAppearanceSettings? _appearance;

    public AppSettings Settings
    {
        get
        {
            if (_settings is not null)
            {
                return _settings;
            }

            _settings = _persistence.Load().Settings ?? new AppSettings();
            HookSettings(_settings);
            return _settings;
        }
        set
        {
            _settings = value;
            HookSettings(_settings);
            SaveSettings();
            OnPropertyChanged(nameof(Settings));
        }
    }

    public AppAppearanceSettings Appearance
    {
        get
        {
            if (_appearance is not null)
            {
                return _appearance;
            }

            _appearance = _persistence.Load().Appearance ?? new AppAppearanceSettings();
            NormalizeAppearance(_appearance);
            HookAppearance(_appearance);
            return _appearance;
        }
        set
        {
            NormalizeAppearance(value);
            if (_appearance is not null)
            {
                _appearance.PropertyChanged -= Appearance_PropertyChanged;
            }

            _appearance = value;
            HookAppearance(_appearance);
            SaveSettings();
            OnPropertyChanged(nameof(Appearance));
        }
    }

    public SettingsService(ILogger<SettingsService> logger, ISettingsPersistence persistence)
    {
        _logger = logger;
        _persistence = persistence;
    }

    public IClusterSettingsStore Clusters => this;

    public ObservableCollection<string> KubeConfigs => Settings.KubeConfigs;

    public ClusterSettings GetClusterSettings(IClusterRuntime cluster) => Settings.GetClusterSettings(cluster);

    public ClusterSettings? FindClusterSettings(IClusterRuntime cluster) => Settings.FindClusterSettings(cluster);

    IReadOnlyCollection<string> IClusterSettingsStore.KubeConfigPaths => Settings.KubeConfigs;

    bool IClusterSettingsStore.KubeConfigAutoDiscoveryEnabled
    {
        get => Settings.KubeConfigAutoDiscoveryEnabled;
        set => Settings.KubeConfigAutoDiscoveryEnabled = value;
    }

    public void AddKubeConfigPath(string path)
    {
        Settings.AddKubeConfig(path);
    }

    public void RemoveKubeConfigPath(string path)
    {
        Settings.RemoveKubeConfig(path);
    }

    public IReadOnlyCollection<string> GetClusterNamespaces(IClusterRuntime cluster)
    {
        return Settings.GetClusterSettings(cluster).Namespaces ?? [];
    }

    public ClusterMetricsSettings GetClusterMetricsSettings(IClusterRuntime cluster)
    {
        return Settings.GetClusterSettings(cluster).MetricsSettings;
    }

    public virtual void SaveSettings()
    {
        _ = TrySaveSettings();
    }

    public virtual bool TrySaveSettings()
    {
        var saved = _persistence.Save(new SettingsPersistenceData
        {
            Settings = Settings,
            Appearance = Appearance,
        });

        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySettings();
        }
        else
        {
            Dispatcher.UIThread.Post(ApplySettings);
        }
        return saved;
    }

    public void AdjustConsoleFontSize(int change)
    {
        Appearance.ConsoleFontSize = Math.Clamp(
            Appearance.ConsoleFontSize + change,
            AppAppearanceSettings.MinimumFontSize,
            AppAppearanceSettings.MaximumFontSize);
    }

    public virtual void ApplySettings()
    {
        if (Application.Current is { } application)
        {
            switch (Appearance.Theme)
            {
                case LocalThemeVariant.Default:
                    application.RequestedThemeVariant = ThemeVariant.Default;
                    break;
                case LocalThemeVariant.Dark:
                    application.RequestedThemeVariant = ThemeVariant.Dark;
                    break;
                case LocalThemeVariant.Light:
                    application.RequestedThemeVariant = ThemeVariant.Light;
                    break;
            }
        }

        if (Application.Current is not null)
        {
            var appFontSize = Convert.ToDouble(Appearance.FontSize);
            Application.Current.Resources[Typography.AppFontSizeResourceKey] = appFontSize;
            Application.Current.Resources[Typography.DockFontSizeResourceKey] = appFontSize;
            Application.Current.Resources[Typography.CodeFontSizeResourceKey] = Convert.ToDouble(Appearance.ConsoleFontSize);
        }

        App.TopLevel?.FontSize = Convert.ToDouble(Appearance.FontSize);
    }

    private void HookSettings(AppSettings settings)
    {
        settings.PreviewFeatures ??= new();
        ValidateMcpGrants(settings);

        if (_hookedSettings is not null)
        {
            _hookedSettings.PropertyChanged -= Settings_PropertyChanged;
        }

        _hookedSettings = settings;
        settings.PropertyChanged += Settings_PropertyChanged;
        HookFeatures(settings.PreviewFeatures);
    }

    private void ValidateMcpGrants(AppSettings settings)
    {
        if (settings.McpExternalClientGrants is null)
        {
            _logger.LogWarning("Replacing a null persisted MCP grant collection with an empty collection.");
            settings.McpExternalClientGrants = [];
        }
        else
        {
            var invalidGrants = settings.McpExternalClientGrants
                .Select((grant, index) => (grant, index))
                .Where(entry => !IsValidGrant(entry.grant))
                .Select(entry => entry.index)
                .ToArray();

            foreach (var index in invalidGrants.Reverse())
            {
                settings.McpExternalClientGrants.RemoveAt(index);
            }

            if (invalidGrants.Length > 0)
            {
                _logger.LogWarning("Discarded {GrantCount} invalid persisted MCP client grant(s).", invalidGrants.Length);
            }
        }
    }

    private static bool IsValidGrant(McpExternalClientGrant? grant)
    {
        if (grant is null
            || string.IsNullOrWhiteSpace(grant.Id)
            || string.IsNullOrWhiteSpace(grant.Name)
            || string.IsNullOrWhiteSpace(grant.TokenVerifier)
            || grant.TokenVerifier.Length != 64
            || grant.AllowedClusters is null
            || grant.AllowedClusters.Any(string.IsNullOrWhiteSpace))
        {
            return false;
        }

        try
        {
            return Convert.FromHexString(grant.TokenVerifier).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void NormalizeAppearance(AppAppearanceSettings appearance)
    {
        var fontSize = Math.Clamp(
            appearance.FontSize,
            AppAppearanceSettings.MinimumFontSize,
            AppAppearanceSettings.MaximumFontSize);
        var consoleFontSize = Math.Clamp(
            appearance.ConsoleFontSize,
            AppAppearanceSettings.MinimumFontSize,
            AppAppearanceSettings.MaximumFontSize);

        if (appearance.FontSize != fontSize || appearance.ConsoleFontSize != consoleFontSize)
        {
            _logger.LogWarning("Clamping persisted appearance font sizes to the supported range.");
            appearance.FontSize = fontSize;
            appearance.ConsoleFontSize = consoleFontSize;
        }
    }

    private void HookFeatures(FeatureSettings? features)
    {
        if (_hookedFeatures is not null)
        {
            _hookedFeatures.PropertyChanged -= Features_PropertyChanged;
        }

        _hookedFeatures = features;
        if (features is not null)
        {
            features.PropertyChanged += Features_PropertyChanged;
        }
    }

    private void HookAppearance(AppAppearanceSettings appearance)
    {
        appearance.PropertyChanged -= Appearance_PropertyChanged;
        appearance.PropertyChanged += Appearance_PropertyChanged;
    }

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.PreviewFeatures) && sender is AppSettings settings)
        {
            HookFeatures(settings.PreviewFeatures);
        }
        SaveSettings();
    }

    private void Features_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        SaveSettings();
    }

    private void Appearance_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        SaveSettings();
    }

}
