// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool commandSearchOpen;

    private sealed record SearchCommand(MenuItem Menu, string Title, string Category, string Shortcut,
        ToolCommand DirectTool = null, EditorShortcut Workflow = null, Action Argument = null)
    {
        internal string Keywords => DirectTool?.Aliases ?? Workflow?.Id ?? (Menu == null ? "" : AutomationProperties.GetName(Menu) ?? "");
    }

    private IEnumerable<SearchCommand> SearchableCommands(Menu menu, Dictionary<string, string> sequences = null)
    {
        foreach (var command in CommandSearchItems(menu.Items.OfType<MenuItem>(), ""))
            yield return command;

        foreach (var binding in EditorShortcuts.Commands)
        {
            if (!IsWorkflowCommand(binding) || binding.Id is "advanced-edit" or "repeat-edit" ||
                !CanRunWorkflow(binding)) continue;
            var caption = binding.Label.Split(": ", 2);
            if (binding.Id.StartsWith("sequence.", StringComparison.Ordinal))
            {
                if (sequences == null || !sequences.TryGetValue(binding.Id, out var name)) continue;
                caption[1] += " · " + name;
            }
            yield return new SearchCommand(null, caption[1], caption[0],
                EditorShortcuts.Effective(binding, shortcutOverrides)?.ToString() ?? "", Workflow: binding);
        }

        if (this.FindControl<ListBox>("ToolBox") is not { IsEffectivelyEnabled: true }) yield break;
        foreach (var direct in ToolCommands)
            yield return new SearchCommand(null, direct.Name, ShapeKind(direct.Tool) >= 0 ? "Tools / Shapes" : "Tools",
                ToolCommandShortcut(direct), direct);
    }

    private async void OnFindCommand(object sender, RoutedEventArgs e) => await ShowCommandSearchAsync();

    internal async Task ShowCommandSearchAsync()
    {
        if (commandSearchOpen || windowClosed || ActivePrecisionPane != null ||
            this.FindControl<Menu>("EditorMenu") is not { } editorMenu) return;
        commandSearchOpen = true;
        try
        {
            var source = OwnedWindows.FirstOrDefault(window => window.IsActive) ?? this;
            var previous = source.FocusManager?.GetFocusedElement();
            var target = doc;
            var selected = await ChooseCommandAsync(editorMenu, source is AnimationTimelineWindow);
            if (source.IsVisible && !windowClosed && doc == target && previous is Control { IsEffectivelyVisible: true } control &&
                TopLevel.GetTopLevel(control) == source)
            {
                if (!source.IsActive) source.Activate();
                control.Focus(NavigationMethod.Tab);
            }
            if (selected == null || windowClosed || ActivePrecisionPane != null) return;
            if (selected.Argument != null)
            {
                if (CanNavigatePanels && doc == target) selected.Argument();
                return;
            }
            if (selected.Workflow != null)
            {
                if (doc == target && CanRunWorkflow(selected.Workflow)) RunWorkflowCommand(selected.Workflow);
                return;
            }
            // Re-resolve before invoking: a plugin refresh can replace menu items while searching.
            var current = SearchableCommands(editorMenu).FirstOrDefault(entry => selected.DirectTool != null
                ? entry.DirectTool == selected.DirectTool : ReferenceEquals(entry.Menu, selected.Menu));
            if (current?.DirectTool is { } direct)
                SelectTool((int)direct.Tool);
            else if (current?.Menu is { } item && ControlAutomationPeer.CreatePeerForElement(item) is IInvokeProvider invoke)
                invoke.Invoke();
        }
        finally { commandSearchOpen = false; }
    }

    private static IEnumerable<SearchCommand> CommandSearchItems(IEnumerable<MenuItem> items, string category)
    {
        foreach (var item in items)
        {
            if (!item.IsVisible || !item.IsEnabled || !item.IsEffectivelyEnabled ||
                item.Name == "FindCommandMenu" || item.Header is not string raw) continue;
            var title = raw.Replace("__", "\u0001").Replace("_", "").Replace("\u0001", "_").Trim().TrimEnd('…', '.');
            if (title.Length == 0) continue;
            if (item.ItemCount > 0)
            {
                string nested = category.Length > 0 ? $"{category} / {title}" : title;
                foreach (var entry in CommandSearchItems(item.Items.OfType<MenuItem>(), nested))
                    yield return entry;
            }
            else if (item.Command?.CanExecute(item.CommandParameter) != false)
                yield return new SearchCommand(item, title, category.Length > 0 ? category : "Editor",
                    item.InputGesture is KeyGesture key ? new EditorChord(key.Key, key.KeyModifiers).ToString() : "");
        }
    }

    // Exact arguments are resolved on the final TextChanging event. A malformed
    // numeric command never falls through to a similarly named menu item.
    private bool TryCommandArguments(string query, out List<SearchCommand> matches)
    {
        matches = new();
        if (!CanNavigatePanels || doc == null) return false;
        foreach (string name in new[] { "layer opacity", "opacity", "size", "zoom" })
        {
            if (!query.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase)) continue;
            var input = query[(name.Length + 1)..].Trim();
            if (input.Length == 0 || !char.IsDigit(input[0]) && !"+-*/.,".Contains(input[0])) return false;
            if (NamedParameter(name) is { } parameter &&
                TryExactValue(input, parameter.Current, parameter.Minimum, parameter.Maximum, out var value))
            {
                var layer = doc.Active;
                var originalTool = tool;
                matches.Add(new(null, $"{parameter.Name} → {value:G12}", "Set value", "", Argument: () =>
                {
                    if (doc.Active == layer && originalTool == tool && NamedParameter(name)?.Current == parameter.Current)
                        parameter.Apply(value);
                }));
            }
            return true;
        }
        if (query.StartsWith("frame ", StringComparison.OrdinalIgnoreCase) && int.TryParse(query[6..], out int frame))
        {
            if (frame >= 1 && frame <= (animationTimeline?.Count ?? 0))
            {
                Guid identity = animationTimeline[frame - 1].Id;
                matches.Add(new(null, $"Frame {frame}", "Go to frame", "", Argument: () =>
                {
                    int index = animationTimeline?.FindFrame(identity) ?? -1;
                    if (index < 0) return;
                    ShowAnimationTimeline();
                    if (timelineFrameList == null) return;
                    timelineFrameList.SelectedIndex = index;
                    FocusRow(timelineFrameList, index);
                }));
            }
            return true;
        }
        if (!query.StartsWith("layer ", StringComparison.OrdinalIgnoreCase)) return false;
        string key = query[6..].Trim();
        bool numbered = int.TryParse(key, out var number);
        for (int i = 0; i < doc.Layers.Count; ++i)
        {
            var layer = doc.Layers[doc.Layers.Count - 1 - i];
            if (numbered ? number != i + 1 : !layer.Name.Contains(key, StringComparison.OrdinalIgnoreCase)) continue;
            var identity = layer.EditIdentity;
            matches.Add(new(null, $"{i + 1}  {layer.Name}", "Go to layer", "", Argument: () =>
            {
                int index = doc.Layers.FindIndex(candidate => candidate.EditIdentity == identity);
                if (index >= 0) SelectKeyboardLayer(doc.Layers.Count - 1 - index, false);
            }));
        }
        return numbered || matches.Count > 0;
    }

    private async Task<SearchCommand> ChooseCommandAsync(Menu editorMenu, bool fromTimeline)
    {
        var sequences = SequenceNames();
        var picker = new Window
        {
            Title = "Find Command", Width = 520, Height = 480, MinWidth = 350, MinHeight = 300,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var search = new TextBox { PlaceholderText = "Commands, shortcuts, size 12, layer 2, frame 3", MaxLength = 96 };
        AutomationProperties.SetName(search, "Search commands");
        var results = new ListBox
        {
            ItemTemplate = new FuncDataTemplate<SearchCommand>((entry, _) =>
            {
                if (entry == null) return null;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
                var label = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = entry.Title, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = entry.Category, FontSize = 11, Opacity = .72,
                            TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                };
                var shortcut = new TextBlock
                {
                    Text = entry.Shortcut, FontSize = 11, Opacity = .72, VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(label);
                row.Children.Add(shortcut);
                Grid.SetColumn(shortcut, 1);
                AutomationProperties.SetName(row, entry.Shortcut.Length == 0 ? $"{entry.Title}, {entry.Category}" :
                    $"{entry.Title}, {entry.Category}, {entry.Shortcut}");
                return row;
            }),
        };
        AutomationProperties.SetName(results, "Command results");
        var empty = new TextBlock { Text = "No available commands match.", IsVisible = false, Opacity = .78 };
        var run = new Button { Content = "Run command", HorizontalAlignment = HorizontalAlignment.Right };
        void Refresh()
        {
            var query = (search.Text ?? "").Trim();
            var terms = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            static bool Contains(string value, string term) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
            var matches = SearchableCommands(editorMenu, sequences)
                .Where(entry => terms.All(term => Contains(entry.Title, term) || Contains(entry.Category, term) ||
                    Contains(entry.Keywords, term) || entry.Shortcut.Equals(term, StringComparison.OrdinalIgnoreCase) ||
                    (entry.DirectTool != null && Contains(entry.DirectTool.Id, term))))
                .OrderBy(entry => query.Length == 0 || entry.Title.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                    entry.Shortcut.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                    query.Equals(entry.DirectTool?.Id, StringComparison.OrdinalIgnoreCase) ? 0 :
                    entry.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1 :
                    terms.All(term => Contains(entry.Title, term)) ? 2 : 3)
                .ThenBy(entry => (entry.Workflow?.Scope == ShortcutScope.Timeline) == fromTimeline ? 0 : 1)
                .ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Category, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (TryCommandArguments(query, out var arguments)) matches = arguments.ToArray();
            results.ItemsSource = matches;
            results.SelectedIndex = matches.Length > 0 ? 0 : -1;
            empty.IsVisible = matches.Length == 0;
            run.IsEnabled = matches.Length > 0;
        }
        void Activate()
        {
            if (results.SelectedItem is SearchCommand entry) picker.Close(entry);
        }

        // TextChanged is deferred. A fast Enter could still invoke the previous result.
        search.TextChanging += (_, _) => Refresh();
        run.Click += (_, _) => Activate();
        results.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual target &&
                (target is ListBoxItem || target.FindAncestorOfType<ListBoxItem>() != null))
                Activate();
        };
        picker.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None) return;
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                picker.Close();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Activate();
            }
            else if (search.IsKeyboardFocusWithin && results.ItemCount > 0 && e.Key is Key.Down or Key.Up)
            {
                e.Handled = true;
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, results.ItemCount - 1);
                results.ScrollIntoView(results.SelectedItem);
            }
        }, RoutingStrategies.Tunnel);
        picker.Opened += (_, _) => search.Focus();

        var layout = new DockPanel { Margin = new Thickness(12) };
        search.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(search, Dock.Top);
        run.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(run, Dock.Bottom);
        DockPanel.SetDock(empty, Dock.Top);
        layout.Children.Add(search);
        layout.Children.Add(run);
        layout.Children.Add(empty);
        layout.Children.Add(results);
        picker.Content = layout;
        Refresh();
        return await picker.ShowDialog<SearchCommand>(this);
    }
}
