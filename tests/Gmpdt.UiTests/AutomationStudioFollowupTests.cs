// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace Gmpdt.UiTests;

public sealed class AutomationStudioFollowupTests
{
    private static JsonElement Call(MainWindow window, string tool, object args) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation(tool, JsonSerializer.SerializeToElement(args)));

    [AvaloniaFact]
    public void LineBoilAppendsFromCanvasAndFromFrameWithoutPartialFailure()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            Call(window, "new_image", new { width = 24, height = 20, transparent = true });
            Call(window, "paint_stroke", new { points = new[] { new { x = 12, y = 10 } }, size = 5 });
            var first = Call(window, "animation", new { action = "line_boil", count = 3, fps = 8 });
            Assert.Equal(3, first.GetProperty("count").GetInt32());
            Assert.All(first.GetProperty("frames").EnumerateArray(), frame =>
            {
                Assert.Equal(125, frame.GetProperty("delayMs").GetInt32());
                Assert.Equal(24, frame.GetProperty("width").GetInt32());
            });
            var original = window.AnimationFrames[0].Image.GetPixel(12, 10);
            var next = Call(window, "animation", new { action = "line_boil", index = 0, count = 2, seed = 123 });
            Assert.Equal(5, next.GetProperty("count").GetInt32());
            Assert.Equal(original, window.AnimationFrames[0].Image.GetPixel(12, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => Call(window, "animation", new { action = "line_boil", count = 13 }));
            Assert.Equal(5, window.AnimationFrames.Count);
        }
        finally
        {
            Call(window, "close_tab", new { index = 1, discard = true });
            window.AnimationFrames.MarkSaved();
            window.CloseAnimationTimeline();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void BrushLabImportsAssetsCopiesFactoryAndExportsWithoutReplacing()
    {
        var temp = Directory.CreateTempSubdirectory("gmpdt-mcp-brush-assets-");
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(temp.FullName) };
        window.Show();
        try
        {
            string path = Path.Combine(temp.FullName, "tip.png");
            using (var image = Px.Make(8, 8))
            {
                image.SetPixel(4, 3, SD.Color.Black);
                image.Save(path, SDI.ImageFormat.Png);
            }
            var factory = window.CurrentBrush;
            var copy = Call(window, "brush_lab_assets", new { action = "import_tip", path, saveAs = "Asset test" });
            string name = copy.GetProperty("name").GetString();
            Assert.NotEqual(factory.Name, name);
            Assert.Equal(8, copy.GetProperty("tip").GetProperty("width").GetInt32());
            var stack = Call(window, "brush_lab_assets", new { action = "add_material", name, path, tint = true });
            Assert.True(stack.GetProperty("materials")[0].GetProperty("tint").GetBoolean());
            var paper = Call(window, "brush_lab_assets", new { action = "set_paper", name, path, scale = 2, blend = "multiply" });
            Assert.Equal("Multiply", paper.GetProperty("paper").GetProperty("blend").GetString());
            Assert.Equal(2, paper.GetProperty("paper").GetProperty("scale").GetInt32());
            var preview = Call(window, "preview_brush", new { name });
            var png = Convert.FromBase64String(preview.GetProperty("data").GetString());
            Assert.Equal(new byte[] { 137, 80, 78, 71 }, png[..4]);
            var pad = Call(window, "preview_brush", new { name, width = 64, height = 48, points = new[]
                { new { x = 12, y = 12, pressure = .2 }, new { x = 32, y = 18, pressure = .9 } } });
            Assert.Equal(64, pad.GetProperty("width").GetInt32());
            Assert.Equal(48, pad.GetProperty("height").GetInt32());
            var exported = Call(window, "brush_lab_assets", new { action = "export", name, path = Path.Combine(temp.FullName, "export.json") });
            var export = exported.GetProperty("path").GetString();
            var before = File.ReadAllBytes(export);
            Assert.Throws<IOException>(() => Call(window, "brush_lab_assets", new { action = "export", name, path = export }));
            Assert.Equal(before, File.ReadAllBytes(export));
            Assert.Equal(factory.Tip, BrushPreset.Builtins.First(b => b.Name == factory.Name).Tip);
        }
        finally
        {
            window.Close();
            temp.Delete(true);
        }
    }
}
