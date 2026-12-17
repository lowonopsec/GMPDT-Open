// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LayerPresetRenameTests
{
    [AvaloniaFact]
    public async Task RenameFromMenuPreservesSavedVisibilityAndUndoesAsOneChange()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            LayerVisibilityPresets.Capture(doc, "Eyes_1");
            doc.Active.Visible = false;
            doc.Commit("Hide", false);
            doc.AddLayer();
            int before = doc.HI;
            var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Header, "_Layers"));
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            var presets = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "_Visibility Presets"));
            var rename = presets.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "_Rename"));
            var item = Assert.Single(rename.Items.OfType<MenuItem>());
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var text = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            Assert.Equal("Eyes_1", text.Text);
            text.Text = "  Blink  ";
            dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Equal(before + 1, doc.HI);
            Assert.Equal("Blink", Assert.Single(LayerVisibilityPresets.Names(doc)));
            Assert.True(doc.Layers[0].Settings.VisibilityPresets["Blink"]);
            Assert.Null(doc.Active.Settings.VisibilityPresets);
            Assert.False(doc.Layers[0].Visible);
            doc.Undo();
            Assert.Equal("Eyes_1", Assert.Single(LayerVisibilityPresets.Names(doc)));
            doc.Redo();
            Assert.Equal("Blink", Assert.Single(LayerVisibilityPresets.Names(doc)));
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [Theory]
    [InlineData(".ora")]
    [InlineData(".gmpdt")]
    public void RenamingRejectsConflictsAndUsesExistingFormat(string extension)
    {
        var temp = Directory.CreateTempSubdirectory("rename-");
        try
        {
            using var doc = new Document(2, 2, false);
            LayerVisibilityPresets.Capture(doc, "A");
            LayerVisibilityPresets.Capture(doc, "B");
            int before = doc.HI;
            Assert.Throws<InvalidOperationException>(() => LayerVisibilityPresets.Rename(doc, "A", "B"));
            Assert.Throws<ArgumentException>(() => LayerVisibilityPresets.Rename(doc, "A", " "));
            Assert.False(LayerVisibilityPresets.Rename(doc, "A", "A"));
            Assert.Equal(before, doc.HI);
            Assert.True(LayerVisibilityPresets.Rename(doc, "A", "Smile"));
            string path = Path.Combine(temp.FullName, "saved" + extension);
            DocumentIo.Save(doc, path);
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(new[] { "B", "Smile" }, LayerVisibilityPresets.Names(reopened));
        }
        finally { temp.Delete(true); }
    }
}
