using System;
using System.Drawing;
using System.Numerics;

namespace PaintClone
{
    internal enum LayerColorLabel { None, Red, Orange, Yellow, Green, Cyan, Blue, Purple, Pink, Gray }
    internal enum ClippedCoverage { None, Mask, Stencil }

#if GMPDT_UNIFIED
    // The immediate folder is kept in FolderId/FolderName for flat-project compatibility.
    // The immutable chain starts at that folder's parent, nearest ancestor first.
    internal sealed record LayerFolderAncestor(string Id, string Name, LayerFolderAncestor Parent = null)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public LayerFolderAppearance Appearance { get; init; }
    }

    // Null is pass-through. Even Normal at 100% has different semantics when isolated.
    internal sealed record LayerFolderAppearance(float Opacity = 1f, BlendMode Blend = BlendMode.Normal)
    {
        internal bool IsValid => Opacity is >= 0 and <= 1 && Enum.IsDefined(Blend);
    }
#endif

    internal sealed record LayerSettings(
        bool AlphaLock = false,
        bool Clipped = false,
        string FolderId = null,
        string FolderName = null,
        LiveAdjustment Adjustment = null,
        TextLayerData Text = null, ShapeLayerData Shape = null, LiveAdjustment LayerEffect = null,
        bool FloodReference = false, bool Draft = false, bool FloodReferenceFolder = false,
        LayerColorLabel ColorLabel = LayerColorLabel.None)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ComicPanelLayout ComicPanels { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public EffectRecipe EffectStack { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public VectorInkLayerData VectorInk { get; init; }

        internal bool HasLayerEffects => EffectStack?.HasEnabledSteps ?? (LayerEffect != null);
        internal bool HasNativeCreativeMetadata => HasArtworkFrame || VectorInk != null || EffectStack != null
#if GMPDT_UNIFIED
            || VisibilityPresets != null
#endif
            ;

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public ClippedCoverage ClippedCoverage { get; init; }

#if GMPDT_UNIFIED
        // Keeping each layer's state with its settings makes the preset follow that
        // layer across moves, undo, and project reloads, even with duplicate names.
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public System.Collections.Immutable.ImmutableDictionary<string, bool> VisibilityPresets { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ArtworkFrame Artwork { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public LayerFolderAncestor FolderParent { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public LayerFolderAppearance FolderAppearance { get; init; }

        internal LayerFolderAncestor Folder => FolderId == null ? null :
            new LayerFolderAncestor(FolderId, FolderName, FolderParent) { Appearance = FolderAppearance };

        internal bool HasIsolatedFolder
        {
            get
            {
                if (FolderAppearance != null) return true;
                for (var p = FolderParent; p != null; p = p.Parent)
                    if (p.Appearance != null) return true;
                return false;
            }
        }

        internal LayerSettings WithFolder(LayerFolderAncestor folder) => this with
        {
            FolderId = folder?.Id, FolderName = folder?.Name, FolderParent = folder?.Parent,
            FolderAppearance = folder?.Appearance
        };

        internal LayerSettings WithFolderAppearance(LayerFolderAncestor folder, LayerFolderAppearance appearance)
        {
            LayerFolderAncestor Update(LayerFolderAncestor node) =>
                node == null ? null : node == folder ? node with { Appearance = appearance } :
                    node with { Parent = Update(node.Parent) };
            return WithFolder(Update(Folder));
        }

        internal string FolderPath
        {
            get
            {
                string path = FolderName;
                for (var p = FolderParent; p != null; p = p.Parent)
                    path = p.Name + " › " + path;
                return path;
            }
        }

        internal bool IsInFolder(LayerFolderAncestor folder)
        {
            for (var current = Folder; current != null; current = current.Parent)
                if (current == folder) return true;
            return false;
        }

        internal LayerSettings RemoveFolder(LayerFolderAncestor folder)
        {
            LayerFolderAncestor Remove(LayerFolderAncestor current) =>
                current == null ? null : current == folder ? current.Parent :
                    current with { Parent = Remove(current.Parent) };
            return WithFolder(Remove(Folder));
        }

        internal bool ValidFolderAncestry()
        {
            if (FolderAppearance is { IsValid: false }) return false;
            if (FolderParent == null && FolderAppearance == null) return true; // Leave existing flat folder metadata unchanged.
            if (!ValidFolderPart(FolderId, 128) || !ValidFolderPart(FolderName, 100)) return false;
            var ids = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal) { FolderId };
            const int maxDepth = 8;
            for (var parent = FolderParent; parent != null; parent = parent.Parent)
            {
                if (parent.Appearance is { IsValid: false } || ids.Count >= maxDepth || !ValidFolderPart(parent.Id, 128) ||
                    !ValidFolderPart(parent.Name, 100) || !ids.Add(parent.Id)) return false;
            }
            return true;
        }

        private static bool ValidFolderPart(string text, int max) =>
            !string.IsNullOrWhiteSpace(text) && text.Length <= max;
#endif
        internal LayerSettings InheritFolder() =>
            new LayerSettings(FolderId: FolderId, FolderName: FolderName)
#if GMPDT_UNIFIED
                { FolderParent = FolderParent, FolderAppearance = FolderAppearance }
#endif
                ;

        internal bool HasArtworkFrame
        {
            get
            {
#if GMPDT_UNIFIED
                return Artwork != null;
#else
                return false;
#endif
            }
        }

        internal LayerSettings MapArtwork(Func<double, double, (double X, double Y)> transform)
        {
#if GMPDT_UNIFIED
            if (Artwork == null) return this;
            var updated = Artwork.Map((x, y) =>
            {
                var (px, py) = transform(x, y);
                return new ArtworkPoint(px, py);
            });
            return this with { Artwork = updated.IsValid() ? updated : null };
#else
            return this;
#endif
        }

        internal LayerSettings DropArtwork()
        {
#if GMPDT_UNIFIED
            if (Artwork != null) return this with { Artwork = null };
#endif
            return this;
        }
    }

    // Centerline rectangles are kept separately from the exported raster pixels.
    internal sealed record ComicPanelBounds(double X, double Y, double Width, double Height);
    internal sealed record ComicPanelLayout(double Border, ComicPanelBounds[] Panels)
    {
        internal const int MaximumPanels = 144;

        internal bool IsValid(int width, int height)
        {
            if (!double.IsFinite(Border) || Border < 1 || Border > 60 ||
                Panels is not { Length: >= 1 and <= MaximumPanels }) return false;
            double inset = Border * .5 - .001;
            foreach (var panel in Panels)
                if (panel == null || !double.IsFinite(panel.X) || !double.IsFinite(panel.Y) ||
                    !double.IsFinite(panel.Width) || !double.IsFinite(panel.Height) ||
                    panel.Width <= Border || panel.Height <= Border ||
                    panel.X < inset || panel.Y < inset ||
                    panel.X + panel.Width + inset > width || panel.Y + panel.Height + inset > height)
                    return false;
            return true;
        }
    }

    internal sealed record ShapeLayerData(int Kind, int First, int Second, float Width, int Fill, int Dash,
        bool Antialias, bool Curve, float X, float Y, float W, float H, float[] Geometry);

    internal sealed record LiveAdjustment(string Effect, double[] Values)
    {
        internal Effect Resolve() => Fx.FindEffect(Effect);
    }

    internal static class LayerBlending
    {
        internal static int Composite(int background, int source, float opacity, BlendMode mode)
        {
            float sa = (source >>> 24) * (opacity / 255f);
            if (sa <= 0) return background;
            float da = (background >>> 24) / 255f;
            if (da == 0) return (source & 0xFFFFFF) | (Channel(sa) << 24);
            float alpha = sa + da * (1 - sa);
            Vector3 b = Rgb(background), s = Rgb(source);
            Vector3 blended = Blend(mode, b, s);
            Vector3 color = ((1 - sa) * da * b + sa * (1 - da) * s + sa * da * blended) / alpha;
            return (Channel(alpha) << 24) | (Channel(color.X) << 16) | (Channel(color.Y) << 8) | Channel(color.Z);
        }

        private static int Channel(float value) => (int)(Math.Clamp(value, 0, 1) * 255 + 0.5f);
        private static Vector3 Rgb(int argb) => new Vector3((argb >> 16) & 255, (argb >> 8) & 255, argb & 255) / 255f;
        private static float Lum(Vector3 c) => Vector3.Dot(c, new Vector3(.3f, .59f, .11f));
        private static float Min(Vector3 c) => Math.Min(c.X, Math.Min(c.Y, c.Z));
        private static float Max(Vector3 c) => Math.Max(c.X, Math.Max(c.Y, c.Z));
        private static float Sat(Vector3 c) => Max(c) - Min(c);

        private static Vector3 Blend(BlendMode mode, Vector3 b, Vector3 s) => mode switch
        {
            BlendMode.DarkerColor => Lum(b) <= Lum(s) ? b : s,
            BlendMode.LighterColor => Lum(b) >= Lum(s) ? b : s,
            BlendMode.Hue => SetLum(SetSat(s, Sat(b)), Lum(b)),
            BlendMode.Saturation => SetLum(SetSat(b, Sat(s)), Lum(b)),
            BlendMode.Color => SetLum(s, Lum(b)),
            BlendMode.Luminosity => SetLum(b, Lum(s)),
            _ => new Vector3(Document.BlendFn(mode, b.X, s.X), Document.BlendFn(mode, b.Y, s.Y),
                Document.BlendFn(mode, b.Z, s.Z))
        };

        private static Vector3 SetSat(Vector3 c, float saturation)
        {
            float range = Sat(c);
            return range > 0 ? (c - new Vector3(Min(c))) * (saturation / range) : Vector3.Zero;
        }

        private static Vector3 SetLum(Vector3 c, float luminance)
        {
            c += new Vector3(luminance - Lum(c));
            float low = Min(c), high = Max(c);
            var gray = new Vector3(luminance);
            if (low < 0) c = gray + (c - gray) * (luminance / (luminance - low));
            if (high > 1) c = gray + (c - gray) * ((1 - luminance) / (high - luminance));
            return c;
        }
    }
}
