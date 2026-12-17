// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EffectStackPreviewRetentionTests
{
    [AvaloniaFact]
    public async Task ReorderingKeepsTheVisibleOverlayUntilReplacementAndOffOrCloseClearsIt()
    {
        var editor = new MainWindow();
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        var view = editor.FindControl<DocumentView>("View")!;
        var document = view.Document;
        document.MarkSaved();
        int history = document.HI;
        try
        {
            using var frame = editor.CaptureRenderedFrame();
            var edit = editor.EditLayerEffectStack();
            var dialog = Assert.Single(editor.OwnedWindows, window => window.Title == "Layer Effect Stack");
            using var dialogFrame = dialog.CaptureRenderedFrame();
            Click(dialog, "Load VHS Cover");
            await WaitForReady(dialog);
            var previous = Assert.IsType<WriteableBitmap>(CanvasOverlay(view));

            Click(dialog, "Move Down");
            // Observe on the same dispatcher turn as the real button event, before the
            // asynchronous full recipe can publish. The current overlay must still exist.
            Assert.Same(previous, CanvasOverlay(view));

            var preview = Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(),
                check => Equals(check.Content, "Preview on canvas"));
            preview.IsChecked = false;
            Assert.Null(CanvasOverlay(view));

            preview.IsChecked = true;
            await WaitForReady(dialog);
            Assert.IsType<WriteableBitmap>(CanvasOverlay(view));
            Click(dialog, "Move Up");
            Click(dialog, "Cancel");
            await edit.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            await Task.Delay(30, TestContext.Current.CancellationToken);
            Assert.Null(CanvasOverlay(view));
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);
        }
        finally
        {
            foreach (var child in editor.OwnedWindows.ToArray()) child.Close();
            Dispatcher.UIThread.RunJobs();
            if (editor.IsVisible) editor.Close();
        }
    }

    [AvaloniaFact]
    public async Task SplitComparesCommittedStackAndStagedStepsWithoutRenderingAgain()
    {
        var editor = new MainWindow();
        editor.Show();
        Dispatcher.UIThread.RunJobs();
        var view = editor.FindControl<DocumentView>("View")!;
        var document = view.Document;
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".gmpdt");
        try
        {
            document.CanvasSize(112, 72, 0, 0);
            const int original = unchecked((int)0xFF335577);
            const int inverted = unchecked((int)0xFFCCAA88);
            var source = Enumerable.Repeat(original, document.W * document.H).ToArray();
            Px.Set(document.Active.Bmp, source);
            document.Touch();
            document.Active.Settings = document.Active.Settings with
            {
                EffectStack = new(1, "Invert", [new("Invert Colors", [], true, 8)])
            };
            document.Commit("Set existing stack");
            document.MarkSaved();
            int history = document.HI;
            int frames = document.Timelapse.Count;
            view.Fit();
            Assert.Equal((inverted, inverted), ComparisonPixels(editor, view));

            var edit = editor.EditLayerEffectStack();
            var dialog = Assert.Single(editor.OwnedWindows, w => w.Title == "Layer Effect Stack");
            using var dialogFrame = dialog.CaptureRenderedFrame();
            Click(dialog, "Toggle Effect");
            await WaitForReady(dialog);
            var overlay = Assert.IsType<WriteableBitmap>(CanvasOverlay(view));
            var slider = Assert.Single(dialog.GetVisualDescendants().OfType<Slider>(),
                control => AutomationProperties.GetName(control) == "Before/after split");
            Assert.True(slider.IsEnabled);
            Assert.Equal((original, original), ComparisonPixels(editor, view));

            slider.Value = 50;
            Assert.Equal((inverted, original), ComparisonPixels(editor, view));
            Assert.Same(overlay, CanvasOverlay(view));
            Assert.True(slider.Focus());
            dialog.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            dialog.KeyReleaseQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.True(slider.Value > 50);
            Assert.Same(overlay, CanvasOverlay(view));
            Assert.Equal(history, document.HI);
            Assert.Equal(frames, document.Timelapse.Count);
            Assert.False(document.Dirty);

            var preview = Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(),
                check => Equals(check.Content, "Preview on canvas"));
            preview.IsChecked = false;
            Assert.False(slider.IsEnabled);
            Assert.Null(CanvasOverlay(view));
            Assert.Equal((inverted, inverted), ComparisonPixels(editor, view));
            preview.IsChecked = true;
            await WaitForReady(dialog);
            Assert.True(slider.IsEnabled);
            Assert.Equal((inverted, original), ComparisonPixels(editor, view));

            slider.Value = 100; // The fully-before view must not affect which settings are committed.
            Assert.Equal((inverted, inverted), ComparisonPixels(editor, view));
            Click(dialog, "Apply");
            await edit.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
            Assert.Null(CanvasOverlay(view));
            Assert.Equal(history + 1, document.HI);
            Assert.Equal(source, Px.Get(document.Active.Bmp));
            Assert.Equal((original, original), ComparisonPixels(editor, view));

            DocumentIo.Save(document, path);
            using var reopened = DocumentIo.Open(path);
            Assert.False(Assert.Single(reopened.Active.Settings.EffectStack.Steps).Enabled);
            Assert.Equal(original, reopened.Composite().GetPixel(0, 0).ToArgb());
            reopened.Undo();
            Assert.Equal(inverted, reopened.Composite().GetPixel(0, 0).ToArgb());
            reopened.Redo();
            Assert.Equal(original, reopened.Composite().GetPixel(0, 0).ToArgb());
        }
        finally
        {
            foreach (var child in editor.OwnedWindows.ToArray()) child.Close();
            Dispatcher.UIThread.RunJobs();
            if (editor.IsVisible) { document.MarkSaved(); editor.Close(); }
            File.Delete(path);
        }
    }

    private static (int Left, int Right) ComparisonPixels(MainWindow editor, DocumentView view)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = editor.CaptureRenderedFrame();
        using var png = new MemoryStream();
        frame.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        using var bitmap = SKBitmap.Decode(png);
        var bounds = view.ImageRect.Intersect(new Rect(view.Bounds.Size));
        int Sample(double fraction)
        {
            var local = new Point(bounds.X + bounds.Width * fraction, bounds.Y + bounds.Height * 0.3);
            var pixel = view.TranslatePoint(local, editor)!.Value;
            return unchecked((int)(uint)bitmap.GetPixel((int)Math.Round(pixel.X), (int)Math.Round(pixel.Y)));
        }
        return (Sample(0.24), Sample(0.76));
    }

    private static object CanvasOverlay(DocumentView view) =>
        typeof(DocumentView).GetField("editSurface", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view);

    private static void Click(Window dialog, string label) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitForReady(Window dialog)
    {
        bool Ready() => dialog.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Preview ready");
        for (int i = 0; i < 150 && !Ready(); i++)
            await Task.Delay(40, TestContext.Current.CancellationToken);
        Assert.True(Ready(), "The latest Effect Stack preview should finish.");
    }
}
