// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.Json.Serialization;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

internal enum EffectTweenEasing { Linear, SmoothStep }

internal sealed record EffectTweenKey(int Frame, double Value);

internal sealed record EffectTweenSettings(
    string Effect, double Start, double End, EffectTweenEasing Easing, int Count, int Delay,
    int ParameterIndex = 0, bool Plugin = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EffectTweenKey[] Keys = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Stepped = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Elapsed = false)
{
    internal const int Strength = -1;
    internal static Effect[] Catalog() => Fx.AllEffects.Where(effect => effect.Run != null)
        .DistinctBy(effect => effect.Key, StringComparer.OrdinalIgnoreCase)
        .OrderBy(effect => effect.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    internal static bool IsNumeric(Param p) => !p.Color && p.Choices == null &&
        double.IsFinite(p.Min) && double.IsFinite(p.Max) && double.IsFinite(p.Def) && p.Min < p.Max &&
        p.Min >= -1e15 && p.Max <= 1e15;

    internal Param Parameter(Effect effect) => ParameterIndex == Strength
        ? new Param { Name = "Effect strength (%)", Min = 0, Max = 100, Def = 100, Int = false }
        : ParameterIndex >= 0 && ParameterIndex < effect.Ps.Length && IsNumeric(effect.Ps[ParameterIndex])
            ? effect.Ps[ParameterIndex] : throw new InvalidDataException("The saved effect parameter is no longer available.");

    internal void ValidateSaved(bool allowUnavailablePlugin = false)
    {
        if (string.IsNullOrWhiteSpace(Effect) || Effect.Length > 512 ||
            !double.IsFinite(Start) || !double.IsFinite(End) || Math.Abs(Start) > 1e15 || Math.Abs(End) > 1e15 ||
            ParameterIndex < Strength || ParameterIndex > 512 || (Plugin && !PluginHost.IsEffectKey(Effect)) ||
            !Enum.IsDefined(Easing) || Count is < 2 or > AnimationTimeline.MaxFrames ||
            Delay is < AnimationTimeline.MinimumDelay or > AnimationTimeline.MaximumDelay)
            throw new InvalidDataException("Invalid effect keyframes, frame count, or duration.");
        ValidateKeys(null);
        if (allowUnavailablePlugin && Plugin)
        {
            // Projects retain rendered frames and a recipe even on computers without the
            // approved plug-in. Loading a project never enables or runs a plug-in.
            if (ParameterIndex == Strength && (Start < 0 || Start > 100 || End < 0 || End > 100))
                throw new InvalidDataException("Invalid saved effect strength.");
            return;
        }
        Validate();
    }

    internal Effect Validate()
    {
        var effect = Fx.FindEffect(Effect);
        if (effect == null || Plugin != (effect.PluginEffectId != null))
            throw new InvalidDataException(Plugin
                ? "The effect plug-in isn't enabled or installed. The rendered frames can still be used and exported."
                : "The animated effect is not available.");
        var parameter = Parameter(effect);
        if (!Fx.IsValidParameter(parameter, Start) || !Fx.IsValidParameter(parameter, End) ||
            !Enum.IsDefined(Easing) || Count is < 2 or > AnimationTimeline.MaxFrames ||
            Delay is < AnimationTimeline.MinimumDelay or > AnimationTimeline.MaximumDelay)
            throw new InvalidDataException("Invalid effect keyframes, frame count, or duration.");
        ValidateKeys(parameter);
        return effect;
    }

    private void ValidateKeys(Param parameter)
    {
        if (Keys == null) return;
        int previous = 0;
        foreach (var key in Keys)
        {
            if (key == null || key.Frame <= previous || key.Frame >= Count - 1 ||
                !double.IsFinite(key.Value) || Math.Abs(key.Value) > 1e15 ||
                ParameterIndex == Strength && (key.Value < 0 || key.Value > 100) ||
                parameter != null && !Fx.IsValidParameter(parameter, key.Value))
                throw new InvalidDataException("Keyframes must be distinct, ordered, inside the clip and within the parameter range.");
            previous = key.Frame;
        }
    }

    internal double ValueAt(double t, bool integer, int[] holds = null)
    {
        t = Math.Clamp(t, 0, 1);
        int first = 0, last = Count - 1;
        double from = Start, to = End;
        if (Keys != null || Stepped || (Elapsed && holds != null))
        {
            double position = t * last;
            // Frame coordinates reconstructed from normalized scrub positions must
            // land exactly on their keys, especially for discontinuous holds.
            if (Math.Abs(position - Math.Round(position)) < 1e-9) position = Math.Round(position);
            foreach (var key in Keys ?? Array.Empty<EffectTweenKey>())
            {
                if (position < key.Frame) { last = key.Frame; to = key.Value; break; }
                first = key.Frame;
                from = key.Value;
            }
            if (Stepped) t = position == last ? 1 : 0;
            else if (Elapsed && holds != null)
            {
                // An exposure starts at the sum of the preceding holds. Exclude
                // the last hold so the destination key always reaches its value.
                double duration = 0, elapsed = 0;
                for (int i = first; i < last; i++)
                {
                    duration += holds[i];
                    elapsed += holds[i] * Math.Clamp(position - i, 0, 1);
                }
                t = elapsed / duration;
            }
            else t = (position - first) / (last - first);
        }
        if (Easing == EffectTweenEasing.SmoothStep) t = t * t * (3 - 2 * t);
        double value = (1 - t) * from + t * to;
        return integer ? Math.Round(value, MidpointRounding.AwayFromZero) : value;
    }
}

internal sealed record EffectTweenSource(int[] Pixels, int Width, int Height, byte[] OriginalPng = null)
{
    internal static EffectTweenSource Capture(SD.Bitmap input) =>
        new(Px.Get(input), input.Width, input.Height);

    internal static EffectTweenSource Restore(byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false);
        using var source = NativeProjectFile.DecodePng(stream);
        return new EffectTweenSource(Px.Get(source), source.Width, source.Height, png);
    }

    internal byte[] Encode()
    {
        if (OriginalPng != null) return OriginalPng;
        using var bitmap = Px.Make(Width, Height);
        Px.Set(bitmap, Pixels);
        using var stream = new MemoryStream();
        bitmap.Save(stream, SDI.ImageFormat.Png);
        return stream.ToArray();
    }

    internal SD.Bitmap Render(EffectTweenSettings settings, Effect effect, double position, CancellationToken token, int[] holds = null)
    {
        var parameters = effect.Ps.Select(p => p.Def).ToArray();
        bool fade = settings.ParameterIndex == EffectTweenSettings.Strength;
        double value = settings.ValueAt(position, !fade && effect.Ps[settings.ParameterIndex].Int, holds);
        if (!fade) parameters[settings.ParameterIndex] = value;
        int mix = fade ? (int)Math.Round(value * 255 / 100) : 255;
        // Never pass the retained source to an effect that might use it as scratch.
        int[] result = mix == 0 ? Pixels : Fx.RenderEffect(effect, (int[])Pixels.Clone(), Width, Height, parameters, null, token);
        token.ThrowIfCancellationRequested();
        if (mix is > 0 and < 255)
            for (int i = 0; i < result.Length; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                result[i] = Px.Lerp(Pixels[i], result[i], mix);
            }
        var frame = Px.Make(Width, Height);
        try { Px.Set(frame, result); return frame; }
        catch { frame.Dispose(); throw; }
    }
}

