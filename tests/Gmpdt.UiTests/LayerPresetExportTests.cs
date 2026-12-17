// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerPresetExportTests
{
    [AvaloniaFact]
    public async Task MenuOffersSavedLooksAndExportsFullPngsWithoutEditing()
    {
        var temp = Directory.CreateTempSubdirectory("preset-export-");
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            var menu = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Layers"));
            var presets = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Visibility Presets"));
            var export = presets.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Export PNGs to ZIP…"));
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            Assert.False(export.IsEnabled);
            doc.Active.Visible = false;
            doc.AddLayer();
            doc.Active.Bmp.SetPixel(1, 1, SD.Color.Blue);
            doc.Touch();
            doc.Commit("Blue");
            doc.AddLayer();
            doc.Active.Bmp.SetPixel(1, 1, SD.Color.Red);
            doc.Touch();
            doc.Commit("Red");
            LayerVisibilityPresets.Capture(doc, "A/B");
            doc.Active.Visible = false;
            doc.Commit("Hide red", false);
            LayerVisibilityPresets.Capture(doc, "A:B");
            doc.AddLayer();
            doc.Active.Bmp.SetPixel(0, 1, SD.Color.Green);
            doc.Touch();
            doc.Commit("Shared highlight");
            doc.MarkSaved();
            var active = doc.Active;
            var revision = doc.DisplayRevision;
            var history = doc.HI;
            var time = doc.Timelapse.Revision;
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
            Assert.True(export.IsEnabled);
            export.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var boxes = dialog.GetVisualDescendants().OfType<CheckBox>().ToArray();
            Assert.Equal(new[] { "01 A_B.png", "02 A_B.png" }, boxes.Select(c => ((TextBlock)c.Content).Text));
            var save = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Save ZIP…"));
            Assert.All(boxes, box => Assert.True(box.IsChecked));
            var selectAll = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Select all"));
            var clear = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Clear selection"));
            Assert.False(selectAll.IsEnabled);
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.All(boxes, box => Assert.False(box.IsChecked));
            Assert.False(clear.IsEnabled);
            Assert.False(save.IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "0 of 2 selected");
            boxes[1].IsChecked = true;
            Assert.True(save.IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "1 of 2 selected");
            selectAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.All(boxes, box => Assert.True(box.IsChecked));
            Assert.False(selectAll.IsEnabled);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "2 of 2 selected");
            dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Cancel"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(window.OwnedWindows);

            string path = Path.Combine(temp.FullName, "variants.zip");
            await window.ExportVisibilityPresetsAsync(doc, revision, LayerVisibilityPresets.Names(doc), path,
                false, CancellationToken.None);
            using var zip = ZipFile.OpenRead(path);
            Assert.Equal(new[] { "01 A_B.png", "02 A_B.png" }, zip.Entries.Select(entry => entry.FullName));
            for (int i = 0; i < 2; i++)
            {
                using var stream = zip.Entries[i].Open();
                using var png = new SD.Bitmap(stream);
                Assert.Equal((doc.W, doc.H), (png.Width, png.Height));
                Assert.Equal((i == 0 ? SD.Color.Red : SD.Color.Blue).ToArgb(), png.GetPixel(1, 1).ToArgb());
                Assert.Equal(SD.Color.Green.ToArgb(), png.GetPixel(0, 1).ToArgb());
                Assert.Equal(0, png.GetPixel(0, 0).A);
            }
            var single = Path.Combine(temp.FullName, "one.zip");
            await window.ExportVisibilityPresetsAsync(doc, revision, new[] { "A:B" }, single,
                false, CancellationToken.None);
            using var one = ZipFile.OpenRead(single);
            Assert.Equal(zip.Entries[1].FullName, Assert.Single(one.Entries).FullName);
            Assert.Equal(SD.Color.Blue.ToArgb(), doc.Composite().GetPixel(1, 1).ToArgb());
            Assert.Equal(history, doc.HI);
            Assert.Equal(time, doc.Timelapse.Revision);
            Assert.Same(active, doc.Active);
            Assert.Equal(revision, doc.DisplayRevision);
            Assert.False(doc.Dirty);
        }
        finally { doc.MarkSaved(); window.Close(); temp.Delete(true); }
    }

    [Fact]
    public void NestedFolderMaskAndDraftClipBoundariesMatchManualExport()
    {
        using var doc = new Document(3, 2, false);
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Blue);
        doc.Touch();
        doc.AddLayer();
        var folder = new LayerFolderAncestor("inner", "Face", new LayerFolderAncestor("outer", "Body"))
            { Appearance = new LayerFolderAppearance(0.5f) };
        doc.Active.Settings = doc.Active.Settings.WithFolder(folder);
        doc.Active.Bmp.SetPixel(1, 0, SD.Color.Green);
        doc.Active.RasterMask = new byte[] { 0, 128, 0, 0, 0, 0 };
        doc.Touch();
        doc.AddLayer();
        doc.Active.Settings = doc.Active.Settings with { Draft = true };
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Yellow);
        doc.Touch();
        doc.AddLayer();
        doc.Active.Settings = doc.Active.Settings with { Clipped = true };
        doc.Active.Bmp.SetPixel(0, 0, SD.Color.Red);
        doc.Active.Bmp.SetPixel(1, 0, SD.Color.Red);
        doc.Touch();
        doc.Commit("Fixture");
        LayerVisibilityPresets.Capture(doc, "A");
        using var expected = doc.CopyExportComposite();
        doc.Layers[1].Visible = false;
        doc.Commit("Hide face", false);
        using var result = LayerVisibilityPresets.RenderExport(doc, "A");
        Assert.Equal(Px.Get(expected), Px.Get(result));
        Assert.Equal(SD.Color.Blue.ToArgb(), result.GetPixel(0, 0).ToArgb());
        Assert.InRange(result.GetPixel(1, 0).A, 63, 65);
        Assert.False(doc.Layers[1].Visible);
    }

    [AvaloniaFact]
    public async Task FailureCancellationAndStaleDocumentsLeaveExistingZipUntouched()
    {
        var temp = Directory.CreateTempSubdirectory("preset-fail-");
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            LayerVisibilityPresets.Capture(doc, "A");
            LayerVisibilityPresets.Capture(doc, "B");
            var revision = doc.DisplayRevision;
            string path = Path.Combine(temp.FullName, "keep.zip");
            File.WriteAllText(path, "Original");
            await Assert.ThrowsAsync<IOException>(() => window.ExportVisibilityPresetsAsync(doc, revision,
                new[] { "A" }, path, false, CancellationToken.None));
            await Assert.ThrowsAsync<InvalidOperationException>(() => window.ExportVisibilityPresetsAsync(doc, revision,
                new[] { "A", "Unknown" }, path, true, CancellationToken.None));
            using var stop = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => window.ExportVisibilityPresetsAsync(doc, revision,
                new[] { "A", "B" }, path, true, stop.Token, (i, _) => { if (i == 2) stop.Cancel(); }));
            doc.AddLayer();
            await Assert.ThrowsAsync<InvalidOperationException>(() => window.ExportVisibilityPresetsAsync(doc, revision,
                new[] { "A" }, path, true, CancellationToken.None));
            Assert.Equal("Original", File.ReadAllText(path));
            Assert.Single(Directory.GetFileSystemEntries(temp.FullName));
        }
        finally { doc.MarkSaved(); window.Close(); temp.Delete(true); }
    }
}
