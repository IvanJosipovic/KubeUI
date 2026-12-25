using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using KubeUI.App.Services.Settings;
using KubeUI.App.Tests.Infra;
using Shouldly;
using SVCSystems.Avalonia.CSharpUI;

namespace KubeUI.App.Tests.Foundation.Styles;

public sealed class TypographyTests
{
    [AvaloniaFact]
    public void generated_resource_context_menu_text_follows_app_typography()
    {
        var application = Application.Current!;
        application.TryGetResource(Typography.AppFontFamilyResourceKey, ThemeVariant.Default, out var fontResource).ShouldBeTrue();
        var expectedFont = fontResource.ShouldBeOfType<FontFamily>();
        var menu = MenuPresenter.CreateContextMenu();
        menu.ItemsSource = new[]
        {
            new MenuItemViewModel { Title = "Resource action", Command = new RelayCommand(static () => { }) },
            new MenuItemViewModel
            {
                Title = "More",
                Items = new AvaloniaList<MenuItemViewModel>
                {
                    new() { Title = "Nested action", Command = new RelayCommand(static () => { }) }
                }
            }
        };
        var target = new Border { ContextMenu = menu };
        var window = new Window { Width = 400, Height = 200, Content = target };
        var settings = application.GetRequiredTestService<ISettingsService>();
        var originalFontSize = settings.Appearance.FontSize;
        try
        {
            settings.Appearance.FontSize = 13m;
            settings.ApplySettings();
            window.Show();
            menu.Open(target);
            Dispatcher.UIThread.RunJobs();

            var item = menu.ContainerFromIndex(0).ShouldBeOfType<MenuItem>();
            var text = item.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == "Resource action");
            TestScreenshot.CaptureIfEnabled(TopLevel.GetTopLevel(item).ShouldNotBeNull(), "ResourceContextMenuTypography");
            item.FontFamily.ShouldBe(expectedFont);
            text.FontFamily.ShouldBe(expectedFont);
            item.FontSize.ShouldBe(13d);
            text.FontSize.ShouldBe(13d);

            var group = menu.ContainerFromIndex(1).ShouldBeOfType<MenuItem>();
            group.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            var nested = group.ContainerFromIndex(0).ShouldBeOfType<MenuItem>();
            var nestedText = nested.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == "Nested action");
            nested.FontFamily.ShouldBe(expectedFont);
            nestedText.FontFamily.ShouldBe(expectedFont);
            nested.FontSize.ShouldBe(13d);
            nestedText.FontSize.ShouldBe(13d);

            settings.Appearance.FontSize = 18m;
            settings.ApplySettings();
            Dispatcher.UIThread.RunJobs();
            item.FontFamily.ShouldBe(expectedFont);
            text.FontFamily.ShouldBe(expectedFont);
            item.FontSize.ShouldBe(18d);
            text.FontSize.ShouldBe(18d);
            nested.FontFamily.ShouldBe(expectedFont);
            nestedText.FontFamily.ShouldBe(expectedFont);
            nested.FontSize.ShouldBe(18d);
            nestedText.FontSize.ShouldBe(18d);
        }
        finally
        {
            menu.Close();
            window.Close();
            settings.Appearance.FontSize = originalFontSize;
            settings.ApplySettings();
        }
    }

    [AvaloniaFact]
    public void context_menu_items_follow_the_app_font_size()
    {
        var target = new Border();
        var item = new MenuItem().Header("Resource action");
        var contextMenu = new ContextMenu().Items(item);
        target.ContextMenu = contextMenu;
        var window = new Window().Content(target);
        var settings = Application.Current.GetRequiredTestService<ISettingsService>();
        var originalFontSize = settings.Appearance.FontSize;
        settings.Appearance.FontSize = 13m;
        settings.ApplySettings();
        try
        {
            window.Show();
            contextMenu.Open(target);
            Dispatcher.UIThread.RunJobs();

            contextMenu.IsOpen.ShouldBeTrue();
            item.FontSize.ShouldBe(13d);
            item.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Resource action")
                .FontSize.ShouldBe(13d);

            settings.Appearance.FontSize = 18m;
            settings.ApplySettings();
            Dispatcher.UIThread.RunJobs();
            item.FontSize.ShouldBe(18d);
            item.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Resource action")
                .FontSize.ShouldBe(18d);
        }
        finally
        {
            window.Close();
            settings.Appearance.FontSize = originalFontSize;
            settings.ApplySettings();
        }
    }

    [AvaloniaFact]
    public void Code_typography_resources_define_shared_font_and_size()
    {
        Application.Current!.TryGetResource("KubeUICodeFontFamily", ThemeVariant.Default, out var fontFamily);
        Application.Current.TryGetResource("KubeUICodeFontSize", ThemeVariant.Default, out var fontSize);

        fontFamily.ShouldBeOfType<FontFamily>().Name.ShouldBe("Cascadia Mono");
        fontSize.ShouldBe(12d);
    }

    [AvaloniaFact]
    public void Application_typography_resources_define_shared_ui_roles()
    {
        Application.Current!.TryGetResource("KubeUIAppFontFamily", ThemeVariant.Default, out var appFontFamily);
        Application.Current.TryGetResource("KubeUIAppFontSize", ThemeVariant.Default, out var appFontSize);
        Application.Current.TryGetResource("KubeUITitleFontSize", ThemeVariant.Default, out var titleFontSize);
        Application.Current.TryGetResource("KubeUIMetadataFontSize", ThemeVariant.Default, out var metadataFontSize);

        var family = appFontFamily.ShouldBeOfType<FontFamily>();
        FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var typeface).ShouldBeTrue();
        typeface.FamilyName.ShouldBe(Typography.AppFontFamilyName);
        appFontSize.ShouldBe(13d);
        titleFontSize.ShouldBe(24d);
        metadataFontSize.ShouldBe(11d);
    }

    [Fact]
    public void Console_font_size_defaults_to_shared_code_size()
    {
        new AppearanceSettings().ConsoleFontSize.ShouldBe(12m);
    }
}
