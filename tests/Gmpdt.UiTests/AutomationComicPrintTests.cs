// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AutomationComicPrintTests
{
    [AvaloniaFact]
    public void ExportUsesDesktopTrimDpiAndDoesNotEditCanvasOrReplaceByDefault()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-comic-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "page.png");
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            var layout = new ComicPressLayout(document.W, document.H, 4, 3, 300);
            ComicPressLayout.Set(document, layout);
            document.Active.Bmp.SetPixel(4, 4, SD.Color.Fuchsia);
            document.Active.Bmp.SetPixel(3, 3, SD.Color.Blue);
            document.Touch();
            document.Commit("Ink");
            document.MarkSaved();
            int history = document.HI;

            var result = JsonSerializer.SerializeToElement(window.AutomationExportComicPrint(
                JsonSerializer.SerializeToElement(new { path, region = "trim", dpi = 350 })));
            Assert.Equal(document.W - 8, result.GetProperty("width").GetInt32());
            Assert.Equal(document.H - 8, result.GetProperty("height").GetInt32());
            Assert.Equal(350, result.GetProperty("dpi").GetInt32());
            Assert.Equal("trim", result.GetProperty("region").GetString());
            byte[] bytes = File.ReadAllBytes(path);
            Assert.Equal(137, bytes[0]);
            Assert.True(bytes.AsSpan(37, 4).SequenceEqual("pHYs"u8));
            uint expectedPpm = (uint)Math.Round(350 / .0254);
            Assert.Equal(expectedPpm, BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(41, 4)));
            using (var image = new SD.Bitmap(path))
            {
                Assert.Equal(new SD.Size(document.W - 8, document.H - 8), image.Size);
                Assert.Equal(SD.Color.Fuchsia.ToArgb(), image.GetPixel(0, 0).ToArgb());
            }
            Assert.Equal(SD.Color.Blue.ToArgb(), document.Active.Bmp.GetPixel(3, 3).ToArgb());
            Assert.Equal(history, document.HI);
            Assert.False(document.Dirty);

            byte[] original = { 8, 9, 10 };
            File.WriteAllBytes(path, original);
            var error = Assert.Throws<IOException>(() => window.AutomationExportComicPrint(
                JsonSerializer.SerializeToElement(new { path, region = "safe" })));
            Assert.Contains("overwrite=true", error.Message, StringComparison.Ordinal);
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Throws<ArgumentException>(() => window.AutomationExportComicPrint(
                JsonSerializer.SerializeToElement(new { path = Path.Combine(folder, "bad.jpg") })));
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            window.Close();
            Directory.Delete(folder, recursive: true);
        }
    }
}