internal sealed record EffectTweenSegment(EffectTweenSettings Settings, byte[] SourcePng);

public sealed partial class AnimationTimeline
{
    internal const int MaximumTweenSourceBytes = 72 * 1024 * 1024;

    private void DetachTween(EffectTweenSegment segment)
    {
        if (segment == null) return;
        for (int i = 0; i < Count; i++)
            if (ReferenceEquals(frames[i].Tween, segment))
                frames[i] = frames[i] with { Tween = null, TweenIndex = 0 };
    }

    internal static AnimationTimeline RenderTween(
        EffectTweenSource source, EffectTweenSettings settings, CancellationToken token, int[] holds = null)
    {
        var effect = settings.Validate();
        if (holds != null && (holds.Length != settings.Count || holds.Any(d => d is < MinimumDelay or > MaximumDelay)))
            throw new InvalidDataException("The frame durations do not match the keyframes.");
        ValidateCanvas(source.Width, source.Height, settings.Count);
        token.ThrowIfCancellationRequested();
        byte[] png = source.Encode();
        if (png.Length > MaximumTweenSourceBytes) throw new InvalidOperationException("The effect animation source is too large.");
        var tween = new EffectTweenSegment(settings, png);
        var staged = new AnimationTimeline();
        try
        {
            for (int index = 0; index < settings.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                double position = index / (double)(settings.Count - 1);
                var frame = source.Render(settings, effect, position, token, holds);
                staged.frames.Add(NewFrame(frame, holds?[index] ?? settings.Delay) with { Tween = tween, TweenIndex = index });
            }
            return staged;
        }
        catch
        {
            staged.Dispose();
            throw;
        }
    }

