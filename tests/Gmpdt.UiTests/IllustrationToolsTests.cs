// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public class IllustrationToolsTests
{
    [Fact]
    public void TemplateAndQuickClipsKeepTheirFolderAndReferenceThroughUndoAndNativeSave()
    {
        using var doc = IllustrationLayers.Create(32, 24, SD.Color.Coral);
        Assert.Equal(SD.Color.Coral.ToArgb(), doc.Composite().GetPixel(2, 2).ToArgb());
        Assert.Equal(.3f, doc.Active.Opacity);
        Assert.Equal(BlendMode.Screen, doc.Layers[6].Blend);
        Assert.Equal(BlendMode.Additive, doc.Layers[7].Blend);
        doc.Cur = 2;
        var basis = doc.Active;
        Assert.True(IllustrationLayers.AddClipped(doc, true));
        Assert.Equal(5, doc.Cur);
        Assert.Equal(basis.Settings.Folder, doc.Active.Settings.Folder);
        Assert.True(doc.Active.IsClipped);
        Assert.Equal(BlendMode.Additive, doc.Active.Blend);
        doc.Undo();
        Assert.Equal(8, doc.Layers.Count);
        doc.Cur = 2;
        Assert.True(IllustrationLayers.AddClipped(doc, false));
        Assert.Equal(BlendMode.Multiply, doc.Active.Blend);
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(directory, "test.gmpdt");
            DocumentIo.Save(doc, path);
            using var loaded = DocumentIo.Open(path);
            Assert.Equal(9, loaded.Layers.Count);
            Assert.Equal("Line Art", Assert.Single(loaded.Layers, l => l.Settings.FloodReference).Name);
            Assert.Equal("Coloring", loaded.Active.Settings.FolderName);
            Assert.True(loaded.Active.IsClipped);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static int[] Render(string name, int[] pixels, int side, Action<double[]> set = null, byte[] mask = null)
    {
        var effect = Fx.Effects.Single(e => e.Name == name);
        double[] p = effect.Ps.Select(param => param.Def).ToArray();
        set?.Invoke(p);
        return Fx.RenderEffect(effect, pixels, side, side, p, mask, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void LineWeightAndStickerHaveDistinctInkAndBorderColors()
    {
        int ink = SD.Color.Coral.ToArgb();
        var s = new int[49];
        s[24] = ink;
        var expanded = Render("Line Weight", s, 7);
        Assert.Equal(ink, expanded[23]);
        Assert.Equal(ink, expanded[24]);
        Assert.Equal(0, expanded[22]);
        var thinned = Render("Line Weight", expanded, 7, p => p[0] = -1);
        Assert.Equal(ink, thinned[24]);
        Assert.Equal(0, thinned[23] >>> 24);
        var sticker = Render("Sticker Outline", s, 7, p => { p[0] = 1; p[1] = SD.Color.Pink.ToArgb(); });
        Assert.Equal(SD.Color.Pink.ToArgb(), sticker[23]);
        Assert.Equal(ink, sticker[24]);
        Assert.Equal(0, s[23]);
    }

    [Fact]
    public void LightsFollowTheSilhouetteAndLeaveTransparentPixelsAlone()
    {
        var s = new int[81];
        int paint = SD.Color.Gray.ToArgb();
        for (int y = 2; y <= 6; y++)
            for (int x = 2; x <= 6; x++) s[y * 9 + x] = paint;
        var shade = Render("Cel Shadow", s, 9, p => { p[0] = 0; p[1] = 1; });
        Assert.Equal(paint, shade[38]);
        Assert.True(SD.Color.FromArgb(shade[42]).R < 128);
        var light = Render("Chromatic Edge Light", s, 9, p => { p[0] = 0; p[1] = 1; });
        Assert.NotEqual(paint, light[38]);
        Assert.NotEqual(light[38], light[42]);
        Assert.Equal(paint, light[40]);
        var hair = Render("Hair Highlight", s, 9, p => { p[0] = 50; p[1] = 50; });
        Assert.NotEqual(s, hair);
        foreach (var result in new[] { shade, light, hair })
            Assert.Equal(s.Select(c => c >>> 24), result.Select(c => c >>> 24));
    }

    [Fact]
    public void IrisHasPupilGlintAndTransparentSurroundAndHonorsTheSelection()
    {
        var s = new int[101 * 101];
        var iris = Render("Iris", s, 101);
        Assert.Equal(0, iris[0]);
        Assert.Equal(255, iris[5100] >>> 24);
        Assert.True(SD.Color.FromArgb(iris[5100]).B < SD.Color.FromArgb(iris[7120]).B);
        Assert.True(SD.Color.FromArgb(iris[35 * 101 + 40]).R > 200);
        var mask = new byte[s.Length];
        mask[5100] = 255;
        var selected = Render("Iris", s, 101, mask: mask);
        Assert.Equal(iris[5100], Assert.Single(selected, c => c != 0));
    }

    [Fact]
    public void PaletteKeepsTheChosenHueAndAddsADarkerShadowAndComplement()
    {
        var ramp = PaletteFiles.IllustrationRamp(SD.Color.Red);
        Assert.Equal(12, ramp.Length);
        Assert.Equal(SD.Color.Red.ToArgb(), ramp[3].Color.ToArgb());
        Assert.True(ramp[0].Color.R < ramp[1].Color.R);
        Assert.Equal(SD.Color.Cyan.ToArgb(), ramp[10].Color.ToArgb());
    }

    [Fact]
    public void QrPreservesBrushSettingsAndRejectsBadOrOversizeInputs()
    {
        var original = new BrushPreset("Ink — ペン", Taper: .48f, DefaultSize: 12,
            Advanced: new BrushAdvancedSettings(Flow: .65f), TipWidth: 2, TipHeight: 2, Tip: new byte[] { 1, 2, 3, 4 });
        string code = BrushQr.Encode(original);
        var brush = BrushQr.Decode(code);
        Assert.Equal(original.Name, brush.Name);
        Assert.Equal(original.Taper, brush.Taper);
        Assert.Equal(original.Tip, brush.Tip);
        Assert.Equal(.65f, brush.Advanced.Flow);
        using var image = new SD.Bitmap(new MemoryStream(BrushQr.Png(code)));
        Assert.Equal(image.Width, image.Height);
        Assert.True(image.Width > 100);
        Assert.Throws<InvalidDataException>(() => BrushQr.Decode("https://example.org"));
        Assert.Throws<InvalidDataException>(() => BrushQr.Decode(new string('a', 3000)));
        var tip = new byte[128 * 128];
        new Random(7).NextBytes(tip);
        Assert.Throws<InvalidDataException>(() => BrushQr.Encode(original with { TipWidth = 128, TipHeight = 128, Tip = tip }));
    }
}
