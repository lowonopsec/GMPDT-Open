// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace PaintClone;

internal enum TimingAction { Set, Offset, Scale, Reverse, Interpolate }

public sealed partial class AnimationTimeline
{
    internal int FindArtwork(Guid id) => frames.FindIndex(frame => frame.ArtworkId == id);

    internal bool IsLinked(int index) => frames.Any(frame =>
        frame.ArtworkId == frames[index].ArtworkId && frame.Id != frames[index].Id);

    private Guid ReplacementArtwork(int index) => IsLinked(index) ? Guid.NewGuid() : frames[index].ArtworkId;

    internal bool MakeIndependent(int index)
    {
        CheckIndex(index);
        if (!IsLinked(index)) return false;
        frames[index] = frames[index] with { ArtworkId = Guid.NewGuid() };
        IsModified = true;
        return true;
    }

    private int[] OrderedIndices(int[] selected)
    {
        if (selected == null || selected.Length == 0 || selected.Length > Count)
            throw new InvalidOperationException("Select frames first.");
        int[] indices = selected.Order().ToArray();
        if (indices[0] < 0 || indices[^1] >= Count || indices.Distinct().Count() != indices.Length)
            throw new InvalidOperationException("The frame selection is no longer available.");
        return indices;
    }

    // Each exposure keeps its own image lifetime and hold. ArtworkId joins the
    // editable tabs and Cel is immutable until the next successful canvas sync.
    internal int RepeatRange(int[] selected, int copies, bool linked)
    {
        int[] indices = OrderedIndices(selected);
        int insertion = indices[^1] + 1;
        if (copies < 1 || copies > (MaxFrames - Count) / indices.Length)
            throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
        int count = copies * indices.Length;
        ValidateCanvas(frames[0].Image.Width, frames[0].Image.Height, Count + count);
        if (indices.Any(i => frames[i].Tween != null))
            throw new InvalidOperationException("Select ordinary cels to repeat. Duplicate frame makes a separate still from an effect clip.");
        long extra = indices.Sum(i => frames[i].Cel?.LongLength ?? 0) * copies;
        if (frames.Sum(f => f.Cel?.LongLength ?? 0) + extra > MaximumProjectBytes)
            throw new InvalidOperationException("The repeated cels exceed the project storage limit.");

        frames.EnsureCapacity(Count + count);
        var staged = new List<Frame>(count);
        try
        {
            for (int i = 0; i < count; i++)
            {
                var source = frames[indices[i % indices.Length]];
                var copy = NewFrame(Px.Clone(source.Image), source.Delay, source.Cel);
                staged.Add(linked ? copy with { ArtworkId = source.ArtworkId } : copy);
            }
        }
        catch
        {
            foreach (var copy in staged) copy.Image.Dispose();
            throw;
        }
        frames.InsertRange(insertion, staged);
        IsModified = true;
        return insertion;
    }

    private readonly record struct TimingChange(int Index, Guid Id, int Before, int After);
    private readonly List<TimingChange[]> timingHistory = new();
    private int timingCursor;

    internal bool EditTiming(int[] selected, TimingAction action, int value = 0, int end = 0, int step = 1)
    {
        if (step is < 1 or > MaxFrames) throw new ArgumentOutOfRangeException(nameof(step));
        var indices = OrderedIndices(selected).Where((_, i) => i % step == 0).ToArray();
        if (action is TimingAction.Reverse or TimingAction.Interpolate && indices.Length < 2)
            throw new InvalidOperationException("Choose at least two frames after applying the step.");
        if (action == TimingAction.Scale && value <= 0)
            throw new InvalidOperationException("Enter a positive percent.");
        var changes = new List<TimingChange>(indices.Length);
        for (int i = 0; i < indices.Length; i++)
        {
            var frame = frames[indices[i]];
            double duration = action switch
            {
                TimingAction.Set => value,
                TimingAction.Offset => (double)frame.Delay + value,
                TimingAction.Scale => frame.Delay * (double)value / 100,
                TimingAction.Reverse => frames[indices[indices.Length - i - 1]].Delay,
                TimingAction.Interpolate => value + ((double)end - value) * i / (indices.Length - 1),
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            int next = (int)Math.Clamp(Math.Round(duration, MidpointRounding.AwayFromZero), MinimumDelay, MaximumDelay);
            if (next != frame.Delay) changes.Add(new TimingChange(indices[i], frame.Id, frame.Delay, next));
        }
        if (changes.Count == 0) return false;
        var edit = changes.ToArray();
        timingHistory.RemoveRange(timingCursor, timingHistory.Count - timingCursor);
        timingHistory.Add(edit);
        if (timingHistory.Count > 60) timingHistory.RemoveAt(0);
        timingCursor = timingHistory.Count;
        ApplyTiming(edit, true);
        return true;
    }

    internal bool RestoreTiming(bool redo)
    {
        int at = redo ? timingCursor : timingCursor - 1;
        if (at < 0 || at >= timingHistory.Count) return false;
        var edit = timingHistory[at];
        if (edit.Any(change => change.Index >= Count || frames[change.Index].Id != change.Id ||
            frames[change.Index].Delay != (redo ? change.Before : change.After)))
        {
            timingHistory.Clear();
            timingCursor = 0;
            return false;
        }
        ApplyTiming(edit, redo);
        timingCursor += redo ? 1 : -1;
        return true;
    }

    private void ApplyTiming(TimingChange[] edit, bool forward)
    {
        foreach (var change in edit)
            frames[change.Index] = frames[change.Index] with { Delay = forward ? change.After : change.Before };
        IsModified = true;
    }
}
