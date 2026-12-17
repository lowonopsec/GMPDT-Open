// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class CheckerboardPatternTests
{
    [AvaloniaTheory]
    [InlineData(1, 0, 0)]
    [InlineData(1, -7, -13)]
    [InlineData(1, -127, -236)]
    [InlineData(1, -4.35, -9.55)]
    [InlineData(1.25, -4, -16)]
    [InlineData(1.25, -4.8, -9.6)]
    [InlineData(1.25, -7.4, -13.1)]
    [InlineData(1.5, -8, -24)]
    [InlineData(2, -7.5, -13.5)]
    public void MatchesEveryLegacyCheckerPixel(double scale, double imageX, double imageY)
    {
        var image = new Rect(imageX, imageY, 1024, 1024);
        var clipped = new Rect(3.25, 6.4, 91.75, 69.6);
        Assert.Equal(Render(false, image, clipped, scale), Render(true, image, clipped, scale));
    }

    [AvaloniaTheory]
    [InlineData(1, .5, .5)]
    [InlineData(1.25, .8, 1.6)]
    public void PreservesCheckerPixelsWhenTheViewIsOffsetInItsWindow(double scale, double x, double y)
    {
        var offset = new Point(x, y);
        var image = new Rect(-7 - x, -13 - y, 1024, 1024);
        var clip = new Rect(3.25, 6.4, 91.75, 69.6);
        Assert.Equal(Render(false, image, clip, scale, offset), Render(true, image, clip, scale, offset));
    }

    internal static SKColor[] Render(bool pattern, Rect image, Rect viewport, double scale, Point offset = default)
    {
        using var target = new RenderTargetBitmap(new PixelSize(160, 160), new Vector(96 * scale, 96 * scale));
        using (var dc = target.CreateDrawingContext())
        using (dc.PushTransform(Matrix.CreateTranslation(offset.X, offset.Y)))
        {
            dc.FillRectangle(Avalonia.Media.Brushes.DarkBlue, new Rect(0, 0, 160, 160));
            if (pattern) DocumentView.DrawCheckerboardPattern(dc, viewport, image, scale, offset);
            else DocumentView.DrawCheckerboardSquares(dc, viewport, image);
        }
        using var encoded = new MemoryStream();
        target.Save(encoded, PngBitmapEncoderOptions.Default);
        using var result = SKBitmap.Decode(encoded.ToArray());
        return result.Pixels;
    }
}

public sealed class CheckerboardProfile
{
    [AvaloniaFact]
    public void MeasureRenderComponents()
    {
        if (Environment.GetEnvironmentVariable("GMPDT_CHECKER_CSV") is not { Length: > 0 } path) return;
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
        output.WriteLine("workload,sample,elapsed_ms");
        const int side = 12000;
        const int extent = 672;
        using var document = new Document(side, side);
        document.Layers.Add(new Layer(side, side, "Ink"));
        using (var graphics = System.Drawing.Graphics.FromImage(document.Active.Bmp))
            graphics.Clear(System.Drawing.Color.FromArgb(207, 93, 40, 228));
        var view = new DocumentView { Document = document };
        var viewport = new Rect(0, 0, extent, extent);
        view.Measure(viewport.Size);
        view.Arrange(viewport);
        using var target = new RenderTargetBitmap(new PixelSize(extent, extent));
        view.RestoreViewport((640d / side, 16, 16));
        try
        {
            using (var dc = target.CreateDrawingContext()) view.Render(dc);
            var field = typeof(DocumentView).GetField("overview",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var image = (WriteableBitmap)field!.GetValue(view);
            for (int i = -8; i < 150; i++)
            {
                double drawSide = (i & 1) == 0 ? 640 : 704;
                double pan = (extent - drawSide) / 2;
                var aligned = new Rect(pan, pan, drawSide, drawSide);
                var offset = new Rect(pan + .25, pan - .75, drawSide, drawSide);
                foreach (int workload in new[] { i & 1, (i + 1) & 1, 2, 3, 4 })
                {
                    long start = System.Diagnostics.Stopwatch.GetTimestamp();
                    using (var dc = target.CreateDrawingContext())
                    {
                        switch (workload)
                        {
                            case 0: DocumentView.DrawCheckerboardSquares(dc, aligned.Intersect(viewport), aligned); break;
                            case 1: DocumentView.DrawCheckerboardPattern(dc, aligned.Intersect(viewport), aligned, 1, default); break;
                            case 2: DocumentView.DrawCheckerboardSquares(dc, offset.Intersect(viewport), offset); break;
                            case 3: DocumentView.DrawCheckerboardPattern(dc, offset.Intersect(viewport), offset, 1, default); break;
                            case 4: dc.DrawImage(image, aligned); break;
                        }
                    }
                    double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    if (i >= 0)
                        output.WriteLine(FormattableString.Invariant($"{workload},{i},{elapsed:F5}"));
                }
            }
        }
        finally { view.DisposeSurface(); }
    }
}
