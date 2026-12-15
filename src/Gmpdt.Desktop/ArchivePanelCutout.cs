// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PaintClone;

/// <summary>Ink stamps and torn-paper accents for the Ghost Archive panel chrome.</summary>
internal sealed class ArchivePanelCutout : Control
{
    public static readonly StyledProperty<string> PaperProperty =
        AvaloniaProperty.Register<ArchivePanelCutout, string>(nameof(Paper), "bone");

    public string Paper { get => GetValue(PaperProperty); set => SetValue(PaperProperty, value); }

    static ArchivePanelCutout() => AffectsRender<ArchivePanelCutout>(PaperProperty);

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 30 || h < 8) return;
        var tint = Color.Parse(Paper switch
        {
            "acid" => "#BCE778",
            "silver" => "#CCDACD",
            "moss" => "#A9CA94",
            _ => "#E1DDD0",
        });
        var ink = new SolidColorBrush(Color.Parse("#202921"));
        var toned = new SolidColorBrush(tint);
        var edge = new Pen(new SolidColorBrush(Color.Parse("#74856E")), 1);
        var scratch = new Pen(ink, 1);
        double left = 3, right = w - 5;
        var cut = new StreamGeometry();
        using (var g = cut.Open())
        {
            g.BeginFigure(new Point(left, 1), true);
            g.LineTo(new Point(right - 13, 1));
            g.LineTo(new Point(right - 9, 5));
            g.LineTo(new Point(right, 5));
            g.LineTo(new Point(right - 5, h - 2));
            g.LineTo(new Point(21, h - 2));
            g.LineTo(new Point(17, h - 5));
            g.LineTo(new Point(left, h - 5));
            g.EndFigure(true);
        }
        context.DrawGeometry(toned, edge, cut);
        // Keep all marks outside the caption, and make them registration marks;
        // no imitation status readouts or decorative words.
        if (w > 87)
        {
            for (int i = 0; i < 4; ++i)
            {
                double x = right - 10 - i * 4;
                context.DrawLine(scratch, new Point(x, 8), new Point(x - 5, h - 6));
            }
        }
        if (w > 144)
        {
            double x = right - 46;
            context.DrawLine(scratch, new Point(x - 4, h / 2), new Point(x + 4, h / 2));
            context.DrawLine(scratch, new Point(x, h / 2 - 4), new Point(x, h / 2 + 4));
        }
    }
}
