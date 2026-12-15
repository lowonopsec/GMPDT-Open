// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using System.Linq;

namespace PaintClone;

/// <summary>Keep the original icon silhouette and apply contrast ink only on skinned controls.</summary>
public sealed class SkinGlyph : Control
{
    public static readonly StyledProperty<IImage> SourceProperty = AvaloniaProperty.Register<SkinGlyph, IImage>(nameof(Source));
    public static readonly StyledProperty<IBrush> InkProperty = AvaloniaProperty.Register<SkinGlyph, IBrush>(nameof(Ink));
    public static readonly StyledProperty<IBrush> PlateProperty = AvaloniaProperty.Register<SkinGlyph, IBrush>(nameof(Plate));
    private Border menuFace;
    private static readonly Color DarkMenuColor = Color.Parse("#101A28");
    private static readonly IBrush DarkMenuInk = new SolidColorBrush(DarkMenuColor);
    private static readonly double DarkMenuLuminance = MainWindow.Luminance(DarkMenuColor);
    private sealed class Mask { public IBrush Brush; }
    private static readonly ConditionalWeakTable<IImage, Mask> Masks = new();

    static SkinGlyph() => AffectsRender<SkinGlyph>(SourceProperty, InkProperty, PlateProperty);
    public IImage Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public IBrush Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    public IBrush Plate { get => GetValue(PlateProperty); set => SetValue(PlateProperty, value); }

    // Menu icons can stay realized across a palette change. Derive their ink
    // from the actual menu row being drawn, not whichever tint last reached the icon.
    internal IBrush RenderInk
    {
        get
        {
            if (Ink == null || menuFace?.Background is not { } background) return Ink;
            double min, max;
            if (background is ISolidColorBrush solid && solid.Color.A == 255)
                min = max = MainWindow.Luminance(solid.Color);
            else if (background is IGradientBrush gradient && gradient.GradientStops.Count > 0)
            {
                min = 1;
                max = 0;
                foreach (var stop in gradient.GradientStops)
                {
                    if (stop.Color.A != 255) return Ink;
                    var level = MainWindow.Luminance(stop.Color);
                    min = System.Math.Min(min, level);
                    max = System.Math.Max(max, level);
                }
            }
            else return Ink;
            return 1.05 / (max + .05) >= (min + .05) / (.05 + DarkMenuLuminance)
                ? Brushes.White : DarkMenuInk;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!Classes.Contains("commandGlyph")) return;
        menuFace = this.GetVisualAncestors().OfType<Border>().FirstOrDefault(x => x.Name == "PART_LayoutRoot");
        if (menuFace != null) menuFace.PropertyChanged += OnMenuFaceChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (menuFace != null) menuFace.PropertyChanged -= OnMenuFaceChanged;
        menuFace = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnMenuFaceChanged(object sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Border.BackgroundProperty) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Source == null || Bounds.Width <= 0 || Bounds.Height <= 0 || Source.Size.Width <= 0 || Source.Size.Height <= 0) return;
        double scale = System.Math.Min(Bounds.Width / Source.Size.Width, Bounds.Height / Source.Size.Height);
        var size = Source.Size * scale;
        var rect = new Rect((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2, size.Width, size.Height);
        var ink = RenderInk;
        if (ink == null || Masks.GetValue(Source, BuildMask).Brush is not { } mask)
        {
            context.DrawImage(Source, rect);
            return;
        }
        if (Plate != null)
        {
            context.DrawRectangle(Plate, null, new Rect(Bounds.Size), 3, 3);
            rect = rect.Deflate(2);
        }
        using (context.PushOpacityMask(mask, rect))
            context.FillRectangle(ink, rect);
    }

    private static Mask BuildMask(IImage image)
    {
        IBrush brush = image switch
        {
            CroppedBitmap { Source: Bitmap atlas } sprite => new ImageBrush(atlas)
            {
                SourceRect = new RelativeRect(
                    sprite.SourceRect.X / (double)atlas.PixelSize.Width, sprite.SourceRect.Y / (double)atlas.PixelSize.Height,
                    sprite.SourceRect.Width / (double)atlas.PixelSize.Width, sprite.SourceRect.Height / (double)atlas.PixelSize.Height,
                    RelativeUnit.Relative),
                Stretch = Stretch.Fill,
            },
            IImageBrushSource bitmap => new ImageBrush(bitmap) { Stretch = Stretch.Fill },
            DrawingImage { Drawing: { } drawing } => new DrawingBrush(drawing) { Stretch = Stretch.Fill },
            _ => null,
        };
        return new Mask { Brush = brush };
    }
}
