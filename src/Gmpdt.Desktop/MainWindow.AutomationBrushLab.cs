// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>Read or safely update Brush Lab dynamics through local MCP automation.</summary>
        internal bool TryExecuteAutomationBrushLab(string command, JsonElement args, out object result)
        {
            result = null;
            if (command == "get_brush_settings")
            {
                var preset = ResolveAutomationBrush(args);
                result = BrushSettings(preset);
                return true;
            }
            if (command != "update_brush_settings") return false;

            var source = ResolveAutomationBrush(args);
            if (!args.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
                throw new ArgumentException("settings must be an object containing at least one supported brush parameter.");
            if (!settings.EnumerateObject().Any())
                throw new ArgumentException("settings must contain at least one supported brush parameter.");

            // BrushPreset and BrushAdvancedSettings are immutable records. Only explicitly supplied
            // values are changed; unmentioned values, tips, materials and procedural scripts survive.
            var advanced = source.Advanced ?? new BrushAdvancedSettings();
            bool advancedChanged = false;
            var updated = source;
            foreach (var property in settings.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "grain": updated = updated with { Grain = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "scatter": updated = updated with { Scatter = ReadFloat(property.Value, 0, 3, property.Name) }; break;
                    case "rotation": updated = updated with { Rotation = ReadFloat(property.Value, -360, 360, property.Name) }; break;
                    case "rotationJitter": updated = updated with { RotationJitter = ReadFloat(property.Value, 0, 360, property.Name) }; break;
                    case "followStroke": updated = updated with { FollowStroke = ReadBool(property.Value, property.Name) }; break;
                    case "textureScale": updated = updated with { TextureScale = ReadFloat(property.Value, .2f, 20, property.Name) }; break;
                    case "wetMix": updated = updated with { WetMix = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "taper": updated = updated with { Taper = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "dualColor": updated = updated with { DualColor = ReadBool(property.Value, property.Name) }; break;
                    case "stabilization": updated = updated with { Stabilization = ReadFloat(property.Value, 0, .95f, property.Name) }; break;
                    case "defaultSize": updated = updated with { DefaultSize = ReadFloat(property.Value, 0, 500, property.Name) }; break;
                    case "defaultHardness": updated = updated with { DefaultHardness = ReadInt(property.Value, -1, 100, property.Name) }; break;
                    case "defaultSpacing": updated = updated with { DefaultSpacing = ReadInt(property.Value, 1, 400, property.Name) }; break;
                    case "opacity": updated = updated with { Opacity = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "advanced":
                        advanced = ApplyAdvancedPatch(advanced, property.Value);
                        advancedChanged = true;
                        break;
                    default:
                        throw new ArgumentException($"Unsupported brush setting '{property.Name}'. No settings were saved. Use get_brush_settings to inspect supported values.");
                }
            }
            if (advancedChanged) updated = updated with { Advanced = advanced.Normalize() };

            if (!CustomBrushLibrary.TryValidate(updated, out var normalized, out string error))
                throw new ArgumentException("Invalid brush settings: " + error);

            // Updating a library preset edits that preset; factory/family brushes are copied to
            // the user's library so built-ins are never mutated. Save precedes selection, so a
            // failed write cannot leave the active in-memory brush silently diverged from disk.
            bool isCustom = IsStoredAutomationBrush(source);
            var saved = isCustom ? RequireBrushLibrary().Save(normalized) : SaveNewCustomBrush(RequireBrushLibrary(), normalized, "copy");
            RememberCustomBrush(saved);
            SelectCustomBrushPreset(saved);
            result = BrushSettings(saved);
            return true;
        }

        private BrushPreset ResolveAutomationBrush(JsonElement args, bool requireName = false)
        {
            bool? custom = ReadAutomationBrushOrigin(args, "custom");
            if (!args.TryGetProperty("name", out var nameValue))
            {
                if (requireName || custom.HasValue) throw new ArgumentException("Provide the brush name.");
                return brushPreset ?? throw new ArgumentException("There is no active brush preset. Pass name or select a preset first.");
            }
            if (nameValue.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(nameValue.GetString()))
                throw new ArgumentException("name must be a non-empty brush name.");

            return FindAutomationBrush(nameValue.GetString().Trim(), custom)
                ?? throw new ArgumentException("Unknown brush preset. Use list_brushes.");
        }

        private static bool? ReadAutomationBrushOrigin(JsonElement args, string property)
        {
            if (!args.TryGetProperty(property, out var origin)) return null;
            if (origin.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new ArgumentException(property + " must be a boolean.");
            return origin.GetBoolean();
        }

        private BrushPreset FindAutomationBrush(string name, bool? custom)
        {
            // Match the native Favorites lookup by name plus origin. Without the
            // discriminator, retain the historical factory-first search order.
            BrushFavorite[] addresses = custom is bool isCustom ? [new(name, isCustom)] : [new(name, false), new(name, true)];
            return ResolveBrushes(addresses).FirstOrDefault();
        }

        private bool IsStoredAutomationBrush(BrushPreset brush) =>
            CustomBrushPresets.Any(item => ReferenceEquals(item, brush));

        private static object BrushSettings(BrushPreset brush) => new
        {
            name = brush.Name,
            custom = !IsBuiltInBrush(brush),
            settings = new
            {
                grain = brush.Grain, scatter = brush.Scatter, rotation = brush.Rotation,
                rotationJitter = brush.RotationJitter, followStroke = brush.FollowStroke,
                textureScale = brush.TextureScale, wetMix = brush.WetMix, taper = brush.Taper,
                dualColor = brush.DualColor, stabilization = brush.Stabilization,
                defaultSize = brush.DefaultSize, defaultHardness = brush.DefaultHardness,
                defaultSpacing = brush.DefaultSpacing, opacity = brush.Opacity,
                advanced = AdvancedSettings(brush.Advanced), hasTip = brush.Tip != null,
                materialCount = brush.Materials?.Length ?? 0,
                procedural = !string.IsNullOrWhiteSpace(brush.ProceduralScript),
            }
        };

        private static object AdvancedSettings(BrushAdvancedSettings value) => value == null ? null : new
        {
            pressureSize = value.PressureSize, pressureOpacity = value.PressureOpacity,
            pressureCurve = value.PressureCurve, minimumWidth = value.MinimumWidth,
            minimumOpacity = value.MinimumOpacity, flow = value.Flow, airbrush = value.Airbrush,
            endTaper = value.EndTaper, endTaperLength = value.EndTaperLength,
            speedWidth = value.SpeedWidth, speedOpacity = value.SpeedOpacity,
            speedSpacing = value.SpeedSpacing, scatterSize = value.ScatterSize,
            scatterSizeJitter = value.ScatterSizeJitter, outline = value.Outline,
            nonOverlappingStipple = value.NonOverlappingStipple, hueJitter = value.HueJitter,
            repeatRibbon = value.RepeatRibbon, ribbonRepeatScale = value.RibbonRepeatScale,
            ribbonHue = value.RibbonHue, ribbonHueVariation = value.RibbonHueVariation,
        };

        private static BrushAdvancedSettings ApplyAdvancedPatch(BrushAdvancedSettings source, JsonElement patch)
        {
            if (patch.ValueKind != JsonValueKind.Object || !patch.EnumerateObject().Any())
                throw new ArgumentException("advanced must be a non-empty object.");
            var result = source;
            foreach (var property in patch.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "pressureSize": result = result with { PressureSize = ReadNullableBool(property.Value, property.Name) }; break;
                    case "pressureOpacity": result = result with { PressureOpacity = ReadNullableBool(property.Value, property.Name) }; break;
                    case "pressureCurve": result = result with { PressureCurve = ReadNullableFloat(property.Value, .25f, 4, property.Name) }; break;
                    case "minimumWidth": result = result with { MinimumWidth = ReadFloat(property.Value, .01f, 1, property.Name) }; break;
                    case "minimumOpacity": result = result with { MinimumOpacity = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "flow": result = result with { Flow = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "endTaper": result = result with { EndTaper = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "endTaperLength": result = result with { EndTaperLength = ReadFloat(property.Value, .25f, 12, property.Name) }; break;
                    case "speedWidth": result = result with { SpeedWidth = ReadFloat(property.Value, -1, 1, property.Name) }; break;
                    case "speedOpacity": result = result with { SpeedOpacity = ReadFloat(property.Value, -1, 1, property.Name) }; break;
                    case "speedSpacing": result = result with { SpeedSpacing = ReadFloat(property.Value, -1, 1, property.Name) }; break;
                    case "scatterSize": result = result with { ScatterSize = ReadFloat(property.Value, .1f, 2, property.Name) }; break;
                    case "scatterSizeJitter": result = result with { ScatterSizeJitter = ReadFloat(property.Value, 0, 1, property.Name) }; break;
                    case "outline": result = result with { Outline = ReadFloat(property.Value, 0, .95f, property.Name) }; break;
                    case "nonOverlappingStipple": result = result with { NonOverlappingStipple = ReadBool(property.Value, property.Name) }; break;
                    case "hueJitter": result = result with { HueJitter = ReadFloat(property.Value, 0, 180, property.Name) }; break;
                    case "repeatRibbon": result = result with { RepeatRibbon = ReadBool(property.Value, property.Name) }; break;
                    case "ribbonRepeatScale": result = result with { RibbonRepeatScale = ReadFloat(property.Value, .25f, 4, property.Name) }; break;
                    case "ribbonHue": result = result with { RibbonHue = ReadFloat(property.Value, -180, 180, property.Name) }; break;
                    case "ribbonHueVariation": result = result with { RibbonHueVariation = ReadFloat(property.Value, 0, 180, property.Name) }; break;
                    default: throw new ArgumentException($"Unsupported advanced brush setting '{property.Name}'. No settings were saved.");
                }
            }
            return result;
        }

        private static float ReadFloat(JsonElement value, float min, float max, string name)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out float result) || !float.IsFinite(result) || result < min || result > max)
                throw new ArgumentException($"{name} must be a finite number from {min} through {max}.");
            return result;
        }

        private static float? ReadNullableFloat(JsonElement value, float min, float max, string name) =>
            value.ValueKind == JsonValueKind.Null ? null : ReadFloat(value, min, max, name);

        private static int ReadInt(JsonElement value, int min, int max, string name)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int result) || result < min || result > max)
                throw new ArgumentException($"{name} must be an integer from {min} through {max}.");
            return result;
        }

        private static bool ReadBool(JsonElement value, string name) => value.ValueKind switch
        {
            JsonValueKind.True => true, JsonValueKind.False => false,
            _ => throw new ArgumentException($"{name} must be true or false."),
        };

        private static bool? ReadNullableBool(JsonElement value, string name) => value.ValueKind switch
        {
            JsonValueKind.Null => null, JsonValueKind.True => true, JsonValueKind.False => false,
            _ => throw new ArgumentException($"{name} must be true, false, or null."),
        };
    }
}
