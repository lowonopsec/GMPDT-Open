// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class McpBrushPressureTests
{
    [AvaloniaFact]
    public void PaintStrokeUsesOptionalPerPointPressureAndPreservesLegacyDefault()
    {
        var window = new MainWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Run(window, "new_image", new { width = 100, height = 40, transparent = true });
            Run(window, "set_editor", new { brush = "Round", brushSize = 20, hardness = 100, primary = "#FF000000" });

            Run(window, "paint_stroke", new { points = new[] { new { x = 15, y = 20, pressure = 0f } }, antialias = false });
            Run(window, "paint_stroke", new { points = new[] { new { x = 45, y = 20, pressure = 1f } }, antialias = false });
            // An omitted sample remains the legacy full-pressure behavior.
            Run(window, "paint_stroke", new { points = new[] { new { x = 75, y = 20 } }, antialias = false });

            Assert.Equal("#00000000", Sample(window, 19, 20));
            Assert.Equal("#FF000000", Sample(window, 51, 20));
            Assert.Equal("#FF000000", Sample(window, 81, 20));
            Assert.Throws<ArgumentOutOfRangeException>(() => Run(window, "paint_stroke",
                new { points = new[] { new { x = 10, y = 10, pressure = 1.01f } } }));
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            window.Close();
        }
    }

    private static string Sample(MainWindow window, int x, int y) =>
        Run(window, "sample_pixel", new { x, y }).GetProperty("color").GetString();

    private static JsonElement Run(MainWindow window, string command, object arguments)
    {
        JsonElement result = JsonSerializer.SerializeToElement(window.ExecuteAutomation(command,
            JsonSerializer.SerializeToElement(arguments)));
        return result;
    }
}
