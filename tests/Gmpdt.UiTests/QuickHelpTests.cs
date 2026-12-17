// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class QuickHelpTests
{
    [AvaloniaFact]
    public void HelpMatchesCurrentToolAndRemappedKeysAndOpensCommandSearch()
    {
        var editor = new MainWindow();
        editor.Show();
        var view = editor.FindControl<DocumentView>("View");
        try
        {
            editor.ApplyEditorShortcuts(new() { ["fit"] = new EditorChord(Key.F9, KeyModifiers.Control), ["undo"] = null });
            view.Focus();
            editor.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.None);
            int history = view.Document.HI;
            editor.KeyPressQwerty(PhysicalKey.F1, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var help = Assert.Single(editor.OwnedWindows);
            Assert.Equal("Quick Help", help.Title);
            var text = string.Join(" ", help.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            Assert.Contains("Clone Stamp", text);
            Assert.Contains("Ctrl+click", text);
            Assert.Contains("Ctrl+F9", text);
            Assert.DoesNotContain("Ctrl+Z", text);
            Assert.Contains(".gmpdt", text);
            Assert.Contains("About GMPDT", text);
            help.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(editor.OwnedWindows);
            editor.FindControl<MenuItem>("QuickHelpMenu").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            help = Assert.Single(editor.OwnedWindows);
            var find = help.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "HelpFindCommand");
            find.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var search = Assert.Single(editor.OwnedWindows);
            Assert.Equal("Find Command", search.Title);
            search.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(editor.OwnedWindows);
            Assert.Equal(history, view.Document.HI);
            Assert.Equal("Clone Stamp", editor.FindControl<TextBlock>("CurrentTool").Text);
        }
        finally
        {
            foreach (var child in editor.OwnedWindows.ToArray()) child.Close();
            editor.Close();
        }
    }

    [AvaloniaFact]
    public void AllToolsHaveInstructionsAndTheRailProvidesAccessibleHelp()
    {
        foreach (var tool in Enum.GetValues<PaintTool>())
            Assert.False(string.IsNullOrWhiteSpace(MainWindow.ToolGuidance(tool)), tool.ToString());
        var editor = new MainWindow();
        editor.Show();
        try
        {
            var tools = editor.FindControl<ListBox>("ToolBox").Items.OfType<ListBoxItem>().ToList();
            Assert.NotEmpty(tools);
            foreach (var item in tools)
                Assert.Equal(MainWindow.ToolGuidance((PaintTool)(int)item.Tag), AutomationProperties.GetHelpText(item));
        }
        finally { editor.Close(); }
    }
}
