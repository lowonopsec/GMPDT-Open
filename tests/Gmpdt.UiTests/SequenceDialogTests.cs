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
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class SequenceDialogTests
{
    private static void Click(Window w, string title) =>
        Assert.Single(w.GetLogicalDescendants().OfType<Button>(), b => Equals(b.Content, title))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static T Field<T>(Window w, string name) where T : Control =>
        Assert.Single(w.GetLogicalDescendants().OfType<T>(), c => AutomationProperties.GetName(c) == name);

    [AvaloniaFact]
    public async Task AdvancedEditRecordsReplaysAndCancelsThroughTheEditor()
    {
        var editor = new MainWindow();
        editor.Show();
        editor.ApplyEditorShortcuts(new());
        var view = editor.FindControl<DocumentView>("View");
        var doc = view.Document;
        try
        {
            view.Focus();
            void Record() => editor.FindControl<MenuItem>("RecordSequenceMenu").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Record();
            editor.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.None);
            var dialog = Assert.Single(editor.OwnedWindows);
            Field<TextBox>(dialog, "Sequence name").Text = "Fade and hide";
            Field<NumericUpDown>(dialog, "Value").Value = 60;
            Click(dialog, "Add step");
            Field<ComboBox>(dialog, "Operation").SelectedIndex = (int)EditAction.Hide;
            Click(dialog, "Add step");
            using (var capture = dialog.CaptureRenderedFrame())
            {
                Assert.NotNull(capture);
                if (Environment.GetEnvironmentVariable("GMPDT_SEQUENCE_CAPTURE") is { Length: > 0 } output)
                    capture.Save(output);
            }
            int before = doc.HI;
            Click(dialog, "Apply");
            await Task.Yield();
            Assert.Equal(before + 1, doc.HI);
            Assert.False(doc.Active.Visible);
            Assert.Equal(.6f, doc.Active.Opacity);
            Record();
            var replay = Assert.Single(editor.OwnedWindows);
            Assert.Equal(2, Field<ListBox>(replay, "Steps · bottom layer to top").ItemCount);
            Click(replay, "Cancel");
            await Task.Yield();
            Assert.Equal(before + 1, doc.HI);
            doc.Undo();
            Assert.True(doc.Active.Visible);
            view.Focus();
            editor.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
            Assert.False(doc.Active.Visible);
            Assert.Equal(.6f, doc.Active.Opacity);
        }
        finally
        {
            foreach (var dialog in editor.OwnedWindows.ToArray()) dialog.Close();
            doc.MarkSaved();
            editor.Close();
        }
    }

    [AvaloniaFact]
    public async Task MappedStackKeepsValuesEditableAndCancelsCleanly()
    {
        var editor = new MainWindow();
        editor.Show();
        var doc = editor.FindControl<DocumentView>("View").Document;
        try
        {
            var task = editor.EditLayerEffectStack();
            var stack = Assert.Single(editor.OwnedWindows);
            Click(stack, "Load VHS Cover");
            Click(stack, "Map controls…");
            var map = Assert.Single(stack.OwnedWindows);
            Click(map, "Link parameter");
            Field<NumericUpDown>(map, "Amount (%)").Value = 70;
            Click(map, "Use controls");
            await Task.Yield();
            Click(stack, "A/B");
            Assert.Empty(Field<ListBox>(stack, "Effect steps").Items);
            Click(stack, "A/B");
            Assert.Equal(3, Field<ListBox>(stack, "Effect steps").ItemCount);
            Click(stack, "Cancel");
            await task;
            Assert.Null(doc.Active.Settings.EffectStack);
        }
        finally
        {
            doc.MarkSaved();
            editor.Close();
        }
    }
}
