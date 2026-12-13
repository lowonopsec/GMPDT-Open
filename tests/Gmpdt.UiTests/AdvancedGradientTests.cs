// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SD = System.Drawing;
using Stop = PaintClone.GradientRamp.Stop;
using Xunit;

namespace Gmpdt.UiTests;

public class AdvancedGradientTests
{
    [Fact]
    public void StopBoundariesSpreadNegativeDistancesReverseAndAlpha()
    {
        var stops = new[] { new Stop(0, SD.Color.Red.ToArgb()), new Stop(25, SD.Color.Blue.ToArgb()), new Stop(100, SD.Color.White.ToArgb()) };
        var repeated = new GradientRamp(stops, GradientRamp.Spread.Repeat, false, 100);
        Assert.Equal(SD.Color.Blue.ToArgb(), repeated.Sample(-0.75f));
        Assert.Equal(SD.Color.Red.ToArgb(), repeated.Sample(1f));
        var mirrored = new GradientRamp(stops, GradientRamp.Spread.Mirror, false, 100);
        Assert.Equal(SD.Color.Blue.ToArgb(), mirrored.Sample(-0.25f));
        Assert.Equal(SD.Color.Blue.ToArgb(), mirrored.Sample(1.75f));
        var reverse = new GradientRamp(stops, GradientRamp.Spread.Clamp, true, 50);
        Assert.Equal(SD.Color.FromArgb(128, 0, 0, 255).ToArgb(), reverse.Sample(.75f));
        Assert.Equal(SD.Color.FromArgb(128, 255, 0, 0).ToArgb(), reverse.Sample(2f));
        Assert.Throws<ArgumentException>(() => new GradientRamp(new[] { stops[0], stops[0], stops[2] }, GradientRamp.Spread.Clamp, false, 100));
    }

    [Fact]
    public void GeometryAndSelectionUseSameCompositor()
    {
        var source = Enumerable.Repeat(SD.Color.White.ToArgb(), 9).ToArray();
        var mask = Enumerable.Repeat((byte)255, 9).ToArray();
        mask[0] = 0;
        mask[1] = 128;
        var output = new int[9];
        var ramp = new GradientRamp(new[] { new Stop(0, SD.Color.Black.ToArgb()), new Stop(100, SD.Color.Red.ToArgb()) },
            GradientRamp.Spread.Clamp, false, 100);
        void Draw(int mode)
        {
            var p = new GradientParameters(new SD.Size(3, 3), new SD.Rectangle(0, 0, 3, 3),
                new SD.PointF(1.5f, 1.5f), new SD.PointF(2.5f, 1.5f), mode, 0, 0, true);
            GradientRaster.RenderCpu(p, source, mask, output, ramp);
        }
        Draw(5);
        Assert.Equal(source[0], output[0]);
        Assert.Equal(Px.Lerp(source[1], SD.Color.Red.ToArgb(), 128), output[1]);
        Assert.Equal(SD.Color.Black.ToArgb(), output[4]);
        Assert.Equal(SD.Color.Red.ToArgb(), output[8]);
        Draw(4);
        Assert.Equal(SD.Color.Black.ToArgb(), output[5]);
        Assert.Equal(ramp.Sample(.25f), output[7]);
        Assert.Equal(ramp.Sample(.5f), output[3]);
    }

    [AvaloniaFact]
    public void RealStopEditorDragCancelAndSingleUndo()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            using var _ = window.CaptureRenderedFrame();
            var view = window.FindControl<DocumentView>("View");
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var doc = view.Document;
            int history = doc.HI;
            int before = doc.Active.Bmp.GetPixel(160, 100).ToArgb();
            void Drag()
            {
                view.Focus();
                Point At(int x) => view.TranslatePoint(new Point(view.PanX + x * view.Zoom, view.PanY + 100 * view.Zoom), window).Value;
                window.MouseDown(At(100), MouseButton.Left);
                window.MouseMove(At(220), RawInputModifiers.LeftMouseButton);
                window.MouseUp(At(220), MouseButton.Left);
            }
            void Click(Button button)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            void Edit(string label)
            {
                var dialog = Assert.Single(window.OwnedWindows);
                Click(dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label)));
            }
            var opacity = window.FindControl<Slider>("GradientOpacity");
            opacity.Value = 0;
            Drag();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(history, doc.HI);
            opacity.Value = 100;
            Drag();
            var button = window.FindControl<Button>("GradientStopsButton");
            Click(button);
            Edit("Dusk");
            Edit("Add stop");
            var editor = Assert.Single(window.OwnedWindows);
            var position = editor.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "Stop position in percent");
            position.Value = 30;
            Assert.Equal(30d, position.Value);
            Edit("Use gradient");
            Assert.Equal(history, doc.HI);
            Assert.Equal(before, doc.Active.Bmp.GetPixel(160, 100).ToArgb());
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Equal(history, doc.HI);
            Drag();
            Click(button);
            Edit("Swatches");
            Edit("Cancel");
            view.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(history + 1, doc.HI);
            var pixel = doc.Active.Bmp.GetPixel(160, 100);
            Assert.True(pixel.R > pixel.G && pixel.B > pixel.G);
            doc.Undo();
            Assert.Equal(before, doc.Active.Bmp.GetPixel(160, 100).ToArgb());
        }
        finally { window.Close(); }
    }
}
