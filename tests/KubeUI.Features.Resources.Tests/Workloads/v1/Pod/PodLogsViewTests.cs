using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Xaml.Interactivity;
using AvaloniaEdit;
using k8s;
using k8s.Models;
using KubeUI.Controls.Layout;
using KubeUI.Features.Resources.Workloads.v1.Pod.Behaviors;
using KubeUI.Features.Resources.Workloads.v1.Pod.Services;
using KubeUI.Features.Resources.Workloads.v1.Pod.ViewModels;
using KubeUI.Features.Resources.Workloads.v1.Pod.Views;
using FluentIcons.Avalonia;
using Microsoft.Extensions.Logging;
using Shouldly;
using TreeComboBox = Ursa.Controls.TreeComboBox;

namespace KubeUI.Features.Resources.Tests.Workloads.v1.Pod;

public sealed class PodLogsViewTests
{
    [AvaloniaFact]
    public async Task copy_context_menu_item_uses_a_direct_command()
    {
        using var viewModel = Application.Current.GetRequiredTestService<PodLogsViewModel>();
        using var window = Application.Current.CreateTestWindow(width: 800, height: 600);
        PodLogsView view = new() { DataContext = viewModel };

        window.Content = view;
        window.Show();
        await TestApplicationExtensions.WaitForUiAsync(TestContext.Current.CancellationToken);

        var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
        editor.KeyBindings.ShouldContain(binding => binding.Gesture == new KeyGesture(Key.C, KeyModifiers.Control));
        view.KeyBindings.ShouldBeEmpty();
        var contextMenu = editor.ContextMenu.ShouldBeOfType<ContextMenu>();
        var copyItem = contextMenu.Items.OfType<MenuItem>().Single();

        copyItem.Command.ShouldNotBeNull();
        Interaction.GetBehaviors(copyItem).ShouldBeEmpty();
        copyItem.HotKey.ShouldBeNull();
        copyItem.InputGesture.ShouldBe(new KeyGesture(Key.C, KeyModifiers.Control));
    }

