// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PeriodWorkspacePackageTests
{
    private const string DefaultLayout = """
        {
          "leftWidth":128,"rightWidth":156,"gap":12,"padding":16,
          "left":["tools","brushes"],"right":["layers","history","colors"],
          "brushControls":"under-canvas","navigation":"under-canvas"
        }
        """;

    [Fact]
    public void WorkspaceLayoutPreservesTypedDimensionsPlacementAndRailOrder()
    {
        var layout = JsonNode.Parse(DefaultLayout)!.AsObject();
        layout["left"] = new JsonArray("brushes", "tools");
        layout["right"] = new JsonArray("colors", "layers", "history");
        layout["brushControls"] = "top";
        layout["navigation"] = "status-bar";

        using var source = Package(layout.ToJsonString());
        var chrome = EditorThemePackage.Read(source).Variants["main"].Chrome;
        var workspace = Assert.IsType<EditorThemeWorkspaceLayout>(chrome.WorkspaceLayout);
        Assert.Equal((128, 156, 12, 16), (workspace.LeftWidth, workspace.RightWidth, workspace.Gap, workspace.Padding));
        Assert.Equal(["brushes", "tools"], workspace.Left);
        Assert.Equal(["colors", "layers", "history"], workspace.Right);
        Assert.Equal("top", workspace.BrushControls);
        Assert.Equal("status-bar", workspace.Navigation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PackagesWithoutLayoutKeepTheirPriorWorkspace(bool period)
    {
        using var source = Package(null, period);
        var chrome = EditorThemePackage.Read(source).Variants["main"].Chrome;
        Assert.Equal(period ? EditorThemePackage.PeriodLayout : null, chrome.Layout);
        Assert.Null(chrome.WorkspaceLayout);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("ring")]
    [InlineData("hue-strip")]
    public void ColorPickerStyleIsOptionalAndOnlyDispatchesNativeStyles(string style)
    {
        var layout = JsonNode.Parse(DefaultLayout)!.AsObject();
        layout["colorPicker"] = style;
        using var source = Package(layout.ToJsonString());
        Assert.Equal(style, EditorThemePackage.Read(source).Variants["main"].Chrome.WorkspaceLayout.ColorPicker);
    }

    [Fact]
    public void WorkspaceLayoutCannotBeAddedToAnOrdinaryVariant()
    {
        using var source = Package(DefaultLayout, period: false);
        Assert.Throws<InvalidDataException>(() => EditorThemePackage.Read(source));
    }

    [Theory]
    [InlineData("leftWidth", null)]
    [InlineData("leftWidth", "95")]
    [InlineData("leftWidth", "321")]
    [InlineData("leftWidth", "128.5")]
    [InlineData("rightWidth", null)]
    [InlineData("rightWidth", "111")]
    [InlineData("rightWidth", "361")]
    [InlineData("gap", null)]
    [InlineData("gap", "33")]
    [InlineData("padding", null)]
    [InlineData("padding", "-1")]
    [InlineData("padding", "49")]
    [InlineData("left", null)]
    [InlineData("left", "null")]
    [InlineData("left", "[\"tools\",\"tools\"]")]
    [InlineData("left", "[\"tools\",\"Brushes\"]")]
    [InlineData("left", "[\"tools\",\"layers\"]")]
    [InlineData("left", "[\"tools\",\"brushes\",\"colors\"]")]
    [InlineData("right", null)]
    [InlineData("right", "[\"layers\",\"colors\"]")]
    [InlineData("right", "[\"layers\",\"history\",null]")]
    [InlineData("right", "[\"layers\",{},\"colors\"]")]
    [InlineData("brushControls", null)]
    [InlineData("brushControls", "\"left\"")]
    [InlineData("navigation", null)]
    [InlineData("navigation", "\"toolbar\"")]
    [InlineData("colorPicker", "\"unknown\"")]
    [InlineData("colorPicker", "1")]
    [InlineData("extra", "true")]
    public void InvalidLayoutEvenInInactiveVariantRejectsWholePackage(string property, string replacement)
    {
        var layout = JsonNode.Parse(DefaultLayout)!.AsObject();
        if (replacement == null)
            Assert.True(layout.Remove(property));
        else
            layout[property] = JsonNode.Parse(replacement);
        using var source = Package(null, inactive: layout.ToJsonString());
        Assert.Throws<InvalidDataException>(() => EditorThemePackage.Read(source));
    }

    [Fact]
    public void RejectDuplicateLayoutFieldsAndCombinedWidthsOverBudget()
    {
        string duplicate = DefaultLayout.Replace("\"gap\":12", "\"gap\":12,\"Gap\":12");
        using var duplicated = Package(duplicate);
        Assert.Throws<InvalidDataException>(() => EditorThemePackage.Read(duplicated));

        var layout = JsonNode.Parse(DefaultLayout)!.AsObject();
        layout["leftWidth"] = 320;
        layout["rightWidth"] = 360;
        using var tooWide = Package(layout.ToJsonString());
        Assert.Throws<InvalidDataException>(() => EditorThemePackage.Read(tooWide));
    }

    [Fact]
    public void EmbeddedV2SkinStillRejectsArrays()
    {
        using var source = Package(DefaultLayout, skin: """{"radius":0,"border":[1,2],"transitionMs":0}""");
        Assert.Throws<InvalidDataException>(() => EditorThemePackage.Read(source));
    }

    private static MemoryStream Package(string layout, bool period = true, string inactive = null,
        string skin = """{"radius":0,"border":1,"transitionMs":0}""")
    {
        string theme = $$"""{"version":2,"colors":{"window":"#181818"},"skin":{{skin}}}""";
        static string Chrome(string settings, bool enablePeriod)
        {
            var fields = new List<string>();
            if (enablePeriod) fields.Add(@"""layout"":""period-scene""");
            if (settings != null) fields.Add("\"workspaceLayout\":" + settings);
            return "{" + string.Join(",", fields) + "}";
        }
        string manifest = $$"""
            {
              "version":3,"id":"workspace-fixture","name":"Workspace Fixture","defaultVariant":"main","assets":{},
              "variants":{
                "main":{"theme":{{theme}},"chrome":{{Chrome(layout, period)}}},
                "alternate":{"theme":{{theme}},"chrome":{{Chrome(inactive, true)}}}
              }
            }
            """;
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = archive.CreateEntry("manifest.json").Open())
            entry.Write(Encoding.UTF8.GetBytes(manifest));
        stream.Position = 0;
        return stream;
    }
}
