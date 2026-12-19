// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, MenuItem> shortcutMenus = new(StringComparer.Ordinal);
    private readonly List<(ListBoxItem Item, EditorShortcut Command, string DefaultTip)> shortcutToolTips = new();
    private Dictionary<string, EditorChord?> shortcutOverrides = new(StringComparer.Ordinal);
    private readonly Dictionary<EditorChord, EditorShortcut> editorKeys = new();
    private readonly Dictionary<EditorChord, EditorShortcut> timelineKeys = new();
    private string shortcutPath;
    private bool shortcutDialogOpen;

    private void InitializeCustomShortcuts()
    {
        var mainMenu = this.GetLogicalDescendants().OfType<Menu>().FirstOrDefault();
        if (mainMenu == null) return;
        var commands = EditorShortcuts.Commands.Where(c => c.Menu).ToDictionary(c => c.Default.Value);
        foreach (var menu in EnumerateShortcutItems(mainMenu.Items.OfType<MenuItem>()))
            if (menu.InputGesture is KeyGesture gesture &&
                commands.TryGetValue(new EditorChord(gesture.Key, gesture.KeyModifiers), out var command))
                shortcutMenus.TryAdd(command.Id, menu);

        if (this.FindControl<ListBox>("ToolBox") is ListBox tools)
            foreach (var item in tools.Items.OfType<ListBoxItem>())
                if (item.Tag is int index && ToolTip.GetTip(item) is string tip &&
                    ToolCommands.FirstOrDefault(tool => (int)tool.Tool == index)?.Shortcut is { } command)
                    shortcutToolTips.Add((item, command, tip));

        string configDirectory = StudioProfileStore.ResolveDirectory();
        shortcutPath = configDirectory == null ? null : Path.Combine(configDirectory, "keyboard-shortcuts.json");
        ApplyEditorShortcuts(EditorShortcutStore.Read(shortcutPath));
        InstallPanelKeys(this);
        InstallExactSliderEditing();
    }

    private static IEnumerable<MenuItem> EnumerateShortcutItems(IEnumerable<MenuItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in EnumerateShortcutItems(item.Items.OfType<MenuItem>())) yield return child;
        }
    }

    internal void ApplyEditorShortcuts(Dictionary<string, EditorChord?> overrides)
    {
        if (!EditorShortcuts.Validate(overrides, out string error)) throw new ArgumentException(error, nameof(overrides));
        shortcutOverrides = new(overrides, StringComparer.Ordinal);
        editorKeys.Clear();
        timelineKeys.Clear();
        foreach (var command in EditorShortcuts.Commands)
        {
            if (EditorShortcuts.Effective(command, shortcutOverrides) is { } key)
            {
                if ((command.Scope & ShortcutScope.Editor) != 0) editorKeys.Add(key, command);
                if ((command.Scope & ShortcutScope.Timeline) != 0) timelineKeys.Add(key, command);
            }
            if (shortcutMenus.TryGetValue(command.Id, out var item))
            {
                var effective = EditorShortcuts.Effective(command, shortcutOverrides);
                var current = item.InputGesture is KeyGesture gesture ? new EditorChord(gesture.Key, gesture.KeyModifiers) : (EditorChord?)null;
                if (current != effective) item.InputGesture = effective?.Gesture;
            }
        }
        foreach (var (item, command, defaultTip) in shortcutToolTips)
        {
            if (!shortcutOverrides.TryGetValue(command.Id, out var chord))
                ToolTip.SetTip(item, defaultTip);
            else
            {
                string name = AutomationProperties.GetName(item);
                ToolTip.SetTip(item, chord is EditorChord key ? $"{name} ({key})" : name);
            }
        }
        if (periodTextControlsActive) RefreshPeriodToolShortcuts();
    }

    partial void InstallPanelKeys(Window window)
    {
        window.AddHandler(KeyDownEvent, OnRemappedEditorKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnRemappedEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || periodEffectOverlay != null || IsFontPickerLetterKey(e) ||
            ShortcutFocusIsTextInput(e.Source) || e.Source is MenuItem or Menu) return;
        var chord = new EditorChord(e.Key, e.KeyModifiers);
        bool timeline = sender is AnimationTimelineWindow;
        if (!timeline && ActivePrecisionPane == null && NavigateList(e)) { e.Handled = true; return; }
        var keys = timeline ? timelineKeys : editorKeys;
        if (keys.TryGetValue(chord, out var command))
        {
            if (command.Id == "slider-value") return; // The slider owns exact entry, including on modal dialogs.
            if (timeline && command.Scope == ShortcutScope.Timeline && timelineFrameList?.IsKeyboardFocusWithin != true)
                return;
            // Leave existing defaults to their original handlers, preserving control-specific behavior.
            if (sender == this && !shortcutOverrides.ContainsKey(command.Id) && !IsWorkflowCommand(command)) return;
            if (ActivePrecisionPane != null && !IsPrecisionSharedCommand(command.Id)) return;
            e.Handled = true;
            if (IsWorkflowCommand(command))
            {
                if (CanRunWorkflow(command)) RunWorkflowCommand(command);
            }
            else RunRemappedEditorShortcut(command.Id);
        }
        else if (!timeline && EditorShortcuts.LegacyCommand(chord) is string legacy && shortcutOverrides.ContainsKey(legacy))
            e.Handled = true;
    }

    private static bool ShortcutFocusIsTextInput(object source) =>
        source is TextBox or NumericUpDown or ComboBox ||
        source is Visual visual && visual.GetVisualAncestors().Any(ancestor => ancestor is TextBox or NumericUpDown or ComboBox);

    private void RunRemappedEditorShortcut(string id)
    {
        if (ActivePrecisionPane != null && !IsPrecisionSharedCommand(id)) return;
        if (ToolCommands.FirstOrDefault(command => command.Key == id) is { } direct)
        {
            SelectTool((int)direct.Tool);
            return;
        }
        switch (id)
        {
            case "find-command": OnFindCommand(this, null); break;
            case "new": OnNew(this, null); break;
            case "open": OnOpen(this, null); break;
            case "save": OnSave(this, null); break;
            case "save-as": OnSaveAs(this, null); break;
            case "close": OnCloseDocument(this, null); break;
            case "undo": Undo(); break;
            case "redo": Redo(); break;
            case "cut": CopySelection(cut: true); break;
            case "copy": CopySelection(cut: false); break;
            case "copy-merged": CopySelection(cut: false, merged: true); break;
            case "paste": PasteClipboard(0); break;
            case "paste-layer": PasteClipboard(1); break;
            case "paste-image": PasteClipboard(2); break;
            case "select-all": OnSelectAll(this, null); break;
            case "deselect": Deselect(); break;
            case "invert-selection": OnInvertSelection(this, null); break;
            case "zoom-in": OnZoomIn(this, null); break;
            case "zoom-out": OnZoomOut(this, null); break;
            case "fit": OnFit(this, null); break;
            case "actual": OnActualSize(this, null); break;
            case "crop": OnCropSelection(this, null); break;
            case "resize": OnResize(this, null); break;
            case "canvas-size": OnCanvasSize(this, null); break;
            case "add-layer": OnAddLayer(this, null); break;
            case "duplicate-layer": OnDuplicateLayer(this, null); break;
            case "merge-layer": OnMergeDown(this, null); break;
            case "quick-eraser": ToggleQuickEraser(); break;
            case "transparent-ink": ToggleTransparentInk(); break;
            case "tool-wheel": _ = ShowToolWheelAsync(); break;
            case "cycle-selection": SelectTool((int)NextSelectionTool()); break;
            case "cycle-move": SelectTool((int)NextMoveTool()); break;
            case "cycle-shapes": SelectTool((int)ShapeTools[(Array.IndexOf(ShapeTools, tool) + 1) % ShapeTools.Length]); break;
        }
    }

    internal async Task ShowEditorShortcutsAsync(Window owner = null)
    {
        if (shortcutDialogOpen || windowClosed) return;
        shortcutDialogOpen = true;
        try { await BuildEditorShortcutsDialog().ShowDialog(owner ?? this); }
        finally { shortcutDialogOpen = false; }
    }

    internal Window BuildEditorShortcutsDialog(Action<Dictionary<string, EditorChord?>> saveOverride = null)
    {
        var staged = new Dictionary<string, EditorChord?>(shortcutOverrides, StringComparer.Ordinal);
        var sequences = SequenceNames();
        var currentKeys = EditorShortcuts.Commands.ToDictionary(c => c.Id, c => EditorShortcuts.Effective(c, staged));
        bool reviewingImport = false;
        EditorShortcut capture = null;
        var dialog = new Window
        {
            Title = "Keyboard Shortcuts", Width = 625, Height = 510, MinWidth = 500, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var search = new TextBox { PlaceholderText = "Search commands or keys (layer, Ctrl+B, =B)", MaxLength = 96 };
        AutomationProperties.SetName(search, "Search commands or keys");
        var changed = new CheckBox { Content = "Changed only" };
        var filter = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(changed, 1);
        filter.Children.Add(search);
        filter.Children.Add(changed);
        var noResults = new TextBlock {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
        var bindings = new ListBox { SelectionMode = Avalonia.Controls.SelectionMode.Single };
        AutomationProperties.SetName(bindings, "Shortcut commands");
        var notice = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
        var record = new Button { Content = "Record shortcut" };
        var disable = new Button { Content = "Unassign" };
        var reset = new Button { Content = "Reset selected" };
        var resetAll = new Button { Content = "Reset all" };
        var import = new Button { Content = "Import…" };
        var export = new Button { Content = "Export…" };
        ToolTip.SetTip(import, "Replace the list with a shortcut set. Review before saving.");
        ToolTip.SetTip(export, "Export the whole shortcut set, including unsaved changes");
        var apply = new Button { Content = "Save", IsDefault = true, MinWidth = 75 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 75 };
        var heading = new TextBlock
        {
            Text = "Search with Ctrl+F. Select a command and press Enter or Record shortcut, then press the new keys.",
            TextWrapping = TextWrapping.Wrap,
        };
        var tools = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 7, LineSpacing = 4,
            Children = { record, disable, reset, resetAll, import, export } };
        var footer = new StackPanel
        {
            Spacing = 7, Children =
            {
                tools, notice,
                new StackPanel { Spacing = 7, Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right, Children = { apply, cancel } },
            },
        };
        var grid = new Grid { Margin = new Thickness(14), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 8 };
        Grid.SetRow(filter, 1); Grid.SetRow(bindings, 2); Grid.SetRow(noResults, 2); Grid.SetRow(footer, 3);
        grid.Children.Add(heading); grid.Children.Add(filter); grid.Children.Add(bindings);
        grid.Children.Add(noResults); grid.Children.Add(footer);
        dialog.Content = grid;

        void Refresh(string keepId = null)
        {
            keepId ??= (bindings.SelectedItem as ListBoxItem)?.Tag as string;
            CancelCapture();
            var query = search.Text?.Trim() ?? "";
            bool exactKey = query.StartsWith('=');
            if (exactKey) query = query[1..].Trim();
            bindings.Items.Clear();
            bool anyChanges = false;
            foreach (var command in EditorShortcuts.Commands)
            {
                var effective = EditorShortcuts.Effective(command, staged);
                var baseline = reviewingImport ? currentKeys[command.Id] : command.Default;
                // Defaults displaced by older profiles have no override to export.
                bool different = effective != baseline &&
                    (staged.ContainsKey(command.Id) || (reviewingImport && shortcutOverrides.ContainsKey(command.Id)));
                anyChanges |= different;
                if (changed.IsChecked == true && !different) continue;
                var binding = effective?.ToString() ?? "Unassigned";
                string caption = sequences.TryGetValue(command.Id, out var sequence)
                    ? command.Label + " · " + sequence : command.Label;
                string previous = reviewingImport && different ? baseline?.ToString() ?? "Unassigned" : null;
                if (exactKey ? !binding.Equals(query, StringComparison.OrdinalIgnoreCase) &&
                               !string.Equals(previous, query, StringComparison.OrdinalIgnoreCase)
                    : !caption.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                      !command.Id.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                      !binding.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                      previous?.Contains(query, StringComparison.OrdinalIgnoreCase) != true) continue;
                string display = previous == null ? binding : $"{previous} → {binding}";
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
                    Children = { new TextBlock { Text = caption, TextTrimming = TextTrimming.CharacterEllipsis } } };
                var keyLabel = new TextBlock { Text = display };
                Grid.SetColumn(keyLabel, 1);
                row.Children.Add(keyLabel);
                var item = new ListBoxItem { Content = row, Tag = command.Id };
                AutomationProperties.SetName(item, caption + ", " + display);
                bindings.Items.Add(item);
                if (keepId == command.Id) bindings.SelectedItem = item;
            }
            if (bindings.SelectedItem == null && bindings.ItemCount > 0) bindings.SelectedIndex = 0;
            noResults.Text = changed.IsChecked == true && !anyChanges
                ? (reviewingImport ? "These shortcuts match your current keys." : "All shortcuts are set to their defaults.") +
                    $" Turn off {changed.Content} to see all commands."
                : $"No matches. Clear the search or turn off {changed.Content}.";
            noResults.IsVisible = bindings.ItemCount == 0;
            record.IsEnabled = reset.IsEnabled = disable.IsEnabled = !noResults.IsVisible;
            if (bindings.SelectedIndex >= 0) bindings.ScrollIntoView(bindings.SelectedIndex);
        }

        search.TextChanged += (_, _) => Refresh();
        changed.IsCheckedChanged += (_, _) => Refresh();
        search.GotFocus += (_, _) => CancelCapture();
        bindings.SelectionChanged += (_, _) => CancelCapture();
        void CancelCapture()
        {
            if (capture == null) return;
            capture = null;
            notice.Text = "Recording cancelled.";
        }

        EditorShortcut Selected() => bindings.SelectedItem is ListBoxItem row && row.Tag is string id
            ? EditorShortcuts.Commands.First(c => c.Id == id) : null;

        void Set(EditorShortcut command, EditorChord? chord)
        {
            if (command == null) return;
            if (!EditorShortcuts.TryStage(staged, command, chord, out string error))
            {
                notice.Text = error;
                return;
            }
            Refresh(command.Id);
            notice.Text = chord is EditorChord key ? $"{command.Label}: {key}" : $"{command.Label}: Unassigned";
        }

        record.Click += (_, _) => BeginRecording();
        void BeginRecording()
        {
            capture = Selected();
            if (capture == null) return;
            record.Focus();
            notice.Text = $"Recording {capture.Label}. Press the shortcut, or Esc to stop recording.";
        }
        disable.Click += (_, _) => { capture = null; Set(Selected(), null); };
        reset.Click += (_, _) =>
        {
            capture = null;
            if (Selected() is EditorShortcut command) Set(command, command.Default);
        };
        resetAll.Click += (_, _) =>
        {
            capture = null; staged.Clear(); Refresh(); notice.Text = "All defaults restored. Save to apply them.";
        };
        import.Click += async (_, _) =>
        {
            CancelCapture();
            try
            {
                var path = await PickWorkspaceProfile(dialog, "Import shortcuts", PortableWorkspace.KeysSuffix);
                if (path == null || !dialog.IsVisible) return;
                staged = PortableWorkspace.ReadKeys(path);
                reviewingImport = true;
                changed.Content = "Changes from current";
                ToolTip.SetTip(changed, "Show how the pending keys differ from the shortcuts you were using before opening this dialog.");
                search.Text = "";
                changed.IsChecked = true;
                Refresh();
                notice.Text = "Review the changes, then Save to apply them or Cancel to keep your current keys.";
            }
            catch (Exception error) when (PortableWorkspace.IsFileError(error))
            {
                if (dialog.IsVisible) await Dialogs.Info(dialog, "Could not import shortcuts", error.Message);
            }
        };
        export.Click += async (_, _) =>
        {
            CancelCapture();
            try
            {
                await PortableWorkspace.Export(dialog, "Shortcuts", PortableWorkspace.KeysSuffix, PortableWorkspace.ExportKeys(staged));
            }
            catch (Exception error) when (PortableWorkspace.IsFileError(error))
            {
                if (dialog.IsVisible) await Dialogs.Info(dialog, "Could not export shortcuts", error.Message);
            }
        };
        cancel.Click += (_, _) => dialog.Close();
        apply.Click += async (_, _) =>
        {
            capture = null;
            try
            {
                if (saveOverride == null)
                {
                    EditorShortcutStore.Write(shortcutPath, staged);
                    ApplyEditorShortcuts(staged);
                }
                else saveOverride(staged);
                dialog.Close();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                await Dialogs.Info(dialog, "Could not save shortcuts", ex.Message);
            }
        };
        dialog.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (capture == null)
            {
                if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
                {
                    e.Handled = true;
                    search.Focus();
                    search.SelectAll();
                }
                else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Enter &&
                    (search.IsKeyboardFocusWithin || bindings.IsKeyboardFocusWithin))
                {
                    e.Handled = true; // Never save the entire profile from the search box.
                    BeginRecording();
                }
                else if (e.KeyModifiers == KeyModifiers.None && search.IsKeyboardFocusWithin &&
                    bindings.ItemCount > 0 && e.Key is Key.Down or Key.Up)
                {
                    e.Handled = true;
                    bindings.SelectedIndex = Math.Clamp(bindings.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, bindings.ItemCount - 1);
                    bindings.ScrollIntoView(bindings.SelectedIndex);
                }
                return;
            }
            e.Handled = true;
            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
                Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
            var command = capture;
            capture = null;
            if (e.Key == Key.Escape) notice.Text = "Recording cancelled.";
            else Set(command, new EditorChord(e.Key, e.KeyModifiers));
        }, RoutingStrategies.Tunnel);
        Refresh();
        return dialog;
    }
}
