// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using PaintClone;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

[Collection("Independent Avalonia dispatchers")]
public sealed class CheckerboardDispatcherTests
{
    [Fact]
    public async Task Aligned_Transparent_Canvas_Renders_On_A_Second_Dispatcher()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var second = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        (int Thread, SKColor[] Pixels) initial;
        (int Thread, SKColor[] Pixels) whileFirstExists;

        await using (var first = HeadlessUnitTestSession.StartNew(typeof(TestApp)))
        {
            initial = await first.Dispatch(RenderCanvas, timeout.Token);
            whileFirstExists = await second.Dispatch(RenderCanvas, timeout.Token);
        }

        var afterFirstDisposal = await second.Dispatch(RenderCanvas, timeout.Token);
        Assert.NotEqual(initial.Thread, whileFirstExists.Thread);
        Assert.Equal(whileFirstExists.Thread, afterFirstDisposal.Thread);
        Assert.Equal(initial.Pixels, whileFirstExists.Pixels);
        Assert.Equal(initial.Pixels, afterFirstDisposal.Pixels);
    }

    private static (int Thread, SKColor[] Pixels) RenderCanvas()
    {
        using var document = new Document(32, 32);
        document.Layers.Add(new Layer(32, 32, "Transparent artwork"));
        Px.Set(document.Active.Bmp, new int[32 * 32]);
        document.Commit("Transparent artwork", preserveLayerAlpha: false);
        var view = new DocumentView { Document = document };
        var viewport = new Rect(0, 0, 96, 96);
        view.Measure(viewport.Size);
        view.Arrange(viewport);
        view.RestoreViewport((1, 16, 24));
        try
        {
            using var target = new RenderTargetBitmap(new PixelSize(96, 96));
            using (var context = target.CreateDrawingContext())
                view.Render(context);
            using var encoded = new MemoryStream();
            target.Save(encoded, PngBitmapEncoderOptions.Default);
            using var pixels = SKBitmap.Decode(encoded.ToArray());
            Assert.Equal(new SKColor(0x57, 0x57, 0x57), pixels.GetPixel(20, 28));
            Assert.Equal(new SKColor(0x3c, 0x3c, 0x3c), pixels.GetPixel(28, 28));
            return (Environment.CurrentManagedThreadId, pixels.Pixels);
        }
        finally { view.DisposeSurface(); }
    }
}
