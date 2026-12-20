// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

internal enum EditScope { Active, Selected, Visible }
internal enum EditAction
{
    SetOpacity, OffsetOpacity, ScaleOpacity, ReverseOpacity, InterpolateOpacity,
    Show, Hide, ToggleVisibility, ReplaceStack, AppendStack, FilterSelection, AdjustStack, RampStack
}

// A binding addresses a specific occurrence, including when a recipe uses one effect twice.
internal sealed record EffectBinding(int Step, string Effect, int Parameter, double Low, double High, bool Smooth)
{
    internal EffectRecipe Apply(EffectRecipe recipe, double percent)
    {
        if ((uint)Step >= recipe.Steps.Length || recipe.Steps[Step].Effect != Effect)
            throw new InvalidDataException("A mapped effect has changed.");
        var step = recipe.Steps[Step];
        if ((uint)Parameter >= step.Values.Length) throw new InvalidDataException("Unknown effect parameter.");
        var p = step.Resolve().Ps[Parameter];
        if (p.Color || p.Choices != null || !Fx.IsValidParameter(p, Low) || !Fx.IsValidParameter(p, High))
            throw new InvalidDataException("Choose numeric endpoints within the parameter range.");
        double t = percent / 100;
        if (Smooth) t = t * t * (3 - 2 * t);
        var value = Math.Clamp((1 - t) * Low + t * High, p.Min, p.Max);
        if (p.Int) value = Math.Round(value, MidpointRounding.AwayFromZero);
        var updated = step with { Values = step.Values.SetItem(Parameter, value) };
        return recipe with { Steps = recipe.Steps.SetItem(Step, updated) };
    }
}

internal sealed record MacroControl(string Name, double Percent, ImmutableArray<EffectBinding> Targets);
internal sealed record EditStep(EditAction Action, double Value = 0, double End = 100,
    EffectRecipe Recipe = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<MacroControl> Controls = default)
{
    internal EffectRecipe Resolve()
    {
        if (!Enum.IsDefined(Action) || !double.IsFinite(Value) || !double.IsFinite(End) ||
            Math.Abs(Value) > 10000 || Math.Abs(End) > 10000)
            throw new InvalidDataException("Invalid operation or numeric value.");
        if (Action < EditAction.ReplaceStack)
        {
            if (Recipe != null || !Controls.IsDefaultOrEmpty) throw new InvalidDataException("Unexpected effects.");
            return null;
        }
        if (Recipe?.IsValid() != true || (!Controls.IsDefault && Controls.Length > 8))
            throw new InvalidDataException("Choose a supported effect stack and up to eight controls.");
        if (Action is EditAction.AdjustStack or EditAction.RampStack && Controls.IsDefaultOrEmpty)
            throw new InvalidDataException("Link at least one parameter in Map controls.");
        if (Action == EditAction.RampStack && (Value is < 0 or > 100 || End is < 0 or > 100))
            throw new InvalidDataException("Enter start and end percentages from 0 to 100.");
        var recipe = Recipe;
        var used = new HashSet<(int, int)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Controls.IsDefault)
            foreach (var control in Controls)
            {
                if (control == null || !EditingSequence.ValidName(control.Name) || !names.Add(control.Name) ||
                    !double.IsFinite(control.Percent) || control.Percent is < 0 or > 100 ||
                    control.Targets.IsDefaultOrEmpty || control.Targets.Length > 64)
                    throw new InvalidDataException("Each named control needs targets and a value between 0 and 100.");
                foreach (var binding in control.Targets)
                {
                    if (binding == null || !used.Add((binding.Step, binding.Parameter)))
                        throw new InvalidDataException("Only one control can drive each parameter.");
                    recipe = binding.Apply(recipe, control.Percent);
                }
            }
        return recipe;
    }
}

