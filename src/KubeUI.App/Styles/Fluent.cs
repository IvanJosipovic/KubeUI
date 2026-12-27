using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Xaml.Interactivity;
using AvaloniaEdit;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Themes.Fluent;
using Dock.Model.Core;
using FluentAvalonia.Styling;
using KubeUI.App.Infrastructure.Presentation;
using KubeUI.Controls.Styles;
using KubeUI.Features.Clusters.Workspace;
using LiveMarkdown.Avalonia;
using Semi.Avalonia;
using SvcSystems.UI.Terminal;
using Ursa.Controls;
using Ursa.Themes.Semi;
using Westermo.GraphX.Controls.Avalonia.Themes.Fluent;
using AvaloniaStyles = Avalonia.Styling.Styles;
using LayoutOrientation = Avalonia.Layout.Orientation;

namespace KubeUI.App.Styles;

public sealed class Fluent : AvaloniaStyles
{
    private static readonly CultureInfo s_locale = CultureInfo.CurrentUICulture;
    private static readonly Uri s_baseUri = new("avares://KubeUI.Foundation");
    private readonly ColorPaletteResources _lightPalette = CreateLightPalette();
    private readonly ColorPaletteResources _darkPalette = CreateDarkPalette();

    [RequiresUnreferencedCode("Fluent styles load Avalonia styles from runtime XAML resources.")]
    public Fluent()
    {
        Add(new SemiTheme { Locale = s_locale });
        Add(new UrsaSemiTheme { Locale = s_locale });
        Add(new GraphXFluentTheme());
        Add(new FluentAvaloniaTheme());
        Add(CreateFluentTheme());
        Add(CreateTypographyResources());
        Add(new SemanticThemeStyles());
        Add(new KubeUI.Features.Resources.Styles.ResourceFeatureStyles());
        Add(new DynamicTableViewTheme());
        Add(CreateStyleInclude("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"));
        Add(CreateStyleInclude("avares://LiveMarkdown.Avalonia/Styles.axaml"));
        Add(CreateMarkdownTypographyStyles());
        Add(new DockFluentTheme());
        Add(new TerminalTheme());

        Add(new Style<ToolControl>()
            .Background(new DynamicResourceExtension("SystemRegionBrush")));

        Add(new Style<DocumentControl>()
            .Setter(DocumentControl.HeaderTemplateProperty, new FuncDataTemplate<IDockable>((dockable, _) => CreateDocumentHeader(dockable!), false)));

        Add(new SharedControlStyles());

        Add(new Style<HostWindow>()
            .Background(new DynamicResourceExtension("SystemRegionBrush"))
            .Opacity(1d)
            .RequestedThemeVariant(CompiledBinding.Create<Application, ThemeVariant?>(x => x.RequestedThemeVariant, source: Application.Current))
            .TransparencyLevelHint([WindowTransparencyLevel.None]));

        Add(new Style<TableViewRow>()
            .Background(new DynamicResourceExtension("SystemRegionBrush")));
        Add(new Style<TableViewColumnHeader>()
            .Background(new DynamicResourceExtension("SystemAltHighColor")));
    }

    private FluentTheme CreateFluentTheme()
    {
        var theme = new FluentTheme
        {
            DensityStyle = DensityStyle.Compact
        };

        theme.Palettes.Add(ThemeVariant.Light, _lightPalette);
        theme.Palettes.Add(ThemeVariant.Dark, _darkPalette);

        return theme;
    }

