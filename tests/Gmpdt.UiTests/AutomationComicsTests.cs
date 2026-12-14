// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationComicsTests
{
    [AvaloniaFact]
    public void PanelPreviewIsScreenOnlyAndCommitIsOneUndoableEdit()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var page = window.FindControl<DocumentView>("View")!.Document;
            int before = page.HI;
            Call(window, "comic_panel_layout", "{\"action\":\"preview\",\"direction\":\"side_by_side\",\"count\":3,\"gutter\":8,\"border\":4}");
            Assert.Equal(before, page.HI);
            Assert.Single(page.Layers);

            Call(window, "comic_panel_layout", "{\"action\":\"commit\"}");
            Assert.Equal(before + 1, page.HI);
            Assert.Equal("Divide Comic Panel", page.Hist[page.HI].Name);
            Assert.Equal(3, page.Active.Settings.ComicPanels.Panels.Length);
            page.Undo();
            Assert.Equal(before, page.HI);
            Assert.Single(page.Layers);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CancelingPanelPreviewAndTogglingManuscriptGuidesDoNotChangeHistory()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var page = window.FindControl<DocumentView>("View")!.Document;
            int before = page.HI;
            Call(window, "comic_panel_layout", "{\"action\":\"preview\"}");
            Call(window, "comic_panel_layout", "{\"action\":\"cancel\"}");
            Assert.Equal(before, page.HI);
            Assert.Null(page.Active.Settings.ComicPanels);
            Call(window, "manuscript_guides", "{\"enabled\":true}");
            Assert.True(window.ManuscriptGuidesEnabled);
            Assert.Equal(before, page.HI);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CreatingComicPageUsesExistingTemplateAndOneInitialCommit()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var original = window.FindControl<DocumentView>("View")!.Document;
            Call(window, "comic_page", "{\"template\":\"web_portrait\",\"rows\":2,\"columns\":1,\"margin\":40,\"name\":\"Episode 1\"}");
            var page = window.FindControl<DocumentView>("View")!.Document;
            Assert.NotSame(original, page);
            Assert.Equal((1080, 1920), (page.W, page.H));
            Assert.Equal("Episode 1", page.Name);
            Assert.Equal(new[] { "Background", "Panel Borders" }, page.Layers.Select(layer => layer.Name));
            Assert.True(window.ManuscriptGuidesEnabled);
            Assert.Equal("Create Comic Page", page.Hist[page.HI].Name);
            Assert.Equal(1, page.HI);
        }
        finally { window.Close(); }
    }

    private static void Call(MainWindow window, string command, string arguments)
    {
        using var json = JsonDocument.Parse(arguments);
        window.ExecuteAutomation(command, json.RootElement);
    }
}