    internal (int Start, EffectTweenSegment Segment)? EditableTweenAt(int index)
    {
        if (index < 0 || index >= Count) return null;
        var frame = frames[index];
        if (frame.Tween is not { } segment) return null;
        int start = index - frame.TweenIndex;
        if (start < 0 || start + segment.Settings.Count > Count) return null;
        for (int i = 0; i < segment.Settings.Count; i++)
        {
            if (!ReferenceEquals(frames[start + i].Tween, segment) || frames[start + i].TweenIndex != i)
                return null;
        }
        return (start, segment);
    }

    internal int MaximumTweenFrames(int width, int height, int replacing = 0)
    {
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new InvalidOperationException($"Timeline frames are limited to {MaxSide} pixels per side.");
        if (Count > 0 && frames[0].Image.Size != new SD.Size(width, height))
            throw new InvalidOperationException("The source must match the current timeline canvas size.");
        return Math.Max(0, (int)Math.Min(MaxFrames, MaximumPixels / ((long)width * height)) - Count + replacing);
    }

    internal int CommitTween(AnimationTimeline staged, EffectTweenSegment replacing, bool keepFrameDurations = false)
    {
        ArgumentNullException.ThrowIfNull(staged);
        if (staged.Count < 2 || staged.EditableTweenAt(0) is null)
            throw new ArgumentException("The generated keyframes are incomplete.", nameof(staged));
        int start = Count;
        int removing = 0;
        if (replacing != null)
        {
            start = frames.FindIndex(frame => ReferenceEquals(frame.Tween, replacing));
            var editable = EditableTweenAt(start);
            if (!editable.HasValue || editable.Value.Start != start ||
                !ReferenceEquals(editable.Value.Segment, replacing))
                throw new InvalidOperationException("These keyframes no longer form an editable range.");
            removing = replacing.Settings.Count;
        }

        var size = staged.frames[0].Image.Size;
        if (staged.Count > MaximumTweenFrames(size.Width, size.Height, removing))
            throw new InvalidOperationException("Not enough timeline space for these frames.");
        long sources = staged.frames[0].Tween.SourcePng.Length;
        for (int i = 0; i < Count; i++)
            if ((i < start || i >= start + removing) && frames[i].TweenIndex == 0 &&
                EditableTweenAt(i) is { } existing)
                sources += existing.Segment.SourcePng.Length;
        if (sources > MaximumCelBytes)
            throw new InvalidOperationException("The project contains too much effect animation source data.");

        if (keepFrameDurations && (replacing == null || removing != staged.Count))
            throw new InvalidOperationException("Keeping individual durations requires the same number of frames.");

        frames.EnsureCapacity(Count - removing + staged.Count);
        // Individual holds belong to the frames, not to the tween's nominal generation setting.
        if (keepFrameDurations)
            for (int i = 0; i < removing; i++)
                staged.frames[i] = staged.frames[i] with { Delay = frames[start + i].Delay };
        for (int i = 0; i < removing; i++) frames[start + i].Image.Dispose();
        frames.RemoveRange(start, removing);
        frames.InsertRange(start, staged.frames);
        staged.frames.Clear();
        IsModified = true;
        return start;
    }
}
