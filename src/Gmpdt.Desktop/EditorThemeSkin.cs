// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PaintClone;

internal sealed record EditorSkinPaint(string Top = null, string Bottom = null,
    string Edge = null, string Text = null, string Highlight = null, bool? Image = null, string Finish = null);
internal sealed record EditorSkinStates(EditorSkinPaint Normal = null, EditorSkinPaint Hover = null,
    EditorSkinPaint Pressed = null, EditorSkinPaint Checked = null, EditorSkinPaint Disabled = null,
    EditorSkinPaint Focus = null);
internal sealed record EditorSkinOverlay(string Selection = null, string Guide = null,
    string SurroundTexture = null, double SurroundOpacity = .12);
internal sealed record EditorThemeSkin(double Radius = 4, double Border = 1, int TransitionMs = 0,
    string TabNavigation = "default", Dictionary<string, EditorSkinStates> Controls = null, EditorSkinOverlay Overlay = null,
    string UiFont = null)
{
    // Resolved from standalone-v3 chrome. Legacy v2 JSON remains unchanged.
    internal EditorSkinControlGeometry Geometry { get; init; }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        MaxDepth = 12,
    };

    internal static readonly string[] Roles = { "button", "toolbar", "menu", "tab", "slider", "scrollbar", "panel" };
    internal static readonly string[] Finishes = { "flat", "bevel", "pearl", "glass", "candy", "metal", "facet", "leather", "workstation", "keycap", "hinge", "vn-lacquer", "photocopy" };
    internal const int MaxPngBytes = 256 * 1024;
    internal const int MaxFileBytes = 512 * 1024;

    internal static EditorThemeSkin Read(JsonElement element)
    {
        CheckUniqueProperties(element);
        EditorThemeSkin skin;
        try { skin = element.Deserialize<EditorThemeSkin>(JsonOptions) ?? throw new InvalidDataException("Skin must be an object."); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid skin field or value.", ex); }
        if (!double.IsFinite(skin.Radius) || skin.Radius is < 0 or > 20 ||
            !double.IsFinite(skin.Border) || skin.Border is < 0 or > 3 ||
            skin.TransitionMs is < 0 or > 250 || skin.TabNavigation is not ("default" or "cycle" or "contained"))
            throw new InvalidDataException("Invalid skin metrics or toolbar keyboard mode.");
        if (skin.UiFont is not (null or "default" or "serif" or "monospace"))
            throw new InvalidDataException("Interface font must be default, serif, or monospace.");
        if (skin.Controls != null)
        {
            foreach (var (role, states) in skin.Controls)
            {
                if (!Roles.Contains(role, StringComparer.Ordinal) || states == null)
                    throw new InvalidDataException("Unknown skin control role.");
                foreach (var paint in new[] { states.Normal, states.Hover, states.Pressed, states.Checked, states.Disabled, states.Focus })
                    if (paint != null)
                    {
                        CheckColors(paint.Top, paint.Bottom, paint.Edge, paint.Text, paint.Highlight);
                        if (paint.Finish != null && !Finishes.Contains(paint.Finish, StringComparer.Ordinal))
                            throw new InvalidDataException("Unknown control finish.");
                        if (paint.Image == true && skin.Overlay?.SurroundTexture == null)
                            throw new InvalidDataException("An image fill needs an embedded PNG.");
                    }
            }
        }
        if (skin.Overlay is { } overlay)
        {
            CheckColors(overlay.Selection, overlay.Guide);
            if (!double.IsFinite(overlay.SurroundOpacity) || overlay.SurroundOpacity is < 0 or > 1)
                throw new InvalidDataException("Canvas texture opacity must be between 0 and 1.");
            if (overlay.SurroundTexture != null)
            {
                using var image = DecodeTexture(overlay.SurroundTexture);
            }
        }
        return skin;
    }

    internal static void CheckUniqueProperties(JsonElement value, bool allowArrays = false)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate theme field: " + property.Name);
                CheckUniqueProperties(property.Value, allowArrays);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            if (!allowArrays) throw new InvalidDataException("Unexpected array in theme.");
            foreach (var item in value.EnumerateArray())
                CheckUniqueProperties(item, allowArrays);
        }
    }

    private static void CheckColors(params string[] values)
    {
        foreach (var value in values)
            if (value != null && !EditorThemePalette.TryParseColor(value, out _))
                throw new InvalidDataException("Skin colors must be #RRGGBB.");
    }

    internal static Bitmap DecodeTexture(string encoded)
    {
        if (encoded.Length > ((MaxPngBytes + 2) / 3) * 4)
            throw new InvalidDataException("Skin PNG exceeds 256 KiB.");
        byte[] data;
        try { data = Convert.FromBase64String(encoded); }
        catch (FormatException ex) { throw new InvalidDataException("Canvas texture must be a base64 PNG.", ex); }
        if (data.Length is < 33 or > MaxPngBytes ||
            !data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8, 4)) != 13 ||
            !data.AsSpan(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16, 4)) is < 1 or > 512 ||
            BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20, 4)) is < 1 or > 512)
            throw new InvalidDataException("Canvas texture must be a PNG no larger than 512 × 512 pixels.");
        using var stream = new MemoryStream(data, writable: false);
        try { return new Bitmap(stream); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
        { throw new InvalidDataException("Could not decode canvas texture.", ex); }
    }

    internal static IReadOnlyList<(string Name, EditorThemePalette Palette)> Presets { get; } =
        Array.AsReadOnly(new[]
        {
            Make("Luna", "bevel", 5, 1, 0, "ECE9D8 F4F2E5 D8E6F7 9DABBC 6B82A1 182642 424B58 174CA9 C4DAF8",
                "FFFFFF E4DFCF 61748D 162130 FFFFFF", "FFF7D9 F3D789 8F6310 302000 FFFFFF",
                "BEC9D7 E8EBF1 405A7A 102747 7D8CA6", "81B8F7 2C59BF 153D9A FFFFFF E5F5FF"),
            Make("Aqua", "pearl", 14, 1, 110, "E5EAED F3F5F7 DCE5EA B4BDC9 748692 172632 3B5363 07518F C3E3FC",
                "F8FCFD BDCAD2 718B9C 183242 FFFFFF", "81D4FF B8F2FF 477DAA 12354E FFFFFF",
                "269FE6 9CDFFF 42799F 112B3B E3F9FF", "EDF3F5 B6C4CE 708597 172632 FFFFFF",
                "aqua-stripes.png", .74),
            Make("Aero", "glass", 6, 1, 140, "E5F6FF F4FAFD D0EEFC 1A83C8 4495BD 102536 32516A 087FBC C1EFFF",
                "F7FDFF BBDDEA 528DAE 163448 FFFFFF", "C1F4FF 84DFFB 0D78AB 0B324B FFFFFF",
                "63BACB B2EAAF 1B7594 0A3242 ECFFF4", "B8EDFF 2A8BC8 135F97 0B2B47 F1FEFF",
                "aero-lagoon.png", .94),
            Make("Web Gloss", "candy", 12, 1, 95, "24183C 30224B 483666 23423F 7A62A1 F9F4FF D8C5EF 92E551 4A6C55",
                "BDF460 53951E 355F19 17290A F4FFDC", "F4DD79 B8BE32 767E12 252C05 FFF9BE",
                "65A933 A6DE48 3D721A 152306 9CCB38", "9873C9 4C2D79 5E4590 FFFFFF E3C2F6"),
            Make("Y2K Chrome", "metal", 2, 2, 80, "161C25 242B36 3B4854 0C1420 738491 F0FAFF B5C6DD 7CFFE2 245058",
                "D6E1E8 536573 343A48 101923 EFFFFF", "ADF9E8 6DB8BA 25626C 091C22 FFFFFF",
                "5A8291 C5F1E4 284E58 0A2227 D3FFFF", "697B84 28343F 718999 FFFFFF B4DADB"),
            Make("Crystal", "facet", 8, 1, 120, "E0DAF3 F5F0FE D8CCF4 7B82AF 8D83B4 2A2349 453C64 5546A4 CFE0FD",
                "F6EEFF B2B9F1 7564A5 292047 FFFFFF", "E7FAFF 87BBED 5C54A0 201B46 FFFFFF",
                "798BCA DBC9F7 5A4B91 261F49 EBF8FF", "D3D5F9 8377B8 665493 201944 F5ECFF"),
            Make("Skeuomorphic", "leather", 3, 2, 0, "302720 42352C 584738 493124 8A7059 F9ECD4 D8BD9D FBD09A 70442B",
                "846955 443024 AA896E FFF2D5 C9AA8C", "A58161 66442D C3A17C FFF6DD E4C59C",
                "423023 795437 C89D73 FFF4DA A57D59", "795439 3A2218 6E4835 FFF3E0 D3AE7B",
                "wood-grain.png", .77),
            Make("SGI Indigo Magic", "workstation", 0, 2, 0, "465F65 536E75 627E84 3C776E 2D4A52 F2F7F4 D6E5E3 A0C6BC 64627F",
                "78939A 506B72 2C4149 F7FAF5 AFC3C3", "719E93 4F796E 37584F F8FFF7 C4E1CB",
                "59727B 809A9F 293F46 FFFFFF 9DB4B8", "6C858D 536D74 273F48 F3F8F5 B3C6C9",
                "indigo-stipple.png", .91),
            Make("Technozen", "keycap", 7, 1, 85, "F1F1ED FAF9F4 E4E8E0 DFDCCD 969F94 232C28 45554D 387B76 BFDCCF",
                "FFFDF4 DDE2D7 A7AFA1 263631 FFFFFA", "F6FAF2 C5DECF 779786 1E443A FFFFFA",
                "B6D2C4 E7F0E2 78988C 16382E DAF7E6", "FFFFF9 D8DCD3 9AA496 24352D FFFFFF",
                "technozen-town.png", .86),
            Make("Kawaii Web", "candy", 12, 1, 95, "F8EDFC FFF3FF F3D7F3 EDD0F4 9D6CAD 47224D 644466 9870BB EAD4FD",
                "FFE0F3 EAB0E3 A768AA 49214D FFECFA", "CDF7F5 99D9EA 648DA6 243B63 F9FEFF",
                "F3AFCF FFCCE9 945B9E 45204C FFE9F7", "EADFFF C19EEE 8E68AE 412756 FEF2FF",
                "heisei-stationery.png", .86),
            Make("Heisei Retro", "glass", 8, 1, 95, "FFE4EF FFF2F7 FBC5DD F8A9CD B96B96 551D41 74365D A74477 FCC0DD",
                "FFF7FB F5A9CB B96B96 592342 FFFFFF", "FFF9FB FBC5DF BA5E90 57183D FFFFFF",
                "EA8FBE FBD2E7 AF5888 53183C FFF2F7", "FFE2EF F492BD B46B92 572541 FFFFFF",
                "heisei-gloss-hearts.png", .92),
            Make("Strawberry Pillow", "pearl", 5, 1, 85, "FFF4C5 FFF6CC F7DFA9 F7BEAB B78162 572F2B 76503F A36559 F4CEAD",
                "FFF7CD F8D5AF B98062 572F2B FFFFDC", "FFF4BC F4B4A4 A86B61 582B29 FFF8D6",
                "E9B099 FBDABB A66C59 572B29 FFF1C5", "FFF0B8 F4BBAB AD7966 572F2B FFFAD0",
                "strawberry-pillow.png", .93),
            Make("Ink Rhythm", "hinge", 7, 2, 70, "282126 343037 4F4850 2A242A 7B747A F1ECE4 D1C8C6 F2A6AD 6D343D",
                "E7E3DB A9A69F 5E555A 261F25 FFFFF5", "F2ECE3 BFB7AE 8E7275 2D2025 FFFAF1",
                "DFAFB0 9D565E 826067 28181D F6D3CE", "514950 30282E 80757C FBF5EA 7F777C",
                "ink-rhythm.png", .82, separateMenuChrome: true),
            Make("Summer Save", "vn-lacquer", 5, 1, 75, "E3F0FF D8E9FA BCD5F6 C3DEFE 4B6CA6 172C4B 355379 27599A A9CCFE",
                "3A5690 233751 6A92CA EDF7FF 587ABD", "5079BC 2C4D82 92BBEE F6FCFF 658BD2",
                "315B9A 243650 648CCA EDF6FF 5177AE", "4B6BA9 2C416E 698FC6 F0F8FF 719AD6",
                "summer-save.png", .96, separateMenuChrome: true, uiFont: "serif"),

        });

    private static (string, EditorThemePalette) Make(string name, string finish, double radius, double border, int ms,
        string colors, string normal, string hover, string down, string chrome, string image = null, double opacity = .12,
        bool separateMenuChrome = false, string uiFont = null)
    {
        EditorSkinPaint Paint(string sequence)
        {
            var s = sequence.Split(' ');
            return new("#" + s[0], "#" + s[1], "#" + s[2], "#" + s[3], "#" + s[4], Finish: finish);
        }
        var disabled = new EditorSkinPaint("#ADB6BD", "#939EA7", "#747E8C", "#26333E", Finish: "flat");
        var plate = new EditorSkinStates(Paint(normal), Paint(hover), Paint(down), Paint(down), disabled);
        var trim = new EditorSkinStates(Paint(chrome), Paint(hover), Paint(down), Paint(down), disabled);
        var values = colors.Split(' ').Select(c => Color.Parse("#" + c)).ToArray();
        string C(EditorThemeRole role) => EditorThemePalette.Hex(values[(int)role]);
        var panel = new EditorSkinStates(new EditorSkinPaint(C(EditorThemeRole.Raised), C(EditorThemeRole.Surface),
            C(EditorThemeRole.Border), C(EditorThemeRole.Text), Finish: finish is "metal" or "facet" or "leather" or "hinge" or "photocopy" ? finish : null));
        var menu = plate with { Normal = separateMenuChrome ? trim.Normal : panel.Normal };
        var roles = Roles.ToDictionary(key => key, key => key switch
        {
            "toolbar" => trim, "tab" => plate, "panel" => panel, "menu" => menu, _ => plate,
        });
        EditorSkinOverlay overlay = null;
        if (image != null)
        {
            using var input = typeof(EditorThemeSkin).Assembly.GetManifestResourceStream("Gmpdt.Theme." + image)
                ?? throw new InvalidOperationException("A built-in theme asset is missing.");
            using var bytes = new MemoryStream();
            input.CopyTo(bytes);
            overlay = new(SurroundTexture: Convert.ToBase64String(bytes.ToArray()), SurroundOpacity: opacity);
        }
        return (name, new EditorThemePalette(values, new(radius, border, ms, "default", roles, overlay, uiFont)));
    }
}
