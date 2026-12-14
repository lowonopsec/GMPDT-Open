// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

public sealed partial class MainWindow
{
    private bool TryExecuteAutomationBrushAssets(string command, JsonElement args, out object result)
    {
        result = null;
        if (command is not ("brush_lab_assets" or "preview_brush")) return false;
        var brush = ResolveAutomationBrush(args);
        if (command == "preview_brush")
        {
            using var bitmap = AutomationBrushPreview(brush, args);
            using var png = new MemoryStream();
            bitmap.Save(png, SDI.ImageFormat.Png);
            result = new { data = Convert.ToBase64String(png.ToArray()), mimeType = "image/png",
                width = bitmap.Width, height = bitmap.Height };
            return true;
        }

        string action = String(args, "action").ToLowerInvariant();
        if (action == "inspect")
        {
            result = DescribeBrushAssets(brush);
            return true;
        }
        if (action == "export")
        {
            string path = LocalPath(args);
            if (!TryExportBrushFile(brush, path, Boolean(args, "overwrite", false), out string error))
                throw new IOException(error);
            result = new { name = brush.Name, path = CompleteBrushExportPath(path) };
            return true;
        }

        var materials = new List<BrushMaterial>(brush.Materials ?? Array.Empty<BrushMaterial>());
        var advanced = brush.Advanced ?? new BrushAdvancedSettings();
        var edited = brush;
        switch (action)
        {
            case "import_tip":
            {
                string path = LocalPath(args);
                if (!IsBrushRasterFile(path)) throw new ArgumentException("Use a PNG, BMP, or GIF tip.");
                if (!CustomBrushImport.TryLoad(path, out var imported, out var error))
                    throw new ArgumentException(error);
                edited = brush with { TipWidth = imported.TipWidth, TipHeight = imported.TipHeight, Tip = imported.Tip };
                break;
            }
            case "clear_tip":
                edited = brush with { TipWidth = 0, TipHeight = 0, Tip = null };
                break;
            case "add_material":
            {
                if (materials.Count >= BrushMaterial.MaxCount)
                    throw new InvalidOperationException("The material stack is already full.");
                string path = LocalPath(args);
                bool tint = Boolean(args, "tint", false);
                BrushMaterial material;
                if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
                    material = SvgBrushTipImport.Load(path) with { Tint = tint };
                else
                {
                    if (!IsBrushRasterFile(path)) throw new ArgumentException("Use PNG, BMP, GIF, or a single-path SVG.");
                    if (!CustomBrushImport.TryReadImageSize(path, out var error)) throw new ArgumentException(error);
                    material = BrushMaterial.FromImage(path, tint);
                }
                materials.Insert(Integer(args, "index", 0, materials.Count, materials.Count), material);
                edited = brush with { Materials = materials.ToArray() };
                break;
            }
            case "remove_material":
                materials.RemoveAt(Integer(args, "index", 0, materials.Count - 1));
                edited = brush with { Materials = materials.ToArray() };
                break;
            case "move_material":
            {
                int index = Integer(args, "index", 0, materials.Count - 1);
                int to = Integer(args, "to", 0, materials.Count - 1);
                var picked = materials[index];
                materials.RemoveAt(index);
                materials.Insert(to, picked);
                edited = brush with { Materials = materials.ToArray() };
                break;
            }
            case "set_material":
            {
                int index = Integer(args, "index", 0, materials.Count - 1);
                materials[index] = materials[index] with { Tint = Boolean(args, "tint", materials[index].Tint) };
                edited = brush with { Materials = materials.ToArray() };
                break;
            }
            case "set_order":
                edited = brush with { MaterialOrder = String(args, "order").ToLowerInvariant() switch
                {
                    "sequential" => BrushMaterialOrder.Sequential,
                    "seededrandom" => BrushMaterialOrder.SeededRandom,
                    _ => throw new ArgumentException("Use Sequential or SeededRandom."),
                } };
                break;
            case "remove_paper":
                edited = brush with { Advanced = advanced with { PaperTexture = null } };
                break;
            case "set_paper":
            {
                var previous = advanced.PaperTexture;
                var tile = previous?.Tile;
                if (args.TryGetProperty("path", out _))
                {
                    string path = LocalPath(args);
                    if (!IsBrushRasterFile(path)) throw new ArgumentException("Use PNG, BMP, or GIF paper.");
                    if (!CustomBrushImport.TryReadImageSize(path, out var error)) throw new ArgumentException(error);
                    tile = BrushMaterial.FromImage(path);
                }
                if (tile == null) throw new ArgumentException("Provide a path when the brush has no paper texture.");
                var mode = String(args, "blend", (previous?.Blend ?? BrushTextureBlend.Mask).ToString()).ToLowerInvariant() switch
                {
                    "mask" => BrushTextureBlend.Mask,
                    "multiply" => BrushTextureBlend.Multiply,
                    "overlay" => BrushTextureBlend.Overlay,
                    _ => throw new ArgumentException("Use Mask, Multiply, or Overlay."),
                };
                var paper = new BrushPaperTexture(tile, Number(args, "scale", .25f, 20, previous?.Scale ?? 1),
                    Number(args, "strength", 0, 1, previous?.Strength ?? 1), Number(args, "minimumDepth", 0, 1, previous?.MinimumDepth ?? 0),
                    mode, Boolean(args, "randomOffset", previous?.RandomOffset ?? false));
                edited = brush with { Advanced = advanced with { PaperTexture = paper } };
                break;
            }
            default: throw new ArgumentException("Unknown Brush Lab assets action.");
        }

        string saveAs = OptionalString(args, "saveAs", CustomBrushLibrary.MaxNameLength);
        bool update = saveAs == null && CustomBrushPresets.Any(item =>
            item.Name.Equals(brush.Name, StringComparison.OrdinalIgnoreCase));
        if (saveAs != null) edited = edited with { Name = saveAs };
        if (!CustomBrushLibrary.TryValidate(edited, out var normalized, out var validation))
            throw new ArgumentException(validation);
        var store = RequireBrushLibrary();
        var saved = update ? store.Save(normalized) : SaveNewCustomBrush(store, normalized, "copy");
        RememberCustomBrush(saved);
        SelectCustomBrushPreset(saved);
        result = DescribeBrushAssets(saved);
        return true;
    }

