using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using k8s.Models;
using KubeUI.Controls.Styles;

namespace KubeUI.Features.Clusters.Presentation;

public sealed partial class NamespaceScopePicker : UserControl
{
    private readonly ObservableCollection<V1Namespace> _filtered = [];
    private readonly TextBox _search;
    private readonly ListBox _results;
    private readonly Popup _popup;
    private readonly Border _popupSurface;
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 6) };
    private readonly Button _clear;
    private readonly Button _dropDown;
    private INotifyCollectionChanged? _source;
    private INotifyCollectionChanged? _selection;
    private IDisposable? _formatSubscription;
    private bool _preserveSearchOnClose;
    private bool _restoreFocusOnClose = true;
    private string? _searchBeforeClear;
    private string _countFormat = ClustersLanguageManager.Instance.NamespaceScopePicker_SelectedCount.CurrentValue()
        ?? throw new InvalidOperationException("The selected namespace count format is missing.");

    /// <summary>Gets or sets the available namespaces.</summary>
    [GeneratedDirectProperty]
    public partial IEnumerable? Namespaces { get; set; }

    /// <summary>Gets or sets the caller-owned selection list.</summary>
    [GeneratedDirectProperty]
    public partial IList? SelectedNamespaces { get; set; }

    /// <summary>Gets or sets whether selection is linked.</summary>
    [GeneratedDirectProperty(UnsetValue = true)]
    public partial bool IsSelectionLinked { get; set; } = true;

    /// <summary>Gets or sets whether namespace selection is enabled.</summary>
    [GeneratedDirectProperty(UnsetValue = true)]
    public partial bool IsSelectionEnabled { get; set; } = true;

    /// <summary>Gets or sets whether the link toggle is enabled.</summary>
    [GeneratedDirectProperty(UnsetValue = true)]
    public partial bool IsLinkEnabled { get; set; } = true;

    /// <summary>Gets or sets the namespace selector width, excluding the link toggle.</summary>
    [GeneratedDirectProperty(UnsetValue = 200d)]
    public partial double PickerWidth { get; set; } = 200;

    /// <summary>Creates the namespace multi-select and adjacent link toggle.</summary>
    public NamespaceScopePicker()
    {
        Focusable = true;
        _search = new TextBox
        {
            MinWidth = 24,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        _search.Background(Brushes.Transparent);
        _search.Bind(AutomationProperties.NameProperty, ClustersLanguageManager.Instance.NamespaceScopePicker_Search.ToBinding());
        _search.TextChanged += OnSearchTextChanged;
        _search.GotFocus += OnSearchGotFocus;
        _search.LostFocus += OnSearchLostFocus;
        _search.KeyDown += OnSearchKeyDown;

        _results = new ListBox
        {
            ItemsSource = _filtered,
            MinWidth = 140,
            MaxHeight = 300,
            SelectionMode = SelectionMode.Single,
            ItemTemplate = new FuncDataTemplate<V1Namespace>((ns, _) =>
            {
                var check = new FluentIcon
                {
                    Icon = Icon.Checkmark,
                    Width = 16,
                    Height = 16,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = ns is not null && SelectedNamespaces?.Contains(ns) == true ? 1 : 0
                };
                var name = new TextBlock
                {
                    Text = ns?.Metadata?.Name ?? string.Empty,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(name, 2);
                return new Grid
                {
                    Height = 22,
                    ColumnDefinitions = ColumnDefinitions.Parse("16,6,*"),
                    Children = { check, name }
                };
            })
        };
        _results.KeyDown += OnResultsKeyDown;
        _results.AddHandler(
            PointerPressedEvent,
            OnResultsPointerPressed,
            RoutingStrategies.Tunnel);

        _popupSurface = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(2),
            Child = new StackPanel
            {
                Children = { _status, _results }
            }
        };
        _popupSurface
            .Background(new DynamicResourceExtension("SystemRegionBrush"))
            .BorderBrush(new DynamicResourceExtension("SystemBaseMediumLowBrush"));
        _popup = new Popup
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            IsLightDismissEnabled = true,
            OverlayInputPassThroughElement = _search,
            Child = _popupSurface
        };
        _popup.Closed += OnPopupClosed;

        _clear = new Button
        {
            Content = new FluentIcon { Icon = Icon.Dismiss },
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 24,
            MaxHeight = 24,
            Height = 24,
            Width = 24,
            Command = new RelayCommand(ClearSelection)
        };
        _clear.Bind(AutomationProperties.NameProperty, ClustersLanguageManager.Instance.NamespaceScopePicker_ClearSelection.ToBinding());
        _clear.Bind(ToolTip.TipProperty, ClustersLanguageManager.Instance.NamespaceScopePicker_ClearSelection.ToBinding());
        _dropDown = new Button
        {
            Content = new FluentIcon { Icon = Icon.ChevronDown },
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 24,
            MaxHeight = 24,
            Height = 24,
            Width = 24,
            Command = new RelayCommand(ToggleDropDown)
        };
        _dropDown.Bind(AutomationProperties.NameProperty, ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.ToBinding());

        _search.InnerRightContent = new Grid
        {
            Margin = new Thickness(0, 0, 4, 0),
            Children = { _dropDown, _clear }
        };
        var selector = new Panel { Children = { _search, _popup } };
        _popup.PlacementTarget = _search;
        selector.Bind(WidthProperty, CompiledBinding.Create<NamespaceScopePicker, double>(x => x.PickerWidth, source: this));
        selector.Bind(IsEnabledProperty, CompiledBinding.Create<NamespaceScopePicker, bool>(x => x.IsSelectionEnabled, source: this));
        selector.MinWidth = 140;
        selector.Height = 32;
        selector.MaxHeight = 32;
        selector.Margin = new Thickness(0, 0, 2, 0);

        var link = new ToggleButton
        {
            Margin = new Thickness(0, 0, 2, 0),
            Content = new FluentIcon { Icon = Icon.Link }
        };
        ToolTip.SetTip(link, ClustersLanguageManager.Instance.NamespaceScopePicker_LinkNamespaces.CurrentValue()!);
        link.Bind(ToggleButton.IsCheckedProperty, CompiledBinding.Create<NamespaceScopePicker, bool>(x => x.IsSelectionLinked, source: this, mode: BindingMode.TwoWay));
        link.Bind(IsEnabledProperty, CompiledBinding.Create<NamespaceScopePicker, bool>(x => x.IsLinkEnabled, source: this));

        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { selector, link }
        };
        Bind(AutomationProperties.NameProperty, ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.ToBinding());
    }

    internal bool IsDropDownOpen
    {
        get => _popup.IsOpen;
        set
        {
            if (value)
                OpenDropDown(preserveEditorFocus: _search.IsFocused);
            else
                CloseDropDown();
        }
    }

    internal IList? SelectedItems => SelectedNamespaces;
    internal IEnumerable? ItemsSource => Namespaces;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PropertyChanged += OnOwnerPropertyChanged;
        SubscribeSource();
        SubscribeSelection();
        _formatSubscription = ClustersLanguageManager.Instance.NamespaceScopePicker_SelectedCount.Subscribe(value =>
        {
            _countFormat = value ?? throw new InvalidOperationException("The selected namespace count format is missing.");
            UpdatePresentation();
        });
        RefreshResults();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        PropertyChanged -= OnOwnerPropertyChanged;
        if (_source is not null)
            _source.CollectionChanged -= OnSourceChanged;
        if (_selection is not null)
            _selection.CollectionChanged -= OnSelectionChanged;
        _source = null;
        _selection = null;
        _formatSubscription?.Dispose();
        _formatSubscription = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == NamespacesProperty)
        {
            SubscribeSource();
            RefreshResults();
        }
        else if (e.Property == SelectedNamespacesProperty)
        {
            SubscribeSelection();
            UpdateSelectionPresentation();
        }
        else if (e.Property == IsSelectionEnabledProperty && !IsSelectionEnabled)
        {
            if (_popup.IsOpen)
                CloseDropDown(restoreFocus: false);
        }
    }

    private void SubscribeSource()
    {
        if (_source is not null)
            _source.CollectionChanged -= OnSourceChanged;
        _source = Namespaces as INotifyCollectionChanged;
        if (_source is not null)
            _source.CollectionChanged += OnSourceChanged;
    }

    private void SubscribeSelection()
    {
        if (_selection is not null)
            _selection.CollectionChanged -= OnSelectionChanged;
        _selection = SelectedNamespaces as INotifyCollectionChanged;
        if (_selection is not null)
            _selection.CollectionChanged += OnSelectionChanged;
    }

    private void OnSourceChanged(object? sender, NotifyCollectionChangedEventArgs e) => RefreshResults();

    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => UpdateSelectionPresentation();

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        _preserveSearchOnClose = false;
        if (_search.Text?.Length > 0)
            OpenDropDown(preserveEditorFocus: true);
        RefreshResults();
    }

    private void OnSearchGotFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button)
            OpenDropDown(preserveEditorFocus: true);
    }

    private void OnSearchLostFocus(object? sender, RoutedEventArgs e) => UpdatePresentation();

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseDropDown();
            e.Handled = true;
        }
        else if (e.Key == Key.Tab)
        {
            CloseDropDown(restoreFocus: false);
        }
        else if (e.Key is Key.F4 or Key.Down or Key.Up)
        {
            var wasOpen = _popup.IsOpen;
            var selectedIndex = _results.SelectedIndex;
            OpenDropDown(preserveEditorFocus: true);
            if (e.Key != Key.F4 && _results.ItemCount > 0)
            {
                var nextIndex = !wasOpen || selectedIndex < 0
                    ? e.Key == Key.Up ? _results.ItemCount - 1 : 0
                    : Math.Clamp(selectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _results.ItemCount - 1);
                _results.SelectedIndex = nextIndex;
                _results.ScrollIntoView(nextIndex);
            }
            e.Handled = true;
        }
        else if ((e.Key == Key.Return || e.Key == Key.Space)
            && _popup.IsOpen
            && _results.SelectedItem is V1Namespace selected)
        {
            Commit(selected);
            e.Handled = true;
        }
    }

    private void OnResultsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Return or Key.Space)
        {
            Commit(_results.SelectedItem as V1Namespace);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape || e.Key == Key.Tab)
        {
            CloseDropDown();
            e.Handled = e.Key == Key.Escape;
        }
    }

    private void OnResultsPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_results).Properties.IsLeftButtonPressed)
            return;
        var item = (e.Source as StyledElement)?.DataContext as V1Namespace;
        if (item is null)
            return;
        Commit(item);
        e.Handled = true;
    }

    private void Commit(V1Namespace? item)
    {
        if (!IsSelectionEnabled || item is null || SelectedNamespaces is not { } selected)
            return;
        if (selected.IsReadOnly || selected.IsFixedSize)
            return;

        var selectedIndex = _results.SelectedIndex;
        if (selected.Contains(item))
            selected.Remove(item);
        else
            selected.Add(item);
        UpdateSelectionPresentation();
        _results.SelectedIndex = selectedIndex;
        _search.Focus();
        Dispatcher.UIThread.Post(
            () => _results.SelectedIndex = selectedIndex,
            DispatcherPriority.Background);
    }

    private void ClearSelection()
    {
        if (!IsSelectionEnabled)
            return;
        if (SelectedNamespaces is { IsReadOnly: true } or { IsFixedSize: true })
            return;
        _searchBeforeClear = _search.Text;
        SelectedNamespaces?.Clear();
        _search.Text = _searchBeforeClear;
        _preserveSearchOnClose = true;
        UpdateSelectionPresentation();
    }

    private void ToggleDropDown()
    {
        if (_popup.IsOpen)
        {
            CloseDropDown();
            return;
        }

        OpenDropDown(preserveEditorFocus: true);
        _search.Focus();
    }

    private void OpenDropDown(bool preserveEditorFocus = false)
    {
        if (!preserveEditorFocus && _search.IsFocused)
            Focus();
        if (!_popup.IsOpen)
            RefreshResults();
        _popupSurface.MinWidth = PickerWidth;
        _search.IsVisible = true;
        _popup.IsOpen = true;
        UpdatePresentation();
    }

    private void CloseDropDown(bool restoreFocus = true)
    {
        _restoreFocusOnClose = restoreFocus;
        _popup.IsOpen = false;
        _search.Text = string.Empty;
        if (restoreFocus)
            this.Focus();
        UpdatePresentation();
    }

    private void OnPopupClosed(object? sender, EventArgs e)
    {
        if (!_preserveSearchOnClose)
            _search.Text = string.Empty;
        else
            _search.Text = _searchBeforeClear;
        _preserveSearchOnClose = false;
        _searchBeforeClear = null;
        if (_restoreFocusOnClose)
            Focus();
        _restoreFocusOnClose = true;
        UpdatePresentation();
    }

    private void RefreshResults()
    {
        if (_results is null)
            return;

        var query = _search.Text ?? string.Empty;
        var namespaces = Namespaces?.OfType<V1Namespace>().ToArray() ?? [];
        var matches = namespaces
            .Where(ns => ns.Metadata?.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();
        ReconcileFilteredResults(matches);
        _status.Text = matches.Length == 0
            ? (namespaces.Length > 0
                ? ClustersLanguageManager.Instance.NamespaceScopePicker_NoMatches.CurrentValue()
                : ClustersLanguageManager.Instance.NamespaceScopePicker_NoNamespaces.CurrentValue())
            : null;
        _status.IsVisible = matches.Length == 0;
        _results.IsVisible = matches.Length > 0;
        UpdateSelectionPresentation();
    }

    private void UpdateSelectionPresentation()
    {
        UpdatePresentation();
        foreach (var check in _results.GetVisualDescendants().OfType<FluentIcon>())
        {
            if (check.DataContext is V1Namespace namespaceValue)
                check.Opacity = SelectedNamespaces?.Contains(namespaceValue) == true ? 1 : 0;
        }
    }

    private void ReconcileFilteredResults(IReadOnlyList<V1Namespace> matches)
    {
        for (var index = 0; index < matches.Count; index++)
        {
            var match = matches[index];
            if (index < _filtered.Count && ReferenceEquals(_filtered[index], match))
                continue;

            var existingIndex = _filtered.IndexOf(match);
            if (existingIndex >= 0)
                _filtered.Move(existingIndex, index);
            else
                _filtered.Insert(index, match);
        }

        while (_filtered.Count > matches.Count)
            _filtered.RemoveAt(_filtered.Count - 1);
    }

    private void UpdatePresentation()
    {
        var count = SelectedNamespaces?.Count ?? 0;
        var names = SelectedNamespaces?
            .OfType<V1Namespace>()
            .Select(ns => ns.Metadata?.Name)
            .Where(name => name is not null)
            .ToArray() ?? [];
        var selectedNames = names.Length == 0 ? null : string.Join(", ", names);
        ToolTip.SetTip(this, selectedNames);
        AutomationProperties.SetHelpText(this, selectedNames);
        var isEditing = _popup.IsOpen || _search.IsFocused;
        if (isEditing || count == 0)
            _search.PlaceholderText = ClustersLanguageManager.Instance.NamespaceScopePicker_SelectNamespace.CurrentValue();
        else if (count == 1 && names.Length == 1)
            _search.PlaceholderText = names[0];
        else
            _search.PlaceholderText = string.Format(CultureInfo.CurrentCulture, _countFormat, count);
        var canMutateSelection = SelectedNamespaces is { IsReadOnly: false, IsFixedSize: false };
        _clear.IsVisible = count > 0 && canMutateSelection;
        _clear.IsEnabled = canMutateSelection;
        _dropDown.IsVisible = count == 0;
    }
}
