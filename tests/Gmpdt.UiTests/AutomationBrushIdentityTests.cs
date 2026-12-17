// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationBrushIdentityTests
{
    [AvaloniaFact]
    public void FactoryAndSameNamedCustomCanBothBeSelectedAndUsed()
    {
        using var session = new Session();
        var rows = session.Call("list_brushes").EnumerateArray().Where(row => row.GetProperty("Name").GetString() == "Round").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Contains(rows, row => row.GetProperty("custom").GetBoolean());
        Assert.Contains(rows, row => !row.GetProperty("custom").GetBoolean());

        session.Call("select_brush", new { name = "Round" });
        Assert.Same(session.Factory, session.Window.CurrentBrush); // Preserve the old lookup precedence.
        session.Call("set_editor", new { brushSize = 4, hardness = 100 });
        session.PaintCenter();
        Assert.Equal("#00000000", session.SampleOutsideSmallBrush());
        session.Call("history", new { action = "undo" });

        var selected = session.Call("select_brush", new { name = "Round", custom = true });
        Assert.Equal(19f, session.Window.CurrentBrush.DefaultSize);
        Assert.True(selected.GetProperty("custom").GetBoolean());
        var custom = session.Call("get_brush_settings", new { name = "Round", custom = true });
        Assert.Equal(19f, custom.GetProperty("settings").GetProperty("defaultSize").GetSingle());
        Assert.True(custom.GetProperty("custom").GetBoolean());
        session.PaintCenter();
        Assert.Equal("#FFFF0000", session.SampleOutsideSmallBrush());
        var customPreview = session.Call("preview_brush", new { name = "Round", custom = true }).GetProperty("data").GetString();
        var factoryPreview = session.Call("preview_brush", new { name = "Round", custom = false }).GetProperty("data").GetString();
        Assert.NotEqual(factoryPreview, customPreview);

        Assert.Throws<ArgumentException>(() => session.Call("select_brush", new { name = "Watercolor", custom = true }));
        Assert.Equal(19f, session.Window.CurrentBrush.DefaultSize);
        session.Call("select_brush", new { name = "Round", custom = false });
        Assert.Same(session.Factory, session.Window.CurrentBrush);
    }

    [AvaloniaFact]
    public void IdenticalCustomCopyDoesNotMarkTheFactoryBrushAsCustom()
    {
        using var session = new Session(identicalCopy: true);
        Assert.Equal(session.Factory, Assert.Single(session.Store.Load()));
        var rows = session.Call("list_brushes").EnumerateArray().Where(row => row.GetProperty("Name").GetString() == "Round").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Single(rows, row => !row.GetProperty("custom").GetBoolean());
        Assert.Single(rows, row => row.GetProperty("custom").GetBoolean());
        session.Call("select_brush", new { name = "Round", custom = true });
        Assert.NotSame(session.Factory, session.Window.CurrentBrush);
        var picker = session.Window.FindControl<Avalonia.Controls.ListBox>("BrushPaneList");
        Assert.Same(session.Window.CurrentBrush, Assert.IsType<Avalonia.Controls.ListBoxItem>(picker.SelectedItem).Tag);
    }

    [AvaloniaFact]
    public void CustomPresetDoesNotInheritFactoryFamilyMetadataByName()
    {
        using var session = new Session();
        var family = BuiltInBrushFamilies.Collections[0];
        var preset = family.Entries[0].Preset;
        session.Store.Save(preset with { DefaultSize = 23 });
        session.Window.ReloadCustomBrushLibrary();

        var rows = session.Call("list_brushes").EnumerateArray()
            .Where(row => row.GetProperty("Name").GetString() == preset.Name).ToArray();
        Assert.Equal(family.Name, Assert.Single(rows, row => !row.GetProperty("custom").GetBoolean()).GetProperty("collection").GetString());
        var custom = Assert.Single(rows, row => row.GetProperty("custom").GetBoolean());
        Assert.Null(custom.GetProperty("collection").GetString());
        Assert.Null(custom.GetProperty("useCase").GetString());
        session.Call("select_brush", new { name = preset.Name, custom = true });
        Assert.Equal(23f, session.Window.CurrentBrush.DefaultSize);
    }

    [AvaloniaTheory]
    [InlineData("update_brush_settings")]
    [InlineData("brush_lab_assets")]
    public void LegacyBareFactoryEditCreatesACopyAndPreservesTheCustomBrushWithSameName(string command)
    {
        using var session = new Session();
        var originalFile = Assert.Single(Directory.GetFiles(session.Store.Folder, "*.json"));
        var original = File.ReadAllBytes(originalFile);
        object args = command == "update_brush_settings"
            ? new { name = "Round", settings = new { defaultSize = 33 } }
            : new { name = "Round", action = "clear_tip" };
        var result = session.Call(command, args);
        Assert.NotEqual("Round", result.GetProperty("name").GetString());
        Assert.True(result.GetProperty("custom").GetBoolean());
        Assert.Equal(original, File.ReadAllBytes(originalFile));
        Assert.Equal(2, session.Store.Load().Count);

        object update = command == "update_brush_settings"
            ? new { name = "Round", custom = true, settings = new { defaultSize = 23 } }
            : new { name = "Round", custom = true, action = "clear_tip" };
        result = session.Call(command, update);
        Assert.Equal("Round", result.GetProperty("name").GetString());
        Assert.Equal(2, session.Store.Load().Count);
        var saved = session.Store.Load().Single(brush => brush.Name == "Round");
        if (command == "update_brush_settings") Assert.Equal(23f, saved.DefaultSize);
        else Assert.Null(saved.Tip);
    }

    private sealed class Session : IDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("gmpdt-mcp-brush-identity-");
        internal BrushPreset Factory => BrushPreset.Builtins.Single(brush => brush.Name == "Round");
        internal MainWindow Window { get; }
        internal CustomBrushLibrary Store { get; }

        internal Session(bool identicalCopy = false)
        {
            Store = new CustomBrushLibrary(folder.FullName);
            Store.Save(identicalCopy ? Factory :
                Factory with { DefaultSize = 19, DefaultHardness = 100, TipWidth = 2, TipHeight = 2, Tip = [255, 255, 255, 255] });
            Window = new MainWindow { CustomBrushStore = Store };
            Window.Show();
            Call("new_image", new { width = 32, height = 32, transparent = true });
        }

        internal JsonElement Call(string command, object args = null) =>
            JsonSerializer.SerializeToElement(Window.ExecuteAutomation(command, JsonSerializer.SerializeToElement(args ?? new { })));

        internal void PaintCenter() => Call("paint_stroke", new
        {
            points = new[] { new { x = 16, y = 16 } }, antialias = false, color = "#FFFF0000",
        });

        internal string SampleOutsideSmallBrush() => Call("sample_pixel", new { x = 22, y = 16 }).GetProperty("color").GetString();

        public void Dispose()
        {
            Call("close_tab", new { index = 1, discard = true });
            Window.Close();
            folder.Delete(recursive: true);
        }
    }
}
