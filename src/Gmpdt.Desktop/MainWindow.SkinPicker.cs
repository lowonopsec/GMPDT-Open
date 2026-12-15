// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Use the same template on the closed selector and inside the dropdown.
    // Text remains the item value for standard keyboard search and selection.
    internal static void AddFullSkinPreviews(ComboBox picker)
    {
        var template = new FuncDataTemplate<string>((name, _) =>
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var skin = EditorThemeSkin.Presets.FirstOrDefault(p => p.Name == name).Palette;
            if (skin != null) row.Children.Add(new SkinPickerThumbnail(name, skin));
            row.Children.Add(new TextBlock
            {
                Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            return row;
        });
        picker.ItemTemplate = template;
        picker.SelectionBoxItemTemplate = template;
    }

    internal sealed class SkinPickerThumbnail : Control
    {
        private readonly IBrush rail;
        private readonly IBrush surround;
        private readonly IBrush chrome;
        private readonly IBrush control;
        private readonly IBrush paper = new SolidColorBrush(Color.Parse("#FFFCF7"));
        private readonly IPen frame;
        private readonly IPen detail;
        private readonly string finish;
        private readonly string skinName;

        internal SkinPickerThumbnail(string name, EditorThemePalette palette)
        {
            skinName = name;
            Width = 32;
            Height = 20;
            VerticalAlignment = VerticalAlignment.Center;
            IsHitTestVisible = false;
            var toolbar = palette.Skin.Controls["toolbar"].Normal;
            var button = palette.Skin.Controls["button"].Normal;
            var panel = palette.Skin.Controls["panel"].Normal;
            finish = toolbar.Finish;
            IBrush Paint(EditorSkinPaint surface) =>
                Gradient(Parse(surface.Top, palette[EditorThemeRole.Raised]),
                    Parse(surface.Bottom, palette[EditorThemeRole.Surface]), surface.Highlight, surface.Finish);
            rail = Paint(panel);
            chrome = Paint(toolbar);
            control = Paint(button);
            surround = new SolidColorBrush(palette[EditorThemeRole.Canvas]);
            frame = new Pen(new SolidColorBrush(palette[EditorThemeRole.Border]), 1);
            detail = new Pen(new SolidColorBrush(palette[EditorThemeRole.Accent]), 1);
        }

        public override void Render(DrawingContext drawing)
        {
            var boundary = new Rect(.5, .5, 31, 19);
            drawing.DrawRectangle(surround, frame, boundary, 3, 3);
            drawing.DrawRectangle(chrome, null, new Rect(1, 1, 30, 5), 2, 2);
            drawing.DrawRectangle(rail, null, new Rect(1, 6, 7, 13), 1, 1);
            drawing.DrawRectangle(paper, null, new Rect(13, 8, 12, 8.5), .5, .5);
            double radius = finish is "pearl" or "candy" or "facet" ? 1.35 : .45;
            foreach (int y in new[] { 8, 12, 16 })
                drawing.DrawRectangle(control, null, new Rect(2.5, y, 4, 2.5), radius, radius);
            switch (finish)
            {
                case "glass" when skinName == "Heisei Retro":
                    drawing.DrawEllipse(chrome, null, new Point(27, 9.2), 1.8, 1.4);
                    drawing.DrawEllipse(chrome, null, new Point(29, 9.2), 1.8, 1.4);
                    drawing.DrawLine(detail, new Point(25.4, 10), new Point(28, 13));
                    drawing.DrawLine(detail, new Point(28, 13), new Point(30.6, 10));
                    break;
                case "photocopy":
                    drawing.DrawRectangle(chrome, null, new Rect(10, 8, 6, 10));
                    drawing.DrawLine(detail, new Point(27, 7), new Point(27, 17));
                    drawing.DrawLine(detail, new Point(23, 11), new Point(31, 11));
                    drawing.DrawLine(new Pen(Brushes.WhiteSmoke, .8), new Point(24, 14), new Point(30, 8));
                    break;
                case "hinge":
                    drawing.DrawLine(detail, new Point(26, 7), new Point(29, 10));
                    drawing.DrawLine(new Pen(Brushes.WhiteSmoke, .8), new Point(29, 9), new Point(26, 16));
                    drawing.DrawEllipse(chrome, detail, new Point(29, 15), 1.5, 1.5);
                    break;
                case "vn-lacquer":
                    drawing.DrawLine(detail, new Point(9, 6.5), new Point(30, 6.5));
                    drawing.DrawRectangle(chrome, null, new Rect(11, 15.5, 18, 2.5), .5, .5);
                    drawing.DrawEllipse(Brushes.White, null, new Point(28, 9.5), 1.8, 1.25);
                    break;
                case "keycap":
                    drawing.DrawRectangle(new SolidColorBrush(Color.Parse("#78B9C5")), null, new Rect(26, 7.5, 4, 9));
                    drawing.DrawRectangle(new SolidColorBrush(Color.Parse("#B5CB79")), null, new Rect(26, 13, 4, 4));
                    drawing.DrawLine(detail, new Point(26, 12), new Point(30, 12));
                    break;
                case "glass":
                    drawing.DrawEllipse(null, new Pen(Brushes.White, .7), new Point(28, 9.5), 1.5, 1.5);
                    drawing.DrawLine(detail, new Point(26.5, 16.5), new Point(29.5, 14));
                    break;
                case "pearl":
                case "leather":
                    drawing.DrawLine(detail, new Point(9, 11), new Point(12, 11));
                    drawing.DrawLine(detail, new Point(26, 14), new Point(30, 14));
                    break;
                default:
                    drawing.DrawLine(detail, new Point(26.5, 8.5), new Point(29, 8.5));
                    break;
            }
        }
    }
}
