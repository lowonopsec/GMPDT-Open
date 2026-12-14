// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationBrushMaterialTests
{
    private sealed class Session : IDisposable
    {
        private readonly string folder = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-brush-material-" + Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }

        public Session()
        {
            Directory.CreateDirectory(folder);
            Window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
            using (Window.CaptureRenderedFrame()) { }
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    private static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);

    private static JsonElement Copy(MainWindow window, object args)
    {
        Assert.True(window.TryExecuteAutomationBrushMaterials("copy_brush_materials", Args(args), out object result));
        return JsonSerializer.SerializeToElement(result);
    }

    [AvaloniaFact]
    public void CopiesPaperMaterialOntoFreshCustomBrushWithoutMutatingSourceOrDestination()
    {
        using var session = new Session();
        var window = session.Window;
        var source = BuiltInBrushFamilies.All.Single(brush => brush.Name == "Bristol Pencil");
        var destination = BrushPreset.Builtins.Single(brush => brush.Name == "Round");
        window.SelectCustomBrushPreset(destination);

        var result = Copy(window, new { sourceName = "Bristol Pencil", components = new[] { "paper" } });

        Assert.Equal("Bristol Pencil", result.GetProperty("sourceName").GetString());
        Assert.Equal(new[] { "paper" }, result.GetProperty("copiedComponents").EnumerateArray().Select(item => item.GetString()).ToArray());
        var saved = Assert.Single(window.CustomBrushPresets);
        Assert.NotEqual("Round", saved.Name);
        Assert.NotNull(saved.Advanced?.PaperTexture);
        Assert.Null(saved.Tip);
        Assert.Null(saved.Materials);
        Assert.Null(destination.Advanced?.PaperTexture);
        Assert.Same(saved, window.CurrentBrush);

        // Nested pixel bytes are copied; mutating the selected custom copy cannot change its
        // built-in source, and validation has already normalized the saved values.
        Assert.NotSame(source.Advanced.PaperTexture.Tile.Rgba, saved.Advanced.PaperTexture.Tile.Rgba);
        saved.Advanced.PaperTexture.Tile.Rgba[0] ^= 0xFF;
        Assert.NotEqual(source.Advanced.PaperTexture.Tile.Rgba[0], saved.Advanced.PaperTexture.Tile.Rgba[0]);
    }

    [AvaloniaFact]
    public void CopiesTipAndMaterialStackAndPreservesUnselectedDestinationDynamics()
    {
        using var session = new Session();
        var window = session.Window;
        var source = new BrushPreset("Material source", Grain: .31f, DefaultSize: 14)
            .WithTip(BrushTipLibrary.Shape.Nib, .5f)
            with
            {
                Materials = new[] { new BrushMaterial(1, 1, new byte[] { 1, 2, 3, 4 }) },
                MaterialOrder = BrushMaterialOrder.SeededRandom,
            };
        window.CustomBrushStore.Save(source);
        window.ReloadCustomBrushLibrary();
        var destination = BrushPreset.Builtins.Single(brush => brush.Name == "Round");
        window.SelectCustomBrushPreset(destination);

        Copy(window, new { sourceName = "Material source", components = new[] { "tip", "materials" } });

        var copied = Assert.Single(window.CustomBrushPresets.Where(brush => brush.Name != "Material source"));
        Assert.Equal(source.TipWidth, copied.TipWidth);
        Assert.Equal(source.TipHeight, copied.TipHeight);
        Assert.Equal(source.Tip, copied.Tip);
        Assert.Equal(source.MaterialOrder, copied.MaterialOrder);
        Assert.Equal(source.Materials[0].Rgba, copied.Materials[0].Rgba);
        Assert.NotSame(source.Materials[0].Rgba, copied.Materials[0].Rgba);
        Assert.Equal(destination.Grain, copied.Grain);
        Assert.Null(copied.Advanced?.PaperTexture);
    }

    [AvaloniaFact]
    public void RejectsUnsupportedComponentsAndUnknownSourceWithoutCreatingPreset()
    {
        using var session = new Session();
        var window = session.Window;
        window.SelectCustomBrushPreset(BrushPreset.Builtins[0]);

        var unsupported = Assert.Throws<ArgumentException>(() => Copy(window,
            new { sourceName = "Round", components = new[] { "script" } }));
        Assert.Contains("Supported brush material components", unsupported.Message);
        Assert.Throws<ArgumentException>(() => Copy(window, new { sourceName = "not installed" }));
        Assert.Empty(window.CustomBrushPresets);
    }

    [AvaloniaFact]
    public void DefaultCopiesAllMaterialComponentsIntoUniqueNamedCopy()
    {
        using var session = new Session();
        var window = session.Window;
        window.SelectCustomBrushPreset(BrushPreset.Builtins[0]);
        var source = new BrushPreset("Source", Advanced: new BrushAdvancedSettings(PaperTexture:
            new BrushPaperTexture(new BrushMaterial(1, 1, new byte[] { 10, 20, 30, 255 }))))
            .WithTip(BrushTipLibrary.Shape.DotCluster, .7f);
        window.CustomBrushStore.Save(source);
        window.ReloadCustomBrushLibrary();

        var result = Copy(window, new { sourceName = "Source" });

        Assert.True(result.GetProperty("hasTip").GetBoolean());
        Assert.True(result.GetProperty("hasPaperTexture").GetBoolean());
        Assert.Equal("Round Materials", result.GetProperty("name").GetString());
    }
}
