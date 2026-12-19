// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Collections.Generic;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Wire IDs are explicit: changing a translated label, enum name or rail position
    // must not redirect an automation script. Direct shortcuts use the same suffix;
    // cycle-selection / cycle-shapes / cycle-move are not direct tool shortcuts.
    private sealed record ToolCommand(PaintTool Tool, string Key, string Aliases = "")
    {
        internal string Id { get; } = "tool." + Key;
        internal string Name => ToolNames[(int)Tool];
        internal EditorShortcut Shortcut => EditorShortcuts.Commands.First(c => c.Id == Key);
    }

    private static readonly ToolCommand[] ToolCommands =
    {
        new(PaintTool.Brush, "brush", "paint brush pen"),
        new(PaintTool.Eraser, "eraser"),
        new(PaintTool.Pencil, "pencil"),
        new(PaintTool.PaintBucket, "bucket", "fill"),
        new(PaintTool.ColorPicker, "picker", "eyedropper pipette sample"),
        new(PaintTool.RectSelect, "rect-select", "marquee"),
        new(PaintTool.EllipseSelect, "ellipse-select", "marquee"),
        new(PaintTool.LassoSelect, "lasso-select"),
        new(PaintTool.MagicWand, "magic-wand", "fuzzy select"),
        new(PaintTool.MoveSelectedPixels, "move-selected-pixels", "transform rotate"),
        new(PaintTool.MoveSelection, "move-selection"),
        new(PaintTool.Gradient, "gradient", "ramp"),
        new(PaintTool.Line, "line"),
        new(PaintTool.Rectangle, "rectangle"),
        new(PaintTool.Ellipse, "ellipse"),
        new(PaintTool.RoundedRectangle, "rounded-rectangle"),
        new(PaintTool.Zoom, "zoom"),
        new(PaintTool.Pan, "pan", "hand"),
        new(PaintTool.PickLayer, "pick-layer", "object picker"),
        new(PaintTool.EraserBucket, "eraser-bucket"),
        new(PaintTool.Smudge, "smudge", "blend"),
        new(PaintTool.BlurBrush, "blur-brush"),
        new(PaintTool.LiquifyPush, "liquify-push", "warp"),
        new(PaintTool.LassoFill, "lasso-fill"),
        new(PaintTool.LassoEraser, "lasso-eraser"),
        new(PaintTool.SelectionBrush, "selection-brush"),
        new(PaintTool.CloneStamp, "clone", "heal"),
        new(PaintTool.Text, "text", "type typography"),
        new(PaintTool.FreeformShape, "freeform-shape"),
        new(PaintTool.Triangle, "triangle"),
        new(PaintTool.Diamond, "diamond"),
        new(PaintTool.Pentagon, "pentagon"),
        new(PaintTool.Hexagon, "hexagon"),
        new(PaintTool.Star, "star"),
        new(PaintTool.Octagon, "octagon"),
        new(PaintTool.Arrow, "arrow"),
        new(PaintTool.Cross, "cross"),
        new(PaintTool.Trapezoid, "trapezoid"),
        new(PaintTool.Parallelogram, "parallelogram"),
        new(PaintTool.RightTriangle, "right-triangle"),
        new(PaintTool.Heptagon, "heptagon"),
        new(PaintTool.ThreePointStar, "three-point-star"),
        new(PaintTool.FourPointStar, "four-point-star"),
        new(PaintTool.SixPointStar, "six-point-star"),
        new(PaintTool.NotchedArrow, "notched-arrow"),
        new(PaintTool.PentagonArrow, "pentagon-arrow"),
        new(PaintTool.ChevronArrow, "chevron-arrow"),
        new(PaintTool.RectangularCallout, "rectangular-callout"),
        new(PaintTool.RoundedCallout, "rounded-callout"),
        new(PaintTool.EllipseCallout, "ellipse-callout"),
        new(PaintTool.CloudCallout, "cloud-callout"),
        new(PaintTool.LightningBolt, "lightning-bolt"),
        new(PaintTool.CheckMark, "check-mark"),
        new(PaintTool.Multiply, "multiply"),
        new(PaintTool.Gear, "gear"),
        new(PaintTool.Heart, "heart"),
        new(PaintTool.Recolor, "recolor"),
        new(PaintTool.RulerAnchor, "ruler-anchor"),
    };

    internal static IEnumerable<EditorShortcut> UnboundToolShortcuts(EditorShortcut[] defaults) =>
        ToolCommands.Where(tool => !defaults.Any(command => command.Id == tool.Key))
            .Select(tool => new EditorShortcut(tool.Key, "Tool: " + tool.Name, null, false));

    private static ToolCommand ResolveToolCommand(string query) =>
        ToolCommands.FirstOrDefault(command => command.Id.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            command.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException("Unknown tool. Use get_editor to list tool IDs and names.");

    private string ToolCommandShortcut(ToolCommand command) => command.Shortcut is { } shortcut
        ? EditorShortcuts.Effective(shortcut, shortcutOverrides)?.ToString() ?? "" : "";
}
