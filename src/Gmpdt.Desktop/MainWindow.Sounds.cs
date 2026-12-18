// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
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

    private void InitializeSounds()
    {
        if (smoothZoomPath != null)
            soundPath = Path.Combine(Path.GetDirectoryName(smoothZoomPath), "interface-sounds.txt");
        soundsEnabled = EditorOptInPreference.Load(soundPath);
        foreach (string name in new[] { "ToolBox", "LayerList" })
            this.FindControl<ListBox>(name).AddHandler(InputElement.PointerPressedEvent, OnItemPress,
                RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private Control BuildSoundSetting(Window owner)
    {
        var toggle = new CheckBox
        {
            Name = "InterfaceSounds", Content = "Play interface clicks", IsChecked = soundsEnabled
        };
        ToolTip.SetTip(toggle, "Play a click for tools, layers and document tabs.");
        toggle.Click += async (_, _) =>
        {
            try
            {
                bool enabled = toggle.IsChecked == true;
                EditorOptInPreference.Save(soundPath, enabled);
                soundsEnabled = enabled;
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

    // Independent voices keep the original samples. Never queue late clicks.
    private void PlayClick()
    {
        if (!soundsEnabled || !clickSlots.Wait(0)) return;
        _ = Task.Run(() =>
        {
            try
            {
                using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("Gmpdt.Sound.Tool.wav");
                if (stream == null || !soundsEnabled) return;
                if (OperatingSystem.IsWindows())
                {
                    stream.Position = 44;
                    var pcm = new byte[stream.Length - 44];
                    stream.ReadExactly(pcm);
                    PlayWindowsClick(pcm);
                }
                else if (OperatingSystem.IsLinux())
                {
                    bool pulse = File.Exists("/usr/bin/paplay");
                    if (pulse) stream.Position = 44; // canonical PCM header
                    using var player = Process.Start(new ProcessStartInfo(
                        pulse ? "/usr/bin/paplay" : "/usr/bin/aplay",
                        pulse ? "--raw --format=s16le --rate=44100 --channels=1" : "-")
                    { UseShellExecute = false, RedirectStandardInput = true });
                    using (var input = player.StandardInput.BaseStream) stream.CopyTo(input);
                    if (!player.WaitForExit(2500)) player.Kill();
                }
            }
            catch (Exception error) when (error is IOException or Win32Exception or InvalidOperationException
                or DllNotFoundException or EntryPointNotFoundException)
            {
                Debug.WriteLine(error.Message);
            }
            finally { clickSlots.Release(); }
        });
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

    private static void PlayWindowsClick(byte[] pcm)
    {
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
            Marshal.Copy(pcm, 0, header + size, pcm.Length);
            prepared = waveOutPrepareHeader(device, header, size) == 0;
            if (!prepared || waveOutWrite(device, header, size) != 0) return;
            // Opening the device can also signal this event. Check WHDR_INQUEUE.
            while ((Marshal.ReadInt32(header, flags) & 16) != 0)
                if (!done.WaitOne(1000)) { waveOutReset(device); break; }
        }
        finally
        {
            if (!prepared || waveOutUnprepareHeader(device, header, size) == 0)
                Marshal.FreeHGlobal(header);
            waveOutClose(device);
        }
    }
}
