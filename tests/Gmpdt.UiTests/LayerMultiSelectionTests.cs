// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class LayerMultiSelectionTests
{
    [Fact]
    public void MovingAnEmptyLayerCannotSilentlyDiscardItsDisabledMask()
    {
        using var doc = new Document(8, 6, white: false);
        doc.AddLayer();
        var layer = doc.Active;
        layer.RasterMask = Enumerable.Repeat((byte)255, 48).ToArray();
        layer.RasterMask[7] = 15;
        layer.RasterMaskEnabled = false;
        doc.Commit("Mask", pixels: false);
        int before = doc.HI;
        Assert.True(LayerGroupTransform.WouldClipOffset(layer, 1, 0));
        Assert.False(LayerGroupTransform.WouldClipOffset(layer, -1, 0));
        Assert.Throws<InvalidOperationException>(() => LayerGroupTransform.Apply(
            doc, doc.Layers, LayerGroupAction.Move, "Move", x: 1));
        Assert.Equal(15, layer.RasterMask[7]);
        Assert.Equal(before, doc.HI);
    }

    [Fact]
    public void RotationMovesPixelsAndRasterMasksAsOneUndo()
    {
        using var doc = Fixture();
        byte[] mask = Enumerable.Repeat((byte)255, doc.W * doc.H).ToArray();
        mask[2 * doc.W + 3] = 91;
        doc.Layers[0].RasterMask = mask;
        doc.Commit("Mask fixture", pixels: false);
        int before = doc.HI;
        byte[] selection = new byte[doc.W * doc.H];
        selection[3] = 255;
        doc.SetSelection(selection, SelMode.Replace);

        Assert.True(LayerGroupTransform.Apply(doc, doc.Layers.ToArray(), LayerGroupAction.RotateClockwise, "Rotate layers"));

        Assert.Equal(before + 1, doc.HI);
        Assert.Equal(SD.Color.Blue.ToArgb(), doc.Layers[0].Bmp.GetPixel(6, 1).ToArgb());
        Assert.Equal(SD.Color.Yellow.ToArgb(), doc.Layers[0].Bmp.GetPixel(6, 2).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Layers[1].Bmp.GetPixel(4, 5).ToArgb());
        Assert.Equal(91, doc.Layers[0].RasterMask[doc.W + 6]);
        Assert.Equal(255, doc.Layers[0].RasterMask[2 * doc.W + 3]);
        Assert.Equal(255, doc.Mask[3]);

        doc.Undo();
        Assert.Equal(before, doc.HI);
        Assert.Equal(SD.Color.Blue.ToArgb(), doc.Layers[0].Bmp.GetPixel(3, 2).ToArgb());
        Assert.Equal(SD.Color.Red.ToArgb(), doc.Layers[1].Bmp.GetPixel(7, 4).ToArgb());
        Assert.Equal(91, doc.Layers[0].RasterMask[2 * doc.W + 3]);
    }

    [Fact]
    public void MixedParityRotationRoundTripsPixelsAndMasksWithoutDrift()
    {
        using var doc = new Document(8, 8, false);
        doc.Active.Bmp.SetPixel(3, 3, SD.Color.Blue);
        doc.Touch();
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(4, 3, SD.Color.Red);
        doc.Touch();
        doc.Active.RasterMask = Enumerable.Repeat((byte)255, doc.W * doc.H).ToArray();
        doc.Active.RasterMask[3 * doc.W + 4] = 64;
        doc.Commit("Mixed parity");
        var pixels = doc.Layers.Select(layer => Px.Get(layer.Bmp)).ToArray();
        var mask = doc.Active.RasterMask.ToArray();

        void Turn(LayerGroupAction action) =>
            Assert.True(LayerGroupTransform.Apply(doc, doc.Layers, action, "Rotate"));
        void Check()
        {
            Assert.Equal(pixels[0], Px.Get(doc.Layers[0].Bmp));
            Assert.Equal(pixels[1], Px.Get(doc.Layers[1].Bmp));
            Assert.Equal(mask, doc.Active.RasterMask);
        }

        Turn(LayerGroupAction.RotateClockwise);
        Turn(LayerGroupAction.RotateCounterclockwise);
        Check();
        for (int i = 0; i < 4; i++) Turn(LayerGroupAction.RotateClockwise);
        Check();
    }

    [Fact]
    public void InvalidMoveDoesNotMutateEitherLayerOrHistory()
    {
        using var doc = Fixture();
        var pixels = doc.Layers.Select(layer => Px.Get(layer.Bmp)).ToArray();
        var snapshots = doc.Hist.Count;
        var failed = Assert.Throws<InvalidOperationException>(() => LayerGroupTransform.Apply(doc, doc.Layers,
            LayerGroupAction.Move, "Move layers", x: 6));
        Assert.Contains("canvas edge", failed.Message);
        Assert.Equal(snapshots, doc.Hist.Count);
        Assert.Equal(pixels[0], Px.Get(doc.Layers[0].Bmp));
        Assert.Equal(pixels[1], Px.Get(doc.Layers[1].Bmp));
    }

    [AvaloniaFact]
    public async Task SelectionGroupsAdjacentSiblingsAndCanNestWithoutChangingTheirOrder()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.AddLayer();
            doc.AddLayer();
            var list = window.FindControl<ListBox>("LayerList")!;
            ClickRow(window, list, 2, RawInputModifiers.Shift);
            int before = doc.HI;
            await Group("Character");
            Assert.All(doc.Layers, layer => Assert.Equal("Character", layer.Settings.FolderPath));
            Assert.Equal(3, window.SelectedLayers.Length);
            ClickRow(window, list, 0);
            ClickRow(window, list, 1, RawInputModifiers.Shift);
            await Group("Eyes");
            Assert.Equal("Character", doc.Layers[0].Settings.FolderPath);
            Assert.Equal("Character › Eyes", doc.Layers[1].Settings.FolderPath);
            Assert.Equal(doc.Layers[1].Settings.Folder, doc.Layers[2].Settings.Folder);
            Assert.Equal(before + 2, doc.HI);
            doc.Undo();
            Assert.All(doc.Layers, layer => Assert.Equal("Character", layer.Settings.FolderPath));

            async Task Group(string name)
            {
                var pending = window.GroupSelectedLayersAsync();
                var dialog = Assert.Single(window.OwnedWindows);
                Render(dialog);
                dialog.GetVisualDescendants().OfType<TextBox>().Single().Text = name;
                dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "OK"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending;
            }
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [AvaloniaFact]
    public void DragFromThumbnailReordersAndUndoesWithoutChangingActiveLayer()
    {
        var window = new MainWindow();
        window.Show();
        var doc = window.FindControl<DocumentView>("View")!.Document;
        try
        {
            doc.AddLayer();
            doc.AddLayer();
            var list = window.FindControl<ListBox>("LayerList")!;
            Render(window);
            var ids = doc.Layers.Select(layer => layer.EditIdentity).ToArray();
            int history = doc.HI;
            Point Row(int row, double fraction)
            {
                var container = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(row));
                var thumbnail = container.GetVisualDescendants().OfType<Image>().Last();
                return thumbnail.TranslatePoint(new Point(thumbnail.Bounds.Width / 2,
                    thumbnail.Bounds.Height * fraction), window)!.Value;
            }
            var start = Row(0, .5);
            var end = Row(1, .8);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal(new[] { ids[0], ids[2], ids[1] }, doc.Layers.Select(layer => layer.EditIdentity));
            Assert.Equal(ids[2], doc.Active.EditIdentity);
            doc.Undo();
            Assert.Equal(ids, doc.Layers.Select(layer => layer.EditIdentity));
        }
        finally { doc.MarkSaved(); window.Close(); }
    }

    [Fact]
    public void DragRequiresAdjacentSiblingsAndIntactClipChains()
    {
        using var doc = Fixture();
        doc.AddLayer();
        var stack = doc.Layers;
        stack[1].Settings = new LayerSettings(Clipped: true);
        Assert.False(MainWindow.CanDropLayers(doc, new[] { stack[2] }, 1));
        Assert.False(MainWindow.CanDropLayers(doc, new[] { stack[0] }, 3));
        Assert.False(MainWindow.CanDropLayers(doc, new[] { stack[1] }, 3));
        Assert.True(MainWindow.CanDropLayers(doc, new[] { stack[0], stack[1] }, 3));
        stack[2].Settings = new LayerSettings(FolderId: "id", FolderName: "Other");
        Assert.False(MainWindow.CanDropLayers(doc, new[] { stack[0], stack[1] }, 3));
    }

    [AvaloniaFact]
    public async Task ControlAndShiftSelectLayerRowsAndAlignmentCommitsOnce()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            document.AddLayer();
            var low = document.Active;
            low.Bmp.SetPixel(8, 12, SD.Color.Blue);
            document.Touch();
            document.Commit("Blue");
            document.AddLayer();
            var top = document.Active;
            top.Bmp.SetPixel(18, 15, SD.Color.Red);
            document.Touch();
            document.Commit("Red");
            document.MarkSaved();

            var layers = window.FindControl<ListBox>("LayerList")!;
            Render(window);
            ClickRow(window, layers, 0);
            ClickRow(window, layers, 2, RawInputModifiers.Control);
            Assert.Equal(2, window.SelectedLayers.Length);
            Assert.Contains(document.Layers[0], window.SelectedLayers);
            Assert.Contains(top, window.SelectedLayers);

            ClickRow(window, layers, 0);
            ClickRow(window, layers, 1, RawInputModifiers.Shift);
            Assert.Equal(2, window.SelectedLayers.Length);
            Assert.Contains(low, window.SelectedLayers);
            Assert.Contains(top, window.SelectedLayers);
            Assert.Contains(document.Active, window.SelectedLayers);

            int history = document.HI;
            var move = window.MoveSelectedLayersAsync();
            var dialog = Assert.Single(window.OwnedWindows);
            Render(dialog);
            dialog.GetVisualDescendants().OfType<NumericUpDown>()
                .Single(field => AutomationProperties.GetName(field) == "Horizontal pixels").Value = 3;
            dialog.GetVisualDescendants().OfType<NumericUpDown>()
                .Single(field => AutomationProperties.GetName(field) == "Vertical pixels").Value = 2;
            dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "OK"))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await move;
            Assert.Equal(history + 1, document.HI);
            Assert.Equal(SD.Color.Blue.ToArgb(), low.Bmp.GetPixel(11, 14).ToArgb());
            Assert.Equal(SD.Color.Red.ToArgb(), top.Bmp.GetPixel(21, 17).ToArgb());
            Assert.Equal(2, window.SelectedLayers.Length);

            var align = window.GetLogicalDescendants().OfType<MenuItem>().Single(item =>
                AutomationProperties.GetName(item) == "Align Selected Layers: Left (Selection Bounds)");
            align.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(history + 2, document.HI);
            Assert.Equal(SD.Color.Blue.ToArgb(), low.Bmp.GetPixel(11, 14).ToArgb());
            Assert.Equal(SD.Color.Red.ToArgb(), top.Bmp.GetPixel(11, 17).ToArgb());
            Assert.Equal(2, window.SelectedLayers.Length);

            document.Undo();
            Assert.Equal(SD.Color.Red.ToArgb(), document.Layers[^1].Bmp.GetPixel(21, 17).ToArgb());
            Assert.Equal(2, window.SelectedLayers.Length);
            document.Undo();
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
        }
        finally { window.Close(); }
    }

    private static Document Fixture()
    {
        var doc = new Document(12, 12, false);
        doc.Active.Bmp.SetPixel(3, 2, SD.Color.Blue);
        doc.Active.Bmp.SetPixel(4, 2, SD.Color.Yellow);
        doc.Touch();
        doc.Commit("Blue");
        doc.AddLayer();
        doc.Active.Bmp.SetPixel(7, 4, SD.Color.Red);
        doc.Touch();
        doc.Commit("Red");
        return doc;
    }

    private static void ClickRow(MainWindow window, ListBox list, int row, RawInputModifiers flags = RawInputModifiers.None)
    {
        list.ScrollIntoView(row);
        Render(window);
        var container = Assert.IsAssignableFrom<Control>(list.ContainerFromIndex(row));
        var thumbnail = container.GetVisualDescendants().OfType<Image>().Last();
        var point = thumbnail.TranslatePoint(new Point(thumbnail.Bounds.Width / 2, thumbnail.Bounds.Height / 2), window);
        Assert.NotNull(point);
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point.Value));
        Assert.Contains(container, hit.GetSelfAndVisualAncestors());
        window.MouseDown(point.Value, MouseButton.Left, flags);
        window.MouseUp(point.Value, MouseButton.Left, flags);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }
}
