// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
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

public sealed class ArtistHelpTests
{
    [AvaloniaFact]
    public void PrintPresetTracksDpiAndSwapUntilOneDimensionIsEdited()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var result = Dialogs.NewImage(owner);
            var dialog = Assert.Single(owner.OwnedWindows);
            var controls = dialog.GetVisualDescendants().OfType<Control>().ToArray();
            T Field<T>(string name) where T : Control => controls.OfType<T>().Single(c => c.Name == name);
            var preset = Field<ComboBox>("NewCanvasPreset");
            var width = Field<NumericUpDown>("NewCanvasWidth");
            var height = Field<NumericUpDown>("NewCanvasHeight");
            var dpi = Field<NumericUpDown>("NewCanvasDpi");
            foreach (var name in new[] { "NewCanvasGroup", "NewCanvasPreset", "NewCanvasBackground" })
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(Field<ComboBox>(name))));
            Field<ComboBox>("NewCanvasGroup").SelectedIndex = 1;
            preset.SelectedIndex = 1; // A4
            ActionButton(dialog, "Swap width / height").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dpi.Value = 150;
            Assert.Equal(1, preset.SelectedIndex);
            Assert.Equal((1754m, 1240m), (width.Value.Value, height.Value.Value));
            height.Value = 1100;
            Assert.Equal("Custom", preset.SelectedItem);
            dpi.Value = 300;
            Assert.Equal((1754m, 1100m), (width.Value.Value, height.Value.Value));
            preset.SelectedIndex = 1;
            Assert.Equal((2480m, 3508m), (width.Value.Value, height.Value.Value));
            width.Value = 321;
            dpi.Value = 450;
            ActionButton(dialog, "OK").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(result.IsCompletedSuccessfully);
            var selected = result.GetAwaiter().GetResult().Value;
            Assert.Equal((321, 3508, 450), (selected.Width, selected.Height, selected.Dpi.Value));
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void LongDiagnosticsAndSaveNamesKeepActionsVisibleAndEscapeCancels()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            string longName = string.Concat(Enumerable.Repeat("artwork-and-background-", 100));
            var info = Dialogs.Info(owner, "Import", longName);
            CheckAndEscape(owner, "OK");
            Assert.True(info.IsCompletedSuccessfully);

            var save = Dialogs.ConfirmSave(owner, longName);
            CheckAndEscape(owner, "Save", "Discard", "Cancel");
            Assert.True(save.IsCompletedSuccessfully);
            Assert.Equal(SaveDecision.Cancel, save.GetAwaiter().GetResult());

            var prompt = Dialogs.Prompt(owner, "Rename", "Layer name", "Pencils");
            var rename = Assert.Single(owner.OwnedWindows);
            var field = rename.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.Equal("Layer name", AutomationProperties.GetName(field));
            field.Focus();
            field.Text = "Never apply";
            rename.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(prompt.IsCompletedSuccessfully);
            Assert.Null(prompt.GetAwaiter().GetResult());
        }
        finally { owner.Close(); }
    }

    private static void CheckAndEscape(Window owner, params string[] actions)
    {
        var dialog = Assert.Single(owner.OwnedWindows);
        Assert.True(dialog.CanResize);
        dialog.Width = dialog.MinWidth;
        dialog.Height = dialog.MinHeight;
        Dispatcher.UIThread.RunJobs();
        dialog.UpdateLayout();
        var scroll = dialog.GetVisualDescendants().OfType<ScrollViewer>().Single();
        Assert.True(scroll.Viewport.Height > 0 && scroll.Extent.Height > scroll.Viewport.Height);
        foreach (string label in actions)
        {
            var button = ActionButton(dialog, label);
            Assert.DoesNotContain(scroll, button.GetVisualAncestors());
            var bottom = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), dialog).Value;
            Assert.InRange(bottom.X, 1, dialog.ClientSize.Width);
            Assert.InRange(bottom.Y, 1, dialog.ClientSize.Height);
        }
        Assert.True(scroll.Focus());
        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(owner.OwnedWindows);
    }

    private static Button ActionButton(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label));
}
