// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PaintClone;
using SkiaSharp;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class DocumentViewSurfaceCopyTests
{
    [AvaloniaTheory]
    [InlineData(256, 256, 47, 47)]
    [InlineData(256, 128, 47, 24)]
    [InlineData(128, 256, 24, 47)]
    public void LayerThumbnailFitsArtworkWithoutPadding(int width, int height, int previewWidth, int previewHeight)
    {
        using var source = Px.Make(width, height);
        using (var graphics = SD.Graphics.FromImage(source))
            graphics.Clear(SD.Color.Red);
        using var thumbnail = MainWindow.CreateLayerThumbnail(source);
        using var encoded = new MemoryStream();
        thumbnail.Save(encoded, PngBitmapEncoderOptions.Default);
        using var pixels = SKBitmap.Decode(encoded.ToArray());

        Assert.Equal(previewWidth, pixels.Width);
        Assert.Equal(previewHeight, pixels.Height);
        Assert.Equal(SKColors.Red, pixels.GetPixel(0, 0));
        Assert.Equal(SKColors.Red, pixels.GetPixel(previewWidth - 1, previewHeight - 1));
    }

    [AvaloniaFact]
    public void OverviewWeightsAlphaAndUpdatesOnlyDamagedBlocksIncludingPartialEdges()
    {
        using var source = Px.Make(5, 5);
        var pixels = Enumerable.Repeat(0x0000ff00, 25).ToArray();
        pixels[0] = unchecked((int)0xffff0000);
        pixels[24] = unchecked((int)0xff123456);
        Px.Set(source, pixels);
        using var full = new WriteableBitmap(new PixelSize(5, 5), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var overview = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var direct = new WriteableBitmap(new PixelSize(2, 2), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        DocumentView.CopyToSurface(full, source);
        DocumentView.UpdateOverview(full, overview, new SD.Rectangle(0, 0, 5, 5));
        DocumentView.UpdateOverview(source, direct, new SD.Rectangle(0, 0, 5, 5));
        Assert.Equal(ReadRows(overview, 2, 2), ReadRows(direct, 2, 2));
        Assert.Equal(new[] { 0x10100000, 0, 0, pixels[24] }, ReadRows(overview, 2, 2));
        Assert.Equal(pixels, ReadRows(full, 5, 5));

        pixels[0] = pixels[19] = unchecked((int)0xff0000ff);
        Px.Set(source, pixels);
        DocumentView.CopyToSurface(full, source);
        DocumentView.UpdateOverview(full, overview, new SD.Rectangle(4, 3, 1, 1));
        DocumentView.UpdateOverview(source, direct, new SD.Rectangle(4, 3, 1, 1));
        Assert.Equal(ReadRows(overview, 2, 2), ReadRows(direct, 2, 2));
        Assert.Equal(new[] { 0x10100000, 0x40000040, 0, pixels[24] }, ReadRows(overview, 2, 2));
    }

    [AvaloniaFact]
    public void OverviewRequiresVisibleSourceAreaAndPhysicalMinification()
    {
        var image = new Rect(-600, -600, 2400, 2400);
        var viewport = new Size(744, 670);
        Assert.True(DocumentView.UseOverview(image, viewport, .19, 1));
        Assert.False(DocumentView.UseOverview(image, viewport, .228, 1));
        Assert.False(DocumentView.UseOverview(image, viewport, .19, 1.5));
        Assert.True(DocumentView.UseOverview(image, viewport, .125, 2));
        Assert.False(DocumentView.UseOverview(new Rect(710, 0, 2400, 2400), viewport, .1, 1));
        Assert.False(DocumentView.UseOverview(new Rect(0, 0, 204.8, 204.8), viewport, .1, 1));
    }

    [AvaloniaFact]
    public void OverviewCanPaintWithoutFullSurfaceAndRebuildAtNativeZoom()
    {
        using var document = new Document(3200, 3200);
        document.Layers.Add(new Layer(3200, 3200, "Ink"));
        var view = new DocumentView { Document = document };
        var surface = typeof(DocumentView).GetField("surface",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var window = new Window { Width = 400, Height = 400, Content = view };
        view.RestoreViewport((.125, 0, 0));
        window.Show();
        try
        {
            using (Capture(window)) { }
            Assert.Null(surface!.GetValue(view));
            var area = new SD.Rectangle(1580, 1580, 40, 40);
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp))
                graphics.FillRectangle(SD.Brushes.Blue, area);
            document.Touch(area);
            view.RefreshFromDocument();
            using (var frame = Capture(window)) Assert.Equal(SKColors.Blue, frame.GetPixel(200, 200));
            Assert.Null(surface.GetValue(view));

            view.RestoreViewport((1, -1400, -1400));
            using (var frame = Capture(window)) Assert.Equal(SKColors.Blue, frame.GetPixel(200, 200));
            var crop = Assert.IsType<WriteableBitmap>(surface.GetValue(view));
            view.RestoreViewport((.125, 0, 0));
            using (Capture(window)) { }
            Assert.Same(crop, surface.GetValue(view)); // No changes: avoid allocation churn on zoom reversal.
            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp))
                graphics.FillRectangle(SD.Brushes.Red, area);
            document.Touch(area);
            view.RefreshFromDocument();
            using (var frame = Capture(window)) Assert.Equal(SKColors.Red, frame.GetPixel(200, 200));
            Assert.Null(surface.GetValue(view));
            view.RestoreViewport((1, -1400, -1400));
            using (var frame = Capture(window)) Assert.Equal(SKColors.Red, frame.GetPixel(200, 200));
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void OverviewSleepsAcrossCropsAndCatchesUpBeforePresentation()
    {
        using var doc = new Document(3300, 3300, white: true);
        var view = new DocumentView { Document = doc };
        var field = typeof(DocumentView).GetField("overview",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        WriteableBitmap Cache() => (WriteableBitmap)field!.GetValue(view);
        var window = new Window { Width = 400, Height = 400, Content = view };
        view.RestoreViewport((.5, -625, -625));
        window.Show();
        try
        {
            using (Capture(window)) { }
            Assert.Null(Cache());
            var anchor = new Point(200, 200);
            view.ZoomAt(anchor, .2);
            using (Capture(window)) { }
            var cached = Assert.IsType<WriteableBitmap>(Cache());
            var initial = ReadRows(cached, 825, 825);
            view.ZoomAt(anchor, 10);
            using (Capture(window)) { }
            var rect = new SD.Rectangle(1600, 1600, 100, 100);
            using (var g = SD.Graphics.FromImage(doc.Active.Bmp))
                g.FillRectangle(SD.Brushes.Red, rect);
            doc.Touch(rect);
            doc.Commit("Red", brushRegionsTracked: true);
            view.RefreshFromDocument();
            using (var frame = Capture(window)) Assert.Equal(SKColors.Red, frame.GetPixel(200, 200));
            Assert.Same(cached, Cache());
            Assert.Equal(initial, ReadRows(cached, 825, 825));
            view.ZoomAt(anchor, .1);
            using (var frame = Capture(window)) Assert.Equal(SKColors.Red, frame.GetPixel(200, 200));
            Assert.Same(cached, Cache());
            Assert.Equal(new SD.PointF(1650, 1650), view.ToImageUnclamped(anchor));

            view.ZoomAt(anchor, 5);
            doc.Undo();
            view.Refresh();
            using (Capture(window)) { }
            view.ZoomAt(anchor, .2);
            using (var frame = Capture(window)) Assert.Equal(SKColors.White, frame.GetPixel(200, 200));
            view.RefreshCursor();
            using (var frame = Capture(window)) Assert.Equal(SKColors.White, frame.GetPixel(200, 200));
            Assert.Equal(initial, ReadRows(cached, 825, 825));
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void CopyPreservesUnpremultipliedBgraIncludingHiddenRgbAndEveryRow()
    {
        const int width = 5, height = 3;
        // Distinct bytes in every channel, including nonzero RGB at alpha zero.
        int[] sourcePixels =
        {
            0x00123456, 0x0100cfff, 0x7f3ca4c7, unchecked((int)0xff123456), 0x005684ff,
            0x157f3400, 0x00641199, unchecked((int)0xbbcc1234), 0x00135724, 0x4fda7b10,
            0x0000ff01, 0x240001ff, 0x3212097d, unchecked((int)0xdb00ffff), 0x0079a30b,
        };
        using var source = Px.Make(width, height);
        Px.Set(source, sourcePixels);
        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);

        DocumentView.CopyToSurface(target, source);
        Assert.Equal(sourcePixels, ReadRows(target, width, height));
        Assert.Equal(sourcePixels, Px.Get(source));

        // The existing surface is reused for a new frame of the same size.
        Array.Reverse(sourcePixels);
        Px.Set(source, sourcePixels);
        DocumentView.CopyToSurface(target, source);
        Assert.Equal(sourcePixels, ReadRows(target, width, height));
    }

    [AvaloniaFact]
    public void PartialCopyPreservesNeighborsAndHiddenRgbAcrossRows()
    {
        const int width = 5, height = 4;
        const int unchanged = unchecked((int)0xff554433);
        using var source = Px.Make(width, height);
        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        int[] expected = Enumerable.Repeat(unchanged, width * height).ToArray();
        Px.Set(source, expected);
        DocumentView.CopyToSurface(target, source);

        int[] replacement = Enumerable.Range(0, width * height).Select(index => 0x00123450 + index).ToArray();
        Px.Set(source, replacement);
        var area = new SD.Rectangle(2, 1, 2, 3);
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                expected[y * width + x] = replacement[y * width + x];

        DocumentView.CopyToSurface(target, source, area);
        Assert.Equal(expected, ReadRows(target, width, height));
    }

    [AvaloniaFact]
    public void CanvasPresentsBothLocalEditsEvenWhenNavigatorReadsCompositeBetweenThem()
    {
        using var document = new Document(32, 32, white: true);
        document.AddLayer();
        var view = new DocumentView { Document = document };
        RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.None);
        var window = new Window { Width = 220, Height = 220, Content = view };
        window.Show();
        try
        {
            view.RestoreViewport((4, 16, 16));
            using (window.CaptureRenderedFrame()) { }

            document.Active.Bmp.SetPixel(4, 7, SD.Color.Red);
            document.Touch(new SD.Rectangle(4, 7, 1, 1));
            Assert.Equal(SD.Color.Red.ToArgb(), document.Composite().GetPixel(4, 7).ToArgb());
            document.Active.Bmp.SetPixel(19, 13, SD.Color.Blue);
            document.Touch(new SD.Rectangle(19, 13, 1, 1));
            view.RefreshFromDocument();
            using (var frame = Capture(window))
            {
                Assert.Equal(SKColors.Red, frame.GetPixel(34, 46));
                Assert.Equal(SKColors.Blue, frame.GetPixel(94, 70));
                Assert.Equal(SKColors.White, frame.GetPixel(94, 66));
            }

            // A stack-wide visibility change followed by another local edit needs a full copy.
            document.Active.Visible = false;
            document.InvalidateComposite();
            document.Touch(new SD.Rectangle(19, 13, 1, 1));
            view.RefreshFromDocument();
            using (var frame = Capture(window))
            {
                Assert.Equal(SKColors.White, frame.GetPixel(34, 46));
                Assert.Equal(SKColors.White, frame.GetPixel(94, 70));
            }
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void LargeCanvasUsesAVisibleCropThatRefreshesAcrossEditsAndPanning()
    {
        using var document = new Document(9000, 256, white: true);
        document.Active.Bmp.SetPixel(4080, 52, SD.Color.Red);
        document.Active.Bmp.SetPixel(7080, 52, SD.Color.Blue);
        var view = new DocumentView { Document = document };
        RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.None);
        var window = new Window { Width = 220, Height = 200, Content = view };
        window.Show();
        try
        {
            view.RestoreViewport((1, -4000, -12));
            using (var first = Capture(window))
                Assert.Equal(SKColors.Red, first.GetPixel(80, 40));
            var surfaceField = typeof(DocumentView).GetField("surface",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var surface = Assert.IsType<WriteableBitmap>(surfaceField!.GetValue(view));
            Assert.InRange(surface.PixelSize.Width, 220, 500);

            document.Active.Bmp.SetPixel(4080, 52, SD.Color.Green);
            document.Touch(new SD.Rectangle(4080, 52, 1, 1));
            document.Active.Bmp.SetPixel(7081, 52, SD.Color.Blue);
            document.Touch(new SD.Rectangle(7081, 52, 1, 1));
            view.RefreshFromDocument();
            using (var edited = Capture(window))
                Assert.Equal(SKColors.Green, edited.GetPixel(80, 40));
            Assert.Same(surface, surfaceField.GetValue(view));

            view.RestoreViewport((1, -7000, -12));
            using (var panned = Capture(window))
            {
                Assert.Equal(SKColors.Blue, panned.GetPixel(80, 40));
                Assert.Equal(SKColors.Blue, panned.GetPixel(81, 40));
                Assert.Equal(SKColors.White, panned.GetPixel(82, 40));
            }
            Assert.NotSame(surface, surfaceField.GetValue(view));
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ZoomingOutFromActualSizeKeepsTheLargeCanvasTransferBounded()
    {
        // Dimensions only: testing the production crop calculation needs no 12k bitmap.
        using var document = new Document(12000, 12000);
        var view = new DocumentView { Document = document };
        view.Measure(new Size(1920, 1080));
        view.Arrange(new Rect(0, 0, 1920, 1080));
        var anchor = new Point(960, 540);
        view.RestoreViewport((1, -5040, -5460));
        view.ZoomAt(anchor, 1 / 1.2);
        Assert.True(view.TryGetSurfaceBounds(view.ImageRect, out var window));
        Assert.True(window.Contains(new SD.Rectangle(4848, 5352, 2304, 1296)));
        Assert.Equal(new SD.Size(2566, 1558), window.Size);
        Assert.Equal(new SD.PointF(6000, 6000), view.ToImageUnclamped(anchor));

        // The overview cache has its own document-aligned source grid.
        view.ZoomAt(anchor, .125 / view.Zoom);
        Assert.True(view.TryGetSurfaceBounds(view.ImageRect, out var full));
        Assert.Equal(new SD.Rectangle(0, 0, 12000, 12000), full);
    }

    [AvaloniaFact]
    public void MinifiedSmallViewportUsesCropWhenOverviewWouldBeInactive()
    {
        using var document = new Document(12000, 12000);
        var view = new DocumentView { Document = document };
        view.Measure(new Size(400, 400));
        view.Arrange(new Rect(0, 0, 400, 400));
        view.RestoreViewport((.2, -1000, -1000));
        Assert.True(view.TryGetSurfaceBounds(view.ImageRect, out var crop));
        Assert.True(crop.Contains(new SD.Rectangle(5000, 5000, 2000, 2000)));
        Assert.Equal(new SD.Size(2276, 2276), crop.Size);
    }

    [AvaloniaTheory]
    [InlineData(.5)]
    [InlineData(.75)]
    [InlineData(.3125)]
    [InlineData(.25)]
    public void MinifiedCropMatchesFullSurfaceAcrossEdgesAndZoomReentry(double zoom)
    {
        // Same source pixels, once inside a 9k-wide cropped document and once
        // on a smaller full surface. Exercise the real Skia filtering path.
        using var wide = new Document(9000, 512, white: false);
        using var small = new Document(1024, 512, white: false);
        const int offset = 4096;
        var strip = new int[1024 * 512];
        for (int i = 0; i < strip.Length; i++)
            strip[i] = unchecked((int)(0x70000000u | (uint)(i * 7919) & 0x00ffffffu));
        Px.Set(small.Active.Bmp, strip);
        var all = new int[9000 * 512];
        for (int y = 0; y < 512; y++)
            Array.Copy(strip, y * 1024, all, y * 9000 + offset, 1024);
        Px.Set(wide.Active.Bmp, all);

        var view = new DocumentView { Document = small };
        // Keep the default interpolated renderer at 50%. At nonintegral inverse
        // scales use nearest for an exact pixel oracle: Skia's filtered rounding
        // depends on source origin even between two uncropped full images.
        if (zoom != .5) RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.None);
        var window = new Window { Width = zoom == .25 ? 180 : 220, Height = zoom == .25 ? 96 : 120, Content = view };
        const double panX = -48.03125, panY = -16.03125; // Avoid nearest-neighbor boundary ties.
        view.RestoreViewport((zoom, panX, panY));
        window.Show();
        try
        {
            using var expected = Capture(window);
            view.Document = wide;
            view.RestoreViewport((zoom, panX - offset * zoom, panY));
            using var actual = Capture(window);
            Assert.Equal(expected.Pixels, actual.Pixels);
            var surface = typeof(DocumentView).GetField("surface",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var cropped = Assert.IsType<WriteableBitmap>(surface!.GetValue(view));
            Assert.InRange(cropped.PixelSize.Width, 220, 1024);
            var center = new Point(110, 60);
            view.SetActualSize(center);
            using (Capture(window)) { }
            view.ZoomAt(center, zoom);
            using var reentered = Capture(window);
            Assert.Same(cropped, surface.GetValue(view));
            Assert.Equal(expected.Pixels, reentered.Pixels);
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoloShowsCoverageInkWithoutChangingItsRoleOrTheComposite(bool stencil)
    {
        using var doc = new Document(128, 64, white: true);
        doc.AddLayer(commit: false);
        var role = stencil ? ClippedCoverage.Stencil : ClippedCoverage.Mask;
        var layer = doc.Active;
        layer.Settings = layer.Settings with { Clipped = true, ClippedCoverage = role };
        layer.Ink = CompactInkRaster.FromProjection(layer.Bmp, 8, 0xFFFFFF);
        layer.Bmp.SetPixel(65, 34, SD.Color.White);
        doc.Touch();
        doc.Commit("Coverage", pixels: false);
        var before = Px.Get(doc.Composite());
        int history = doc.HI;

        using var solo = DocumentView.CreateSoloLayerPreview(doc);
        Assert.Equal(SD.Color.White.ToArgb(), solo.GetPixel(65, 34).ToArgb());
        Assert.Equal(0, solo.GetPixel(64, 34).A);
        using var cropped = DocumentView.CreateSoloLayerPreview(doc, new SD.Rectangle(64, 32, 8, 8));
        Assert.Equal(new SD.Size(8, 8), cropped.Size);
        Assert.Equal(SD.Color.White.ToArgb(), cropped.GetPixel(1, 2).ToArgb());
        Assert.Equal(role, layer.Settings.ClippedCoverage);
        Assert.True(layer.IsClipped);
        Assert.Equal(history, doc.HI);
        doc.InvalidateComposite();
        Assert.Equal(before, Px.Get(doc.Composite()));
    }

    [AvaloniaFact]
    public void SoloCanvasUsesTheCorrectCroppedOriginAndPaintsAfterPanning()
    {
        using var doc = new Document(9000, 256, white: true);
        doc.Active.Bmp.SetPixel(4080, 52, SD.Color.Red);
        doc.Active.Bmp.SetPixel(7080, 52, SD.Color.Blue);
        var view = new DocumentView { Document = doc, ShowOnlyActiveLayer = _ => true };
        RenderOptions.SetBitmapInterpolationMode(view, BitmapInterpolationMode.None);
        var window = new Window { Width = 220, Height = 200, Content = view };
        view.RestoreViewport((1, -4000, -12));
        window.Show();
        try
        {
            using (var first = Capture(window)) Assert.Equal(SKColors.Red, first.GetPixel(80, 40));
            view.RestoreViewport((1, -7000, -12));
            using (var next = Capture(window)) Assert.Equal(SKColors.Blue, next.GetPixel(80, 40));
            doc.Active.Bmp.SetPixel(7080, 52, SD.Color.Green);
            doc.Touch(new SD.Rectangle(7080, 52, 1, 1));
            view.RefreshFromDocument();
            using var edited = Capture(window);
            Assert.Equal(SKColors.Green, edited.GetPixel(80, 40));
        }
        finally
        {
            view.DisposeSurface();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SoloCropAlignsRasterMaskAndFallsBackForLayerEffects()
    {
        using var doc = new Document(180, 140, white: true);
        var active = doc.Active;
        active.Opacity = .7f;
        active.RasterMask = Enumerable.Range(0, doc.W * doc.H).Select(i => (byte)i).ToArray();
        var area = new SD.Rectangle(73, 49, 39, 41);
        using var full = DocumentView.CreateSoloLayerPreview(doc);
        using var expected = Px.CloneRegion(full, area);
        using var crop = DocumentView.CreateSoloLayerPreview(doc, area);
        Assert.Equal(area.Size, crop.Size);
        Assert.Equal(Px.Get(expected), Px.Get(crop));

        active.Settings = active.Settings with { LayerEffect = new LiveAdjustment("Invert Colors", Array.Empty<double>()) };
        using var effect = DocumentView.CreateSoloLayerPreview(doc, area);
        Assert.Equal(active.Bmp.Size, effect.Size);
        using var reference = DocumentView.CreateSoloLayerPreview(doc);
        Assert.Equal(Px.Get(reference), Px.Get(effect));
    }

    [AvaloniaFact]
    public void SampledThumbnailKeepsOpaqueColorsAndDoesNotBlendHiddenRgbIntoAlpha()
    {
        using var source = Px.Make(8, 4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 8; x++)
                source.SetPixel(x, y, x < 4 ? SD.Color.Blue :
                    y < 2 ? SD.Color.Red : SD.Color.FromArgb(0, 0, 255, 0));

        using var thumbnail = MainWindow.SampleLargeThumbnail(source, 2, 1);
        Assert.Equal(SD.Color.Blue.ToArgb(), thumbnail.GetPixel(0, 0).ToArgb());
        Assert.Equal(SD.Color.FromArgb(128, 255, 0, 0).ToArgb(), thumbnail.GetPixel(1, 0).ToArgb());
    }

    private static SKBitmap Capture(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        using var encoded = new MemoryStream();
        frame.Save(encoded, PngBitmapEncoderOptions.Default);
        encoded.Position = 0;
        return SKBitmap.Decode(encoded);
    }

    private static int[] ReadRows(WriteableBitmap target, int width, int height)
    {
        using var frame = target.Lock();
        var pixels = new int[width * height];
        for (int y = 0; y < height; y++)
            Marshal.Copy(IntPtr.Add(frame.Address, y * frame.RowBytes), pixels, y * width, width);
        return pixels;
    }
}
