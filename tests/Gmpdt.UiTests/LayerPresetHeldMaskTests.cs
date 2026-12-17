// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using SD = System.Drawing;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class LayerPresetHeldMaskTests
{
    [AvaloniaFact]
    public void AccessibleApplyWhileMaskStrokeIsHeldDoesNotCaptureAProvisionalMask()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        var directory = Directory.CreateTempSubdirectory("preset-mask-");
        try
        {
            doc.CanvasSize(64, 40, 0, 0);
            using (var graphics = SD.Graphics.FromImage(doc.Active.Bmp)) graphics.Clear(SD.Color.Navy);
            doc.Touch();
            doc.AddLayer(false);
            doc.Active.Bmp.SetPixel(50, 8, SD.Color.Orange);
            doc.Commit("Artwork");
            LayerVisibilityPresets.Capture(doc, "Accent");
            doc.Layers[1].Visible = false;
            doc.Cur = 0;
            doc.Commit("Hide accent", pixels: false);
            window.FindControl<MenuItem>("AddLayerMaskMenu")!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.True(window.FindControl<MenuItem>("EditLayerMaskMenu")!.IsChecked);
            var tools = window.FindControl<ListBox>("ToolBox")!;
            tools.SelectedItem = tools.Items.OfType<ListBoxItem>().Single(item => AutomationProperties.GetName(item) == "Eraser");
            window.FindControl<NumericUpDown>("BrushSize")!.Value = 10;
            window.FindControl<ToggleButton>("BrushAntialias")!.IsChecked = false;
            doc.Timelapse.Recording = true;
            doc.Timelapse.Capture(doc);
            int before = doc.HI, frames = doc.Timelapse.Count;

            const int x = 22, y = 20;
            int index = y * doc.W + x;
            view.Fit();
            Dispatcher.UIThread.RunJobs();
            using (window.CaptureRenderedFrame()) { }
            Point point = view.TranslatePoint(new Point(view.PanX + (x + .5) * view.Zoom,
                view.PanY + (y + .5) * view.Zoom), window)!.Value;
            IPointer pointer = null;
            view.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer,
                RoutingStrategies.Tunnel, handledEventsToo: true);
            var layers = window.GetLogicalDescendants().OfType<MenuItem>().Single(item => Equals(item.Header, "_Layers"));

            window.MouseDown(point, MouseButton.Left);
            Assert.NotNull(pointer);
            Assert.Same(view, pointer.Captured);
            Assert.Equal((byte)0, doc.Active.RasterMask[index]);
            Assert.Equal(before, doc.HI);
            Assert.Equal(frames, doc.Timelapse.Count);

            // Invoke the same automation providers used by accessibility clients. Menu
            // navigation does not have to release the real pointer painting on the canvas.
            static void Expand(MenuItem item) => ((IExpandCollapseProvider)new MenuItemAutomationPeer(item)).Expand();
            Expand(layers);
            var presets = layers.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Visibility Presets"));
            Expand(presets);
            var apply = presets.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "_Apply"));
            Expand(apply);
            Dispatcher.UIThread.RunJobs();
            var accent = Assert.Single(apply.Items.OfType<MenuItem>());
            Assert.Same(view, pointer.Captured);
            Assert.Equal(before, doc.HI);
            ((IInvokeProvider)new MenuItemAutomationPeer(accent)).Invoke();
            Assert.True(doc.Layers[1].Visible);
            Assert.Equal("Apply Visibility Preset", doc.Hist[doc.HI].Name);

            using var png = new MemoryStream(doc.Timelapse.Snapshot()[^1]);
            using var renderedFrame = SD.Image.FromStream(png);
            using var pixels = new SD.Bitmap(renderedFrame);
            int livePixel = Px.Over(SD.Color.White.ToArgb(), doc.Composite().GetPixel(x, y).ToArgb());
            Assert.Equal((doc.Active.RasterMask[index], livePixel),
                (doc.Hist[doc.HI].Ls[0].RasterMask[index], pixels.GetPixel(x, y).ToArgb()));

            // A voluntary switch of look finalizes the real stroke separately, as for
            // ordinary paint, then commits the requested visibility change.
            Assert.Equal(before + 2, doc.HI);
            Assert.Equal("Paint Layer Mask", doc.Hist[before + 1].Name);
            Assert.Equal((byte)0, doc.Active.RasterMask[index]);
            Assert.Equal(frames + 2, doc.Timelapse.Count);
            window.MouseUp(point, MouseButton.Left);
            Assert.Equal(before + 2, doc.HI);

            string output = Path.Combine(directory.FullName, "mask-look.gmpdt");
            DocumentIo.Save(doc, output);
            using var reopened = DocumentIo.Open(output);
            Assert.Equal((byte)0, reopened.Active.RasterMask[index]);
            Assert.True(reopened.Layers[1].Visible);
            reopened.Undo();
            Assert.False(reopened.Layers[1].Visible);
            Assert.Equal((byte)0, reopened.Active.RasterMask[index]);
            reopened.Undo();
            Assert.Equal((byte)255, reopened.Active.RasterMask[index]);
            reopened.Redo();
            reopened.Redo();
            Assert.True(reopened.Layers[1].Visible);
            Assert.Equal((byte)0, reopened.Active.RasterMask[index]);
        }
        finally
        {
            doc.MarkSaved();
            window.Close();
            directory.Delete(recursive: true);
        }
    }
}
