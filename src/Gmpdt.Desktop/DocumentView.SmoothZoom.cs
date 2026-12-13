// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;

namespace PaintClone;

public sealed partial class DocumentView
{
    private DispatcherTimer zoomTimer;
    private long zoomStarted;
    private double zoomFrom, zoomTarget;
    private Point zoomAnchor, zoomImageAnchor;
    private bool smoothZoom;

    internal bool SmoothZoom
    {
        get => smoothZoom;
        set
        {
            smoothZoom = value;
            if (!value) StopZoomAnimation();
        }
    }

    internal event Action AnimatedZoomChanged;
    internal void StopZoomAnimation() => zoomTimer?.Stop();

    internal void ZoomAt(Point screen, double factor, bool allowAnimation)
    {
        if (!double.IsFinite(factor) || factor <= 0 || Document == null) return;
        if (!allowAnimation || !SmoothZoom || fitPending)
        {
            ZoomAt(screen, factor);
            return;
        }
        double basis = zoomTimer?.IsEnabled == true ? zoomTarget : Zoom;
        double next = Math.Clamp(basis * factor, 0.02, 64);
        if (Math.Abs(next - basis) < 1e-9) return;
        if (Math.Abs(next - Zoom) < 1e-9)
        {
            StopZoomAnimation();
            return;
        }

        if (zoomTimer == null)
        {
            zoomTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            zoomTimer.Tick += (_, _) => AdvanceZoomAnimation(Stopwatch.GetElapsedTime(zoomStarted).TotalMilliseconds / 125);
        }
        zoomFrom = Zoom;
        zoomTarget = next;
        zoomAnchor = screen;
        zoomImageAnchor = new Point((screen.X - PanX) / Zoom, (screen.Y - PanY) / Zoom);
        zoomStarted = Stopwatch.GetTimestamp();
        zoomTimer.Start();
    }

    internal void AdvanceZoomAnimation(double fraction)
    {
        if (zoomTimer?.IsEnabled != true) return;
        double t = Math.Clamp(fraction, 0d, 1d);
        double eased = 1 - Math.Pow(1 - t, 3);
        Zoom = t == 1 ? zoomTarget : zoomFrom * Math.Pow(zoomTarget / zoomFrom, eased);
        PanX = zoomAnchor.X - zoomImageAnchor.X * Zoom;
        PanY = zoomAnchor.Y - zoomImageAnchor.Y * Zoom;
        InvalidateVisual();
        if (t == 1) StopZoomAnimation();
        AnimatedZoomChanged?.Invoke();
    }
}
