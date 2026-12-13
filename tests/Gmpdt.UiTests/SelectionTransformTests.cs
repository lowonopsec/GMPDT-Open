// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class SelectionTransformTests
{
    private const int Ink = unchecked((int)0xffd22834);
    private const int X = 180, Y = 150, Size = 60, Dx = 90, Dy = 40;

    private sealed class Session : IDisposable
    {
        internal readonly MainWindow Window = new();
        internal DocumentView View { get; }
        internal Document Doc => View.Document;

        internal Session(byte coverage = 255)
        {
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            View = Window.FindControl<DocumentView>("View");
            View.Fit();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            var mask = new byte[Doc.W * Doc.H];
            var pixels = new int[mask.Length];
            for (int y = Y; y < Y + Size; y++)
                for (int x = X; x < X + Size; x++)
                {
                    int i = y * Doc.W + x;
                    pixels[i] = Ink;
                    mask[i] = coverage;
                }
            Px.Set(Doc.Active.Bmp, pixels);
            Doc.SetSelection(mask, SelMode.Replace);
            Doc.Commit("Fixture");
            Doc.MarkSaved();
            View.Focus();
        }

        internal int AlphaAt(int x, int y) => Doc.Active.Bmp.GetPixel(x, y).A;
        internal void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, modifiers);
            Dispatcher.UIThread.RunJobs();
        }

        internal void Drag(int x, int y, int dx, int dy, bool copy = false)
        {
            var r = View.ImageRect;
            var start = View.TranslatePoint(new Point(r.X + x * View.Zoom, r.Y + y * View.Zoom), Window)!.Value;
            var end = View.TranslatePoint(new Point(r.X + (x + dx) * View.Zoom, r.Y + (y + dy) * View.Zoom), Window)!.Value;
            var keys = copy ? RawInputModifiers.Control : RawInputModifiers.None;
            Window.MouseDown(start, MouseButton.Left, keys);
            Window.MouseMove(end, keys | RawInputModifiers.LeftMouseButton);
            Window.MouseUp(end, MouseButton.Left, keys);
            Dispatcher.UIThread.RunJobs();
        }

        internal void RotateQuarterTurn(SD.RectangleF bounds, Action whileDragging = null, bool cancel = false)
        {
            var from = FloatingRotation.Handle(bounds, 0, View.Zoom);
            var to = FloatingRotation.Around(from, FloatingRotation.Center(bounds), Math.PI / 2);
            var world = View.ImageRect;
            Point Screen(SD.PointF p) => View.TranslatePoint(
                new Point(world.X + p.X * View.Zoom, world.Y + p.Y * View.Zoom), Window)!.Value;
            Window.MouseDown(Screen(from), MouseButton.Left);
            for (int step = 1; step <= 6; step++)
            {
                var intermediate = FloatingRotation.Around(from, FloatingRotation.Center(bounds), step * (Math.PI / 12));
                Window.MouseMove(Screen(intermediate), RawInputModifiers.Shift | RawInputModifiers.LeftMouseButton);
                whileDragging?.Invoke();
            }
            if (cancel) Key(PhysicalKey.Escape);
            Window.MouseUp(Screen(to), MouseButton.Left, RawInputModifiers.Shift);
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            var args = JsonSerializer.SerializeToElement(new { index = 0, discard = true });
            Window.ExecuteAutomation("close_tab", args);
            if (Window.IsVisible) Window.Close();
        }
    }

    [AvaloniaFact]
    public void Move_Pixels_Previews_Without_Mutating_Document_Then_Commits_Once()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        Assert.Equal("Move Selected Pixels", s.Window.FindControl<TextBlock>("CurrentTool").Text);
        var mask = s.Doc.Mask;
        int history = s.Doc.HI;
        s.Drag(X + 25, Y + 25, Dx, Dy);
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Same(mask, s.Doc.Mask);
        Assert.False(s.Doc.Dirty);
        Assert.Equal(history, s.Doc.HI);
        Assert.Equal(255, s.AlphaAt(X + 25, Y + 25));
        Assert.Equal(0, s.AlphaAt(X + 25 + Dx, Y + 25 + Dy));

        s.Key(PhysicalKey.Enter);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Transform Selected Pixels", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(0, s.AlphaAt(X + 25, Y + 25));
        Assert.Equal(255, s.AlphaAt(X + 25 + Dx, Y + 25 + Dy));
        Assert.Equal(255, s.Doc.Mask[(Y + 25 + Dy) * s.Doc.W + X + 25 + Dx]);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, s.Doc.HI);
        Assert.Equal(255, s.AlphaAt(X + 25, Y + 25));
    }

    [AvaloniaFact]
    public void Ctrl_Move_Duplicates_Selection_Coverage_And_Keeps_Source()
    {
        using var s = new Session(128);
        s.Key(PhysicalKey.M);
        s.Drag(X + 25, Y + 25, Dx, Dy, copy: true);
        s.Key(PhysicalKey.Enter);
        Assert.Equal("Transform Copy of Selected Pixels", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(255, s.AlphaAt(X + 25, Y + 25));
        Assert.InRange(s.AlphaAt(X + 25 + Dx, Y + 25 + Dy), 127, 129);
        Assert.Equal(128, s.Doc.Mask[(Y + 25 + Dy) * s.Doc.W + X + 25 + Dx]);
    }

    [AvaloniaFact]
    public void Move_Selection_Cancels_Cleanly_And_Changes_Only_Mask_On_Finish()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        s.Key(PhysicalKey.M);
        Assert.Equal("Move Selection", s.Window.FindControl<TextBlock>("CurrentTool").Text);
        var pixels = Px.Get(s.Doc.Active.Bmp);
        var mask = s.Doc.Mask;
        int history = s.Doc.HI;

        s.Drag(X + 25, Y + 25, Dx, Dy);
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Same(mask, s.Doc.Mask);
        s.Key(PhysicalKey.Escape);
        Assert.False(s.Window.HasSelectionTransform);
        Assert.Same(mask, s.Doc.Mask);
        Assert.Equal(history, s.Doc.HI);
        Assert.False(s.Doc.Dirty);

        s.Drag(X + 25, Y + 25, Dx, Dy);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Transform Selection", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(0, s.Doc.Mask[(Y + 25) * s.Doc.W + X + 25]);
        Assert.Equal(255, s.Doc.Mask[(Y + 25 + Dy) * s.Doc.W + X + 25 + Dx]);
        Assert.True(pixels.SequenceEqual(Px.Get(s.Doc.Active.Bmp)));
        Assert.False(s.Doc.Dirty);
    }
    [AvaloniaFact]
    public void Moving_Then_Resizing_A_Selection_Uses_The_Original_Corner_Handles()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        s.Key(PhysicalKey.M);
        var original = s.Doc.Mask;
        s.Drag(X + 25, Y + 25, Dx, Dy);
        Assert.True(s.Window.HasSelectionTransform);
        s.Drag(X + Dx + Size, Y + Dy + Size, 30, 20);
        Assert.Same(original, s.Doc.Mask);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(255, s.Doc.Mask[(Y + Dy + Size + 10) * s.Doc.W + X + Dx + Size + 20]);
        Assert.Equal(0, s.Doc.Mask[(Y + Dy + Size + 25) * s.Doc.W + X + Dx + Size + 35]);
        Assert.False(s.Doc.Dirty);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Horizontal_Flip_Commits_When_Bounds_Return_To_Their_Starting_Position(bool movePixels)
    {
        using var s = new Session();
        const int sourceX = X + 14, flippedX = X + Size - 15, y = Y + 20;
        const int stripe = unchecked((int)0xff268624);
        if (movePixels)
            s.Doc.Active.Bmp.SetPixel(sourceX, y, SD.Color.FromArgb(stripe));
        else
        {
            var mask = (byte[])s.Doc.Mask.Clone();
            mask[y * s.Doc.W + sourceX] = 128;
            s.Doc.SetSelection(mask, SelMode.Replace);
        }
        s.Doc.Commit("Asymmetric Fixture", pixels: movePixels, selectionOnly: !movePixels);
        s.Doc.MarkSaved();
        var bounds = s.Doc.SelBounds();
        int history = s.Doc.HI;

        s.Key(PhysicalKey.M);
        if (!movePixels) s.Key(PhysicalKey.M);
        s.Drag(X + Size / 2, Y + Size / 2, 0, 0);
        s.Drag(X + Size, Y, -2 * Size, 0);
        s.Drag(X - Size / 2, Y + Size / 2, Size, 0);
        Assert.True(s.Window.HasSelectionTransform);
        Assert.Equal(history, s.Doc.HI);
        s.Key(PhysicalKey.Enter);

        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal(bounds, s.Doc.SelBounds());
        if (movePixels)
        {
            Assert.Equal(stripe, s.Doc.Active.Bmp.GetPixel(flippedX, y).ToArgb());
            Assert.Equal(Ink, s.Doc.Active.Bmp.GetPixel(sourceX, y).ToArgb());
        }
        else
        {
            Assert.Equal(128, s.Doc.Mask[y * s.Doc.W + flippedX]);
            Assert.Equal(255, s.Doc.Mask[y * s.Doc.W + sourceX]);
            Assert.False(s.Doc.Dirty);
        }
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, s.Doc.HI);
        if (movePixels)
            Assert.Equal(stripe, s.Doc.Active.Bmp.GetPixel(sourceX, y).ToArgb());
        else
            Assert.Equal(128, s.Doc.Mask[y * s.Doc.W + sourceX]);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoundHandleRotatesPixelsOrTheSelectionMaskWithOneUndo(bool movePixels)
    {
        using var s = new Session();
        const int sx = X + 13, sy = Y + 17, dx = X + Size - 18, dy = Y + 13;
        const int accent = unchecked((int)0xff1756bd);
        var mask = (byte[])s.Doc.Mask.Clone();
        if (movePixels) s.Doc.Active.Bmp.SetPixel(sx, sy, SD.Color.FromArgb(accent));
        else { mask[sy * s.Doc.W + sx] = 128; s.Doc.SetSelection(mask, SelMode.Replace); }
        s.Doc.Commit("Asymmetric source", pixels: movePixels, selectionOnly: !movePixels);
        s.Doc.MarkSaved();
        int history = s.Doc.HI;
        var bounds = new SD.RectangleF(X, Y, Size, Size);
        s.Key(PhysicalKey.M);
        if (!movePixels) s.Key(PhysicalKey.M);
        s.Drag(X + 25, Y + 25, 0, 0);
        int moves = 0;
        s.RotateQuarterTurn(bounds, () =>
        {
            Assert.Equal(history, s.Doc.HI);
            Assert.False(s.Doc.Dirty);
            if (++moves != 6) return;
            var status = s.Window.FindControl<TextBlock>("StatusSelection").Text;
            Assert.Contains("90° (180, 150) · 60 × 60", status);
            Assert.Contains("px² bounds", status);
            Assert.EndsWith("px", s.Window.FindControl<TextBlock>("StatusSize").Text);
        }, cancel: true);
        Assert.False(s.Window.HasSelectionTransform);
        Assert.Equal(history, s.Doc.HI);
        if (movePixels) Assert.Equal(accent, s.Doc.Active.Bmp.GetPixel(sx, sy).ToArgb());
        else Assert.Equal(128, s.Doc.Mask[sy * s.Doc.W + sx]);

        s.Drag(X + 25, Y + 25, 0, 0);
        s.RotateQuarterTurn(bounds, () => Assert.Equal(history, s.Doc.HI));
        Assert.False(s.Window.HasSelectionTransform);
        Assert.Equal(history + 1, s.Doc.HI);
        string edit = movePixels ? "Rotate Selected Pixels" : "Rotate Selection";
        Assert.Equal(edit, s.Doc.Hist[s.Doc.HI].Name);
        Assert.Contains(edit, s.Window.FindControl<ListBox>("HistoryList").ItemsSource.Cast<string>());
        if (movePixels)
        {
            Assert.Equal(accent, s.Doc.Active.Bmp.GetPixel(dx, dy).ToArgb());
            Assert.Equal(Ink, s.Doc.Active.Bmp.GetPixel(sx, sy).ToArgb());
        }
        else
        {
            Assert.Equal(128, s.Doc.Mask[dy * s.Doc.W + dx]);
            Assert.Equal(255, s.Doc.Mask[sy * s.Doc.W + sx]);
            Assert.False(s.Doc.Dirty);
        }
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, s.Doc.HI);
        if (movePixels) Assert.Equal(accent, s.Doc.Active.Bmp.GetPixel(sx, sy).ToArgb());
        else Assert.Equal(128, s.Doc.Mask[sy * s.Doc.W + sx]);
    }

    [AvaloniaFact]
    public async System.Threading.Tasks.Task RoundHandleCommitsPlacedImageOnceWhenReleased()
    {
        using var s = new Session();
        var image = Px.Make(40, 20);
        image.SetPixel(5, 5, SD.Color.Fuchsia);
        const int x = 300, y = 240;
        int history = s.Doc.HI;
        var originalMask = s.Doc.Mask;
        Assert.True(await s.Window.StagePlacedBitmapAsync(image, "Rotation Test", true, new SD.PointF(x, y)));
        s.RotateQuarterTurn(new SD.RectangleF(x, y, 40, 20), () => Assert.Equal(history, s.Doc.HI));
        Assert.False(s.Window.HasPlacement);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal("Place Rotated Rotation Test", s.Doc.Hist[s.Doc.HI].Name);
        Assert.Equal(new SD.Rectangle(x + 10, y - 10, 20, 40), s.Doc.SelBounds());
        Assert.Equal(255, s.Doc.Mask[(y - 5) * s.Doc.W + x + 24]);
        Assert.Equal(0, s.Doc.Mask[(y + 5) * s.Doc.W + x + 5]);
        Assert.Equal(SD.Color.Fuchsia.ToArgb(), s.Doc.Active.Bmp.GetPixel(x + 24, y - 5).ToArgb());
        Assert.Equal(0, s.Doc.Active.Bmp.GetPixel(x + 5, y + 5).A);
        s.Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(history, s.Doc.HI);
        Assert.Same(originalMask, s.Doc.Mask);
        s.Key(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(history + 1, s.Doc.HI);
        Assert.Equal(new SD.Rectangle(x + 10, y - 10, 20, 40), s.Doc.SelBounds());
    }

    [AvaloniaFact]
    public void Resizing_From_Inside_A_Handle_Does_Not_Jump_To_The_Pointer()
    {
        using var s = new Session();
        s.Key(PhysicalKey.M);
        s.Key(PhysicalKey.M);
        s.Drag(X + Size / 2, Y + Size / 2, 0, 0);
        s.Drag(X + Size - 4, Y + Size - 4, 5, 3);
        s.Key(PhysicalKey.Enter);
        Assert.Equal(new SD.Rectangle(X, Y, Size + 5, Size + 3), s.Doc.SelBounds());
    }
}
