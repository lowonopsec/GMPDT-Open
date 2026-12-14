// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PaintClone;

internal static partial class AbrBrushImport
{
    // References are zero-based indexes into Pack.Tips. Keep one link per Photoshop
    // preset, even when multiple presets share a mask or use a computed primary.
    internal sealed record TipLink(string Kind, int? MaskIndex, double? Diameter, double? Spacing);
    internal sealed record PresetLink(string Name, TipLink Primary, TipLink Secondary,
        bool DualEnabled, double? DualSpacing, string DualMode);

    private static Pack WithDescriptors(Pack pack, List<string> ids, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 4 or > 4 * 1024 * 1024) return pack;
        List<PresetLink> links;
        try
        {
            var reader = new DescriptorReader(bytes);
            links = reader.Read(ids);
        }
        // Descriptors are optional. Do not let an unknown tag contaminate a later
        // preset, or discard otherwise valid sample data on a failed parse.
        catch (Exception e) when (e is InvalidDataException or DecoderFallbackException) { return pack; }

        int auxiliary = 0, adjusted = 0;
        for (int i = 0; i < pack.Tips.Count; i++)
        {
            var tip = pack.Tips[i];
            var matches = links.Where(x => x.Primary?.MaskIndex == i).ToArray();
            if (matches.Length == 0)
            {
                if (links.Any(x => x.DualEnabled && x.Secondary?.MaskIndex == i))
                {
                    auxiliary++;
                    pack.Tips[i] = tip with { Name = ValidName(tip.Name + " (dual tip)", tip.Name) };
                }
                continue;
            }
            // Never choose arbitrarily among presets sharing a mask. Secondary
            // inner spacing and the dual wrapper's spacing are distinct values.
            double? spacing = matches[0].Primary.Spacing;
            if (spacing is >= 0 and <= 400 && matches.All(x => x.Primary.Spacing == spacing))
            {
                tip = tip with { DefaultSpacing = Math.Max(1, (int)Math.Round(spacing.Value, MidpointRounding.AwayFromZero)) };
                adjusted++;
            }
            if (matches.Length == 1 && matches[0].Name != null)
                tip = tip with { Name = ValidName(matches[0].Name, tip.Name) };
            pack.Tips[i] = tip;
        }
        return pack with { Links = links, AuxiliaryOnly = auxiliary, MatchedSpacing = adjusted };
    }

    // Strict sequential reader for descriptor v16. Unknown fields are consumed
    // structurally, never searched for keys inside opaque blocks or nested effects.
    private ref struct DescriptorReader
    {
        private Slice data;
        private int budget;
        internal DescriptorReader(ReadOnlySpan<byte> bytes)
        {
            data = new Slice(bytes);
            budget = 65536;
        }

        private sealed class Item(string kind)
        {
            internal readonly string Kind = kind;
            internal string Name, Id, Mode;
            internal double? Diameter, Spacing;
            internal bool Dual;
            internal Item Brush, Wrapper;
            internal List<Item> Presets;
        }

        internal List<PresetLink> Read(List<string> ids)
        {
            if (data.I32() != 16) throw Invalid();
            var root = Object(0);
            if (data.Remaining != 0 || root.Kind != "null" || root.Presets == null) throw Invalid();
            var result = new List<PresetLink>();
            foreach (var preset in root.Presets)
            {
                if (preset.Kind != "brushPreset") continue;
                var dual = preset.Wrapper;
                result.Add(new PresetLink(preset.Name, Link(preset.Brush, ids), Link(dual?.Brush, ids),
                    dual?.Dual == true, dual?.Spacing, dual?.Mode));
            }
            return result;
        }

        private static TipLink Link(Item item, List<string> ids)
        {
            if (item == null) return null;
            int index = item.Kind == "sampledBrush" && !string.IsNullOrEmpty(item.Id) ? ids.IndexOf(item.Id) : -1;
            return new TipLink(item.Kind, index >= 0 && ids.LastIndexOf(item.Id) == index ? index : null,
                item.Diameter, item.Spacing);
        }

        private static InvalidDataException Invalid() => new("Unsupported ABR descriptor.");
        private string Tag() => Encoding.Latin1.GetString(data.Take(4));
        private string Key()
        {
            int n = data.Length();
            if (n > 256) throw Invalid();
            return n == 0 ? Tag() : Encoding.Latin1.GetString(data.Take(n));
        }
        private string Text()
        {
            int n = data.Length();
            if (n > 8192) throw Invalid();
            return BigEndianText.GetString(data.Take(n * 2)).TrimEnd('\0');
        }
        private Item Object(int depth)
        {
            if (depth > 20) throw Invalid();
            Text();
            var item = new Item(Key());
            int count = data.Length();
            if (count > 4096) throw Invalid();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string key = Key();
                if (!keys.Add(key)) throw Invalid();
                Value(item, key, Tag(), depth + 1);
            }
            return item;
        }

        private void Value(Item item, string key, string type, int depth)
        {
            if (depth > 20 || --budget < 0) throw Invalid();
            switch (type)
            {
                case "Objc": case "GlbO":
                    var child = Object(depth);
                    if (key == "Brsh") item.Brush = child;
                    else if (key == "dualBrush") item.Wrapper = child;
                    break;
                case "VlLs":
                    int n = data.Length();
                    if (n > 4096) throw Invalid();
                    if (depth == 1 && key == "Brsh")
                    {
                        if (n > 1024) throw Invalid();
                        item.Presets = new List<Item>(n);
                        for (int i = 0; i < n; i++)
                        {
                            if (Tag() is not ("Objc" or "GlbO")) throw Invalid();
                            item.Presets.Add(Object(depth + 1));
                        }
                    }
                    else for (int i = 0; i < n; i++) Value(item, null, Tag(), depth + 1);
                    break;
                case "TEXT":
                    string value = Text();
                    if (key == "sampledData") item.Id = value;
                    else if (key == "Nm  " && !value.Any(c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'))
                        item.Name = ValidName(value, "");
                    break;
                case "UntF":
                    string unit = Tag();
                    double number = BinaryPrimitives.ReadDoubleBigEndian(data.Take(8));
                    if (key == "Spcn" && unit == "#Prc" && double.IsFinite(number)) item.Spacing = number;
                    if (key == "Dmtr" && unit == "#Pxl" && double.IsFinite(number)) item.Diameter = number;
                    break;
                case "bool":
                    int flag = data.U8();
                    if (key == "useDualBrush") item.Dual = flag == 1;
                    break;
                case "enum":
                    string domain = Key(), option = Key();
                    if (domain == "BlnM" && key == "BlnM") item.Mode = option;
                    break;
                case "long": data.Take(4); break;
                case "doub": case "comp": data.Take(8); break;
                case "tdta": case "alis": data.Block(); break;
                case "type": case "GlbC": case "Clss": Text(); Key(); break;
                default: throw Invalid();
            }
        }
    }
}