internal sealed record EditingSequence(int Version, string Name, EditScope Scope, ImmutableArray<EditStep> Steps)
{
    internal const int MaxSteps = 32;
    private const int MaxBytes = 256 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        MaxDepth = 16, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) &&
        name.Length <= 80 && !name.Any(char.IsControl);

    internal EffectRecipe[] Validate()
    {
        if (Version != 1 || !ValidName(Name) || !Enum.IsDefined(Scope) ||
            Steps.IsDefaultOrEmpty || Steps.Length > MaxSteps || Steps.Any(s => s == null))
            throw new InvalidDataException("Use a name and between 1 and 32 editing steps in a version 1 sequence.");
        return Steps.Select(s => s.Resolve()).ToArray();
    }

    internal byte[] Encode()
    {
        Validate();
        var data = JsonSerializer.SerializeToUtf8Bytes(this, Format);
        if (data.Length > MaxBytes) throw new InvalidDataException("Sequence exceeds 256 KiB.");
        return data;
    }

    internal static EditingSequence Read(Stream stream)
    {
        var data = new byte[MaxBytes + 1];
        int count = stream.ReadAtLeast(data, data.Length, false);
        if (count > MaxBytes) throw new InvalidDataException("Sequence exceeds 256 KiB.");
        try
        {
            var sequence = JsonSerializer.Deserialize<EditingSequence>(data.AsSpan(0, count), Format)
                ?? throw new InvalidDataException("Empty sequence.");
            sequence.Validate();
            return sequence;
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid editing sequence.", ex); }
    }
}

// Run all preflight checks before rendering. Only immutable data and private pixel buffers
// cross the worker boundary. A changed selection or history entry invalidates the entire result.
internal static class LayerSequence
{
    private const long MaxPixels = 24L * 1024 * 1024;

    internal static Layer[] Targets(Document document, EditScope scope, Layer[] selected) => scope switch
    {
        EditScope.Active => [document.Active],
        EditScope.Selected => selected,
        EditScope.Visible => document.Layers.Where(l => l.Visible).ToArray(),
        _ => throw new InvalidOperationException("Unknown layer scope.")
    };

    internal static async Task<bool> ApplyAsync(Document document, Layer[] selected, EditingSequence sequence,
        Func<bool> current, CancellationToken token, IProgress<int> progress = null)
    {
        var recipes = sequence.Validate();
        var layers = Targets(document, sequence.Scope, selected);
        if (layers.Length == 0 || layers.Distinct().Count() != layers.Length ||
            layers.Any(l => !document.Layers.Contains(l)))
            throw new InvalidOperationException("Select layers in the current document.");
        var mask = document.Mask;
        var snapshot = document.Hist[document.HI];
        var width = document.W;
        var height = document.H;
        var settings = layers.Select(l => l.Settings).ToArray();
        var opacity = layers.Select(l => l.Opacity).ToArray();
        var visibility = layers.Select(l => l.Visible).ToArray();
        var filters = new List<EffectRecipe>();
        for (int index = 0; index < sequence.Steps.Length; index++)
        {
            var step = sequence.Steps[index];
            if (step.Action == EditAction.FilterSelection)
            {
                if (mask == null || mask.Length != (long)width * height)
                    throw new InvalidOperationException("Select pixels to filter first.");
                if ((long)width * height * layers.Length > MaxPixels)
                    throw new InvalidOperationException("Select fewer layers or use a smaller canvas.");
                if (layers.Any(l => l.Ink != null || l.HasClippedCoverage || l.Settings.Adjustment != null ||
                    l.Settings.Text != null || l.Settings.Shape != null || l.Settings.VectorInk != null ||
                    l.Settings.ComicPanels != null))
                    throw new InvalidOperationException("Filtering selected pixels requires ordinary raster layers.");
                filters.Add(recipes[index]);
                continue;
            }
            if (step.Action == EditAction.ReverseOpacity) { Array.Reverse(opacity); continue; }
            for (int i = 0; i < layers.Length; i++)
            {
                double value = step.Value;
                switch (step.Action)
                {
                    case EditAction.Show: visibility[i] = true; continue;
                    case EditAction.Hide: visibility[i] = false; continue;
                    case EditAction.ToggleVisibility: visibility[i] = !visibility[i]; continue;
                    case EditAction.AdjustStack:
                    case EditAction.RampStack:
                        var live = settings[i].EffectStack;
                        if (live?.IsValid() != true)
                            throw new InvalidOperationException("Each layer needs a compatible live effect stack.");
                        foreach (var control in step.Controls)
                        {
                            double amount = step.Action == EditAction.AdjustStack ? control.Percent :
                                value + (step.End - value) * i / Math.Max(1, layers.Length - 1);
                            foreach (var target in control.Targets)
                                live = target.Apply(live, amount);
                        }
                        settings[i] = settings[i] with { EffectStack = live };
                        continue;
                    case EditAction.AppendStack:
                    case EditAction.ReplaceStack:
                        if (settings[i].Adjustment != null || layers[i].HasClippedCoverage)
                            throw new InvalidOperationException("This layer cannot carry an effect stack.");
                        var recipe = recipes[index];
                        if (step.Action == EditAction.AppendStack)
                        {
                            var before = settings[i].EffectStack?.Steps ??
                                (settings[i].LayerEffect is { } fx ? [LayerEffectStep.FromAdjustment(fx, 0)] : []);
                            recipe = recipe with { Steps = before.AddRange(recipe.Steps) };
                            if (!recipe.IsValid()) throw new InvalidOperationException("Appending requires at most eight supported effects.");
                        }
                        settings[i] = settings[i] with { LayerEffect = null, EffectStack = recipe };
                        continue;
                    case EditAction.OffsetOpacity: value += opacity[i] * 100; break;
                    case EditAction.ScaleOpacity: value *= opacity[i]; break;
                    case EditAction.InterpolateOpacity:
                        value += (step.End - value) * i / Math.Max(1, layers.Length - 1);
                        break;
                }
                opacity[i] = (float)Math.Clamp(value / 100, 0, 1);
            }
        }

        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (!current() || document.HI < 0 || !ReferenceEquals(document.Hist[document.HI], snapshot) ||
                document.Mask != mask || document.W != width || document.H != height ||
                layers.Any(l => !document.Layers.Contains(l)))
                throw new InvalidOperationException("The editing target changed. No changes applied.");
        }

