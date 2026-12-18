// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private string soundPath;
    private volatile bool soundsEnabled;
    internal const int MaxClicks = 6;
    private readonly SemaphoreSlim clickSlots = new(MaxClicks, MaxClicks);
    private static readonly Lazy<EditorThemeAudioClip> BuiltInClick = new(LoadBuiltInClick);
    private static readonly ConditionalWeakTable<Window, object> DialogSoundHooks = new();
    private IReadOnlyDictionary<EditorThemeSoundEvent, EditorThemeAudioClip> themeSoundClips;
    private bool themeSoundsEnabled = true;
    private double themeSoundVolume = 1;
    private EditorThemeAudioSession soundSession = MakeSoundSession(null, true, 1);

    private static EditorThemeAudioClip LoadBuiltInClick()
    {
        using var resource = typeof(MainWindow).Assembly.GetManifestResourceStream("Gmpdt.Sound.Tool.wav");
        if (resource == null) return null;
        var bytes = new byte[checked((int)resource.Length)];
        resource.ReadExactly(bytes);
        return EditorThemeAudioClip.FromWave(bytes, EditorThemeAudioClip.MinCooldownMs);
    }

    private static EditorThemeAudioSession MakeSoundSession(
        IReadOnlyDictionary<EditorThemeSoundEvent, EditorThemeAudioClip> clips, bool enabled, double volume) =>
        new(clips, enabled, volume, () => BuiltInClick.Value);

    // Activation supplies fully validated clips, not paths. The UI thread alone
    // changes generations or reserves a sound; workers only read and release.
    internal void ConfigureStandaloneThemeAudio(IReadOnlyDictionary<EditorThemeSoundEvent, EditorThemeAudioClip> clips,
        bool enabled, double volume)
    {
        if (ReferenceEquals(themeSoundClips, clips) && themeSoundsEnabled == enabled && themeSoundVolume == volume) return;
        var next = MakeSoundSession(clips, enabled, volume);
        themeSoundClips = clips;
        themeSoundsEnabled = enabled;
        themeSoundVolume = volume;
        SwapSoundSession(next);
    }

    private void SwapSoundSession(EditorThemeAudioSession next)
    {
        var previous = soundSession;
        soundSession = next;
        _ = previous.RetireAsync();
    }

    private void InitializeSounds()
    {
        if (smoothZoomPath != null)
            soundPath = Path.Combine(Path.GetDirectoryName(smoothZoomPath), "interface-sounds.txt");
        soundsEnabled = EditorOptInPreference.Load(soundPath);
        Closed += (_, _) => { soundsEnabled = false; _ = soundSession.RetireAsync(); };
        foreach (string name in new[] { "ToolBox", "LayerList" })
            this.FindControl<ListBox>(name).AddHandler(InputElement.PointerPressedEvent, OnItemPress,
                RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(MenuItem.ClickEvent, (_, _) => PlayThemeSound(EditorThemeSoundEvent.Navigation),
            RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private Control BuildSoundSetting(Window owner)
    {
        var toggle = new CheckBox
        {
            Name = "InterfaceSounds", Content = "Play interface clicks", IsChecked = soundsEnabled
        };
        ToolTip.SetTip(toggle, ThemeSurfaces.HasPackageChrome(this)
            ? "Play interface sounds for tools, layers and document tabs. Also enables sounds supplied by standalone themes."
            : "Play a click for tools, layers and document tabs.");
        toggle.Click += async (_, _) =>
        {
            try
            {
                bool enabled = toggle.IsChecked == true;
                EditorOptInPreference.Save(soundPath, enabled);
                soundsEnabled = enabled;
                if (!enabled) SwapSoundSession(MakeSoundSession(themeSoundClips, themeSoundsEnabled, themeSoundVolume));
                if (enabled) PlayClick();
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                toggle.IsChecked = soundsEnabled;
                await Dialogs.Info(owner, "Could not save sound preference", error.Message);
            }
        };
        return toggle;
    }

    private void OnItemPress(object sender, PointerPressedEventArgs e)
    {
        if (soundsEnabled && e.Source is Avalonia.Visual visual &&
            (visual is ListBoxItem || visual.FindAncestorOfType<ListBoxItem>() != null) &&
            e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            PlayClick();
    }

    private void PlayClick() => PlayThemeSound(EditorThemeSoundEvent.Navigation, permitStockFallback: true);

    private static MainWindow SoundOwner(Window window)
    {
        for (Window current = window; current != null; current = current.Owner as Window)
            if (current is MainWindow editor) return editor;
        return null;
    }

    internal static void ReportThemeAudioError(Window owner) =>
        SoundOwner(owner)?.PlayThemeSound(EditorThemeSoundEvent.Error);

    internal static void ConnectDialogSound(Window owner, Window dialog)
    {
        if (owner == dialog || SoundOwner(owner) is not { } editor || DialogSoundHooks.TryGetValue(dialog, out _)) return;
        DialogSoundHooks.Add(dialog, new object());
        dialog.Opened += (_, _) => editor.PlayThemeSound(EditorThemeSoundEvent.DialogTransition);
        dialog.AddHandler(MenuItem.ClickEvent, (_, _) => editor.PlayThemeSound(EditorThemeSoundEvent.Navigation),
            RoutingStrategies.Bubble, handledEventsToo: true);
        dialog.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is not Button action || !action.IsDefault && !action.IsCancel) return;
            editor.PlayThemeSound(action.IsDefault ? EditorThemeSoundEvent.Confirmation : EditorThemeSoundEvent.Cancellation);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    // Independent bounded voices; no queue of deferred clicks and no disk,
    // process creation, or sample conversion on the input/UI thread.
    private void PlayThemeSound(EditorThemeSoundEvent sound, bool permitStockFallback = false)
    {
        // Added event hooks must not consume playback slots for ordinary built-in themes.
        if (!permitStockFallback && themeSoundClips?.ContainsKey(sound) != true) return;
        if (!soundsEnabled || !clickSlots.Wait(0)) return;
        var session = soundSession;
        if (!session.TryReserve(soundsEnabled, sound, Environment.TickCount64, out var clip, permitStockFallback))
        {
            clickSlots.Release();
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var token = session.Token;
                if (token.IsCancellationRequested || !soundsEnabled) return;
                var selected = clip ?? session.GetFallback();
                if (selected == null || token.IsCancellationRequested) return;
                if (OperatingSystem.IsWindows())
                    PlayWindowsClick(selected.Samples, token);
                else if (OperatingSystem.IsLinux())
                    await PlayLinuxClick(selected.Samples, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is IOException or InvalidDataException or Win32Exception
                or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
            {
                Debug.WriteLine(error.Message);
            }
            finally { session.Release(); clickSlots.Release(); }
        });
    }

    private static async Task PlayLinuxClick(ReadOnlyMemory<byte> pcm, CancellationToken cancellation)
    {
        bool pulse = File.Exists("/usr/bin/paplay");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(2500);
        cancellation.ThrowIfCancellationRequested();
        using var player = Process.Start(new ProcessStartInfo(
            pulse ? "/usr/bin/paplay" : "/usr/bin/aplay",
            pulse ? "--raw --format=s16le --rate=44100 --channels=1" : "-q -t raw -f S16_LE -r 44100 -c 1")
        { UseShellExecute = false, RedirectStandardInput = true });
        if (player == null) return;
        try
        {
            var input = player.StandardInput.BaseStream;
            await input.WriteAsync(pcm, timeout.Token).ConfigureAwait(false);
            await input.FlushAsync(timeout.Token).ConfigureAwait(false);
            input.Close();
            await player.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            try { if (!player.HasExited) player.Kill(); }
            catch (InvalidOperationException) { }
        }
    }

    // PlaySound interrupts earlier calls. Give each click its own short-lived
    // waveOut stream and let the Windows shared audio device combine them.
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Type, Channels;
        public uint Rate, BytesPerSecond;
        public ushort Align, Bits, Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint Bytes, Recorded;
        public nint User;
        public uint Flags, Loops;
        public nint Next, Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out nint device, uint id, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(nint device, nint header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(nint device);
    [DllImport("winmm.dll")] private static extern int waveOutClose(nint device);

    private static void PlayWindowsClick(ReadOnlyMemory<byte> pcm, CancellationToken cancellation)
    {
        if (!MemoryMarshal.TryGetArray(pcm, out ArraySegment<byte> source) || cancellation.IsCancellationRequested) return;
        var format = new WaveFormat { Type = 1, Channels = 1, Rate = 44100, BytesPerSecond = 88200, Align = 2, Bits = 16 };
        int size = Marshal.SizeOf<WaveHeader>();
        int flags = Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags)).ToInt32();
        using var done = new AutoResetEvent(false);
        const uint callbackEvent = 0x50000;
        if (waveOutOpen(out var device, uint.MaxValue, ref format,
            done.SafeWaitHandle.DangerousGetHandle(), 0, callbackEvent) != 0) return;
        nint header = 0;
        bool prepared = false;
        try
        {
            header = Marshal.AllocHGlobal(size + pcm.Length);
            Marshal.StructureToPtr(new WaveHeader { Data = header + size, Bytes = (uint)pcm.Length }, header, false);
            Marshal.Copy(source.Array!, source.Offset, header + size, source.Count);
            prepared = waveOutPrepareHeader(device, header, size) == 0;
            if (!prepared || cancellation.IsCancellationRequested || waveOutWrite(device, header, size) != 0) return;
            // Opening the device can also signal this event. Check WHDR_INQUEUE.
            long deadline = Environment.TickCount64 + 1500;
            while ((Marshal.ReadInt32(header, flags) & 16) != 0)
            {
                if (cancellation.IsCancellationRequested || Environment.TickCount64 >= deadline)
                { waveOutReset(device); break; }
                done.WaitOne(25);
            }
        }
        finally
        {
            if (!prepared || waveOutUnprepareHeader(device, header, size) == 0)
                Marshal.FreeHGlobal(header);
            waveOutClose(device);
        }
    }
}
