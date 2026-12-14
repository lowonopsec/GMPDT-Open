// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone;

public sealed partial class MainWindow
{
    /// <summary>
    /// Bounded MCP access to the native comic-project container. This operates only on already
    /// open editor tabs or a local .gmpcomic file; it never modifies page pixels or removes tabs.
    /// </summary>
    internal object AutomationComicProject(JsonElement args)
    {
        string action = String(args, "action");
        switch (action)
        {
            case "list":
                return new
                {
                    activeTab = documents.FindIndex(tab => ReferenceEquals(tab, activeTab)),
                    pages = documents.Select((tab, index) => new
                    {
                        index, name = tab.Document.Name, width = tab.Document.W, height = tab.Document.H,
                        dirty = tab.Document.Dirty,
                        inComicProject = comicProjectPages.Any(page => ReferenceEquals(page, tab.Document)),
                    }).ToArray(),
                    maximumPages = ComicProject.MaximumPages,
                };
            case "organize":
            {
                EnsureComicProjectAutomationIdle();
                var selected = ReadComicProjectTabs(args);
                comicProjectPages = selected.Select(index => documents[index].Document).ToArray();
                return new { orderedTabs = selected, pageCount = selected.Length, saved = false,
                    note = "Order is held for this session; call action=save to write a new .gmpcomic file." };
            }
            case "save":
            {
                EnsureComicProjectAutomationIdle();
                string path = LocalPath(args);
                RequireComicProjectExtension(path);
                if (File.Exists(path))
                    throw new IOException("Refusing to overwrite an existing comic project. Choose a new path.");

                var selected = ReadComicProjectTabs(args);
                var pages = selected.Select(index => documents[index].Document).ToArray();
                // ComicProject.Save uses a same-directory temporary and an atomic no-overwrite move.
                ComicProject.SaveNew(path, pages);
                comicProjectPages = pages;
                return new { path = Path.GetFullPath(path), pageCount = pages.Length,
                    orderedTabs = selected, overwritten = false };
            }
            case "open":
            {
                EnsureComicProjectAutomationIdle();
                string path = LocalPath(args);
                RequireComicProjectExtension(path);
                var pages = ComicProject.Load(path);
                var originalActive = activeTab;
                var opened = new List<Document>();
                try
                {
                    // Append pages without switching the active tab or touching any existing work.
                    foreach (var page in pages)
                    {
                        AddDocument(page, activate: originalActive == null && opened.Count == 0);
                        opened.Add(page);
                    }
                    comicProjectPages = pages;
                    return new
                    {
                        path = Path.GetFullPath(path), pageCount = pages.Count,
                        tabs = pages.Select(page => documents.FindIndex(tab => ReferenceEquals(tab.Document, page))).ToArray(),
                        activeTabPreserved = originalActive == null || ReferenceEquals(activeTab, originalActive),
                    };
                }
                catch
                {
                    foreach (var page in opened)
                    {
                        var tab = documents.FirstOrDefault(candidate => ReferenceEquals(candidate.Document, page));
                        if (tab != null) RemoveDocument(tab);
                        else page.Dispose();
                    }
                    throw;
                }
            }
            default:
                throw new ArgumentException("Use action=list, organize, save, or open.");
        }
    }

    private int[] ReadComicProjectTabs(JsonElement args)
    {
        if (!args.TryGetProperty("tabs", out var value) || value.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("tabs must be an array of open tab indexes in reading order.");
        var indexes = value.EnumerateArray().Select(item =>
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int index) ||
                index < 0 || index >= documents.Count)
                throw new ArgumentException("Each tabs entry must be an open tab index.");
            return index;
        }).ToArray();
        if (indexes.Length is < 1 or > ComicProject.MaximumPages)
            throw new ArgumentException($"Choose 1 to {ComicProject.MaximumPages} pages.");
        if (indexes.Distinct().Count() != indexes.Length)
            throw new ArgumentException("A tab can appear only once in the page order.");
        return indexes;
    }

    private static void RequireComicProjectExtension(string path)
    {
        if (!Path.GetExtension(path).Equals(".gmpcomic", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use the .gmpcomic extension.");
    }

    private void EnsureComicProjectAutomationIdle()
    {
        if (windowClosed) throw new InvalidOperationException("The editor is closing.");
        if (comicDialogOpen) throw new InvalidOperationException("Finish or cancel the open comic dialog first.");
        if (HasCanvasDraft) throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
    }
}
