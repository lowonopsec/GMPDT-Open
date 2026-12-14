// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class AutomationComicsOutputParityTests
{
    [AvaloniaFact]
    public void AddScreentoneUsesEditorRendererAndCreatesOneUndoableLayer()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            // The staggered dot grid has a dot centered at (6, 12). Commit a one-pixel
            // selection so undo has a real earlier history state to restore.
            window.ExecuteAutomation("select_rectangle",
                JsonSerializer.SerializeToElement(new { x = 6, y = 12, width = 1, height = 1 }));
            var mask = (byte[])document.Mask.Clone();
            int before = document.HI;
            var response = JsonSerializer.SerializeToElement(window.ExecuteAutomation("add_screentone",
                JsonSerializer.SerializeToElement(new { color = "#80FF2040", spacing = 12, dotSizePercent = 40 })));
            Assert.Equal("Screentone", response.GetProperty("name").GetString());
            Assert.Equal(12, response.GetProperty("spacing").GetInt32());
            Assert.Equal(40, response.GetProperty("dotSizePercent").GetInt32());
            Assert.Equal("#80FF2040", response.GetProperty("color").GetString());
            Assert.Equal(before + 1, document.HI);
            Assert.Equal("Add Screentone Layer", document.Hist[document.HI].Name);
            Assert.Equal(2, document.Layers.Count);
            Assert.Equal("Screentone", document.Active.Name);
            Assert.Equal(0, document.Active.Bmp.GetPixel(0, 0).A);
            Assert.Equal(128, document.Active.Bmp.GetPixel(6, 12).A);
            document.Undo();
            Assert.Single(document.Layers);
            Assert.Equal(mask, document.Mask);
            Assert.Equal(before, document.HI);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AddScreentoneDefaultsToCurrentPrimaryAndRejectsInvalidRanges()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var document = window.FindControl<DocumentView>("View")!.Document;
            Assert.True(window.TryExecuteAutomationComicsOutput("add_screentone",
                JsonSerializer.SerializeToElement(new { }), out var raw));
            var response = JsonSerializer.SerializeToElement(raw);
            Assert.Equal("#FF000000", response.GetProperty("color").GetString());
            Assert.Equal(12, response.GetProperty("spacing").GetInt32());
            Assert.Equal(40, response.GetProperty("dotSizePercent").GetInt32());
            Assert.Equal(1, document.HI);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                window.TryExecuteAutomationComicsOutput("add_screentone",
                    JsonSerializer.SerializeToElement(new { spacing = 1 }), out _));
            Assert.Throws<ArgumentException>(() =>
                window.TryExecuteAutomationComicsOutput("add_screentone",
                    JsonSerializer.SerializeToElement(new { color = "not-a-color" }), out _));

            Assert.False(window.TryExecuteAutomationComicsOutput("not_owned_here",
                JsonSerializer.SerializeToElement(new { }), out _));
            Assert.Equal(1, document.HI);
            Assert.Equal(2, document.Layers.Count);
        }
        finally
        {
            window.Close();
        }
    }
}
