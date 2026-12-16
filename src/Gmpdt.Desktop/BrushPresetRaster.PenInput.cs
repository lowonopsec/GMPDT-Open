// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using SD = System.Drawing;

namespace PaintClone;

// A default orientation leaves both pressure and the preset angle untouched.
internal readonly record struct PenOrientation(float WidthGain, float Rotation)
{
    internal static PenOrientation From(PenPressureSettings settings, double xTilt, double yTilt, double twist)
    {
        double tilt = Math.Sqrt(xTilt * xTilt + yTilt * yTilt);
        return new(settings.TiltWidth && double.IsFinite(tilt) ? (float)Math.Clamp(tilt / 90, 0, 1) : 0,
            settings.RotateTip && double.IsFinite(twist) ? (float)(twist % 360) : 0);
    }
}

internal sealed partial class BrushPresetRaster
{
    private PenOrientation priorPose, pose;
    private float segmentStart, inverseLength;
    private readonly float postCorrection;

    private void BeginOrientation(SD.PointF point, PenOrientation next)
    {
        priorPose = started ? pose : next;
        pose = next;
        if (priorPose == pose) return;
        segmentStart = traveled;
        float length = Distance(last, point);
        inverseLength = length > .0001f ? 1 / length : 0;
    }

    private float SegmentPosition(float distance) =>
        inverseLength == 0 ? 1 : Math.Clamp((distance - segmentStart) * inverseLength, 0f, 1f);

    private float TiltGain(float distance) => priorPose.WidthGain == pose.WidthGain ? pose.WidthGain
        : priorPose.WidthGain + (pose.WidthGain - priorPose.WidthGain) * SegmentPosition(distance);

    private float TipRotation(float distance) => priorPose.Rotation == pose.Rotation ? pose.Rotation
        : priorPose.Rotation + MathF.IEEERemainder(pose.Rotation - priorPose.Rotation, 360) * SegmentPosition(distance);

    private static float Distance(SD.PointF a, SD.PointF b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    // Move interior samples toward the chord between their neighbors. Weight by
    // distance so a pause or slow input doesn't move a straight line. Bound each
    // adjustment to keep sparse curves close to the artist's original gesture.
    private float CorrectPath(List<StrokeReplaySample> samples)
    {
        var previous = samples[0];
        for (int i = 1; i + 1 < samples.Count; i++)
        {
            var current = samples[i];
            var next = samples[i + 1];
            if (previous.DwellMilliseconds == 0 && current.DwellMilliseconds == 0 && next.DwellMilliseconds == 0)
            {
                var a = previous.Point;
                var p = current.Point;
                var b = next.Point;
                float left = Distance(a, p), right = Distance(p, b);
                if (left > .001f && right > .001f)
                {
                    float t = left / (left + right);
                    float dx = a.X + (b.X - a.X) * t - p.X, dy = a.Y + (b.Y - a.Y) * t - p.Y;
                    float weight = postCorrection * Math.Min(.5f, 6 / Math.Max(.001f, MathF.Sqrt(dx * dx + dy * dy)));
                    samples[i] = current with { Point = new SD.PointF(p.X + weight * dx, p.Y + weight * dy) };
                }
            }
            previous = current;
        }

        float length = 0;
        var lastPoint = samples[0].Point;
        foreach (var sample in samples)
        {
            if (sample.DwellMilliseconds > 0) continue;
            length += Distance(lastPoint, sample.Point);
            lastPoint = sample.Point;
        }
        return length;
    }
}
