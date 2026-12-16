// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;

namespace PaintClone;

internal static class IllustrationLayers
{
    internal static bool Fits(int width, int height) => width > 0 && height > 0 &&
        (long)width * height <= Ora.ImportLimits.Default.MaxExpandedPixels / 8;

    internal static Document Create(int width, int height, Color background)
    {
        if (!Fits(width, height))
            throw new ArgumentException("This canvas is too large to save the illustration stack.");
        var doc = new Document(width, height);
        try
        {
            var colors = new LayerSettings(FolderId: Guid.NewGuid().ToString("N"), FolderName: "Coloring");
            var lights = new LayerSettings(FolderId: Guid.NewGuid().ToString("N"), FolderName: "Lighting");
            Add("Background", new());
            if (background.A != 0)
            {
                using var g = Graphics.FromImage(doc.Active.Bmp);
                g.Clear(background);
            }
            Add("Sketch", new(ColorLabel: LayerColorLabel.Blue), opacity: .3f);
            Add("Base Colors", colors with { ColorLabel = LayerColorLabel.Green });
            Add("Blush", colors with { Clipped = true, ColorLabel = LayerColorLabel.Pink });
            Add("Shadows", colors with { Clipped = true, ColorLabel = LayerColorLabel.Purple }, BlendMode.Multiply);
            Add("Line Art", new(FloodReference: true, ColorLabel: LayerColorLabel.Red));
            Add("Light", lights with { ColorLabel = LayerColorLabel.Orange }, BlendMode.Screen);
            Add("Highlights", lights with { ColorLabel = LayerColorLabel.Yellow }, BlendMode.Additive);
            doc.Cur = 1;
            doc.Commit("New Illustration");
            doc.MarkSaved();
            return doc;
        }
        catch
        {
            doc.Dispose();
            throw;
        }

        void Add(string name, LayerSettings settings, BlendMode blend = BlendMode.Normal, float opacity = 1f) =>
            doc.Layers.Add(new Layer(width, height, name) { Settings = settings, Blend = blend, Opacity = opacity });
    }

    internal static bool AddClipped(Document doc, bool highlight)
    {
        int basis = doc.Cur;
        while (basis >= 0 && doc.Layers[basis].IsClipped) basis--;
        if (basis < 0 || doc.Layers[basis].Settings.Adjustment != null) return false;
        int top = basis;
        while (top + 1 < doc.Layers.Count && doc.Layers[top + 1].IsClipped) top++;
        var settings = doc.Layers[basis].Settings;
        if (settings.Folder != doc.Layers[top].Settings.Folder) return false;
        string name = highlight ? "Highlights" : "Shadows";
        var layer = new Layer(doc.W, doc.H, name)
        {
            Blend = highlight ? BlendMode.Additive : BlendMode.Multiply,
            Settings = settings.InheritFolder() with
            {
                Clipped = true,
                ColorLabel = highlight ? LayerColorLabel.Yellow : LayerColorLabel.Purple
            }
        };
        doc.Layers.Insert(top + 1, layer);
        doc.Cur = top + 1;
        doc.Commit("New Clipped " + name);
        return true;
    }
}
