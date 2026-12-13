// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using PaintClone;
using SD = System.Drawing;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ConvertedBrushImportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportsRealPngWithEitherOpaqueMaskPolarity(bool lightOnDark)
    {
        using var fixture = new Fixture();
        fixture.WriteTip(lightOnDark);
        fixture.Write(new { name = "Converted pen", type = "bitmap", bitmapfile = "tip.png",
            width = 32, opacity = .65, pressureChangesSize = false, pressureChangesOpacity = true,
            minimumBrushSize = .25, applyForegroundColor = 1 });
        var result = ConvertedBrushImport.Read(fixture.Json);
        var tip = Assert.Single(result.Brushes);
        Assert.Equal("Converted pen", tip.Name);
        Assert.Equal(32f, tip.DefaultSize);
        Assert.Equal(.65f, tip.Opacity);
        Assert.False(tip.Advanced.PressureSize);
        Assert.True(tip.Advanced.PressureOpacity);
        Assert.Equal(.25f, tip.Advanced.MinimumWidth);
        Assert.Equal(0, tip.Tip[0]);
        Assert.Equal(255, tip.Tip[4]);
    }

    [Fact]
    public void ColoredStampAndDuplicateNamesSaveAsIndependentLibraryBrushes()
    {
        using var fixture = new Fixture();
        fixture.WriteTip(false);
        var brush = new { name = "Round", type = "bitmap", bitmapfile = "tip.png", applyForegroundColor = 0 };
        fixture.Write(brush, brush, new { type = "other" });
        var store = new CustomBrushLibrary(Path.Combine(fixture.Directory, "library"));
        var result = MainWindow.SaveConvertedBrushes(fixture.Json, store);
        Assert.Equal(1, result.Skipped);
        Assert.Equal(2, result.Brushes.Select(v => v.Name).Distinct().Count());
        Assert.DoesNotContain(result.Brushes, v => v.Name == "Round");
        Assert.All(store.Load(), v => Assert.Single(v.Materials));
        Assert.Equal(2, store.Load().Count());
    }

    [Fact]
    public void MissingPngLeavesLibraryUntouched()
    {
        using var fixture = new Fixture();
        fixture.WriteTip(false);
        fixture.Write(new { name = "Brush one", type = "bitmap", bitmapfile = "tip.png" },
                      new { name = "Brush two", type = "bitmap", bitmapfile = "missing.png" });
        var store = new CustomBrushLibrary(Path.Combine(fixture.Directory, "library"));
        Assert.Throws<FileNotFoundException>(() => MainWindow.SaveConvertedBrushes(fixture.Json, store));
        Assert.Empty(store.Load());
    }

    [Fact]
    public void RejectsNonBitmapExport()
    {
        using var fixture = new Fixture();
        fixture.Write(new { name = "not bitmap", type = "other" });
        Assert.Throws<InvalidDataException>(() => ConvertedBrushImport.Read(fixture.Json));
    }

    [Fact]
    public void RejectsOversizedBatchBeforeDecodingTips()
    {
        using var fixture = new Fixture();
        fixture.Write(Enumerable.Repeat<object>(new { type = "bitmap" }, ConvertedBrushImport.MaxBrushes + 1).ToArray());
        Assert.Throws<InvalidDataException>(() => ConvertedBrushImport.Read(fixture.Json));
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly string Directory = System.IO.Directory.CreateTempSubdirectory("gmpdt-converted-").FullName;
        internal string Json => Path.Combine(Directory, "brush.json");

        internal void Write(params object[] rows) => File.WriteAllText(Json, JsonSerializer.Serialize(rows));

        internal void WriteTip(bool lightOnDark)
        {
            using var png = new SD.Bitmap(3, 3);
            using (var graphics = SD.Graphics.FromImage(png))
                graphics.Clear(lightOnDark ? SD.Color.Black : SD.Color.White);
            png.SetPixel(1, 1, lightOnDark ? SD.Color.White : SD.Color.Black);
            png.Save(Path.Combine(Directory, "tip.png"), SD.Imaging.ImageFormat.Png);
        }

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}