    [AvaloniaTheory]
    [InlineData("", "keep", false, "")]
    [InlineData("skip\nkeep", "", false, "skip\nkeep")]
    [InlineData("skip\nkeep", "missing", false, "")]
    [InlineData("skip\r\nkeep\r\nlast", "keep", false, "keep\r\n")]
    [InlineData("keep keep\nskip\nkeep", "keep", false, "keep keep\nkeep")]
    [InlineData("skip\nkeep", "(?=keep)", true, "keep")]
    [InlineData("skip\nkeep", "\\z", true, "keep")]
    [InlineData("skip\nalpha\nbeta\nlast", "alpha\\nbeta", true, "alpha\nbeta\n")]
    public async Task filter_handles_empty_queries_line_endings_and_regex_boundaries(
        string source, string query, bool regex, string expected)
    {
        TextEditor editor = new() { Document = new AvaloniaEdit.Document.TextDocument(source) };
        PodLogsEditorBehavior behavior = new();
        var behaviors = Interaction.GetBehaviors(editor);
        behaviors.Add(behavior);
        Window window = new() { Content = editor, Width = 800, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var search = editor.SearchPanel.ShouldNotBeNull();
            search.Open();
            await WaitForAsync(() => search.GetVisualDescendants().OfType<ToggleButton>()
                .Any(button => button.Classes.Contains("PodLogsFilterToggle")));
            var toggle = search.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => button.Classes.Contains("PodLogsFilterToggle"));
            var original = editor.Document;
            search.UseRegex = regex;
            search.SearchPattern = query;
            toggle.IsChecked = true;
            await WaitForAsync(() => editor.Document.Text == expected);
            original.Text.ShouldBe(source);
            toggle.IsChecked = false;
            editor.Document.ShouldBeSameAs(original);
            search.SearchPattern.ShouldBe(query);
        }
        finally
        {
            behaviors.Remove(behavior);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task active_filter_tracks_replacement_clear_and_detach_without_retaining_old_source()
    {
        TextEditor editor = new() { Document = new AvaloniaEdit.Document.TextDocument("keep old\nskip") };
        PodLogsEditorBehavior behavior = new();
        var behaviors = Interaction.GetBehaviors(editor);
        behaviors.Add(behavior);
        Window window = new() { Content = editor, Width = 800, Height = 600 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var search = editor.SearchPanel.ShouldNotBeNull();
            search.Open();
            await WaitForAsync(() => search.GetVisualDescendants().OfType<ToggleButton>()
                .Any(button => button.Classes.Contains("PodLogsFilterToggle")));
            var toggle = search.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => button.Classes.Contains("PodLogsFilterToggle"));
            var original = editor.Document;
            search.SearchPattern = "keep";
            toggle.IsChecked = true;
            await WaitForAsync(() => editor.Document.Text == "keep old\n");
            editor.Document = null;
            original.Text = "keep removed source";
            editor.Document.ShouldBeNull();
            var replacement = new AvaloniaEdit.Document.TextDocument("skip\nkeep new");
            editor.Document = replacement;
            await WaitForAsync(() => editor.Document.Text == "keep new");
            original.Text = "keep stale";
            editor.Document.Text.ShouldBe("keep new");
            replacement.Text = string.Empty;
            await WaitForAsync(() => string.IsNullOrEmpty(editor.Document.Text));
            replacement.Text = "keep resumed";
            await WaitForAsync(() => editor.Document.Text == "keep resumed");
            behaviors.Remove(behavior).ShouldBeTrue();
            editor.Document.ShouldBeSameAs(replacement);
            search.GetVisualDescendants().OfType<ToggleButton>()
                .Any(button => button.Classes.Contains("PodLogsFilterToggle")).ShouldBeFalse();
            var detachedDisplay = editor.Document;
            original.Text = "keep detached";
            search.SearchPattern = "missing";
            editor.Document.ShouldBeSameAs(detachedDisplay);
            editor.Document.Text.ShouldBe("keep resumed");
        }
        finally
        {
            behaviors.Remove(behavior);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task normal_multiline_filter_rebuilds_when_append_completes_a_match()
    {
        AvaloniaEdit.Document.TextDocument source = new("prefix\nalpha\n");
        TextEditor editor = new() { Document = source };
        PodLogsEditorBehavior behavior = new();
        var behaviors = Interaction.GetBehaviors(editor);
        behaviors.Add(behavior);
        Window window = new() { Content = editor, Width = 800, Height = 600 };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var search = editor.SearchPanel.ShouldNotBeNull();
            search.Open();
            await WaitForAsync(() => search.GetVisualDescendants().OfType<ToggleButton>()
                .Any(button => button.Classes.Contains("PodLogsFilterToggle")));
            var toggle = search.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => button.Classes.Contains("PodLogsFilterToggle"));

            search.SearchPattern = "alpha\nbeta";
            toggle.IsChecked = true;
            await WaitForAsync(() => string.IsNullOrEmpty(editor.Document.Text));

            await Dispatcher.UIThread.InvokeAsync(() => source.Insert(source.TextLength, "beta"));

            await WaitForAsync(() => editor.Document.Text == "alpha\nbeta");
        }
        finally
        {
            behaviors.Remove(behavior);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task scope_switch_updates_pod_name_selector_and_controller_button()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        var pod = CreatePod();
        V1ReplicaSet replicaSet = new()
        {
            Metadata = new V1ObjectMeta { Name = "app-rs", NamespaceProperty = "default" },
        };
        V1Deployment deployment = new()
        {
            Metadata = new V1ObjectMeta { Name = "app", NamespaceProperty = "default" },
        };
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = pod,
            ContainerName = "app",
            SessionResolution = new PodLogSessionResolution(
                pod,
                "app",
                [pod],
                false,
                false,
                replicaSet),
        };
        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var sourcesSelector = view.GetVisualDescendants()
                .OfType<TreeComboBox>()
                .Single();
            var selectionControls = sourcesSelector.Parent.ShouldBeOfType<StackPanel>();
            bool? selected = null;
            PodLogSourceTreeNode templateNode = new(
                PodLogSourceNodeKind.Container, "test", "app", pod, true,
                (_, value) => selected = value);
            var sourceCheckBox = sourcesSelector.ItemTemplate.ShouldNotBeNull()
                .Build(templateNode).ShouldBeOfType<CheckBox>();
            sourceCheckBox.Content.ShouldBe("app");
            sourceCheckBox.IsChecked.ShouldBe(true);
            sourceCheckBox.IsChecked = false;
            templateNode.IsChecked.ShouldBe(false);
            selected.ShouldBe(false);
            templateNode.UpdateIsChecked(null);
            sourceCheckBox.IsChecked.ShouldBeNull();
            templateNode.UpdateIsChecked(true);
            sourceCheckBox.IsChecked.ShouldBe(true);
            var logControlsBar = selectionControls.Parent.ShouldBeOfType<CompactToolbar>();
            var actionControls = logControlsBar.Trailing.ShouldBeOfType<StackPanel>();
            actionControls.Children
                .OfType<TemplatedControl>()
                .Select(control => ToolTip.GetTip(control))
                .ShouldBe(
                [
                    ResourcesLanguageManager.Instance.PodLogsView_Clear.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_Download.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_FollowLogs.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_Controller.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_Previous.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_Timestamps.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_ShowResourceNames.CurrentValue()!,
                    ResourcesLanguageManager.Instance.PodLogsView_WordWrap.CurrentValue()!,
                ]);
            Control controllerButton = view.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => ReferenceEquals(button.Command, viewModel.JumpToControlledByLogsCommand));
            var followLogsButton = view.GetVisualDescendants()
                .OfType<ToggleButton>()
                .Single(button => Equals(ToolTip.GetTip(button), ResourcesLanguageManager.Instance.PodLogsView_FollowLogs.CurrentValue()!));
            var clearButton = view.GetVisualDescendants()
                .OfType<Button>()
                .Single(button => ReferenceEquals(button.Command, viewModel.ClearCommand));
            viewModel.SelectedScopeItems.Single().DisplayName.ShouldBe("Pod/default/app-7c9dd9f4f4-abcde");
            logControlsBar.Margin.ShouldBe(new Thickness(0, 2));
            logControlsBar.Children.Count.ShouldBe(2);
            Grid.GetRow(logControlsBar).ShouldBe(0);
            view.GetVisualDescendants().OfType<Ursa.Controls.MultiComboBox>().ShouldBeEmpty();
            sourcesSelector.Width.ShouldBe(300);
            sourcesSelector.PlaceholderText.ShouldBe(ResourcesLanguageManager.Instance.PodLogsView_Sources.CurrentValue()!);
            controllerButton.IsVisible.ShouldBeTrue();
            followLogsButton.Content
                .ShouldBeOfType<FluentIcon>()
                .Icon.ShouldBe(FluentIcons.Common.Icon.ArrowDownload);
            followLogsButton.IsVisible.ShouldBeTrue();
            followLogsButton.IsEnabled.ShouldBeTrue();
            followLogsButton.IsChecked.ShouldBe(true);
            clearButton.Content
                .ShouldBeOfType<FluentIcon>()
                .Icon.ShouldBe(FluentIcons.Common.Icon.Broom);
            actionControls.Children.OfType<Border>().ShouldBeEmpty();
            viewModel.Title.ShouldBe("Pod Logs");

