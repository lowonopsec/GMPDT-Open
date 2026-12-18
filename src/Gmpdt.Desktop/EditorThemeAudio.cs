// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PaintClone;

internal enum EditorThemeSoundEvent { Navigation, Confirmation, Cancellation, DialogTransition, Error }

/// <summary>A decoded, short theme sound; players receive trusted raw PCM, never a theme path.</summary>
internal sealed class EditorThemeAudioClip
{
    internal const int Rate = 44100;
    internal const int BytesPerSecond = Rate * 2;
    internal const int MaxWaveBytes = 96 * 1024;
    internal const int MinCooldownMs = 60;
    internal const int MaxCooldownMs = 5000;

    private readonly byte[] samples;
    internal int CooldownMs { get; }
    internal ReadOnlyMemory<byte> Samples => samples;

    private EditorThemeAudioClip(byte[] samples, int cooldownMs)
    {
        this.samples = samples;
        CooldownMs = cooldownMs;
    }

    internal static EditorThemeAudioClip FromWave(ReadOnlySpan<byte> wave, int cooldownMs)
    {
        if (cooldownMs < 0 || cooldownMs > MaxCooldownMs)
            throw new InvalidDataException("A theme sound cooldown is outside the supported range.");
        return new EditorThemeAudioClip(ReadPcm(wave).ToArray(), Math.Max(cooldownMs, MinCooldownMs));
    }

    internal static void ValidateWave(ReadOnlySpan<byte> wave) => _ = ReadPcm(wave);

    private static ReadOnlySpan<byte> ReadPcm(ReadOnlySpan<byte> wave)
    {
        if (wave.Length is < 44 or > MaxWaveBytes ||
            !wave[..4].SequenceEqual("RIFF"u8) || !wave[8..12].SequenceEqual("WAVE"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(wave[4..]) != (uint)wave.Length - 8)
            throw new InvalidDataException("A theme sound must be a short RIFF WAVE file.");

        bool foundFormat = false;
        ReadOnlySpan<byte> pcm = default;
        for (int offset = 12; offset < wave.Length;)
        {
            if (wave.Length - offset < 8)
                throw new InvalidDataException("A theme sound contains a truncated WAVE chunk.");
            var type = wave.Slice(offset, 4);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(wave[(offset + 4)..]);
            offset += 8;
            if (length > wave.Length - offset || length + (length & 1) > wave.Length - offset)
                throw new InvalidDataException("A theme sound contains an invalid WAVE chunk length.");
            var chunk = wave.Slice(offset, (int)length);
            if (type.SequenceEqual("fmt "u8))
            {
                if (foundFormat || chunk.Length is not (16 or 18) ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]) != 1 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]) != Rate ||
                    BinaryPrimitives.ReadUInt32LittleEndian(chunk[8..]) != BytesPerSecond ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]) != 2 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]) != 16 ||
                    (chunk.Length == 18 && BinaryPrimitives.ReadUInt16LittleEndian(chunk[16..]) != 0))
                    throw new InvalidDataException("Theme sounds must be mono, 44.1 kHz, 16-bit PCM WAV.");
                foundFormat = true;
            }
            else if (type.SequenceEqual("data"u8))
            {
                if (!foundFormat || !pcm.IsEmpty || chunk.IsEmpty || chunk.Length > BytesPerSecond || (chunk.Length & 1) != 0)
                    throw new InvalidDataException("A theme sound must have one PCM data chunk of at most one second.");
                pcm = chunk;
            }
            offset += (int)(length + (length & 1));
        }
        if (pcm.IsEmpty) throw new InvalidDataException("A theme sound has no PCM samples.");
        return pcm;
    }

    internal EditorThemeAudioClip WithVolume(double volume)
    {
        if (volume == 1) return this;
        var scaled = new byte[samples.Length];
        for (int i = 0; i < scaled.Length; i += 2)
        {
            short sample = BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(i));
            BinaryPrimitives.WriteInt16LittleEndian(scaled.AsSpan(i), (short)Math.Round(sample * volume));
        }
        return new EditorThemeAudioClip(scaled, CooldownMs);
    }

    internal static bool TryParseEvent(string key, out EditorThemeSoundEvent sound)
    {
        sound = key switch
        {
            "navigation" => EditorThemeSoundEvent.Navigation,
            "confirmation" => EditorThemeSoundEvent.Confirmation,
            "cancellation" => EditorThemeSoundEvent.Cancellation,
            "dialogTransition" => EditorThemeSoundEvent.DialogTransition,
            "error" => EditorThemeSoundEvent.Error,
            _ => (EditorThemeSoundEvent)(-1),
        };
        return sound != (EditorThemeSoundEvent)(-1);
    }
}

/// <summary>One activation's cached volumes, cooldowns, and cancellable playback lifetime.</summary>
internal sealed class EditorThemeAudioSession
{
    private readonly Dictionary<EditorThemeSoundEvent, EditorThemeAudioClip> clips = new();
    private readonly long?[] lastPlayed = new long?[Enum.GetValues<EditorThemeSoundEvent>().Length];
    private readonly CancellationTokenSource cancellation = new();
    private readonly Lazy<EditorThemeAudioClip> fallback;
    private readonly bool defaultBehavior;
    private readonly bool enabled;
    private int references = 1; // One reference for the active theme; each worker takes another.
    private int retired;
    internal CancellationToken Token { get; }

    internal EditorThemeAudioSession(IReadOnlyDictionary<EditorThemeSoundEvent, EditorThemeAudioClip> source,
        bool enabled, double volume, Func<EditorThemeAudioClip> defaultClick)
    {
        Token = cancellation.Token;
        defaultBehavior = source == null;
        volume = double.IsFinite(volume) ? Math.Clamp(volume, 0, 1) : 1;
        this.enabled = enabled && volume > 0;
        if (source != null && this.enabled)
        {
            var scaled = new Dictionary<EditorThemeAudioClip, EditorThemeAudioClip>();
            foreach (var (sound, clip) in source)
            {
                if (!scaled.TryGetValue(clip, out var adjusted))
                    scaled.Add(clip, adjusted = clip.WithVolume(volume));
                clips.Add(sound, adjusted);
            }
        }
        fallback = new Lazy<EditorThemeAudioClip>(() => defaultClick()?.WithVolume(volume));
    }

    internal bool TryReserve(bool globalEnabled, EditorThemeSoundEvent sound, long tick,
        out EditorThemeAudioClip clip, bool permitStockFallback = true)
    {
        clip = null;
        if (!globalEnabled || !enabled || Volatile.Read(ref retired) != 0) return false;
        if (!clips.TryGetValue(sound, out clip) &&
            (sound != EditorThemeSoundEvent.Navigation || !permitStockFallback)) return false;
        // Preserve the original behavior outside standalone themes. Inside a package,
        // cooldowns also keep the stock navigation fallback from chattering.
        int cooldown = clip?.CooldownMs ?? (defaultBehavior ? 0 : EditorThemeAudioClip.MinCooldownMs);
        var previous = lastPlayed[(int)sound];
        if (previous.HasValue && tick - previous.Value < cooldown) return false;
        lastPlayed[(int)sound] = tick;
        Interlocked.Increment(ref references);
        return true;
    }

    internal EditorThemeAudioClip GetFallback() => fallback.Value;

    internal async Task RetireAsync()
    {
        if (Interlocked.Exchange(ref retired, 1) != 0) return;
        try { await cancellation.CancelAsync().ConfigureAwait(false); }
        finally { Release(); }
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref references) == 0) cancellation.Dispose();
    }
}
