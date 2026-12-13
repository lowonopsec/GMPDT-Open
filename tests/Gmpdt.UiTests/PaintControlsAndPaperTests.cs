// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PaintControlsAndPaperTests
{
    [AvaloniaFact]
    public void TextBrushTogglesKeepTheirLabelsAtNarrowAndWideWindowSizes()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.None);
            foreach (double width in new[] { window.MinWidth, 1280d })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                var smooth = window.FindControl<ToggleButton>("BrushSmoothing");
                var ink = window.FindControl<ToggleButton>("VectorInkBrush");
                Assert.True(smooth.Bounds.Width >= 45);
                Assert.True(ink.Bounds.Width >= 70);
                Assert.True(ink.TranslatePoint(new Point(ink.Bounds.Width, ink.Bounds.Height / 2), window)!.Value.X <= window.Bounds.Width);
                var minus = window.FindControl<Button>("BrushSizeDecrease");
                var size = window.FindControl<NumericUpDown>("BrushSize");
                var plus = window.FindControl<Button>("BrushSizeIncrease");
                double X(Control c) => c.TranslatePoint(default, window)!.Value.X;
                Assert.True(X(minus) < X(size) && X(size) < X(plus) && X(plus) < X(smooth));
            }
        }
        finally { window.Close(); }
    }

    [Theory]
    [InlineData(2.5)]
    [InlineData(3.25)]
    [InlineData(4.25)]
    public void CheckerboardWorkIsBoundedByViewportAndKeepsItsImagePhase(double zoom)
    {
        var image = new Rect(-1305.75, -930.125, 2048 * zoom, 1536 * zoom);
        var viewport = new Rect(0, 0, 900, 700);
        var visible = image.Intersect(viewport);
        var (left, top, right, bottom) = DocumentView.CheckerTileBounds(visible, image);
        Assert.InRange((right - left) * (bottom - top), 9800, 10260);
        Assert.Equal((int)Math.Floor(1305.75 / 8), left);
        Assert.Equal((int)Math.Floor(930.125 / 8), top);
        Assert.True(image.X + left * 8 <= visible.X);
        Assert.True(image.X + right * 8 >= visible.Right);
    }

    [Fact]
    public void PaperBrushesAreDistinctAndUseOriginalTiledSurfaces()
    {
        var group = PaperBrushPresets.Collection;
        Assert.Contains(group, BuiltInBrushFamilies.Collections);
        Assert.Equal(6, group.Entries.Length);
        Assert.Equal(6, group.Entries.Select(e => Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(e.Preset.Advanced.PaperTexture.Tile.Rgba))).Distinct().Count());
        foreach (var (preset, _) in group.Entries)
        {
            Assert.True(CustomBrushLibrary.TryValidate(preset, out _, out var error), error);
            Assert.True(preset.RequiresDabs);
            Assert.Equal(group.Name, BuiltInBrushFamilies.CollectionFor(preset));
        }
    }
}