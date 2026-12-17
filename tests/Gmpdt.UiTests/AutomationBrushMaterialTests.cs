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
    [AvaloniaFact]
    public void QualifiedSourceCopiesTheCustomAssetsWithoutChangingLegacyFactoryLookup()
    {
        using var session = new Session();
        var window = session.Window;
        var store = window.CustomBrushStore;
        var factory = BrushPreset.Builtins.Single(preset => preset.Name == "Round");
        var destination = BrushPreset.Builtins.Single(preset => preset.Name == "Fine Inker");
        store.Save(factory with
        {
            TipWidth = 2, TipHeight = 2, Tip = [255, 0, 0, 255],
            Materials = [new BrushMaterial(1, 1, [10, 20, 30, 255])],
            MaterialOrder = BrushMaterialOrder.SeededRandom,
            Advanced = new BrushAdvancedSettings(PaperTexture: new BrushPaperTexture(
                new BrushMaterial(1, 1, [30, 40, 50, 255]))),
        });
        window.ReloadCustomBrushLibrary();
        var custom = Assert.Single(window.CustomBrushPresets);
        var originalFile = Assert.Single(Directory.GetFiles(store.Folder, "*.json"));
        var original = File.ReadAllBytes(originalFile);
        var document = window.FindControl<DocumentView>("View")!.Document;
        int history = document.HI;

        JsonElement CopyThroughEditor(object args)
        {
            window.SelectCustomBrushPreset(destination);
            return JsonSerializer.SerializeToElement(window.ExecuteAutomation("copy_brush_materials", Args(args)));
        }

        var legacy = CopyThroughEditor(new { sourceName = "Round" });
        Assert.False(legacy.GetProperty("hasTip").GetBoolean());
        Assert.False(legacy.GetProperty("hasPaperTexture").GetBoolean());
        Assert.Equal(0, legacy.GetProperty("materialCount").GetInt32());
        Assert.Equal("Fine Inker Materials", legacy.GetProperty("name").GetString());

        var actual = CopyThroughEditor(new { sourceName = "Round", sourceCustom = true, name = "Custom Round components" });
        Assert.True(actual.GetProperty("hasTip").GetBoolean());
        Assert.True(actual.GetProperty("hasPaperTexture").GetBoolean());
        Assert.Equal(1, actual.GetProperty("materialCount").GetInt32());
        Assert.True(actual.GetProperty("sourceCustom").GetBoolean());
        Assert.False(legacy.GetProperty("sourceCustom").GetBoolean());
        var copy = window.CurrentBrush;
        Assert.Equal(custom.Tip, copy.Tip);
        Assert.Equal(custom.Materials[0].Rgba, copy.Materials[0].Rgba);
        Assert.Equal(custom.Advanced.PaperTexture.Tile.Rgba, copy.Advanced.PaperTexture.Tile.Rgba);
        Assert.Equal(custom.MaterialOrder, copy.MaterialOrder);
        Assert.NotSame(custom.Tip, copy.Tip);
        Assert.Equal(destination.Grain, copy.Grain);

        var explicitFactory = CopyThroughEditor(new { sourceName = "Round", sourceCustom = false, name = "Factory components" });
        Assert.False(explicitFactory.GetProperty("sourceCustom").GetBoolean());
        Assert.False(explicitFactory.GetProperty("hasTip").GetBoolean());
        Assert.Equal(original, File.ReadAllBytes(originalFile));
        Assert.Equal(4, store.Load().Count);
        Assert.Equal(history, document.HI);
    }

    [AvaloniaFact]
    public void UnknownSourceOriginIsRejectedBeforeSavingACopy()
    {
        using var session = new Session();
        Assert.Throws<ArgumentException>(() => session.Window.ExecuteAutomation("copy_brush_materials",
            Args(new { sourceName = "Round", sourceCustom = true })));
        Assert.Empty(session.Window.CustomBrushPresets);
    }

}