            viewModel.AutoScrollToBottom = false;
            Dispatcher.UIThread.RunJobs();

            followLogsButton.IsVisible.ShouldBeTrue();
            followLogsButton.IsEnabled.ShouldBeTrue();
            followLogsButton.IsChecked.ShouldBe(false);

            var secondPod = CreatePod();
            secondPod.Metadata.Name = "app-second";
            secondPod.Metadata.Uid = "pod-second-uid";
            viewModel.SetScopes([pod, secondPod], V1Pod.KubeKind);
            Dispatcher.UIThread.RunJobs();

            sourcesSelector.IsVisible.ShouldBeTrue();

            viewModel.Object = deployment;
            viewModel.SessionResolution = new PodLogSessionResolution(
                pod,
                "app",
                [pod],
                true,
                false,
                null);
            Dispatcher.UIThread.RunJobs();

            viewModel.SelectedScopeItems.Single().DisplayName.ShouldBe("Deployment/default/app");
            viewModel.Title.ShouldBe("Deployment Logs");
            sourcesSelector.IsVisible.ShouldBeTrue();
            controllerButton.IsVisible.ShouldBeFalse();
            viewModel.Title.ShouldBe("Deployment Logs");

            deployment.Metadata.NamespaceProperty = null;
            viewModel.Object = null;
            viewModel.Object = deployment;
            Dispatcher.UIThread.RunJobs();

