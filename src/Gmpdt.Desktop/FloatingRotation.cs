// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using Avalonia;
using SD = System.Drawing;

namespace PaintClone;

/// <summary>Image-space geometry shared by selection and placement drafts.</summary>
internal static class FloatingRotation
{
    internal static SD.PointF Center(SD.RectangleF bounds) =>
        new(bounds.Left + bounds.Width * .5f, bounds.Top + bounds.Height * .5f);

    internal static SD.PointF Vector(SD.PointF p, double angle)
    {
        if (angle == 0) return p;
        (double sin, double cos) = Math.SinCos(angle);
        return new((float)(p.X * cos - p.Y * sin), (float)(p.X * sin + p.Y * cos));
    }

    internal static SD.PointF Around(SD.PointF p, SD.PointF center, double angle)
    {
        var offset = Vector(new SD.PointF(p.X - center.X, p.Y - center.Y), angle);
        return new(center.X + offset.X, center.Y + offset.Y);
    }

    internal static SD.PointF[] Corners(SD.RectangleF bounds, double angle, bool flipX = false, bool flipY = false)
    {
        float l = flipX ? bounds.Right : bounds.Left, r = flipX ? bounds.Left : bounds.Right;
        float t = flipY ? bounds.Bottom : bounds.Top, b = flipY ? bounds.Top : bounds.Bottom;
        var center = Center(bounds);
        return new[] { Around(new(l,t), center, angle), Around(new(r,t), center, angle),
            Around(new(r,b), center, angle), Around(new(l,b), center, angle) };
    }

    internal static SD.PointF Handle(SD.RectangleF bounds, double angle, double zoom) =>
        Around(new SD.PointF(bounds.Right + (float)(15 / zoom), bounds.Top - (float)(15 / zoom)),
            Center(bounds), angle);

    internal static double PointerAngle(SD.PointF point, SD.RectangleF bounds)
    {
        var center = Center(bounds);
        return Math.Atan2(point.Y - center.Y, point.X - center.X);
    }

    internal static double Angle(double initial, double initialPointer, double pointer, bool snap)
    {
        double angle = initial + pointer - initialPointer;
        if (snap) angle = Math.Round(angle / (Math.PI / 12)) * (Math.PI / 12);
        angle = Math.IEEERemainder(angle, Math.Tau);
        return Math.Abs(angle) < 1e-8 ? 0 : angle;
    }

    internal static Matrix MatrixAt(SD.RectangleF bounds, double angle)
    {
        if (angle == 0) return Matrix.Identity;
        var center = Center(bounds);
        return Matrix.CreateTranslation(-center.X, -center.Y)
            * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(center.X, center.Y);
    }

    internal static SD.RectangleF Extent(SD.RectangleF bounds, double angle)
    {
        if (angle == 0) return bounds;
        var c = Corners(bounds, angle);
        float l = c[0].X, r = l, t = c[0].Y, b = t;
        for (int i = 1; i < 4; i++)
        {
            l = Math.Min(l, c[i].X); r = Math.Max(r, c[i].X);
            t = Math.Min(t, c[i].Y); b = Math.Max(b, c[i].Y);
        }
        return SD.RectangleF.FromLTRB(l,t,r,b);
    }

    internal static SD.RectangleF Resize(SD.PointF anchor, float dx, float dy, double angle)
    {
        if (angle == 0) return new(Math.Min(anchor.X, anchor.X + dx), Math.Min(anchor.Y, anchor.Y + dy),
            Math.Max(1, Math.Abs(dx)), Math.Max(1, Math.Abs(dy)));
        var midpoint = Vector(new SD.PointF(dx * .5f, dy * .5f), angle);
        float width = Math.Max(1, Math.Abs(dx)), height = Math.Max(1, Math.Abs(dy));
        return new(anchor.X + midpoint.X - width * .5f, anchor.Y + midpoint.Y - height * .5f, width, height);
    }

    internal static bool Hits(SD.PointF at, SD.PointF handle, float radius) =>
        Math.Abs(at.X - handle.X) <= radius && Math.Abs(at.Y - handle.Y) <= radius;

    internal static bool GridAligned(SD.PointF origin, double angle) =>
        Math.Abs(angle / (Math.PI / 2) - Math.Round(angle / (Math.PI / 2))) < 1e-7 &&
        Math.Abs(origin.X - MathF.Round(origin.X)) < 1e-5f &&
        Math.Abs(origin.Y - MathF.Round(origin.Y)) < 1e-5f;
}
