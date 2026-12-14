// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationBrushLabTests
{
    [AvaloniaFact]
    public void Read_and_update_builtin_preset_creates_custom_copy_and_preserves_unspecified_values()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-brush-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var before = JsonSerializer.SerializeToElement(new { name = "Watercolor" });
            Assert.True(window.TryExecuteAutomationBrushLab("get_brush_settings", before, out object original));
            var initial = JsonSerializer.SerializeToElement(original).GetProperty("settings");
            float oldGrain = initial.GetProperty("grain").GetSingle();
            float oldTaper = initial.GetProperty("taper").GetSingle();

            var patch = JsonSerializer.SerializeToElement(new
            {
                name = "Watercolor",
                settings = new { grain = .22, defaultSize = 24, advanced = new { flow = .65 } },
            });
            Assert.True(window.TryExecuteAutomationBrushLab("update_brush_settings", patch, out object result));
            var updated = JsonSerializer.SerializeToElement(result);
            string savedName = updated.GetProperty("name").GetString();
            Assert.NotEqual("Watercolor", savedName); // factory preset is copied, never overwritten
            Assert.Equal(.22f, updated.GetProperty("settings").GetProperty("grain").GetSingle());
            Assert.Equal(oldTaper, updated.GetProperty("settings").GetProperty("taper").GetSingle());
            Assert.Equal(24f, updated.GetProperty("settings").GetProperty("defaultSize").GetSingle());
            Assert.Equal(.65f, updated.GetProperty("settings").GetProperty("advanced").GetProperty("flow").GetSingle());
            Assert.Equal(oldGrain, BrushPreset.Builtins.Single(item => item.Name == "Watercolor").Grain);
            Assert.Contains(window.CustomBrushPresets, preset => preset.Name == savedName);
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    [AvaloniaFact]
    public void Unsupported_or_out_of_range_setting_is_rejected_before_any_preset_is_saved()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gmpdt-mcp-brush-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var window = new MainWindow { CustomBrushStore = new CustomBrushLibrary(folder) };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            foreach (object patch in new object[]
            {
                new { name = "Round", settings = new { mystery = 1 } },
                new { name = "Round", settings = new { grain = 2 } },
                new { name = "Round", settings = new { advanced = new { passes = 3 } } },
            })
            {
                var args = JsonSerializer.SerializeToElement(patch);
                Assert.Throws<ArgumentException>(() => window.TryExecuteAutomationBrushLab("update_brush_settings", args, out _));
                Assert.Empty(window.CustomBrushPresets);
            }
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }
}
