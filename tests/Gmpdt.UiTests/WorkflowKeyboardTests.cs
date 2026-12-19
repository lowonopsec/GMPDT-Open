// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class WorkflowKeyboardTests
{
    [Fact]
    public void ExclusiveScopesShareChordsWhileConflictsAndOldProfilesAreRespected()
    {
        static EditorShortcut Command(string id) => EditorShortcuts.Commands.Single(c => c.Id == id);
        var keys = new Dictionary<string, EditorChord?>();
        Assert.True(EditorShortcuts.Validate(keys, out _));
        Assert.True(EditorShortcuts.TryStage(keys, Command("timeline.repeat"), Command("brush").Default, out _));
        Assert.False(EditorShortcuts.TryStage(keys, Command("timeline.step"), Command("brush").Default, out _));
        Assert.False(EditorShortcuts.TryStage(keys, Command("focus-layers"), Command("brush").Default, out _));
        Assert.True(EditorShortcuts.TryStage(keys, Command("heart"), new(Key.F8, KeyModifiers.None), out _));
        Assert.Null(EditorShortcuts.Effective(Command("focus-canvas"), keys));
        Assert.False(EditorShortcuts.TryStage(keys, Command("focus-canvas"), new(Key.F8, KeyModifiers.None), out _));
        Assert.Equal(Command("timeline.duplicate").Default, Command("deselect").Default);
        Assert.Equal(8, EditorShortcuts.Commands.Count(c => c.Id.StartsWith("sequence.")));
    }

    [Theory]
    [InlineData("=-2", false, 0)]
    [InlineData("-2", true, -2)]
    [InlineData("+=1.25", true, 5.25)]
    [InlineData("-=3", true, 1)]
    [InlineData("*=2", true, 8)]
    [InlineData("/=2", true, 2)]
    [InlineData("/=0", false, 0)]
    [InlineData("1e800", false, 0)]
    [InlineData("NaN", false, 0)]
    [InlineData("11", false, 0)]
    public void ExactValuesRejectInvalidOrOutOfRangeInput(string input, bool valid, double expected)
    {
        Assert.Equal(valid, MainWindow.TryExactValue(input, 4, -10, 10, out var result));
        if (valid) Assert.Equal(expected, result);
    }

    [AvaloniaFact]
    public void PanelRotationRangeSelectionAndFloatingReturnUseRealKeys()
    {
        using var session = new Session();
        var editor = session.Editor;
        var layers = editor.FindControl<ListBox>("LayerList");
        var tools = editor.FindControl<ListBox>("ToolBox");
        Press(editor, PhysicalKey.F7);
        Assert.True(tools.IsKeyboardFocusWithin);
        Press(editor, PhysicalKey.ArrowDown);
        Assert.True(tools.IsKeyboardFocusWithin);
        Press(editor, PhysicalKey.F7, RawInputModifiers.Shift);
        Assert.True(session.View.IsKeyboardFocusWithin);
        Press(editor, PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(2, layers.ItemCount);
        editor.ApplyEditorShortcuts(new() { ["focus-layers"] = new(Key.F11, KeyModifiers.None) });
        Press(editor, PhysicalKey.F11);
        Assert.True(layers.IsKeyboardFocusWithin);
        Press(editor, PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal(2, editor.SelectedLayers.Length);
        Press(editor, PhysicalKey.Home);
        Assert.Single(editor.SelectedLayers);
        var item = editor.GetLogicalDescendants().OfType<MenuItem>()
            .Single(menu => AutomationProperties.GetName(menu) == "Float Layers");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
        var host = Assert.Single(editor.OwnedWindows);
        Assert.Equal(host, TopLevel.GetTopLevel(layers));
        layers.Focus();
        Press(host, PhysicalKey.F8);
        Assert.True(session.View.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public void ExactEntryCommitsOnlyOnAcceptAndLeavesTypingAlone()
    {
        using var session = new Session();
        var editor = session.Editor;
        var number = editor.FindControl<NumericUpDown>("BrushSize");
        var oldSize = number.Value;
        Press(editor, PhysicalKey.F9);
        var exact = Assert.Single(editor.OwnedWindows);
        Input(exact).Text = "14.25";
        Press(exact, PhysicalKey.Escape);
        Assert.Equal(oldSize, number.Value);
        Press(editor, PhysicalKey.F9);
        exact = Assert.Single(editor.OwnedWindows);
        Input(exact).Text = "1e700";
        Press(exact, PhysicalKey.Enter);
        Assert.True(exact.IsVisible);
        Input(exact).Text = "14.25";
        Press(exact, PhysicalKey.Enter);
        Assert.Equal(14.25m, number.Value);
        Assert.True(session.View.IsKeyboardFocusWithin);
        var hex = editor.FindControl<TextBox>("PrimaryHex");
        Assert.True(hex.Focus());
        Press(editor, PhysicalKey.F9);
        Assert.Empty(editor.OwnedWindows);
        Assert.True(hex.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public void ShiftEnterOnSliderEditsAValueAndCreatesOneHistoryEntry()
    {
        using var session = new Session();
        var slider = session.Editor.FindControl<Slider>("LayerOpacity");
        var doc = session.View.Document;
        int before = doc.HI;
        Assert.True(slider.Focus());
        Press(session.Editor, PhysicalKey.Enter, RawInputModifiers.Shift);
        var exact = Assert.Single(session.Editor.OwnedWindows);
        Input(exact).Text = "-=20";
        Press(exact, PhysicalKey.Enter);
        Assert.Equal(.8f, doc.Active.Opacity, 3);
        Assert.Equal(before + 1, doc.HI);
        Assert.True(slider.IsKeyboardFocusWithin);
        Press(session.Editor, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(1f, doc.Active.Opacity);
    }

    [AvaloniaFact]
    public void PaletteTakesTypedArgumentsAndRechecksTheTarget()
    {
        using var session = new Session();
        var editor = session.Editor;
        var doc = session.View.Document;
        void Run(string query)
        {
            session.View.Focus();
            Press(editor, PhysicalKey.P, RawInputModifiers.Control | RawInputModifiers.Shift);
            var picker = Assert.Single(editor.OwnedWindows);
            Input(picker).Text = query;
            Press(picker, PhysicalKey.Enter);
            Assert.False(picker.IsVisible);
        }
        Run("size 12.5");
        Assert.Equal(12.5m, editor.FindControl<NumericUpDown>("BrushSize").Value);
        Run("layer opacity 25");
        Assert.Equal(.25f, doc.Active.Opacity);
        Press(editor, PhysicalKey.D, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Equal(2, doc.Layers.Count);
        int before = doc.HI;
        Run("layer 2");
        Assert.Equal(0, doc.Cur);
        Run("layer 1");
        Assert.Equal(1, doc.Cur);
        Assert.Equal(before, doc.HI);
        editor.ApplyEditorShortcuts(new() { ["heart"] = new(Key.F11, KeyModifiers.None) });
        Press(editor, PhysicalKey.F11);
        Assert.Equal("Heart", editor.FindControl<TextBlock>("CurrentTool").Text);
    }

    private static TextBox Input(Window dialog) => dialog.GetVisualDescendants().OfType<TextBox>().Single();
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        Pump();
    }

    private sealed class Session : IDisposable
    {
        internal readonly MainWindow Editor = new();
        internal readonly DocumentView View;
        internal Session()
        {
            Editor.InitializeStudioLayout();
            Editor.Show();
            Editor.ApplyEditorShortcuts(new());
            Pump();
            using var frame = Editor.CaptureRenderedFrame();
            View = Editor.FindControl<DocumentView>("View");
            View.Focus();
        }

        public void Dispose()
        {
            foreach (var child in Editor.OwnedWindows.ToArray()) child.Close();
            View.Document.MarkSaved();
            Editor.Close();
        }
    }
}
