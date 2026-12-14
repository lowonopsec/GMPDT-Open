// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// Copies selected, already-validated material data from a named preset onto the
        /// current brush. The result is always a fresh user preset; factory presets and the
        /// source are never mutated. This command intentionally does not accept scripts or
        /// arbitrary serialized brush data.
        /// </summary>
        internal bool TryExecuteAutomationBrushMaterials(string command, JsonElement args, out object result)
        {
            result = null;
            if (command != "copy_brush_materials") return false;

            string sourceName = RequiredString(args, "sourceName", 80);
            BrushPreset source = BrushPreset.Builtins.Concat(BuiltInBrushFamilies.All).Concat(CustomBrushPresets)
                .FirstOrDefault(brush => brush.Name.Equals(sourceName, StringComparison.OrdinalIgnoreCase));
            if (source == null) throw new ArgumentException("Unknown source brush. Use list_brushes.");
            if (brushPreset == null) throw new InvalidOperationException("Select a destination brush first.");

            string[] components = ReadComponents(args);
            var destination = brushPreset;
            BrushPreset copied = destination;

            if (components.Contains("tip", StringComparer.OrdinalIgnoreCase))
            {
                copied = copied with
                {
                    TipWidth = source.TipWidth,
                    TipHeight = source.TipHeight,
                    Tip = source.Tip?.ToArray(),
                };
            }
            if (components.Contains("materials", StringComparer.OrdinalIgnoreCase))
            {
                copied = copied with
                {
                    Materials = CloneMaterials(source.Materials),
                    MaterialOrder = source.MaterialOrder,
                };
            }
            if (components.Contains("paper", StringComparer.OrdinalIgnoreCase))
            {
                var destinationAdvanced = copied.Advanced ?? new BrushAdvancedSettings();
                copied = copied with
                {
                    Advanced = destinationAdvanced with { PaperTexture = ClonePaper(source.Advanced?.PaperTexture) },
                };
            }

            // A caller can optionally provide a readable label; the catalog will uniquify it
            // against both disk and built-in names, and SaveCatalogCopy never replaces a file.
            string name = OptionalString(args, "name", 80);
            string proposedName = name ?? (destination.Name + " Materials");
            if (proposedName.Length > CustomBrushLibrary.MaxNameLength)
                proposedName = proposedName[..CustomBrushLibrary.MaxNameLength];
            copied = copied with { Name = proposedName };

            if (!CustomBrushLibrary.TryValidate(copied, out var normalized, out string validationError))
                throw new ArgumentException("The material stack is invalid: " + validationError);
            var saved = SaveNewCustomBrush(EnsureCustomBrushStore(), normalized, "copy");
            RememberCustomBrush(saved);
            SelectCustomBrushPreset(saved);

            result = new
            {
                name = saved.Name,
                sourceName = source.Name,
                copiedComponents = components,
                hasTip = saved.Tip != null,
                materialCount = saved.Materials?.Length ?? 0,
                hasPaperTexture = saved.Advanced?.PaperTexture != null,
            };
            return true;
        }

        private static string[] ReadComponents(JsonElement args)
        {
            if (!args.TryGetProperty("components", out var value))
                return new[] { "tip", "materials", "paper" };
            if (value.ValueKind != JsonValueKind.Array)
                throw new ArgumentException("components must be an array containing tip, materials, and/or paper.");

            var allowed = new HashSet<string>(new[] { "tip", "materials", "paper" }, StringComparer.OrdinalIgnoreCase);
            var components = new List<string>();
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                    throw new ArgumentException("Each components item must be a string.");
                string component = item.GetString()?.Trim();
                if (string.IsNullOrEmpty(component) || !allowed.Contains(component))
                    throw new ArgumentException("Supported brush material components are tip, materials, and paper.");
                if (!components.Contains(component, StringComparer.OrdinalIgnoreCase)) components.Add(component.ToLowerInvariant());
            }
            if (components.Count == 0) throw new ArgumentException("Choose at least one brush material component.");
            return components.ToArray();
        }

        private static string RequiredString(JsonElement args, string key, int maximumLength)
        {
            string value = OptionalString(args, key, maximumLength);
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException($"{key} is required.");
            return value.Trim();
        }

        private static string OptionalString(JsonElement args, string key, int maximumLength)
        {
            if (!args.TryGetProperty(key, out var value)) return null;
            if (value.ValueKind != JsonValueKind.String) throw new ArgumentException($"{key} must be a string.");
            string text = value.GetString();
            if (text is { Length: > 0 } && (text.Length > maximumLength || text.Any(char.IsControl)))
                throw new ArgumentException($"{key} must be at most {maximumLength} characters and contain no control characters.");
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        private static BrushMaterial[] CloneMaterials(BrushMaterial[] materials) => materials?.Select(CloneMaterial).ToArray();

        private static BrushMaterial CloneMaterial(BrushMaterial material) => material == null ? null : material with
        {
            Rgba = material.Rgba?.ToArray(),
            VectorTip = material.VectorTip is { } vector ? vector with { } : null,
        };

        private static BrushPaperTexture ClonePaper(BrushPaperTexture paper) => paper == null ? null : paper with
        {
            Tile = CloneMaterial(paper.Tile),
        };
    }
}