        var replacements = new System.Drawing.Bitmap[layers.Length];
        try
        {
            if (filters.Count > 0)
                for (int i = 0; i < layers.Length; i++)
                {
                    Check();
                    var pixels = Px.Get(layers[i].Bmp);
                    bool preserveAlpha = settings[i].AlphaLock;
                    var output = await Task.Run(() =>
                    {
                        var source = pixels;
                        foreach (var filter in filters)
                        {
                            var result = filter.RenderBackground(source, width, height, token);
                            for (int j = 0; j < result.Length; j++)
                            {
                                if ((j & 4095) == 0) token.ThrowIfCancellationRequested();
                                if (mask[j] != 255) result[j] = Px.Lerp(source[j], result[j], mask[j]);
                                if (preserveAlpha) result[j] = Px.WithOriginalAlpha(source[j], result[j]);
                            }
                            source = result;
                        }
                        return source;
                    }, token);
                    if (!output.AsSpan().SequenceEqual(pixels))
                    {
                        replacements[i] = Px.Make(width, height);
                        Px.Set(replacements[i], output);
                    }
                    progress?.Report((i + 1) * 100 / layers.Length);
                }
            Check();
            bool changed = false;
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                // ImmutableArray equality uses storage identity. Do not add undo entries for a
                // repeated mapped edit that resolves to the same concrete parameters.
                if (layer.Settings.EffectStack is { } previous && settings[i].EffectStack is { } updated &&
                    previous.Name == updated.Name && previous.Steps.Length == updated.Steps.Length &&
                    previous.Steps.Zip(updated.Steps).All(pair => pair.First.SameSettings(pair.Second)))
                    settings[i] = layer.Settings;
                changed |= layer.Visible != visibility[i] || layer.Opacity != opacity[i] || layer.Settings != settings[i];
            }
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                layer.Visible = visibility[i];
                layer.Opacity = opacity[i];
                layer.Settings = settings[i];
                if (replacements[i] == null) continue;
                layer.Bmp.Dispose();
                layer.Bmp = replacements[i];
                replacements[i] = null;
                layer.Dirty = changed = true;
            }
            if (changed) document.Commit(sequence.Name, pixels: false, keepText: true);
            return changed;
        }
        finally { foreach (var bmp in replacements) bmp?.Dispose(); }
    }
}