    private static AvaloniaStyles CreateMarkdownTypographyStyles()
    {
        // The bundled LiveMarkdown styles hard-code "Arial, 'Segoe UI', sans-serif"
        // and the library FontSizeM (14) for markdown text. Re-apply the application
        // typography so markdown follows the standard, user-configurable app font.
        var styles = new AvaloniaStyles
        {
            new Style<MarkdownTextBlock>()
                .Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(Typography.AppFontFamilyResourceKey))
                .Setter(TextElement.FontSizeProperty, new DynamicResourceExtension(Typography.AppFontSizeResourceKey)),
            new Style<CodeBlock>()
                .Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(Typography.CodeFontFamilyResourceKey))
                .Setter(TextElement.FontSizeProperty, new DynamicResourceExtension(Typography.CodeFontSizeResourceKey)),
        };

        // Code inside markdown follows the same code font and user-configurable
        // console size as the YAML editor, console, and log views.
        styles.Add(CreateMarkdownCodeStyle(
            x => x.OfType<MarkdownRenderer>().Descendant().OfType<CodeInline>()));

        return styles;
    }

    private static Style CreateMarkdownCodeStyle(Func<Selector?, Selector> selector)
    {
        var style = new Style(selector);
        style.Setters.Add(new Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(Typography.CodeFontFamilyResourceKey)));
        style.Setters.Add(new Setter(TextElement.FontSizeProperty, new DynamicResourceExtension(Typography.CodeFontSizeResourceKey)));
        return style;
    }

    private static AvaloniaStyles CreateTypographyResources()
    {
        var application = Application.Current ?? throw new InvalidOperationException("Application is required to initialize typography.");
        var styles = new AvaloniaStyles
        {
            Resources = new ResourceDictionary
            {
                [Typography.AppFontFamilyResourceKey] = new FontFamily(Typography.AppFontFamilySource),
                [Typography.AppFontSizeResourceKey] = Typography.DefaultAppFontSize,
                [Typography.CodeFontFamilyResourceKey] = new FontFamily(Typography.CodeFontFamilyName),
                [Typography.CodeFontSizeResourceKey] = Typography.DefaultCodeFontSize,
                [Typography.TitleFontSizeResourceKey] = Typography.DefaultTitleFontSize,
                [Typography.MetadataFontSizeResourceKey] = Typography.DefaultMetadataFontSize
            }
        };

        styles.Add(new Style<Control>()
            .Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(Typography.AppFontFamilyResourceKey))
            .Setter(TextElement.FontSizeProperty, new DynamicResourceExtension(Typography.AppFontSizeResourceKey)));

        // Native popup roots do not reliably receive dynamic-resource size updates.
        styles.Add(new Style<MenuItem>()
            .Setter(TextElement.FontFamilyProperty, new DynamicResourceExtension(Typography.AppFontFamilyResourceKey))
            .Setter(TextElement.FontSizeProperty, new CompiledBinding(
                new CompiledBindingPathBuilder().StreamObservable<object?>().Build())
            {
                Source = application.GetResourceObservable(Typography.AppFontSizeResourceKey)
            }));

        return styles;
    }

    internal ResourceDictionary CreateMarkdownResourceOverrides() => new()
    {
        ThemeDictionaries =
        {
            [ThemeVariant.Light] = CreateMarkdownLightResources(),
            [ThemeVariant.Dark] = CreateMarkdownDarkResources(),
        }
    };

    private ResourceDictionary CreateMarkdownLightResources()
    {
        return new()
        {
            ["BorderColor"] = _lightPalette.BaseMediumLow,
            ["ForegroundColor"] = _lightPalette.BaseHigh,
            ["CardBackgroundColor"] = _lightPalette.RegionColor,
            ["SecondaryCardBackgroundColor"] = _lightPalette.BaseLow,
            ["CodeInlineColor"] = _lightPalette.BaseMediumHigh,
            ["QuoteBorderColor"] = _lightPalette.BaseMediumLow,
        };
    }

    private ResourceDictionary CreateMarkdownDarkResources()
    {
        return new()
        {
            ["BorderColor"] = _darkPalette.BaseMediumLow,
            ["ForegroundColor"] = _darkPalette.BaseHigh,
            ["CardBackgroundColor"] = _darkPalette.RegionColor,
            ["SecondaryCardBackgroundColor"] = _darkPalette.BaseLow,
            ["CodeInlineColor"] = _darkPalette.BaseMediumHigh,
            ["QuoteBorderColor"] = _darkPalette.BaseMediumLow,
        };
    }

    private static ColorPaletteResources CreateLightPalette() => new()
    {
        Accent = Color("#ff0073cf"),
        ErrorText = Color("#B00020"),
        AltHigh = Color("#FFFFFF"),
        AltLow = Color("#FFFFFF"),
        AltMedium = Color("#FFFFFF"),
        AltMediumHigh = Color("#FFFFFF"),
        AltMediumLow = Color("#FFFFFF"),
        BaseHigh = Color("#000000"),
        BaseLow = Color("#ffcccccc"),
        BaseMedium = Color("#ff898989"),
        BaseMediumHigh = Color("#ff5d5d5d"),
        BaseMediumLow = Color("#ff737373"),
        ChromeAltLow = Color("#ff5d5d5d"),
        ChromeBlackHigh = Color("#000000"),
        ChromeBlackLow = Color("#ffcccccc"),
        ChromeBlackMedium = Color("#ff5d5d5d"),
        ChromeBlackMediumLow = Color("#ff898989"),
        ChromeDisabledHigh = Color("#ffcccccc"),
        ChromeDisabledLow = Color("#ff898989"),
        ChromeGray = Color("#ff737373"),
        ChromeHigh = Color("#ffcccccc"),
        ChromeLow = Color("#ffececec"),
        ChromeMedium = Color("#ffe6e6e6"),
        ChromeMediumLow = Color("#ffececec"),
        ChromeWhite = Color("#FFFFFF"),
        ListLow = Color("#ffe6e6e6"),
        ListMedium = Color("#ffcccccc"),
        RegionColor = Color("#EEEEF2")
    };

    private static ColorPaletteResources CreateDarkPalette() => new()
    {
        Accent = Color("#ff0073cf"),
        ErrorText = Color("#FF8A80"),
        AltHigh = Color("#000000"),
        AltLow = Color("#000000"),
        AltMedium = Color("#000000"),
        AltMediumHigh = Color("#000000"),
        AltMediumLow = Color("#000000"),
        BaseHigh = Color("#FFFFFF"),
        BaseLow = Color("#ff333333"),
        BaseMedium = Color("#ff9a9a9a"),
        BaseMediumHigh = Color("#ffb4b4b4"),
        BaseMediumLow = Color("#ff676767"),
        ChromeAltLow = Color("#ffb4b4b4"),
        ChromeBlackHigh = Color("#000000"),
        ChromeBlackLow = Color("#ffb4b4b4"),
        ChromeBlackMedium = Color("#000000"),
        ChromeBlackMediumLow = Color("#000000"),
        ChromeDisabledHigh = Color("#ff333333"),
        ChromeDisabledLow = Color("#ff9a9a9a"),
        ChromeGray = Color("#808080"),
        ChromeHigh = Color("#808080"),
        ChromeLow = Color("#ff151515"),
        ChromeMedium = Color("#ff1d1d1d"),
        ChromeMediumLow = Color("#ff2c2c2c"),
        ChromeWhite = Color("#FFFFFF"),
        ListLow = Color("#ff1d1d1d"),
        ListMedium = Color("#ff333333"),
        RegionColor = Color("#1E1E1E")
    };

    [RequiresUnreferencedCode("Calls Avalonia.Markup.Xaml.Styling.StyleInclude.StyleInclude(Uri)")]
    private static StyleInclude CreateStyleInclude(string source) => new(s_baseUri) { Source = new Uri(source) };

    private static Color Color(string value) => Avalonia.Media.Color.Parse(value);

    private static StackPanel CreateDocumentHeader(IDockable dockable)
    {
        var cluster = GetCluster(dockable);

        return new StackPanel()
            .VerticalAlignment(VerticalAlignment.Center)
            .Orientation(LayoutOrientation.Horizontal)
            .Children(
                CreateClusterIndicator(cluster),
                new TextBlock()
                    .VerticalAlignment(VerticalAlignment.Center)
                    .FontSize(new DynamicResourceExtension(Typography.AppFontSizeResourceKey))
                    .BindValue(TextBlock.TextProperty, CompiledBinding.Create<IDockable, string?>(x => x.Title, source: dockable)));
    }

    private static Rectangle CreateClusterIndicator(ClusterWorkspace? cluster)
    {
        var indicator = new Rectangle()
            .Width(10)
            .Height(10)
            .Margin(0, 0, 2, 0)
            .IsVisible(cluster != null)
            .Stroke(Brushes.Gray)
            .StrokeThickness(0.6);

        return cluster == null
            ? indicator
            : indicator
                .Fill(cluster, x => x.ClusterColor)
                .ToolTip_Tip(cluster, x => x.DisplayName);
    }

    private static ClusterWorkspace? GetCluster(IDockable dockable)
    {
        return (dockable as IClusterWorkspaceContext)?.Cluster;
    }
}
