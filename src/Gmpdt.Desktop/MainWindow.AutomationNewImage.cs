// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    /// <summary>
    /// Creates a canvas through the same preset sizing and DPI metadata used by the New Image
    /// dialog. Either explicit pixel dimensions or a desktop preset may be supplied.
    /// </summary>
    private object CreateAutomationImage(JsonElement args)
    {
        string presetName = args.TryGetProperty("preset", out _) ? String(args, "preset") : null;
        bool orientationProvided = args.TryGetProperty("orientation", out _);
        string orientationName = String(args, "orientation", "portrait").ToLowerInvariant();
        bool landscape = orientationName switch
        {
            "portrait" => false,
            "landscape" => true,
            var invalid => throw new ArgumentException($"Unknown orientation '{invalid}'. Use portrait or landscape.")
        };

        NewCanvasPreset preset = null;
        if (presetName != null)
        {
            preset = NewCanvasPreset.All.SingleOrDefault(item =>
                item.Name.Equals(presetName, StringComparison.OrdinalIgnoreCase));
            if (preset == null)
                throw new ArgumentException("Unknown preset. Available presets: " +
                    string.Join(", ", NewCanvasPreset.All.Select(item => item.Name)));
        }

        bool hasWidth = args.TryGetProperty("width", out _);
        bool hasHeight = args.TryGetProperty("height", out _);
        if (preset == null && (!hasWidth || !hasHeight))
            throw new ArgumentException("Provide both width and height, or choose a preset.");
        if (preset != null && (hasWidth != hasHeight))
            throw new ArgumentException("When overriding preset dimensions, provide both width and height.");

        int dpi = Integer(args, "dpi", 72, 1200, 300);
        int width, height;
        if (hasWidth && hasHeight)
        {
            width = Integer(args, "width", 1, 20000);
            height = Integer(args, "height", 1, 20000);
        }
        else
        {
            bool useDpi = preset.Paper;
            int sizingDpi = useDpi ? dpi : 300;
            (width, height) = preset.Pixels(sizingDpi, false);
        }
        if (orientationProvided && (landscape && width < height || !landscape && height < width))
            (width, height) = (height, width);

        SD.Color background = args.TryGetProperty("background", out _)
            ? SD.Color.FromArgb(ColorValue(args, "background", unchecked((int)0xffffffff)))
            : Boolean(args, "transparent", false) ? SD.Color.Transparent : SD.Color.White;
        var created = new Document(width, height, background);
        created.Name = String(args, "name", "Untitled");
        int? storedDpi = args.TryGetProperty("dpi", out _) || preset?.Paper == true ? dpi : null;
        if (storedDpi is { } value)
        {
            var guides = placedDrawingGuides.GetValue(created, static _ => new CanvasDrawingGuides());
            guides.Unit = CanvasRulerUnit.Centimeters;
            guides.Dpi = value;
        }

        FinishPendingOperation();
        AddDocument(created);
        return new
        {
            name = created.Name,
            width = created.W,
            height = created.H,
            background = "#" + unchecked((uint)background.ToArgb()).ToString("X8"),
            dpi = storedDpi,
            preset = preset?.Name,
            orientation = width == height ? "square" : width > height ? "landscape" : "portrait"
        };
    }
}