    private static SD.Bitmap AutomationBrushPreview(BrushPreset brush, JsonElement args)
    {
        if (!args.TryGetProperty("points", out var input)) return BrushPresetRaster.RenderPreview(brush);
        if (input.ValueKind != JsonValueKind.Array || input.GetArrayLength() is < 1 or > 512)
            throw new ArgumentException("Use 1 to 512 test-pad points.");
        int width = Integer(args, "width", 32, 512, 240);
        int height = Integer(args, "height", 24, 256, 96);
        float size = Number(args, "size", .25f, 128, Math.Clamp(brush.DefaultSize, 4, 128));
        int hardness = Integer(args, "hardness", 0, 100, brush.DefaultHardness < 0 ? 75 : brush.DefaultHardness);
        int first = ColorValue(args, "primary", SD.Color.Black.ToArgb());
        int second = ColorValue(args, "secondary", SD.Color.Gray.ToArgb());
        var points = input.EnumerateArray().Select(p =>
            (Point: new SD.PointF(Number(p, "x", 0, width - 1), Number(p, "y", 0, height - 1)),
            Pressure: p.TryGetProperty("pressure", out var sample) ? ReadPressure(sample) : 1f)).ToArray();

        var bitmap = Px.Make(width, height);
        try
        {
            var raster = new BrushPresetRaster(bitmap, width, height, brush, SD.Color.FromArgb(first),
                SD.Color.FromArgb(second), size, hardness, 1, true,
                pressure: PenPressureSettings.Default, usePresetPressure: true);
            foreach (var point in points) raster.Add(point.Point, point.Pressure);
            raster.Finish();
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
    }

    private static bool IsBrushRasterFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".bmp" or ".gif";

    private static object DescribeBrushAssets(BrushPreset brush)
    {
        var paper = brush.Advanced?.PaperTexture;
        return new
        {
            name = brush.Name,
            tip = brush.Tip == null ? null : new { width = brush.TipWidth, height = brush.TipHeight },
            materialOrder = brush.MaterialOrder.ToString(),
            materials = (brush.Materials ?? Array.Empty<BrushMaterial>()).Select((m, index) =>
                new { index, width = m.Width, height = m.Height, tint = m.Tint, isVector = m.VectorTip != null }).ToArray(),
            paper = paper == null ? null : new { width = paper.Tile.Width, height = paper.Tile.Height,
                scale = paper.Scale, strength = paper.Strength, minimumDepth = paper.MinimumDepth, blend = paper.Blend.ToString(), randomOffset = paper.RandomOffset },
        };
    }
}
