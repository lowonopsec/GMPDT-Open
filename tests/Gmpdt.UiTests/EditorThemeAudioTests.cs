// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class EditorThemeAudioTests
{
    private static byte[] BuiltInWave()
    {
        using var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("Gmpdt.Sound.Tool.wav")!;
        using var stream = new MemoryStream();
        resource.CopyTo(stream);
        return stream.ToArray();
    }

    [Fact]
    public void DecodesExistingStockClipAndAppliesGainWithoutMutatingOriginal()
    {
        var decoded = EditorThemeAudioClip.FromWave(BuiltInWave(), 0);
        Assert.InRange(decoded.Samples.Length, 2, EditorThemeAudioClip.BytesPerSecond);
        Assert.Equal(EditorThemeAudioClip.MinCooldownMs, decoded.CooldownMs);
        Assert.Same(decoded, decoded.WithVolume(1));
        var reduced = decoded.WithVolume(0.5);
        Assert.Equal(decoded.Samples.Length, reduced.Samples.Length);
        var silence = decoded.WithVolume(0);
        Assert.All(silence.Samples.ToArray(), b => Assert.Equal(0, b));
        for (int i = 0; i < decoded.Samples.Length; i += 2)
        {
            short before = BinaryPrimitives.ReadInt16LittleEndian(decoded.Samples.Span[i..]);
            Assert.Equal((short)Math.Round(before * 0.5), BinaryPrimitives.ReadInt16LittleEndian(reduced.Samples.Span[i..]));
        }
    }

    [Fact]
    public void RejectsTruncatedAndMislabeledWaves()
    {
        var original = BuiltInWave();
        Assert.Throws<InvalidDataException>(() => EditorThemeAudioClip.FromWave(original[..^1], 100));
        var wrongFormat = original.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(wrongFormat.AsSpan(22), 2); // stereo
        Assert.Throws<InvalidDataException>(() => EditorThemeAudioClip.FromWave(wrongFormat, 100));
        var oversized = original.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(oversized.AsSpan(16), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => EditorThemeAudioClip.FromWave(oversized, 100));
        Assert.Throws<InvalidDataException>(() => EditorThemeAudioClip.FromWave(original, EditorThemeAudioClip.MaxCooldownMs + 1));
    }

    [Fact]
    public void ReadsBoundedPaddedJunkChunkInsteadOfAssumingFortyFourByteHeader()
    {
        var original = BuiltInWave();
        byte[] withJunk = new byte[original.Length + 10];
        original.AsSpan(0, 12).CopyTo(withJunk);
        "JUNK"u8.CopyTo(withJunk.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(withJunk.AsSpan(16), 1);
        original.AsSpan(12).CopyTo(withJunk.AsSpan(22));
        BinaryPrimitives.WriteUInt32LittleEndian(withJunk.AsSpan(4), (uint)withJunk.Length - 8);
        Assert.Equal(EditorThemeAudioClip.FromWave(original, 100).Samples.ToArray(),
            EditorThemeAudioClip.FromWave(withJunk, 100).Samples.ToArray());
    }

    [Theory]
    [InlineData("navigation", true)]
    [InlineData("confirmation", true)]
    [InlineData("cancellation", true)]
    [InlineData("dialogTransition", true)]
    [InlineData("error", true)]
    [InlineData("hover", false)]
    [InlineData("pointerMoved", false)]
    [InlineData("sliderDragging", false)]
    public void OnlyDiscreteSoundEventsCanBeConfigured(string name, bool expected) =>
        Assert.Equal(expected, EditorThemeAudioClip.TryParseEvent(name, out _));

    [Fact]
    public async Task GlobalOptInAndThemeMuteWinOverMappings()
    {
        var clip = EditorThemeAudioClip.FromWave(BuiltInWave(), 100);
        var clips = new Dictionary<EditorThemeSoundEvent, EditorThemeAudioClip> { [EditorThemeSoundEvent.Error] = clip };
        var session = new EditorThemeAudioSession(clips, true, 1, () => clip);
        Assert.False(session.TryReserve(false, EditorThemeSoundEvent.Error, 10, out _));
        Assert.True(session.TryReserve(true, EditorThemeSoundEvent.Error, 10, out var played));
        Assert.Same(clip, played);
        session.Release();
        Assert.False(session.TryReserve(true, EditorThemeSoundEvent.Error, 109, out _));
        Assert.True(session.TryReserve(true, EditorThemeSoundEvent.Error, 110, out _));
        session.Release();
        await session.RetireAsync();

        foreach (var muted in new[]
        {
            new EditorThemeAudioSession(clips, false, 1, () => clip),
            new EditorThemeAudioSession(clips, true, 0, () => clip),
        })
        {
            Assert.False(muted.TryReserve(true, EditorThemeSoundEvent.Error, 110, out _));
            Assert.False(muted.TryReserve(true, EditorThemeSoundEvent.Navigation, 110, out _));
            await muted.RetireAsync();
        }
    }

    [Fact]
    public async Task RetiringThemeCancelsPlaybackAndRestoresOnlyStockFallback()
    {
        var clip = EditorThemeAudioClip.FromWave(BuiltInWave(), 120);
        var clips = new Dictionary<EditorThemeSoundEvent, EditorThemeAudioClip> { [EditorThemeSoundEvent.DialogTransition] = clip };
        var theme = new EditorThemeAudioSession(clips, true, 0.5, () => clip);
        Assert.True(theme.TryReserve(true, EditorThemeSoundEvent.DialogTransition, 2, out var themed));
        Assert.NotSame(clip, themed);
        Assert.True(theme.TryReserve(true, EditorThemeSoundEvent.Navigation, 2, out var fallback));
        Assert.Null(fallback);
        Assert.Same(theme.GetFallback(), theme.GetFallback());
        Assert.NotSame(clip, theme.GetFallback());
        theme.Release();

        await theme.RetireAsync();
        Assert.True(theme.Token.IsCancellationRequested);
        Assert.False(theme.TryReserve(true, EditorThemeSoundEvent.DialogTransition, 500, out _));
        theme.Release();
        var stock = new EditorThemeAudioSession(null, true, 1, () => clip);
        Assert.False(stock.TryReserve(true, EditorThemeSoundEvent.DialogTransition, 2, out _));
        Assert.False(stock.TryReserve(true, EditorThemeSoundEvent.Navigation, 2, out _, permitStockFallback: false));
        Assert.True(stock.TryReserve(true, EditorThemeSoundEvent.Navigation, 2, out fallback));
        Assert.Null(fallback);
        Assert.Same(clip, stock.GetFallback());
        stock.Release();
        await stock.RetireAsync();
    }
}
