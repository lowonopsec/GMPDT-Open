// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AdvancedThemeTests
{
    // Synthetic RGBA PNGs with valid checksums. The wide and tall variants
    // compress to under 100 bytes: byte limits alone are not sufficient.
    private const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4/37PfwAJRQOqJ7vU0QAAAABJRU5ErkJggg==";
    private const string Wide = "iVBORw0KGgoAAAANSUhEUgAAAgEAAAABCAYAAABHeX1IAAAAG0lEQVR4nGP4/37P/1E8ikfxKB7Fo3gUjzwMAO57VhNF1a8gAAAAAElFTkSuQmCC";
    private const string Tall = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAIBCAYAAACIitWgAAAAIElEQVR4nGP4/37Pf4ZRYpQYJUaJUWKUGCVGiVFiRBEAB5RWE7b5/9cAAAAASUVORK5CYII=";

    private static string Theme(string skin) =>
        "{\"version\":2,\"colors\":{\"window\":\"#123456\"},\"skin\":" + skin + "}";

    private static string WithTexture(string data) =>
        Theme("{\"overlay\":{\"surroundTexture\":\"" + data + "\",\"surroundOpacity\":0.25}}");

    [Fact]
    public void Legacy_Palette_Remains_Version_One_Without_A_Skin()
    {
        using var files = new Scratch();
        var legacy = files.Read("""{"version":1,"colors":{"window":"#123456"}}""");
        Assert.Null(legacy.Skin);
        legacy.Write(files.Saved);
        using var saved = JsonDocument.Parse(File.ReadAllBytes(files.Saved));
        Assert.Equal(1, saved.RootElement.GetProperty("version").GetInt32());
        Assert.False(saved.RootElement.TryGetProperty("skin", out _));
        Assert.True(legacy.SameAppearance(EditorThemePalette.Read(files.Saved)));
    }

    [Fact]
    public void Same_Colors_Do_Not_Identify_Different_Controls()
    {
        using var files = new Scratch();
        var bevel = files.Read(Theme("""{"radius":1,"border":2}"""));
        var capsule = files.Read(Theme("""{"radius":20,"border":2}"""));
        Assert.True(bevel.SameColors(capsule));
        Assert.False(bevel.SameAppearance(capsule));
        Assert.False(bevel.SameAppearance(files.Read("""{"version":1,"colors":{"window":"#123456"}}""")));
    }

    [Theory]
    [InlineData("default")]
    [InlineData("cycle")]
    [InlineData("contained")]
    public void Skin_States_Overlay_And_Toolbar_Arrow_Mode_Survive_Export_And_Reload(string navigation)
    {
        using var files = new Scratch();
        var skin = """
            {
              "radius": 20, "border": 3, "transitionMs": 250, "tabNavigation": "NAV",
              "controls": {
                "button": {
                  "normal": { "top":"#FFFFFF", "bottom":"#9DC2EB", "edge":"#0F2233",
                              "text":"#102233", "highlight":"#EDF7FF" },
                  "hover": { "edge": "#FDAD28" },
                  "pressed": { "top": "#3775BB" },
                  "checked": { "bottom": "#28649A" },
                  "disabled": { "text": "#6D7280" },
                  "focus": { "edge": "#003399" }
                },
                "toolbar": { "normal": { "top": "#DAF0FF" } },
                "panel": { "normal": { "top": "#E9E0CF" } },
                "menu": { "hover": { "bottom": "#80D7FF" } },
                "tab": { "checked": { "top": "#AABCFF" } },
                "slider": { "normal": { "top": "#ABCDEF" } },
                "scrollbar": { "normal": { "top": "#FEDCBA" } }
              },
              "overlay": { "selection": "#FFAADD", "guide": "#915ACD" }
            }
            """.Replace("NAV", navigation, StringComparison.Ordinal);
        var source = files.Read(Theme(skin));
        Assert.NotNull(source.Skin);
        Assert.Equal(navigation, source.Skin.TabNavigation);
        source.Write(files.Saved);
        using var saved = JsonDocument.Parse(File.ReadAllBytes(files.Saved));
        Assert.Equal(2, saved.RootElement.GetProperty("version").GetInt32());
        var settings = saved.RootElement.GetProperty("skin");
        Assert.Equal("#FDAD28", settings.GetProperty("controls").GetProperty("button")
            .GetProperty("hover").GetProperty("edge").GetString());
        Assert.Equal("#915ACD", settings.GetProperty("overlay").GetProperty("guide").GetString());
        Assert.True(source.SameAppearance(EditorThemePalette.Read(files.Saved)));
    }

    [AvaloniaFact]
    public void Presets_Are_Distinct_And_Round_Trip()
    {
        using var files = new Scratch();
        var presets = EditorThemeSkin.Presets;
        Assert.Equal(14, presets.Count);
        Assert.DoesNotContain(presets, p => p.Name == "Ghost Archive");
        foreach (var label in new[] { "SGI Indigo Magic", "Technozen", "Kawaii Web", "Heisei Retro", "Strawberry Pillow", "Ink Rhythm", "Summer Save" })
            Assert.NotNull(presets.Single(x => x.Name == label).Palette.Skin.Overlay.SurroundTexture);
        Assert.True(presets.Select(p => p.Palette.Skin.Controls["button"].Normal.Finish).Distinct().Count() >= 7);
        var aero = presets.Single(p => p.Name == "Aero").Palette.Skin;
        Assert.True(aero.Overlay.SurroundOpacity >= .9);
        using var artwork = EditorThemeSkin.DecodeTexture(aero.Overlay.SurroundTexture);
        Assert.Equal(512, artwork.PixelSize.Width);
        Assert.Equal(presets.Count, presets.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (int i = 0; i < presets.Count; i++)
        {
            var palette = presets[i].Palette;
            Assert.NotNull(palette.Skin);
            for (int j = 0; j < i; j++) Assert.False(palette.SameAppearance(presets[j].Palette));
            palette.Write(files.Saved);
            Assert.True(palette.SameAppearance(EditorThemePalette.Read(files.Saved)), presets[i].Name);
        }
    }

    [Theory]
    [InlineData("""{"uiFont":"avares://font-file"}""")]
    [InlineData("""{"radius":-1}""")]
    [InlineData("""{"radius":21}""")]
    [InlineData("""{"border":-1}""")]
    [InlineData("""{"border":4}""")]
    [InlineData("""{"transitionMs":-1}""")]
    [InlineData("""{"transitionMs":251}""")]
    [InlineData("""{"tabNavigation":"execute"}""")]
    [InlineData("""{"radius":2,"radius":6}""")]
    [InlineData("""{"controls":{"panel":null}}""")]
    [InlineData("""{"controls":{"button":{"normal":{"edge":"#000000","edge":"#FFFFFF"}}}}""")]
    [InlineData("""{"overlay":{"surroundOpacity":-0.01}}""")]
    [InlineData("""{"overlay":{"surroundOpacity":1.01}}""")]
    [InlineData("""{"overlay":{"selection":"red"}}""")]
    [InlineData("""{"overlay":{"url":"https://example.invalid/image.png"}}""")]
    [InlineData("""{"controls":{"button":{"normal":{"finish":"unsupported"}}}}""")]
    [InlineData("""{"controls":{"unknown":{"normal":{"top":"#FFFEEF"}}}}""")]
    [InlineData("""{"controls":{"button":{"other":{"text":"#000000"}}}}""")]
    [InlineData("""{"controls":{"button":{"hover":{"top":"#123"}}}}""")]
    [InlineData("""{"controls":{"button":{"pressed":{"command":"save"}}}}""")]
    [InlineData("""{"controls":{"button":{"normal":{"xaml":"<Button/>"}}}}""")]
    [InlineData("""{"controls":{"button":{"normal":{"image":"file:///texture.png"}}}}""")]
    [InlineData("""{"controls":{"button":{"normal":{"image":true}}}}""")]
    public void Rejects_Unsupported_Or_Out_Of_Range_Skin_Properties(string json)
    {
        using var files = new Scratch();
        Assert.Throws<InvalidDataException>(() => files.Read(Theme(json)));
        Assert.True(EditorThemePreferences.Load(files.Input).SameAppearance(EditorThemePalette.Black));
    }

    [AvaloniaFact]
    public void Embedded_Texture_And_Image_State_Round_Trip_Without_External_Files()
    {
        using var files = new Scratch();
        var source = files.Read(Theme("""
            {
              "controls": { "button": { "hover": { "image": true, "text": "#112233" } } },
              "overlay": { "surroundTexture": "PIXEL", "surroundOpacity": 0.25 }
            }
            """.Replace("PIXEL", Pixel, StringComparison.Ordinal)));
        source.Write(files.Saved);
        using var saved = JsonDocument.Parse(File.ReadAllBytes(files.Saved));
        Assert.True(saved.RootElement.GetProperty("skin").GetProperty("controls").GetProperty("button")
            .GetProperty("hover").GetProperty("image").GetBoolean());
        Assert.Equal(Pixel, saved.RootElement.GetProperty("skin").GetProperty("overlay")
            .GetProperty("surroundTexture").GetString());
        Assert.True(source.SameAppearance(EditorThemePalette.Read(files.Saved)));
    }

    [Theory]
    [InlineData("not-base64")]
    [InlineData("https://example.invalid/not-a-texture.png")]
    [InlineData("iVBORw0KGgo=")] // PNG signature only
    [InlineData(Wide)]
    [InlineData(Tall)]
    public void Refuses_Invalid_Or_Oversized_Textures(string data)
    {
        using var files = new Scratch();
        Assert.Throws<InvalidDataException>(() => files.Read(WithTexture(data)));
    }

    [Fact]
    public void File_And_Texture_Byte_Limits_Are_Independent()
    {
        using var files = new Scratch();
        var image = new byte[256 * 1024 + 1];
        Convert.FromBase64String(Pixel).CopyTo(image, 0);
        var tooMuchImage = WithTexture(Convert.ToBase64String(image));
        Assert.True(tooMuchImage.Length < 512 * 1024);
        Assert.Throws<InvalidDataException>(() => files.Read(tooMuchImage));

        var json = Theme("""{"radius":0,"border":0,"transitionMs":0}""");
        Assert.NotNull(files.Read(json.PadRight(512 * 1024)).Skin);
        Assert.Throws<InvalidDataException>(() => files.Read(json.PadRight(512 * 1024 + 1)));
    }

    private sealed class Scratch : IDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("gmpdt-skin-").FullName;
        internal string Input => Path.Combine(directory, "input.json");
        internal string Saved => Path.Combine(directory, "export.json");
        internal EditorThemePalette Read(string text)
        {
            File.WriteAllText(Input, text);
            return EditorThemePalette.Read(Input);
        }
        public void Dispose() => Directory.Delete(directory, recursive: true);
    }
}
