// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using PaintClone;
using PaintClone.FieldLab;
using SkiaSharp;
using Xunit;

namespace Gmpdt.UiTests;

public class FieldLabGalleryTests
{
    [Fact]
    public void RenderSavedPresetsAndVerifyAgainstTheOriginalLayer()
    {
        string directory = Environment.GetEnvironmentVariable("GMPDT_FIELD_LAB_GALLERY");
        bool export = !string.IsNullOrEmpty(directory);
        int w = export ? 768 : 96, h = w * 3 / 4;
        int[] original = FieldLabSearchTests.Coast(w, h);
        var samples = new Samples(original, w, h);
        var cancel = TestContext.Current.CancellationToken;
        var atlas = Evolution.Search(samples, new int[samples.Pixels.Length], Field.MaxCost,
            0x8f32ab1u, cancel: cancel);
        if (export)
        {
            if (Directory.Exists(directory)) throw new IOException("Choose a new gallery folder.");
            Directory.CreateDirectory(directory);
            SaveImage("source", original, w, h);
        }

        int[] sheet = new int[w * h * 9];
        int tile = 0;
        Insert(original);
        foreach (var elite in atlas.Occupied)
        {
            using var memory = new MemoryStream();
            FieldLabRendererTests.Preset(elite.Genome).Save(memory);
            memory.Position = 0;
            var preset = CustomPixelFilterPreset.Load(memory);
            int[] result = preset.Compile().Render(original, w, h, [preset.P, preset.Q, preset.T], cancel);
            Assert.Equal(elite.Pixels, new Samples(result, w, h).Pixels);
            Insert(result);
            if (!export) continue;
            string name = $"coast-{elite.Cell + 1}";
            using var output = File.Open(Path.Combine(directory, name + ".gmppixel"), FileMode.CreateNew);
            memory.WriteTo(output);
            SaveImage(name, result, w, h);
        }
        if (export) SaveImage("gallery", sheet, w * 3, h * 3);

        void Insert(int[] pixels)
        {
            if (tile >= 9) return; // Sheet holds the source plus up to eight candidates.
            for (int y = 0; y < h; y++)
                Array.Copy(pixels, y * w, sheet, (y + tile / 3 * h) * w * 3 + tile % 3 * w, w);
            tile++;
        }

        void SaveImage(string name, int[] pixels, int width, int height)
        {
            using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
            Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var output = File.Open(Path.Combine(directory, name + ".png"), FileMode.CreateNew);
            png.SaveTo(output);
        }
    }
}
