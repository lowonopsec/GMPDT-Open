// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class CommandSearchTests
{
    [AvaloniaFact]
    public void SearchByCategoryInvokesTheRealLayerCommandAndEscapeCancels()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            var dialog = Open(window, view);
            foreach (var query in new[] { "file batch cover variants", "layers effect stack", "layers add editable ink" })
            {
                Search(dialog).Text = query;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, Results(dialog).ItemCount);
            }

            Search(dialog).Text = "layers duplicate";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, Results(dialog).ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, view.Document.Layers.Count);

            dialog = Open(window, view);
            Search(dialog).Text = "layers delete";
            Dispatcher.UIThread.RunJobs();
            dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, view.Document.Layers.Count);
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SkipsDisabledCommandsAndRunsEnabledCommandWithItsParameterOnce()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var menu = window.FindControl<Menu>("EditorMenu")!;
        var testMenu = new MenuItem { Header = "Diagnostics" };
        object observed = null;
        int calls = 0;
        testMenu.Items.Add(new MenuItem { Header = "_Audit Enabled", CommandParameter = "argument",
            Command = new TestCommand(true, value => { observed = value; calls++; }) });
        testMenu.Items.Add(new MenuItem { Header = "_Audit Disabled", Command = new TestCommand(false, _ => calls++) });
        menu.Items.Add(testMenu);
        try
        {
            var dialog = Open(window, view);
            Search(dialog).Text = "diagnostics audit";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, Results(dialog).ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, calls);
            Assert.Equal("argument", observed);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TypingInATextBoxDoesNotOpenCommandSearch()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            var text = window.GetVisualDescendants().OfType<TextBox>()
                .First(candidate => candidate.IsEffectivelyVisible && candidate.IsEnabled);
            Assert.True(text.Focus());
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void RemappedShortcutOpensAndArrowSelectsTheNextCommand()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var testMenu = new MenuItem { Header = "Diagnostics" };
        var clicked = "";
        foreach (var name in new[] { "Audit Alpha", "Audit Beta" })
        {
            var item = new MenuItem { Header = name };
            item.Click += (_, _) => clicked = name;
            testMenu.Items.Add(item);
        }
        window.FindControl<Menu>("EditorMenu")!.Items.Add(testMenu);
        try
        {
            window.ApplyEditorShortcuts(new Dictionary<string, EditorChord?>
            {
                ["find-command"] = new EditorChord(Key.F7, KeyModifiers.None),
            });
            Dispatcher.UIThread.RunJobs();
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.OwnedWindows);
            window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows, child => child.Title == "Find Command");
            Search(dialog).Text = "diagnostics audit";
            Dispatcher.UIThread.RunJobs();
            Search(dialog).Focus();
            dialog.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Audit Beta", clicked);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SearchToolsByAliasIdAndCustomShortcutWithoutCreatingHistory()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            int history = view.Document.HI;
            window.ApplyEditorShortcuts(new Dictionary<string, EditorChord?>
            {
                ["picker"] = new EditorChord(Key.F7, KeyModifiers.None),
                ["brush"] = null,
            });
            foreach (var (query, expected) in new[]
            {
                ("eyedropper", "Color Picker"), ("tool.cloud-callout", "Cloud Callout"),
                ("F7", "Color Picker"), ("tools paintbrush", "Paintbrush"),
            })
            {
                var dialog = Open(window, view);
                Search(dialog).Text = query;
                Dispatcher.UIThread.RunJobs();
                Assert.NotEmpty(Results(dialog).Items);
                dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(expected, window.FindControl<TextBlock>("CurrentTool")!.Text);
                Assert.Equal(history, view.Document.HI);
            }
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Color Picker", window.FindControl<TextBlock>("CurrentTool")!.Text);
            var tools = Editor(window).GetProperty("toolCommands").EnumerateArray().ToDictionary(
                row => row.GetProperty("id").GetString()!, row => row.GetProperty("shortcut").GetString());
            Assert.Equal("F7", tools["tool.picker"]);
            Assert.Equal("", tools["tool.brush"]);
            Assert.Equal("", tools["tool.cloud-callout"]); // cycle-shapes is not a direct shortcut
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SearchByCurrentMenuShortcutCommitsOnceAndUndoRestoresTheDocument()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            int history = view.Document.HI;
            var dialog = Open(window, view);
            Search(dialog).Text = "ctrl+shift+d";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, Results(dialog).ItemCount);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history + 1, view.Document.HI);
            Assert.Equal(2, view.Document.Layers.Count);
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history, view.Document.HI);
            Assert.Single(view.Document.Layers);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void EveryToolIdRoundTripsAndUnknownOrInvalidRequestsDoNotSwitchTool()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            var initial = Editor(window);
            var commands = initial.GetProperty("toolCommands").EnumerateArray().ToDictionary(
                row => row.GetProperty("id").GetString()!, row => row.GetProperty("name").GetString());
            Assert.Equal(Enum.GetValues<PaintTool>().Length, commands.Count);
            Assert.Equal(initial.GetProperty("tools").EnumerateArray().Select(t => t.GetString()).Order(),
                commands.Values.Order());
            foreach (var (id, name) in commands)
            {
                var selected = Editor(window, new { tool = id });
                Assert.Equal(id, selected.GetProperty("toolId").GetString());
                Assert.Equal(name, window.FindControl<TextBlock>("CurrentTool")!.Text);
            }
            Editor(window, new { tool = "Paintbrush", brushSize = 2.5 });
            Editor(window, new { tool = "tool.eraser", brushSize = 84 });
            Assert.Throws<ArgumentException>(() => Editor(window, new { tool = "tool.unknown", brushSize = 4 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => Editor(window, new { tool = "tool.brush", brushSize = 900 }));
            Assert.Equal("tool.eraser", Editor(window).GetProperty("toolId").GetString());
            Assert.Equal(2.5, Editor(window, new { tool = "tool.brush" }).GetProperty("brushSize").GetDouble());
            Assert.Equal(84, Editor(window, new { tool = "Eraser" }).GetProperty("brushSize").GetDouble());
            Assert.Equal(84m, window.FindControl<NumericUpDown>("BrushSize")!.Value);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ImmediateEnterUsesLatestTextNotPreviouslyHighlightedAction()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        try
        {
            var dialog = Open(window, view);
            Search(dialog).Text = "duplicate layer";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, Results(dialog).ItemCount);
            // A second key event may arrive before the deferred TextChanged notification.
            Search(dialog).Text = "tool.heart";
            Search(dialog).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Dispatcher.UIThread.RunJobs();
            Assert.Single(view.Document.Layers);
            Assert.Equal("Heart", window.FindControl<TextBlock>("CurrentTool")!.Text);
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            view.Document.MarkSaved();
            window.Close();
        }
    }

    private static JsonElement Editor(MainWindow window, object settings = null) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(settings == null ? "get_editor" : "set_editor",
            JsonSerializer.SerializeToElement(settings ?? new { })));

    private static Window Open(MainWindow owner, DocumentView view)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = owner.CaptureRenderedFrame();
        view.Focus();
        owner.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
        Dispatcher.UIThread.RunJobs();
        return Assert.Single(owner.OwnedWindows, child => child.Title == "Find Command");
    }

    private static TextBox Search(Window dialog) => dialog.GetVisualDescendants().OfType<TextBox>()
        .Single(input => AutomationProperties.GetName(input) == "Search commands");

    private static ListBox Results(Window dialog) => dialog.GetVisualDescendants().OfType<ListBox>()
        .Single(list => AutomationProperties.GetName(list) == "Command results");

    private sealed class TestCommand(bool enabled, Action<object> execute) : ICommand
    {
        public event EventHandler CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object parameter) => enabled;
        public void Execute(object parameter) => execute(parameter);
    }
}
