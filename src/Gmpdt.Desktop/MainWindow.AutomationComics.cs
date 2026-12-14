// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;
using Avalonia;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// Bounded MCP parity for comic setup. The layout command deliberately has separate
        /// preview/commit/cancel phases: preview is a screen overlay and never touches history;
        /// commit uses the editor's existing editable-panel-layer path and creates one undo step.
        /// </summary>
        internal bool TryExecuteAutomationComics(string command, JsonElement args, out object result)
        {
            result = null;
            switch (command)
            {
                case "comic_page":
                    result = AutomationCreateComicPage(args);
                    return true;
                case "comic_panel_layout":
                    result = AutomationComicPanelLayout(args);
                    return true;
                case "manuscript_guides":
                    result = AutomationManuscriptGuides(args);
                    return true;
                default:
                    return false;
            }
        }

        private object AutomationCreateComicPage(JsonElement args)
        {
            EnsureComicAutomationIdle();
            string templateName = String(args, "template", "a5_300dpi");
            int template = templateName switch
            {
                "a5_300dpi" => 0,
                "us_comic_300dpi" => 1,
                "web_portrait" => 2,
                _ => throw new ArgumentException("Unknown comic page template. Use a5_300dpi, us_comic_300dpi, or web_portrait."),
            };
            int rows = Integer(args, "rows", 1, 12, 3);
            int columns = Integer(args, "columns", 1, 12, 2);
            int margin = Integer(args, "margin", 10, 400, 55);
            string name = String(args, "name", "Comic page");
            if (string.IsNullOrWhiteSpace(name) || name.Length > 160)
                throw new ArgumentException("Comic page name must contain 1–160 characters.");

            EndInteractions();
            FinishCanvasDraft();
            var page = CreateComicDocument(template, rows, columns, margin);
            page.Name = name;
            FinishPendingOperation();
            AddDocument(page);
            ManuscriptGuidesEnabled = true;
            view?.InvalidateVisual();
            var size = ComicPageSize(template);
            return new
            {
                name = page.Name, width = size.Width, height = size.Height, template = templateName,
                rows, columns, margin, panelCount = page.Active.Settings.ComicPanels?.Panels.Length ?? 0,
                committed = true, undoSteps = 1, manuscriptGuides = true,
            };
        }

        private object AutomationComicPanelLayout(JsonElement args)
        {
            EnsureComicAutomationIdle();
            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (!args.TryGetProperty("action", out var actionValue) || actionValue.ValueKind != JsonValueKind.String)
                throw new ArgumentException("Specify action: preview, commit, or cancel.");
            string action = actionValue.GetString();

            if (action == "cancel")
            {
                bool hadPreview = comicDivisionPreview != null;
                comicDivisionPreview = null;
                view?.InvalidateVisual();
                return new { canceled = hadPreview, committed = false, historyChanged = false };
            }
            if (action == "commit")
            {
                if (comicDivisionPreview is not { } preview)
                    throw new InvalidOperationException("There is no pending comic-panel preview. Call preview first.");
                if (!ReferenceEquals(preview.Document, document))
                    throw new InvalidOperationException("The active document changed after preview. Cancel and preview again.");
                int before = document.HI;
                CommitComicDivision(document, preview.Panels, (float)preview.Width);
                comicDivisionPreview = null;
                RefreshAutomationUi();
                view?.InvalidateVisual();
                return new { committed = true, panelCount = preview.Panels.Length,
                    undoSteps = document.HI - before, history = document.Hist[document.HI].Name };
            }
            if (action != "preview") throw new ArgumentException("Use action preview, commit, or cancel.");

            bool horizontal = String(args, "direction", "side_by_side") switch
            {
                "side_by_side" => false,
                "top_to_bottom" => true,
                _ => throw new ArgumentException("Direction must be side_by_side or top_to_bottom."),
            };
            int count = Integer(args, "count", 2, 12, 2);
            int gutter = Integer(args, "gutter", 0, 250, 12);
            int border = Integer(args, "border", 1, 60, 4);
            var bounds = document.HasSel ? document.SelBounds() : new System.Drawing.Rectangle(0, 0, document.W, document.H);
            if (!document.HasSel)
            {
                int inset = Math.Min(55, Math.Min(bounds.Width, bounds.Height) / 12);
                bounds.Inflate(-inset, -inset);
            }
            var panels = GetComicDivision(bounds, horizontal, count, gutter, border);
            if (panels.Length == 0)
                throw new ArgumentException("Panel layout does not fit. Reduce count, gutter, or border.");
            comicDivisionPreview = (document, panels, border);
            view?.InvalidateVisual();
            return new
            {
                action = "preview", committed = false, historyChanged = false,
                panelCount = panels.Length, border, direction = horizontal ? "top_to_bottom" : "side_by_side",
                panels = panels.Select(panel => new { x = panel.X, y = panel.Y, width = panel.Width, height = panel.Height }).ToArray(),
                next = "Call comic_panel_layout with action=commit to create one editable border layer and one undo step, or action=cancel.",
            };
        }

        private object AutomationManuscriptGuides(JsonElement args)
        {
            if (args.TryGetProperty("enabled", out var enabled))
            {
                if (enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new ArgumentException("enabled must be a boolean.");
                ManuscriptGuidesEnabled = enabled.GetBoolean();
            }
            else ManuscriptGuidesEnabled = !ManuscriptGuidesEnabled;
            view?.InvalidateVisual();
            return new { enabled = ManuscriptGuidesEnabled, screenOnly = true, historyChanged = false };
        }

        private void EnsureComicAutomationIdle()
        {
            if (windowClosed) throw new InvalidOperationException("The editor is closing.");
            if (comicDialogOpen) throw new InvalidOperationException("Finish or cancel the open comic dialog first.");
            if (HasCanvasDraft) throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
        }
    }
}
