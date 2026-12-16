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
using Color = System.Drawing.Color;

namespace Gmpdt.UiTests;

public sealed class LayerVisibilityPresetTests
{
    [AvaloniaFact]
    public async Task SaveDialogAndApplyMenuPreserveSelectionAndSupportCancel()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.AddLayer();
            var active = doc.Active;
            doc.Layers[0].Visible = false;
            doc.Commit("Hide background", false);
            int before = doc.HI;
            await Save("Cancel");
            Assert.Equal(before, doc.HI);
            await Save("OK");
            Assert.Equal(before + 1, doc.HI);
            doc.Layers[0].Visible = true;
            doc.Commit("Show all", false);
            var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Layers"));
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            var presets = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Visibility Presets"));
            var apply = presets.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Apply"));
            var entry = Assert.Single(apply.Items.OfType<MenuItem>());
            Assert.Equal("Ink", entry.Header);
            entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.False(doc.Layers[0].Visible);
            Assert.Same(active, doc.Active);

            async Task Save(string button)
            {
                var pending = window.SaveLayerVisibilityAsync();
                Dispatcher.UIThread.RunJobs();
                var dialog = Assert.Single(window.OwnedWindows);
                dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = "Ink";
                dialog.GetVisualDescendants().OfType<Button>().Single(item => Equals(item.Content, button))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending;
            }
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [Theory]
    [InlineData(".ora")]
    [InlineData(".gmpdt")]
    public void PresetsFollowLayersAcrossReorderingAndReloadAndApplyInOneUndo(string extension)
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-presets-");
        try
        {
            using var doc = new Document(3, 3, false);
            doc.Active.Name = "Eyes";
            doc.Active.Bmp.SetPixel(1, 1, Color.Blue);
            doc.Touch();
            doc.Commit("Blue");
            doc.AddLayer();
            doc.Active.Name = "Eyes";
            doc.Active.Bmp.SetPixel(1, 1, Color.Red);
            doc.Active.Visible = false;
            doc.Touch();
            doc.Commit("Red");
            Assert.True(LayerVisibilityPresets.Capture(doc, "Open"));
            Assert.False(LayerVisibilityPresets.Capture(doc, "Open"));
            doc.Active.Visible = true;
            doc.Layers[0].Visible = false;
            doc.Commit("Switch", false);
            Assert.True(LayerVisibilityPresets.Capture(doc, "Closed"));
            doc.MoveLayer(-1);
            var path = Path.Combine(temp.FullName, "eyes" + extension);
            DocumentIo.Save(doc, path);
            using var reopened = DocumentIo.Open(path);
            Assert.Equal(new[] { "Closed", "Open" }, LayerVisibilityPresets.Names(reopened));
            Assert.Equal(Color.Red.ToArgb(), reopened.Composite().GetPixel(1, 1).ToArgb());
            reopened.AddLayer();
            var active = reopened.Active;
            active.Visible = false;
            reopened.Commit("New hidden layer", false);
            int before = reopened.HI;
            Assert.True(LayerVisibilityPresets.Apply(reopened, "Open"));
            Assert.False(LayerVisibilityPresets.Apply(reopened, "Open"));
            Assert.Equal(before + 1, reopened.HI);
            Assert.Same(active, reopened.Active);
            Assert.False(active.Visible);
            Assert.Equal(Color.Blue.ToArgb(), reopened.Composite().GetPixel(1, 1).ToArgb());
            reopened.Undo();
            Assert.Equal(Color.Red.ToArgb(), reopened.Composite().GetPixel(1, 1).ToArgb());
            Assert.True(LayerVisibilityPresets.Delete(reopened, "Closed"));
            Assert.Equal("Open", Assert.Single(LayerVisibilityPresets.Names(reopened)));
            reopened.Undo();
            Assert.Equal(2, LayerVisibilityPresets.Names(reopened).Length);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void PresetLimitAndFlattenedSaveGuardLeaveDocumentIntact()
    {
        using var doc = new Document(2, 2, false);
        Assert.Throws<ArgumentException>(() => LayerVisibilityPresets.Capture(doc, "  "));
        for (int i = 0; i < LayerVisibilityPresets.MaxCount; i++)
            Assert.True(LayerVisibilityPresets.Capture(doc, "Look " + i));
        int before = doc.HI;
        Assert.Throws<InvalidOperationException>(() => LayerVisibilityPresets.Capture(doc, "Overflow"));
        Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png")));
        Assert.Equal(before, doc.HI);
        Assert.True(doc.Dirty);
    }
}
