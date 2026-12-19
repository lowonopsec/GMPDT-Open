// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EditingSequenceTests
{
    private static readonly EffectRecipe Invert = new(1, "Negative", [new("Invert Colors", [], true, 0)]);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SequenceUsesOneHistoryEntryAndLeavesFrozenPixelsAlone()
    {
        using var doc = new Document(32, 32, true);
        doc.AddLayer();
        doc.AddLayer();
        int history = doc.HI;
        var frozen = doc.Layers.Select(l => l.Frozen).ToArray();
        var sequence = new EditingSequence(1, "Fade", EditScope.Selected, [
            new(EditAction.InterpolateOpacity, 20, 80), new(EditAction.ReverseOpacity),
            new(EditAction.ScaleOpacity, 50), new(EditAction.ToggleVisibility),
            new(EditAction.AppendStack, Recipe: Invert)]);
        var loaded = EditingSequence.Read(new MemoryStream(sequence.Encode()));
        Assert.True(await LayerSequence.ApplyAsync(doc, doc.Layers.ToArray(), loaded, () => true, Token));
        Assert.Equal(history + 1, doc.HI);
        Assert.Equal(new[] { .4f, .25f, .1f }, doc.Layers.Select(l => l.Opacity));
        Assert.Equal(frozen, doc.Layers.Select(l => l.Frozen));
        Assert.All(doc.Layers, l => Assert.False(l.Visible));
        doc.Undo();
        Assert.All(doc.Layers, l => { Assert.True(l.Visible); Assert.Null(l.Settings.EffectStack); });
        doc.Redo();
        Assert.All(doc.Layers, l => Assert.Equal("Negative", l.Settings.EffectStack.Name));
    }

    [Fact]
    public async Task FilterUsesSoftMaskAndRechecksTargetBeforeCommitting()
    {
        using var doc = new Document(3, 1, true);
        doc.AddLayer();
        foreach (var layer in doc.Layers)
        {
            layer.Settings = layer.Settings with { AlphaLock = true };
            Px.Set(layer.Bmp, [0x7f000000, 0x7f000000, 0x7f000000]);
            layer.Dirty = true;
        }
        doc.Mask = [0, 128, 255];
        doc.Commit("Source", pixels: false);
        var sequence = new EditingSequence(1, "Filter", EditScope.Selected,
            [new(EditAction.Hide), new(EditAction.FilterSelection, Recipe: Invert)]);
        int history = doc.HI;
        int checks = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LayerSequence.ApplyAsync(doc, doc.Layers.ToArray(), sequence, () => ++checks < 3, Token));
        Assert.Equal(history, doc.HI);
        Assert.All(doc.Layers, l => Assert.True(l.Visible));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            LayerSequence.ApplyAsync(doc, doc.Layers.ToArray(), sequence, () => true, new CancellationToken(true)));
        Assert.True(await LayerSequence.ApplyAsync(doc, doc.Layers.ToArray(), sequence, () => true, Token));
        Assert.All(doc.Layers, l => Assert.Equal(new[] { 0x7f000000, Px.Lerp(0x7f000000, 0x7fffffff, 128), 0x7fffffff }, Px.Get(l.Bmp)));
        doc.Undo();
        Assert.All(doc.Layers, l => Assert.All(Px.Get(l.Bmp), p => Assert.Equal(0x7f000000, p)));
    }

    [Fact]
    public void MacroMapsMultipleParametersAndKeepsSeeds()
    {
        var control = new MacroControl("Texture", 25, [
            new(0, "Surface Blur", 0, 3, 7, false), new(0, "Surface Blur", 1, 40, 20, false)]);
        var step = new EditStep(EditAction.ReplaceStack, Recipe:
            new(1, "Finish", [new("Surface Blur", [7, 20], true, 123)]), Controls: [control]);
        var sequence = new EditingSequence(1, "Look", EditScope.Active, [step]);
        var result = EditingSequence.Read(new MemoryStream(sequence.Encode())).Steps[0].Resolve().Steps[0];
        Assert.Equal(new double[] { 4, 35 }, result.Values.ToArray());
        Assert.Equal(123, result.Seed);
        Assert.Throws<InvalidDataException>(() => (step with { Controls = [control, control] }).Resolve());
        var invalid = Encoding.UTF8.GetString(sequence.Encode()).Replace("Surface Blur", "Missing");
        Assert.Throws<InvalidDataException>(() => EditingSequence.Read(new MemoryStream(Encoding.UTF8.GetBytes(invalid))));
        Assert.Throws<InvalidDataException>(() => EditingSequence.Read(new MemoryStream(new byte[262145])));
    }

    [Fact]
    public async Task InvalidAppendCannotPartiallyApplyOrChangeHistory()
    {
        using var doc = new Document(2, 2, true);
        doc.AddLayer();
        doc.Active.Settings = doc.Active.Settings with { EffectStack = EffectRecipe.VhsCover };
        var sequence = new EditingSequence(1, "Too many", EditScope.Visible, [
            new(EditAction.Hide), new(EditAction.AppendStack, Recipe: EffectRecipe.VhsCover),
            new(EditAction.AppendStack, Recipe: EffectRecipe.VhsCover)]);
        int history = doc.HI;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LayerSequence.ApplyAsync(doc, [], sequence, () => true, Token));
        Assert.All(doc.Layers, l => Assert.True(l.Visible));
        Assert.Equal(history, doc.HI);
    }

    [Fact]
    public async Task RampChangesOnlyLinkedParametersAndRejectsMismatchedStacks()
    {
        using var doc = new Document(2, 2, true);
        doc.AddLayer();
        var template = new EffectRecipe(1, "Texture", [new("Surface Blur", [7, 20], true, 123)]);
        var step = new EditStep(EditAction.RampStack, 0, 100, template,
            [new("Finish", 50, [new(0, "Surface Blur", 0, 3, 9, false)])]);
        var sequence = new EditingSequence(1, "Ramp", EditScope.Selected, [step]);
        doc.Layers[0].Settings = new LayerSettings { EffectStack = template };
        var target = doc.Layers.ToArray();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LayerSequence.ApplyAsync(doc, target, sequence, () => true, Token));
        Assert.Same(template, target[0].Settings.EffectStack);
        target[1].Settings = new LayerSettings
        {
            EffectStack = new(1, "Keep", [new("Surface Blur", [6, 35], false, 99)])
        };
        Assert.True(await LayerSequence.ApplyAsync(doc, target, sequence, () => true, Token));
        Assert.Equal(3, target[0].Settings.EffectStack.Steps[0].Values[0]);
        var result = target[1].Settings.EffectStack.Steps[0];
        Assert.Equal(new double[] { 9, 35 }, result.Values.ToArray());
        Assert.False(result.Enabled);
        Assert.Equal(99, result.Seed);
        Assert.False(await LayerSequence.ApplyAsync(doc, target, sequence, () => true, Token));
    }
}
