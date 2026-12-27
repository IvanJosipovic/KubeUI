using System.Collections;
using System.Collections.ObjectModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentIcons.Avalonia;
using k8s.Models;
using KubeUI.Controls.Styles;
using KubeUI.Features.Clusters.Presentation;
using Shouldly;

namespace KubeUI.Features.Clusters.Tests.Presentation;

public sealed class NamespaceScopePickerTests
{
    [AvaloniaFact]
    public void Placeholder_represents_empty_and_selected_states()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker
        {
            Namespaces = new[] { first, second },
            SelectedNamespaces = selected
        };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Search(control).PlaceholderText.ShouldBe("team-a");
        Search(control).InnerLeftContent.ShouldBeNull();

        selected.Add(second);
        Dispatcher.UIThread.RunJobs();
        Search(control).PlaceholderText.ShouldBe("2 namespaces selected");

        selected.Clear();
        Dispatcher.UIThread.RunJobs();
        Search(control).PlaceholderText.ShouldBe(
            ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.CurrentValue());

        Search(control).Focus();
        Dispatcher.UIThread.RunJobs();
        Search(control).PlaceholderText.ShouldBe(
            ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.CurrentValue());
        Search(control).InnerLeftContent.ShouldBeNull();
    }

    [AvaloniaFact]
    public void Textbox_surface_uses_default_theme_states()
    {
        var control = new NamespaceScopePicker { Namespaces = new[] { Namespace("team-a") }, SelectedNamespaces = new ObservableCollection<V1Namespace>() };
        var reference = new TextBox
        {
            Width = 200,
            Height = 32,
            Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        using var window = Application.Current.CreateTestWindow(
            width: 600,
            height: 300,
            content: new StackPanel { Children = { control, reference } });
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Search(control).Classes.ShouldNotContain("CompactToolbarControl");
        var pickerSurface = Surface(Search(control));
        var referenceSurface = Surface(reference);
        AssertSameSurface(pickerSurface, referenceSurface);
        Search(control).Background.ShouldBe(reference.Background);

        MovePointerOver(Search(control));
        var hoveredPickerSurface = Surface(Search(control));
        MovePointerOver(reference);
        var hoveredReferenceSurface = Surface(reference);
        AssertSameSurface(hoveredPickerSurface, hoveredReferenceSurface);

        Picker(control).IsDropDownOpen = true;
        Search(control).Focus();
        Dispatcher.UIThread.RunJobs();
        Search(control).IsFocused.ShouldBeTrue();
        var focusedPickerSurface = Surface(Search(control));
        reference.Focus();
        Dispatcher.UIThread.RunJobs();
        var focusedReferenceSurface = Surface(reference);
        AssertSameSurface(focusedPickerSurface, focusedReferenceSurface);
        Search(control).Padding.ShouldBe(reference.Padding);
        Search(control).VerticalContentAlignment.ShouldBe(reference.VerticalContentAlignment);
        Search(control).CaretBrush.ShouldBe(reference.CaretBrush);
        Search(control).GetVisualDescendants().OfType<TextPresenter>().Single().RenderTransform
            .ShouldBe(reference.GetVisualDescendants().OfType<TextPresenter>().Single().RenderTransform);

        SelectorHost(control).IsEnabled = false;
        reference.IsEnabled = false;
        Dispatcher.UIThread.RunJobs();
        AssertSameSurface(Surface(Search(control)), Surface(reference));

        static (Color Background, Color BorderBrush, Thickness BorderThickness) Surface(TextBox textBox)
        {
            var border = textBox.GetVisualDescendants().OfType<Border>()
                .Single(border => border.Name == "PART_BorderElement");
            return (BrushColor(border.Background), BrushColor(border.BorderBrush), border.BorderThickness);
        }

        static void AssertSameSurface(
            (Color Background, Color BorderBrush, Thickness BorderThickness) actual,
            (Color Background, Color BorderBrush, Thickness BorderThickness) expected)
            => actual.ShouldBe(expected);

        void MovePointerOver(TextBox textBox)
        {
            var point = textBox.TranslatePoint(
                new Point(textBox.Bounds.Width / 2, textBox.Bounds.Height / 2),
                window)!.Value;
            window.MouseMove(point);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Picker_opens_with_inline_input()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var selected = new ObservableCollection<V1Namespace> { first, second };
        var control = new NamespaceScopePicker { Namespaces = new[] { first, second }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var picker = Picker(control);
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_AutocompleteClosed");
        picker.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        picker.IsDropDownOpen.ShouldBeTrue();
        Search(control).IsFocused.ShouldBeFalse();
        Search(control).Bounds.Height.ShouldBe(32);
        SelectorHost(control).Bounds.Height.ShouldBe(32);
        var popup = picker.GetVisualDescendants().OfType<Popup>().Single();
        popup.Child!.Bounds.Width.ShouldBe(SelectorHost(control).Bounds.Width);
        var row = picker.GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<ListBoxItem>().First();
        var check = row.GetVisualDescendants().OfType<FluentIcon>().Single();
        var name = row.GetVisualDescendants().OfType<TextBlock>().Single();
        var checkRight = check.TranslatePoint(new Point(check.Bounds.Width, 0), row)!.Value.X;
        var nameLeft = name.TranslatePoint(new Point(0, 0), row)!.Value.X;
        (nameLeft - checkRight).ShouldBeGreaterThanOrEqualTo(4);
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_AutocompleteOpen");
        Search(control).Focus();
        Dispatcher.UIThread.RunJobs();
        Search(control).InnerLeftContent.ShouldBeNull();
        Search(control).CaretBrush.ShouldNotBe(Brushes.Transparent);
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_TextFocused");
    }

    [AvaloniaFact]
    public void Pointer_press_on_selector_opens_without_typing()
    {
        var control = new NamespaceScopePicker
        {
            Namespaces = new[] { Namespace("team-a") },
            SelectedNamespaces = new ObservableCollection<V1Namespace>()
        };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var picker = Picker(control);
        var selector = SelectorHost(control);
        var point = selector.TranslatePoint(new Point(selector.Bounds.Width / 2, selector.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("The namespace picker is not rendered.");
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        picker.IsDropDownOpen.ShouldBeTrue();
    }

    [AvaloniaFact]
    public void Dropdown_button_stays_open_after_pointer_release()
    {
        var control = new NamespaceScopePicker
        {
            Namespaces = new[] { Namespace("team-a") },
            SelectedNamespaces = new ObservableCollection<V1Namespace>()
        };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var dropdown = control.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) ==
                ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.CurrentValue());
        var point = dropdown.TranslatePoint(
            new Point(dropdown.Bounds.Width / 2, dropdown.Bounds.Height / 2),
            window) ?? throw new InvalidOperationException("The namespace dropdown button is not rendered.");
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_DropdownButtonAfterRelease");

        Picker(control).IsDropDownOpen.ShouldBeTrue();
        window.MouseDown(new Point(500, 250), MouseButton.Left);
        window.MouseUp(new Point(500, 250), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Picker(control).IsDropDownOpen.ShouldBeFalse();

        Search(control).Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Picker(control).IsDropDownOpen.ShouldBeFalse();
    }

    [AvaloniaFact]
    public void Dropdown_button_routes_standard_keyboard_navigation()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var selected = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker
        {
            Namespaces = new[] { first, second },
            SelectedNamespaces = selected
        };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var dropdown = control.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) ==
                ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.CurrentValue());
        var point = dropdown.TranslatePoint(
            new Point(dropdown.Bounds.Width / 2, dropdown.Bounds.Height / 2),
            window) ?? throw new InvalidOperationException("The namespace dropdown button is not rendered.");
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Search(control).IsFocused.ShouldBeTrue();
        var results = Picker(control).GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<ListBox>().Single();

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();
        results.SelectedItem.ShouldBeSameAs(first);
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_KeyboardNavigation");
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
        Dispatcher.UIThread.RunJobs();
        selected.ShouldBe(new[] { first });
        results.SelectedIndex.ShouldBe(0);
        Search(control).IsFocused.ShouldBeTrue();

        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();
        results.SelectedItem.ShouldBeSameAs(second);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        selected.ShouldBe(new[] { first, second });

        window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
        Dispatcher.UIThread.RunJobs();
        results.SelectedItem.ShouldBeSameAs(first);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        selected.ShouldBe(new[] { second });
    }

    [AvaloniaFact]
    public void Search_and_keyboard_selection_use_the_caller_list()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = new[] { first, second }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var picker = Picker(control);
        var selector = SelectorHost(control);
        var input = picker.GetVisualDescendants().OfType<TextBox>().Single();
        input.Focus();
        picker.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("EAM-B");
        Dispatcher.UIThread.RunJobs();
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_AutocompleteSearch");
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Dispatcher.UIThread.RunJobs();
        picker.GetVisualDescendants().OfType<Popup>().Single().Child!.GetVisualDescendants()
            .OfType<ListBox>().Single().SelectedItem.ShouldBeSameAs(second);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBe(new[] { first, second });
        picker.SelectedItems.ShouldBeSameAs(selected);
        input.Text.ShouldBe("EAM-B");
        var filteredResults = picker.GetVisualDescendants().OfType<Popup>().Single().Child!.GetVisualDescendants()
            .OfType<ListBox>().Single();
        filteredResults.Items.Count.ShouldBe(1);
        filteredResults.SelectedItem.ShouldBeSameAs(second);
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_FilteredAfterSelection");

        picker.IsDropDownOpen = false;
        Dispatcher.UIThread.RunJobs();
        input.Text.ShouldBeEmpty();
        selected.ShouldBe(new[] { first, second });
    }

    [AvaloniaFact]
    public void Open_results_follow_external_selection_and_list_replacement()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = new[] { first, second }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var picker = Picker(control);
        picker.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        var checks = picker.GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<FluentIcon>().ToArray();
        checks.ShouldContain(check => ReferenceEquals(check.DataContext, first) && check.Opacity == 1);
        checks.ShouldContain(check => ReferenceEquals(check.DataContext, second) && check.Opacity == 0);
        var rows = picker.GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<ListBoxItem>().ToArray();
        rows.Select(row => row.Bounds.Height).Distinct().ShouldHaveSingleItem();
        AutomationProperties.GetHelpText(picker).ShouldBe("team-a");
        selected.Clear();
        selected.Add(second);
        Dispatcher.UIThread.RunJobs();
        AutomationProperties.GetHelpText(picker).ShouldBe("team-b");

        var replacement = new ObservableCollection<V1Namespace> { first };
        control.SelectedNamespaces = replacement;
        Dispatcher.UIThread.RunJobs();
        AutomationProperties.GetHelpText(picker).ShouldBe("team-a");
        picker.SelectedItems.ShouldBeSameAs(replacement);
    }

    [AvaloniaFact]
    public void Selecting_an_existing_namespace_toggles_it_without_duplicates()
    {
        var first = Namespace("team-a");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = new[] { first }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        SelectFirst();
        selected.ShouldBeEmpty();
        SelectFirst();
        selected.ShouldBe(new[] { first });
        SelectFirst();
        selected.ShouldBeEmpty();

        void SelectFirst()
        {
            Search(control).Focus();
            Picker(control).IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Pointer_selects_and_deselects_without_duplicates()
    {
        var first = Namespace("team-a");
        var selected = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker { Namespaces = new[] { first }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        ClickFirst();
        selected.ShouldBe(new[] { first });
        ClickFirst();
        selected.ShouldBeEmpty();

        void ClickFirst()
        {
            var item = Picker(control).GetVisualDescendants().OfType<Popup>().Single().Child!
                .GetVisualDescendants().OfType<ListBoxItem>().Single();
            var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)
                ?? throw new InvalidOperationException("The namespace result is not rendered.");
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public void Pointer_on_blank_result_area_does_not_toggle_selection()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = new[] { first, second }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        var results = Picker(control).GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<ListBox>().Single();
        results.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();

        var popup = Picker(control).GetVisualDescendants().OfType<Popup>().Single().Child!;
        var point = popup.TranslatePoint(new Point(popup.Bounds.Width - 2, 2), window)
            ?? throw new InvalidOperationException("The namespace popup is not rendered.");
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBe(new[] { first });
    }

    [AvaloniaFact]
    public void Read_only_selection_does_not_throw_or_mutate()
    {
        var first = Namespace("team-a");
        var selected = new ReadOnlyCollection<V1Namespace>(Array.Empty<V1Namespace>());
        var control = new NamespaceScopePicker { Namespaces = new[] { first }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Search(control).Focus();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBeEmpty();
    }

    [AvaloniaFact]
    public void Clear_action_clears_the_selection_without_clearing_search()
    {
        var first = Namespace("team-a");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = new[] { first }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        Search(control).Focus();
        window.KeyTextInput("team");
        Dispatcher.UIThread.RunJobs();
        var clear = control.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(ToolTip.GetTip(button), "Clear namespace selection"));
        Search(control).Text.ShouldBe("team");
        clear.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBeEmpty();
        Search(control).Text.ShouldBe("team");
        Picker(control).SelectedItems.ShouldBeSameAs(selected);
    }

    [AvaloniaFact]
    public void Pointer_clear_clears_selection_without_dismissing_popup_first()
    {
        var first = Namespace("team-a");
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = new[] { first }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Search(control).Focus();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        var clear = control.GetVisualDescendants().OfType<Button>()
            .Single(button => Equals(ToolTip.GetTip(button), "Clear namespace selection"));
        var point = clear.TranslatePoint(
            new Point(clear.Bounds.Width / 2, clear.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("The namespace clear button is not rendered.");
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBeEmpty();
        Picker(control).IsDropDownOpen.ShouldBeTrue();
    }

    [AvaloniaFact]
    public void Tab_closes_popup_without_restoring_picker_focus()
    {
        var control = new NamespaceScopePicker
        {
            Namespaces = new[] { Namespace("team-a") },
            SelectedNamespaces = new ObservableCollection<V1Namespace>()
        };
        var next = new TextBox();
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300,
            content: new StackPanel { Children = { control, next } });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Search(control).Focus();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();

        Picker(control).IsDropDownOpen.ShouldBeFalse();
        Search(control).IsFocused.ShouldBeFalse();
    }

    [AvaloniaFact]
    public void Empty_source_and_no_matches_show_distinct_messages()
    {
        var source = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = new ObservableCollection<V1Namespace>() };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Search(control).Focus();
        Picker(control).IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        Status().ShouldBe("No namespaces available");
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_NoNamespaces");

        source.Add(Namespace("team-a"));
        window.KeyTextInput("missing");
        Dispatcher.UIThread.RunJobs();
        Status().ShouldBe("No matching namespaces");
        TestScreenshot.CaptureIfEnabled(window, "NamespacePicker_NoMatches");

        string? Status() => Picker(control).GetVisualDescendants().OfType<Popup>().Single().Child!
            .GetVisualDescendants().OfType<TextBlock>()
            .Select(text => text.Text)
            .FirstOrDefault(text => text is "No namespaces available" or "No matching namespaces");
    }

    [AvaloniaFact]
    public void Capture_namespace_picker_selection_states()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var source = new ObservableCollection<V1Namespace> { first, second, Namespace("kube-system") };
        var selected = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(width: 600, height: 300, content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Capture("Empty");
        selected.Add(first);
        Capture("One");
        selected.Add(second);
        Capture("Multiple");
        Picker(control).IsDropDownOpen = true;
        Capture("Open");
        Picker(control).IsDropDownOpen = false;
        control.IsSelectionEnabled = false;
        Capture("Disabled");

        void Capture(string state)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            TestScreenshot.CaptureIfEnabled(window, $"NamespacePicker_{state}");
        }
    }

    [AvaloniaFact]
    public void Defaults_show_localized_labels_and_configurable_width()
    {
        var control = new NamespaceScopePicker();
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var selector = SelectorHost(control);
        var link = Link(control);
        control.Namespaces.ShouldBeNull();
        control.SelectedNamespaces.ShouldBeNull();
        control.IsSelectionLinked.ShouldBeTrue();
        control.IsSelectionEnabled.ShouldBeTrue();
        control.IsLinkEnabled.ShouldBeTrue();
        control.PickerWidth.ShouldBe(200);
        selector.Width.ShouldBe(200);
        selector.IsEnabled.ShouldBeTrue();
        link.IsEnabled.ShouldBeTrue();
        link.IsChecked.ShouldBe(true);
        Search(control).PlaceholderText.ShouldBe(
            ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.CurrentValue());
        ToolTip.GetTip(link).ShouldBe(ClustersLanguageManager.Instance.NamespaceScopePicker_LinkNamespaces.CurrentValue());

        control.PickerWidth = 280;
        Dispatcher.UIThread.RunJobs();
        selector.Width.ShouldBe(280);
    }

    [AvaloniaFact]
    public void Layout_and_selection_changes_do_not_refilter_namespaces()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var source = new TrackingNamespaces(first, second);
        var selected = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        source.EnumerationCount = 0;

        control.PickerWidth = 280;
        Dispatcher.UIThread.RunJobs();
        source.EnumerationCount.ShouldBe(0);

        selected.Add(first);
        Dispatcher.UIThread.RunJobs();
        source.EnumerationCount.ShouldBe(0);
    }

    [AvaloniaFact]
    public void Source_and_selection_keep_caller_references_and_retarget_on_replacement()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var source = new ObservableCollection<V1Namespace> { first, second };
        var selected = new ObservableCollection<V1Namespace> { first };
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picker = Picker(control);
        control.Namespaces.ShouldBeSameAs(source);
        picker.ItemsSource.ShouldBeSameAs(source);
        control.SelectedNamespaces.ShouldBeSameAs(selected);
        picker.SelectedItems.ShouldBeSameAs(selected);

        // Keep both selected values valid while changing sources.
        var replacementSource = new ObservableCollection<V1Namespace> { first, second, Namespace("team-c") };
        var replacementSelection = new ObservableCollection<V1Namespace> { second };
        control.Namespaces = replacementSource;
        control.SelectedNamespaces = replacementSelection;
        Dispatcher.UIThread.RunJobs();

        control.Namespaces.ShouldBeSameAs(replacementSource);
        picker.ItemsSource.ShouldBeSameAs(replacementSource);
        control.SelectedNamespaces.ShouldBeSameAs(replacementSelection);
        picker.SelectedItems.ShouldBeSameAs(replacementSelection);
        picker.SelectedItems!.Add(first);
        replacementSelection.ShouldBe(new[] { second, first });
        selected.ShouldBe(new[] { first });
        selected.Add(second);
        replacementSelection.ShouldBe(new[] { second, first });
    }

    [AvaloniaFact]
    public void Selection_mutations_update_same_caller_list_and_empty_has_no_implicit_policy()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var source = new ObservableCollection<V1Namespace> { first, second };
        var selected = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picker = Picker(control);
        picker.SelectedItems.ShouldBeSameAs(selected);
        selected.ShouldBeEmpty();
        picker.SelectedItems!.Add(first);
        selected.ShouldBe(new[] { first });
        picker.SelectedItems.Add(second);
        selected.ShouldBe(new[] { first, second });
        picker.SelectedItems.Remove(first);
        selected.ShouldBe(new[] { second });
        picker.SelectedItems.Clear();
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBeEmpty();
        control.SelectedNamespaces.ShouldBeSameAs(selected);
        picker.SelectedItems.ShouldBeSameAs(selected);
        source.ShouldBe(new[] { first, second });
        control.IsSelectionLinked.ShouldBeTrue();
    }

    [AvaloniaFact]
    public void Link_toggle_is_two_way_without_replacing_selection_or_implementing_link_policy()
    {
        var item = Namespace("team-a");
        var source = new[] { item };
        var selected = new ObservableCollection<V1Namespace> { item };
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var link = Link(control);
        link.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        Dispatcher.UIThread.RunJobs();
        control.IsSelectionLinked.ShouldBeFalse();

        control.IsSelectionLinked = true;
        Dispatcher.UIThread.RunJobs();
        link.IsChecked.ShouldBe(true);
        link.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        Dispatcher.UIThread.RunJobs();
        control.IsSelectionLinked.ShouldBeFalse();
        link.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Dispatcher.UIThread.RunJobs();
        control.IsSelectionLinked.ShouldBeTrue();
        control.Namespaces.ShouldBeSameAs(source);
        control.SelectedNamespaces.ShouldBeSameAs(selected);
        Picker(control).SelectedItems.ShouldBeSameAs(selected);
        selected.ShouldBe(new[] { item });
    }

    [AvaloniaFact]
    public void Selection_and_link_enabled_flags_are_independent_and_allow_read_only_scope()
    {
        var item = Namespace("team-a");
        var selected = new ObservableCollection<V1Namespace> { item };
        var control = new NamespaceScopePicker { Namespaces = new[] { item }, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var selector = SelectorHost(control);
        var link = Link(control);
        control.IsSelectionEnabled = false;
        Dispatcher.UIThread.RunJobs();
        selector.IsEnabled.ShouldBeFalse();
        link.IsEnabled.ShouldBeTrue();

        control.IsLinkEnabled = false;
        Dispatcher.UIThread.RunJobs();
        selector.IsEnabled.ShouldBeFalse();
        link.IsEnabled.ShouldBeFalse();
        selected.ShouldBe(new[] { item });
        control.IsSelectionLinked.ShouldBeTrue();

        control.IsSelectionEnabled = true;
        Dispatcher.UIThread.RunJobs();
        selector.IsEnabled.ShouldBeTrue();
        link.IsEnabled.ShouldBeFalse();
        control.IsLinkEnabled = true;
        Dispatcher.UIThread.RunJobs();
        link.IsEnabled.ShouldBeTrue();
    }

    [AvaloniaFact]
    public void Independent_instances_do_not_share_source_selection_link_or_enabled_state()
    {
        var firstItem = Namespace("team-a");
        var secondItem = Namespace("team-b");
        var firstSelection = new ObservableCollection<V1Namespace> { firstItem };
        var secondSelection = new ObservableCollection<V1Namespace> { secondItem };
        var first = new NamespaceScopePicker { Namespaces = new[] { firstItem }, SelectedNamespaces = firstSelection };
        var second = new NamespaceScopePicker { Namespaces = new[] { secondItem }, SelectedNamespaces = secondSelection };
        var host = new StackPanel { Children = { first, second } };
        using var window = Application.Current.CreateTestWindow(content: host);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Picker(first).SelectedItems!.Clear();
        Link(first).SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        first.IsSelectionEnabled = false;
        first.IsLinkEnabled = false;
        first.PickerWidth = 300;
        Dispatcher.UIThread.RunJobs();

        firstSelection.ShouldBeEmpty();
        first.IsSelectionLinked.ShouldBeFalse();
        secondSelection.ShouldBe(new[] { secondItem });
        Picker(second).ItemsSource.ShouldBeSameAs(second.Namespaces);
        Picker(second).SelectedItems.ShouldBeSameAs(secondSelection);
        second.Namespaces.ShouldNotBeSameAs(first.Namespaces);
        second.IsSelectionLinked.ShouldBeTrue();
        Link(second).IsChecked.ShouldBe(true);
        Picker(second).IsEnabled.ShouldBeTrue();
        Link(second).IsEnabled.ShouldBeTrue();
        SelectorHost(second).Width.ShouldBe(200);
    }

    [AvaloniaFact]
    public void Attach_detach_and_reattach_preserve_caller_source_selection_and_link_state()
    {
        var item = Namespace("team-a");
        var source = new ObservableCollection<V1Namespace> { item };
        var selected = new ObservableCollection<V1Namespace> { item };
        var control = new NamespaceScopePicker
        {
            Namespaces = source,
            SelectedNamespaces = selected,
            IsSelectionLinked = false
        };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var picker = Picker(control);
        var link = Link(control);
        AssertScope();

        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        AssertScope();
        window.Content = control;
        Dispatcher.UIThread.RunJobs();
        AssertScope();

        void AssertScope()
        {
            control.Namespaces.ShouldBeSameAs(source);
            picker.ItemsSource.ShouldBeSameAs(source);
            control.SelectedNamespaces.ShouldBeSameAs(selected);
            picker.SelectedItems.ShouldBeSameAs(selected);
            selected.ShouldBe(new[] { item });
            control.IsSelectionLinked.ShouldBeFalse();
            link.IsChecked.ShouldBe(false);
        }
    }

    [AvaloniaFact]
    public void Reattachment_does_not_restore_selection_cleared_while_detached()
    {
        var first = Namespace("team-a");
        var second = Namespace("team-b");
        var source = new ObservableCollection<V1Namespace> { first, second };
        var selected = new ObservableCollection<V1Namespace>();
        var control = new NamespaceScopePicker { Namespaces = source, SelectedNamespaces = selected };
        using var window = Application.Current.CreateTestWindow(content: control);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picker = Picker(control);
        Search(control).Focus();
        picker.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        selected.ShouldBe(new[] { first });

        window.Content = null;
        Dispatcher.UIThread.RunJobs();
        selected.Clear();

        window.Content = control;
        Dispatcher.UIThread.RunJobs();

        selected.ShouldBeEmpty();
        picker.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        picker.SelectedItems.ShouldBeSameAs(selected);
        selected.ShouldBeEmpty();
    }

    private static NamespaceScopePicker Picker(NamespaceScopePicker control) => control;

    private static Color BrushColor(IBrush? brush)
        => brush switch
        {
            ImmutableSolidColorBrush immutable => immutable.Color,
            SolidColorBrush solid => solid.Color,
            _ => throw new InvalidOperationException($"Expected a solid brush, got {brush?.GetType().Name ?? "null"}.")
        };

    private static Control SelectorHost(NamespaceScopePicker control)
        => ((StackPanel)control.Content!).Children[0];

    private static TextBox Search(NamespaceScopePicker control)
        => control.GetVisualDescendants().OfType<TextBox>().Single();

    private static ToggleButton Link(NamespaceScopePicker control)
        => control.GetVisualDescendants().OfType<ToggleButton>()
            .Single(toggle => Equals(ToolTip.GetTip(toggle), ClustersLanguageManager.Instance.NamespaceScopePicker_LinkNamespaces.CurrentValue()));

    private sealed class TrackingNamespaces(params V1Namespace[] items) : IEnumerable<V1Namespace>
    {
        public int EnumerationCount { get; set; }

        public IEnumerator<V1Namespace> GetEnumerator()
        {
            EnumerationCount++;
            return ((IEnumerable<V1Namespace>)items).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static V1Namespace Namespace(string name)
        => new() { Metadata = new V1ObjectMeta { Name = name } };
}
