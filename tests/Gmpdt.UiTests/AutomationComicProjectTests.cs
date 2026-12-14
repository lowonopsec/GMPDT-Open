// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationComicProjectTests
{
    [AvaloniaFact]
    public void ComicProjectCanListOrganizeSaveAndOpenWithoutReplacingOrClosingTabs()
    {
        var window = new MainWindow();
        window.Show();
        string path = Path.Combine(Path.GetTempPath(), $"gmpdt-{Guid.NewGuid():N}.gmpcomic");
        try
        {
            window.ExecuteAutomation("new_image", JsonSerializer.SerializeToElement(new { width = 32, height = 24, name = "Second" }));
            var listed = Run(window, new { action = "list" });
            Assert.Equal(2, listed.GetProperty("pages").GetArrayLength());
            int active = listed.GetProperty("activeTab").GetInt32();

            var organized = Run(window, new { action = "organize", tabs = new[] { 1, 0 } });
            Assert.Equal(new[] { 1, 0 }, organized.GetProperty("orderedTabs").EnumerateArray().Select(item => item.GetInt32()));
            Assert.Equal(active, Run(window, new { action = "list" }).GetProperty("activeTab").GetInt32());

            var saved = Run(window, new { action = "save", tabs = new[] { 1, 0 }, path });
            Assert.Equal(2, saved.GetProperty("pageCount").GetInt32());
            Assert.False(saved.GetProperty("overwritten").GetBoolean());
            var originalBytes = File.ReadAllBytes(path);
            Assert.Throws<IOException>(() => Run(window, new { action = "save", tabs = new[] { 0 }, path }));
            Assert.Equal(originalBytes, File.ReadAllBytes(path));

            var opened = Run(window, new { action = "open", path });
            Assert.Equal(2, opened.GetProperty("pageCount").GetInt32());
            Assert.True(opened.GetProperty("activeTabPreserved").GetBoolean());
            Assert.Equal(active, Run(window, new { action = "list" }).GetProperty("activeTab").GetInt32());
            Assert.Equal(4, Run(window, new { action = "list" }).GetProperty("pages").GetArrayLength());
        }
        finally
        {
            foreach (var tab in window.OwnedWindows.ToArray()) tab.Close();
            if (window.IsVisible) window.Close();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void ComicProjectRejectsDuplicateOrOutOfRangeTabIndexesAndWrongExtensions()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            Assert.Throws<ArgumentException>(() => Run(window, new { action = "organize", tabs = new[] { 0, 0 } }));
            Assert.Throws<ArgumentException>(() => Run(window, new { action = "organize", tabs = new[] { 9 } }));
            Assert.Throws<ArgumentException>(() => Run(window, new { action = "save", tabs = new[] { 0 }, path = "comic.ora" }));
        }
        finally
        {
            window.Close();
        }
    }

    private static JsonElement Run(MainWindow window, object args) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation("comic_project", JsonSerializer.SerializeToElement(args)));
}