            viewModel.SelectedScopeItems.Single().DisplayName.ShouldBe("Deployment/app");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task resource_name_toggle_is_selected_when_multiple_pods_are_viewed()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
        };

        var secondPod = CreatePod();
        secondPod.Metadata.Name = "app-second";
        secondPod.Metadata.Uid = "pod-second-uid";
        SetResolvedSources(viewModel, [viewModel.Object.ShouldBeOfType<V1Pod>(), secondPod]);

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var toggle = view.GetVisualDescendants()
                .OfType<ToggleButton>()
                .Single(control => Equals(ToolTip.GetTip(control), ResourcesLanguageManager.Instance.PodLogsView_ShowResourceNames.CurrentValue()!));
            viewModel.ShowResourceNames.ShouldBeTrue();
            toggle.IsEnabled.ShouldBeTrue();
            toggle.IsChecked.ShouldBe(true);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task resource_name_toggle_is_selected_when_all_containers_are_viewed()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = string.Empty,
        };
        var sourcePod = viewModel.Object.ShouldBeOfType<V1Pod>();
        sourcePod.Spec!.Containers =
        [
            new V1Container { Name = "app" },
            new V1Container { Name = "sidecar" },
            new V1Container { Name = "metrics" },
        ];
        SetResolvedSources(viewModel, [sourcePod]);

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var toggle = view.GetVisualDescendants()
                .OfType<ToggleButton>()
                .Single(control => Equals(ToolTip.GetTip(control), ResourcesLanguageManager.Instance.PodLogsView_ShowResourceNames.CurrentValue()!));
            viewModel.ShowResourceNames.ShouldBeTrue();
            toggle.IsEnabled.ShouldBeTrue();
            toggle.IsChecked.ShouldBe(true);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task follow_logs_button_remains_enabled_at_and_away_from_the_bottom()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            ScrollOffset = new Vector(0, 100000),
            Logs = new AvaloniaEdit.Document.TextDocument(CreateManyLines(300)),
        };
        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var followLogsButton = view.GetVisualDescendants()
                .OfType<ToggleButton>()
                .Single(button => Equals(ToolTip.GetTip(button), ResourcesLanguageManager.Instance.PodLogsView_FollowLogs.CurrentValue()!));
            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var scrollViewer = await WaitForScrollViewerAsync(editor);
            viewModel.FollowLogs();
            await WaitForAsync(() => scrollViewer.Offset.Y >= scrollViewer.ScrollBarMaximum.Y - 1.0);
            followLogsButton.IsVisible.ShouldBeTrue();
            followLogsButton.IsEnabled.ShouldBeTrue();
            followLogsButton.IsChecked.ShouldBe(true);

            await Dispatcher.UIThread.InvokeAsync(() => scrollViewer.Offset = new Vector(scrollViewer.Offset.X, 80));
            await WaitForAsync(() => !viewModel.AutoScrollToBottom && followLogsButton.IsEnabled);

            followLogsButton.IsChecked = true;
            await WaitForAsync(
                () => viewModel.AutoScrollToBottom
                    && followLogsButton.IsEnabled
                    && followLogsButton.IsChecked == true
                    && scrollViewer.Offset.Y >= scrollViewer.ScrollBarMaximum.Y - 1.0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task follow_logs_button_remains_enabled_when_resizing_creates_vertical_overflow()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            Logs = new AvaloniaEdit.Document.TextDocument(CreateManyLines(20)),
        };
        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 600,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var followLogsButton = view.GetVisualDescendants()
                .OfType<ToggleButton>()
                .Single(button => Equals(ToolTip.GetTip(button), ResourcesLanguageManager.Instance.PodLogsView_FollowLogs.CurrentValue()!));
            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var scrollViewer = await WaitForScrollViewerAsync(editor);
            await WaitForAsync(() => scrollViewer.ScrollBarMaximum.Y == 0);
            followLogsButton.IsEnabled.ShouldBeTrue();
            followLogsButton.IsChecked.ShouldBe(true);

            window.Height = 180;

            await WaitForAsync(() => scrollViewer.ScrollBarMaximum.Y > 0);
            await WaitForAsync(() => viewModel.AutoScrollToBottom
                && scrollViewer.Offset.Y >= scrollViewer.ScrollBarMaximum.Y - 1.0
                && followLogsButton.IsEnabled);
            followLogsButton.IsEnabled.ShouldBeTrue();
            followLogsButton.IsChecked.ShouldBe(true);

            await Dispatcher.UIThread.InvokeAsync(() =>
                scrollViewer.Offset = new Vector(scrollViewer.Offset.X, scrollViewer.ScrollBarMaximum.Y - 4));
            await WaitForAsync(() => viewModel.AutoScrollToBottom);
            followLogsButton.IsChecked.ShouldBe(true);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task view_installs_the_avaloniaedit_search_panel_and_behavior()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };

        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 600,
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            editor.SearchPanel.ShouldNotBeNull();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task search_panel_contains_a_pod_log_filter_toggle()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            editor.SearchPanel.ShouldNotBeNull().Open();
            await WaitForAsync(() => view.GetVisualDescendants().OfType<TextBox>().Any());

            await WaitForAsync(
                () => editor.SearchPanel
                    .GetVisualDescendants()
                    .OfType<ToggleButton>()
                    .Any(button => button.Classes.Contains("PodLogsFilterToggle")));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task filter_toggle_uses_search_panel_options_to_filter_displayed_lines()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            Logs = new AvaloniaEdit.Document.TextDocument("keep keep first\nkeepable\nskip this\nKEEP second keep"),
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var searchPanel = editor.SearchPanel.ShouldNotBeNull();
            searchPanel.Open();
            await WaitForAsync(() => view.GetVisualDescendants().OfType<TextBox>().Any());
            ToggleButton? filterToggle = null;
            await WaitForAsync(() =>
            {
                filterToggle = view.GetVisualDescendants()
                    .OfType<ToggleButton>()
                    .SingleOrDefault(button => button.Classes.Contains("PodLogsFilterToggle"));
                return filterToggle is not null;
            });

            searchPanel.SearchPattern = "keep";
            filterToggle!.IsChecked = true;

            await WaitForAsync(() => editor.Document.Text == "keep keep first\nkeepable\nKEEP second keep");
            var expectedMatchCount = string.Format(CultureInfo.InvariantCulture, SR.SearchXMatches, 5);
            await WaitForAsync(
                () => searchPanel.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Any(textBlock => textBlock.Text == expectedMatchCount));
            editor.Document.ShouldNotBeSameAs(viewModel.Logs);
            viewModel.Logs.Text.ShouldBe("keep keep first\nkeepable\nskip this\nKEEP second keep");

            filterToggle.IsChecked = false;
            await WaitForAsync(() => ReferenceEquals(editor.Document, viewModel.Logs));
            var expectedSearchPosition = string.Format(CultureInfo.InvariantCulture, SR.SearchXOfY, 1, 5);
            await WaitForAsync(
                () => searchPanel.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Any(textBlock => textBlock.Text == expectedSearchPosition));

            filterToggle.IsChecked = true;
            await WaitForAsync(() => editor.Document.Text == "keep keep first\nkeepable\nKEEP second keep");

            searchPanel.WholeWords = true;
            searchPanel.MatchCase = true;
            searchPanel.SearchPattern = "KEEP";
            await WaitForAsync(() => editor.Document.Text == "KEEP second keep");

            searchPanel.UseRegex = true;
            searchPanel.SearchPattern = "^KEEP";
            await WaitForAsync(() => editor.Document.Text == "KEEP second keep");

            searchPanel.SearchPattern = "[";
            viewModel.Logs.Insert(0, "unrelated output\n");
            editor.Document.Text.ShouldBe("KEEP second keep");
            searchPanel.SearchPattern = "^KEEP";
            await WaitForAsync(() => editor.Document.Text == "KEEP second keep");

            searchPanel.MatchCase = false;
            searchPanel.WholeWords = false;
            searchPanel.UseRegex = false;
            searchPanel.SearchPattern = "keep";
            await WaitForAsync(() => editor.Document.Text == "keep keep first\nkeepable\nKEEP second keep");

            viewModel.Logs.Insert(viewModel.Logs.TextLength, "\nkeep third");
            await WaitForAsync(() => editor.Document.Text == "keep keep first\nkeepable\nKEEP second keep\nkeep third");

            searchPanel.FindNext(0);
            var displayedVersion = editor.Document.Version;
            var selectedText = editor.SelectedText;
            viewModel.Logs.Insert(0, "unrelated output\n");
            editor.Document.Version.ShouldBeSameAs(displayedVersion);
            editor.SelectedText.ShouldBe(selectedText);

            searchPanel.Close();
            await WaitForAsync(() => ReferenceEquals(editor.Document, viewModel.Logs));
            filterToggle.IsChecked.ShouldBe(false);
            searchPanel.Open();
            filterToggle.IsChecked = true;
            await WaitForAsync(() => editor.Document.Text == "keep keep first\nkeepable\nKEEP second keep\nkeep third");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task filter_keeps_all_lines_spanned_by_a_regex_match_for_search_count()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            Logs = new AvaloniaEdit.Document.TextDocument("alpha\nmiddle\nomega"),
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };
        Window window = new()
        {
            Content = view,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var searchPanel = editor.SearchPanel.ShouldNotBeNull();
            searchPanel.Open();
            await WaitForAsync(() => view.GetVisualDescendants().OfType<TextBox>().Any());

            ToggleButton? filterToggle = null;
            await WaitForAsync(() =>
            {
                filterToggle = view.GetVisualDescendants()
                    .OfType<ToggleButton>()
                    .SingleOrDefault(button => button.Classes.Contains("PodLogsFilterToggle"));
                return filterToggle is not null;
            });

            searchPanel.UseRegex = true;
            searchPanel.SearchPattern = "alpha[\\s\\S]*omega";
            filterToggle!.IsChecked = true;

            await WaitForAsync(() => editor.Document.Text == "alpha\nmiddle\nomega");
            var expectedSearchCount = SR.Search1Match;
            await WaitForAsync(
                () => searchPanel.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Any(textBlock => textBlock.Text == expectedSearchCount));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task view_disposes_textmate_installation_when_unloaded()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };

        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 600,
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var behavior = Interaction.GetBehaviors(editor).OfType<PodLogsEditorBehavior>().Single();
            behavior.IsTextMateInstalled.ShouldBeTrue();

            var application = Application.Current.ShouldNotBeNull();
            var originalTheme = application.RequestedThemeVariant;
            try
            {
                application.RequestedThemeVariant = global::Avalonia.Styling.ThemeVariant.Light;
                Dispatcher.UIThread.RunJobs();
                behavior.IsTextMateInstalled.ShouldBeTrue();
                application.RequestedThemeVariant = global::Avalonia.Styling.ThemeVariant.Dark;
                Dispatcher.UIThread.RunJobs();
                behavior.IsTextMateInstalled.ShouldBeTrue();
            }
            finally
            {
                application.RequestedThemeVariant = originalTheme;
            }

            window.Content = null;
            Dispatcher.UIThread.RunJobs();

            behavior.IsTextMateInstalled.ShouldBeFalse();

            window.Content = view;
            Dispatcher.UIThread.RunJobs();

            editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            behavior = Interaction.GetBehaviors(editor).OfType<PodLogsEditorBehavior>().Single();
            behavior.IsTextMateInstalled.ShouldBeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void editor_behavior_detaches_cleanly_after_scroll_state_changes()
    {
        TextEditor editor = new();
        PodLogsEditorBehavior behavior = new();
        var behaviors = Interaction.GetBehaviors(editor);
        behaviors.Add(behavior);
        Window window = new()
        {
            Content = editor,
            Width = 800,
            Height = 600,
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            behavior.AutoScrollToBottom = false;
            behavior.AutoScrollToBottom = false;
            behavior.ScrollOffset = new Vector(8, 16);
            behavior.FollowLogsRequested = true;
            Dispatcher.UIThread.RunJobs();

            behaviors.Remove(behavior).ShouldBeTrue();

            behavior.FollowLogsRequested.ShouldBeFalse();
            behavior.ScrollOffset.ShouldBe(default);
            behavior.AutoScrollToBottom.ShouldBeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task paused_status_is_vertically_centered_and_resume_following_is_an_icon_button()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
        };
        PodLogsView view = new() { DataContext = viewModel };
        using var window = Application.Current.CreateTestWindow(width: 1200, height: 300, content: view);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        viewModel.AutoScrollToBottom = false;
        var pausedText = ResourcesLanguageManager.Instance.PodLogsView_UpdatesPaused.CurrentValue()!;
        await WaitForAsync(() => view.GetVisualDescendants().OfType<TextBlock>()
            .Any(text => text.Text == pausedText));
        TestScreenshot.CaptureIfEnabled(window, "PodLogsToolbar");

        var toolbar = view.GetVisualDescendants().OfType<CompactToolbar>().Single();
        var status = view.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == pausedText);
        status.VerticalAlignment.ShouldBe(VerticalAlignment.Center);
        status.Bounds.Height.ShouldBeLessThan(toolbar.Bounds.Height);
        status.TranslatePoint(new Point(0, status.Bounds.Height / 2), toolbar)!.Value.Y
            .ShouldBe(toolbar.Bounds.Height / 2, tolerance: 1d);

        var resume = view.GetVisualDescendants().OfType<Button>()
            .Single(button => ReferenceEquals(button.Command, viewModel.FollowLogsCommand));
        resume.IsVisible.ShouldBeTrue();
        ToolTip.GetTip(resume).ShouldBe(ResourcesLanguageManager.Instance.PodLogsView_ResumeFollowing.CurrentValue()!);
        resume.Content.ShouldBeOfType<FluentIcon>()
            .Icon.ShouldBe(FluentIcons.Common.Icon.ArrowDownload);

        resume.Command!.Execute(null);
        await WaitForAsync(() => viewModel.AutoScrollToBottom && !viewModel.IsDisplayPaused);
    }

    [AvaloniaFact]
    public async Task sources_tree_combo_does_not_increase_the_toolbar_height()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };

        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var sourcesSelector = view.GetVisualDescendants()
                .OfType<TreeComboBox>()
                .Single();
            Control topBar = view.GetVisualDescendants()
                .OfType<CompactToolbar>()
                .Single();

            topBar.Bounds.Height.ShouldBeLessThanOrEqualTo(32);
            sourcesSelector.Bounds.Height.ShouldBeLessThanOrEqualTo(32);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task view_follows_initial_logs_after_the_editor_is_measured()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            Logs = new AvaloniaEdit.Document.TextDocument(CreateManyLines(300)),
        };

        PodLogsView view = new() { DataContext = viewModel };
        Window window = new() { Content = view, Width = 800, Height = 300 };
        window.Show();
        try
        {
            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var scrollViewer = await WaitForScrollViewerAsync(editor);
            await WaitForAsync(() => scrollViewer.ScrollBarMaximum.Y > 0);
            await WaitForAsync(() => scrollViewer.Offset.Y >= scrollViewer.ScrollBarMaximum.Y - 1.0);

            viewModel.AutoScrollToBottom.ShouldBeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task view_sticks_to_bottom_when_logs_append_while_pinned()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            AutoScrollToBottom = true,
            ScrollOffset = new Vector(0, 100000),
            Logs = new AvaloniaEdit.Document.TextDocument(CreateManyLines(200)),
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };

        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var scrollViewer = await WaitForScrollViewerAsync(editor);
            viewModel.FollowLogs();
            await WaitForAsync(() => scrollViewer.Offset.Y >= scrollViewer.ScrollBarMaximum.Y - 1.0);

            var previousBottom = scrollViewer.Offset.Y;
            await Dispatcher.UIThread.InvokeAsync(() => viewModel.Logs.Insert(viewModel.Logs.TextLength, Environment.NewLine + "tail line"));

            await WaitForAsync(() => scrollViewer.Offset.Y > previousBottom);
            scrollViewer.Offset.Y.ShouldBeGreaterThan(previousBottom);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task view_does_not_force_scroll_when_reader_has_moved_away_from_the_bottom()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            AutoScrollToBottom = true,
            ScrollOffset = new Vector(0, 80),
            Logs = new AvaloniaEdit.Document.TextDocument(CreateManyLines(300)),
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };

        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var scrollViewer = await WaitForScrollViewerAsync(editor);
            await WaitForAsync(() => Math.Abs(scrollViewer.Offset.Y - 80) < 1.0);

            var beforeAppend = scrollViewer.Offset.Y;
            await Dispatcher.UIThread.InvokeAsync(() => viewModel.Logs.Insert(viewModel.Logs.TextLength, Environment.NewLine + "older line"));

            await WaitForAsync(() => Math.Abs(scrollViewer.Offset.Y - beforeAppend) < 1.0);
            scrollViewer.Offset.Y.ShouldBe(beforeAppend, tolerance: 1.0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task view_jumps_to_present_when_requested()
    {
        using var workspace = await Application.Current.CreateClusterAsync();
        var services = Application.Current.GetTestServices();
        using PodLogsViewModel viewModel = new(
            services.GetRequiredService<ILogger<PodLogsViewModel>>(),
            services.GetRequiredService<IResourceAppearanceSettings>(),
            new NoOpPodLogExportService(),
            new PodLogSessionResolver(),
            new NoOpPodLogStreamClient())
        {
            Cluster = workspace.Runtime,
            Object = CreatePod(),
            ContainerName = "app",
            AutoScrollToBottom = false,
            ScrollOffset = new Vector(0, 80),
            Logs = new AvaloniaEdit.Document.TextDocument(CreateManyLines(300)),
        };

        PodLogsView view = new()
        {
            DataContext = viewModel,
        };

        Window window = new()
        {
            Content = view,
            Width = 800,
            Height = 300,
        };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();

            var editor = view.GetVisualDescendants().OfType<TextEditor>().Single();
            var scrollViewer = await WaitForScrollViewerAsync(editor);
            await WaitForAsync(() => Math.Abs(scrollViewer.Offset.Y - 80) < 1.0);

            viewModel.FollowLogs();

            await WaitForAsync(() => scrollViewer.Offset.Y >= scrollViewer.ScrollBarMaximum.Y - 1.0);

            viewModel.FollowLogsRequested.ShouldBeFalse();
            viewModel.AutoScrollToBottom.ShouldBeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    private static V1Pod CreatePod()
    {
        return new V1Pod
        {
            Metadata = new V1ObjectMeta
            {
                Name = "app-7c9dd9f4f4-abcde",
                NamespaceProperty = "default",
                Uid = "pod-uid",
            },
            Spec = new V1PodSpec
            {
                Containers =
                [
                    new V1Container
                    {
                        Name = "app",
                    },
                ],
            },
        };
    }

    private static void SetResolvedSources(PodLogsViewModel viewModel, IReadOnlyList<V1Pod> pods)
    {
        viewModel.MultiSessionResolution = new PodLogMultiSessionResolution(
            pods.Select(static pod => new PodLogScopeResolution(
                new PodLogScopeIdentity(pod.Namespace(), pod.Name(), pod.Metadata?.Uid, V1Pod.KubeKind),
                [pod],
                pod,
                null,
                null)).ToArray(),
            pods,
            pods[0],
            "app",
            false);
        viewModel.SetScopes(pods.Cast<IKubernetesObject<V1ObjectMeta>>().ToArray(), V1Pod.KubeKind);
    }

    private static async Task<ScrollViewer> WaitForScrollViewerAsync(TextEditor editor)
    {
        ScrollViewer? scrollViewer = null;
        await WaitForAsync(() =>
        {
            scrollViewer = editor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            return scrollViewer is not null;
        });
        return scrollViewer
            ?? throw new InvalidOperationException("ScrollViewer was not created.");
    }

    private static async Task WaitForAsync(Func<bool> predicate, int timeoutMs = 3000)
    {
        await TestWait.UntilAsync(
            predicate,
            timeoutMs,
            TestContext.Current.CancellationToken,
            () => Dispatcher.UIThread.RunJobs());
    }

    private static string CreateManyLines(int count)
    {
        var builder = new StringBuilder();
        for (var i = 1; i <= count; i++)
        {
            if (i > 1)
            {
                builder.AppendLine();
            }

            builder.Append("line ");
            builder.Append(i);
        }

        return builder.ToString();
    }

    private sealed class NoOpPodLogStreamClient : IPodLogStreamClient
    {
        public Task<Stream> OpenAsync(IClusterRuntime cluster, PodLogReadOptions options, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class NoOpPodLogExportService : IPodLogExportService
    {
        public Task ExportAsync(string suggestedFileName, string content, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }
}
