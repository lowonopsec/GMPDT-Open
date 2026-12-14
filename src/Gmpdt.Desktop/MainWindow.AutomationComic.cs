// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text.Json;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    /// <summary>
    /// Bounded MCP target for exporting the active comic page through the same
    /// trim/bleed/DPI writer used by the Comics menu. The dispatcher registers
    /// this as `export_comic_print`.
    /// </summary>
    internal object AutomationExportComicPrint(JsonElement args)
    {
        if (doc == null) throw new InvalidOperationException("Open or create an image first.");
        string path = AutomationFilePath.Normalize(String(args, "path"));
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Comic print export requires a .png destination.");

        string regionName = String(args, "region", "trim");
        var region = regionName.ToLowerInvariant() switch
        {
            "canvas" or "bleed" or "full" => ComicPressRegion.Canvas,
            "trim" => ComicPressRegion.Trim,
            "safe" => ComicPressRegion.Safe,
            _ => throw new ArgumentException("region must be canvas, trim, or safe."),
        };
        var layout = ComicPressLayout.FromCanvas(doc);
        if (!layout.IsValid())
            throw new InvalidOperationException("The active canvas has no valid comic print layout.");
        int dpi = Integer(args, "dpi", 36, 2400, layout.Dpi);
        bool overwrite = Boolean(args, "overwrite", false);
        if (!overwrite && File.Exists(path))
            throw new IOException("Destination already exists. Use overwrite=true to replace it.");

        // Match the desktop export's completed-edit semantics before producing
        // a flattened crop. The print PNG is output-only and does not alter the
        // canvas, selection, layers or history.
        FinishPendingOperation();
        var document = doc ?? throw new InvalidOperationException("The active document was closed.");
        layout = ComicPressLayout.FromCanvas(document);
        if (!layout.IsValid())
            throw new InvalidOperationException("The active canvas has no valid comic print layout.");
        if (!overwrite && File.Exists(path))
            throw new IOException("Destination already exists. Use overwrite=true to replace it.");

        using var rendered = layout.Render(document, region);
        ComicPressLayout.WritePrintPng(rendered, dpi, path, overwrite);
        var bounds = layout.Bounds(region);
        return new
        {
            path,
            format = "png",
            region = region.ToString().ToLowerInvariant(),
            width = bounds.Width,
            height = bounds.Height,
            dpi,
            bleedPixels = layout.Bleed,
            safeInsetPixels = layout.SafeInset,
            overwritten = overwrite,
        };
    }
}
