// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Orientation = Avalonia.Layout.Orientation;
#if MAGICK_CODECS
using ImageMagick;
#else
using SkiaSharp;
#endif
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;
using AvaloniaBitmap = Avalonia.Media.Imaging.Bitmap;

namespace PaintClone
{
    /// <summary>
    /// Frame list behind the Animation Timeline. It mirrors the original
    /// <c>TimelineWindow</c> storage rules: cloned frames only, a single canvas size,
    /// 240 frames, 4096 pixels per side, the same memory ceiling and a 20-60000 ms
    /// per-frame duration. Rendering, undo and window lifetime stay in the editor.
    /// </summary>
    public sealed partial class AnimationTimeline : IDisposable
    {
        public const int MaxFrames = 240;
        public const int MaxSide = 4096;
        public const int MinimumDelay = 20;
        public const int MaximumDelay = 60000;
        public const int DefaultDelay = 100;
        internal const long MaximumPixels = 120_000_000;

        public readonly record struct Frame(SD.Bitmap Image, int Delay)
        {
            internal Guid Id { get; init; }
            internal Guid ArtworkId { get; init; }
            internal byte[] Cel { get; init; }
            internal EffectTweenSegment Tween { get; init; }
            internal int TweenIndex { get; init; }
        }

        internal bool IsModified { get; private set; }
        internal void MarkSaved() => IsModified = false;
        internal int FindFrame(Guid id) => frames.FindIndex(frame => frame.Id == id);
        private static Frame NewFrame(SD.Bitmap image, int delay, byte[] cel = null) =>
            new Frame(image, ClampDelay(delay)) { Id = Guid.NewGuid(), ArtworkId = Guid.NewGuid(), Cel = cel };

        private readonly List<Frame> frames = new();

        public int Count => frames.Count;

        public Frame this[int index] => frames[index];

        public int Add(SD.Bitmap image, int delay = DefaultDelay)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            Validate(image);
            if (frames.Count >= MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
            long total = (long)image.Width * image.Height * (frames.Count + 1);
            if (total > MaximumPixels)
                throw new InvalidOperationException("The timeline is at its memory limit.");
            frames.Add(NewFrame(Px.Clone(image), delay));
            IsModified = true;
            return frames.Count - 1;
        }

        /// <summary>Replaces a frame's pixels while keeping its editable duration.</summary>
        public void Replace(int index, SD.Bitmap image)
        {
            CheckIndex(index);
            if (image == null) throw new ArgumentNullException(nameof(image));
            Validate(image);
            var previous = frames[index];
            var replacement = Px.Clone(image);
            DetachTween(previous.Tween);
            frames[index] = previous with { Image = replacement, ArtworkId = ReplacementArtwork(index), Cel = null, Tween = null, TweenIndex = 0 };
            IsModified = true;
            previous.Image.Dispose();
        }

        public int Duplicate(int index)
        {
            CheckIndex(index);
            if (frames.Count >= MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
            var source = frames[index];
            long total = (long)source.Image.Width * source.Image.Height * (frames.Count + 1);
            if (total > MaximumPixels)
                throw new InvalidOperationException("The timeline is at its memory limit.");
            CheckCelBytes(source.Cel?.Length ?? 0);
            var duplicate = NewFrame(Px.Clone(source.Image), source.Delay, source.Cel);
            if (index + 1 < Count && ReferenceEquals(frames[index + 1].Tween, source.Tween))
                DetachTween(source.Tween);
            frames.Insert(index + 1, duplicate);
            IsModified = true;
            return index + 1;
        }

        public void Remove(int index)
        {
            CheckIndex(index);
            var frame = frames[index];
            DetachTween(frame.Tween);
            frames.RemoveAt(index);
            IsModified = true;
            frame.Image.Dispose();
        }

        /// <summary>Swaps a frame with its neighbour and returns the new index.</summary>
        public int Move(int index, int delta)
        {
            int target = index + delta;
            if (delta == 0 || index < 0 || index >= frames.Count || target < 0 || target >= frames.Count)
                return index;
            DetachTween(frames[index].Tween);
            DetachTween(frames[target].Tween);
            (frames[index], frames[target]) = (frames[target], frames[index]);
            IsModified = true;
            return target;
        }

        public bool SetDelay(int index, int delayMilliseconds)
        {
            if (index < 0 || index >= frames.Count) return false;
            int clamped = ClampDelay(delayMilliseconds);
            if (frames[index].Delay == clamped) return false;
            return EditTiming([index], TimingAction.Set, clamped);
        }

        public void Clear()
        {
            foreach (var frame in frames) frame.Image.Dispose();
            frames.Clear();
            timingHistory.Clear();
            timingCursor = 0;
        }

        /// <summary>
        /// Writes the frames to a GIF through the shared <see cref="GifTimeline"/> codec.
        /// Stages a complete encode and preserves existing file access on replacement.
        /// </summary>
        public static void ExportGif(string path, AnimationTimeline timeline, CancellationToken cancellationToken = default)
            => ExportGif(path, timeline, overwrite: true, cancellationToken);

        internal static void ExportGif(string path, AnimationTimeline timeline, bool overwrite, CancellationToken cancellationToken = default)
        {
            if (timeline == null) throw new ArgumentNullException(nameof(timeline));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a GIF destination.", nameof(path));
            if (timeline.Count == 0) throw new InvalidOperationException("Capture at least one frame.");
            AtomicDocumentWrite.Write(path,
                temp => GifTimeline.Save(temp, new CancellableFrames(timeline, cancellationToken)),
                overwrite, cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Reads every frame and per-frame delay from a GIF using the
        /// selected in-process codec and appends them to the timeline.
        /// </summary>
        public static int ImportGif(string path, AnimationTimeline timeline)
        {
            if (timeline == null) throw new ArgumentNullException(nameof(timeline));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a GIF to import.", nameof(path));

#if MAGICK_CODECS
            using var images = new MagickImageCollection();
            images.Read(path);
            if (images.Count > 1) images.Coalesce();

            if (timeline.Count + images.Count > MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");

            var decoded = new List<(SD.Bitmap Image, int Delay)>(images.Count);
            try
            {
                foreach (var image in images)
                {
                    using var png = new MemoryStream(image.ToByteArray(MagickFormat.Png32));
                    int ticks = image.AnimationTicksPerSecond;
                    long milliseconds = ticks == 0
                        ? 0
                        : (long)Math.Round(image.AnimationDelay * 1000.0 / ticks);
                    int delay = milliseconds <= 0
                        ? MinimumDelay
                        : (int)Math.Min(MaximumDelay, milliseconds);
                    decoded.Add((new SD.Bitmap(png), delay));
                }
                foreach (var frame in decoded) timeline.Add(frame.Image, frame.Delay);
                return decoded.Count;
            }
            finally
            {
                foreach (var frame in decoded) frame.Image.Dispose();
            }
#else
            using var codec = SKCodec.Create(path);
            if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Gif)
                throw new InvalidDataException("Choose a valid GIF to import.");
            int count = Math.Max(1, codec.FrameCount);
            if (timeline.Count + count > MaxFrames)
                throw new InvalidOperationException($"The timeline can hold {MaxFrames} frames.");
            int width = codec.Info.Width, height = codec.Info.Height;
            if (width is < 1 or > MaxSide || height is < 1 or > MaxSide ||
                (long)width * height * (timeline.Count + count) > MaximumPixels)
                throw new InvalidDataException("The animated GIF exceeds the timeline's image size or memory limit.");
            if (timeline.Count != 0 && timeline[0].Image.Size != new SD.Size(width, height))
                throw new InvalidOperationException("All timeline frames must have the same dimensions.");

            var frameInfo = codec.FrameInfo;
            // Stage decoded frames. A decode error must leave the original timeline untouched.
            var decoded = new List<Frame>(count);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var bitmap = new SD.Bitmap(width, height);
                    using var frame = bitmap.Pixels.PeekPixels();
                    var result = codec.GetPixels(frame.Info, frame.GetPixels(), frame.RowBytes, new SKCodecOptions(i));
                    if (result != SKCodecResult.Success)
                    {
                        bitmap.Dispose();
                        throw new InvalidDataException($"Could not decode GIF frame {i + 1}.");
                    }
                    int delay = frameInfo.Length > i ? frameInfo[i].Duration : DefaultDelay;
                    decoded.Add(NewFrame(bitmap, delay));
                }
                timeline.frames.AddRange(decoded);
                timeline.IsModified = true;
                return count;
            }
            catch
            {
                foreach (var frame in decoded) frame.Image.Dispose();
                throw;
            }
#endif
        }

        private static int ClampDelay(int delay) => Math.Clamp(delay, MinimumDelay, MaximumDelay);

        private void Validate(SD.Bitmap image)
        {
            if (image.Width <= 0 || image.Height <= 0)
                throw new ArgumentException("Timeline frames must have positive dimensions.");
            if (image.Width > MaxSide || image.Height > MaxSide)
                throw new InvalidOperationException($"Timeline frames are limited to {MaxSide} pixels per side.");
            if (frames.Count > 0 && frames[0].Image.Size != image.Size)
                throw new InvalidOperationException("All frames must have the same canvas size.");
        }

        private void CheckIndex(int index)
        {
            if (index < 0 || index >= frames.Count) throw new ArgumentOutOfRangeException(nameof(index));
        }

        public void Dispose() => Clear();

        // The shared GifTimeline enumerate signature lets us cancel between frames. The
        // temp file is deleted by ExportGif if this throws mid-encode.
        private sealed class CancellableFrames : IReadOnlyList<(SD.Bitmap Image, int Delay)>
        {
            private readonly AnimationTimeline timeline;
            private readonly CancellationToken cancellationToken;

            public CancellableFrames(AnimationTimeline timeline, CancellationToken cancellationToken)
            {
                this.timeline = timeline;
                this.cancellationToken = cancellationToken;
            }

            public int Count
            {
                get
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return timeline.Count;
                }
            }

            public (SD.Bitmap Image, int Delay) this[int index]
            {
                get
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (index < 0 || index >= timeline.Count) throw new ArgumentOutOfRangeException(nameof(index));
                    var frame = timeline[index];
                    return (frame.Image, frame.Delay);
                }
            }

            public IEnumerator<(SD.Bitmap Image, int Delay)> GetEnumerator()
            {
                for (int index = 0; index < Count; index++) yield return this[index];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }

    /// <summary>
    /// Modeless animation tools. The editor retains the project while this window is hidden.
    /// </summary>
    internal sealed partial class AnimationTimelineWindow : Window
    {
        private readonly MainWindow owner;
        private readonly AnimationTimeline timeline;
        private readonly ListBox list;
        private readonly Image preview;
        private readonly NumericUpDown delay;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch playbackClock = new();
        private readonly Button play;
        private readonly Button pause;
        private readonly TextBlock framePosition;
        private WriteableBitmap previewSurface;
        private SD.Bitmap previewedFrame;
        private int[] frameEnds;
        private int[] playbackFrames;
        private int playbackCount;
        private int playbackOffset;
        private int current;
        private bool syncing;

        internal AnimationTimelineWindow(MainWindow owner, AnimationTimeline timeline)
        {
            this.owner = owner;
            this.timeline = timeline;

            Title = "Animation Timeline";
            Width = 720;
            Height = 460;
            MinWidth = 520;
            MinHeight = 320;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.Parse("#1E1E1E"));
            ThemeSurfaces.AddTimelineFallbackStyles(Styles);

            delay = new NumericUpDown
            {
                Minimum = AnimationTimeline.MinimumDelay,
                Maximum = AnimationTimeline.MaximumDelay,
                Value = AnimationTimeline.DefaultDelay,
                Increment = 10,
                Width = 126,
                FormatString = "0",
                ClipValueToMinMax = true,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(delay, "Duration (ms)");
            delay.ValueChanged += OnDelayChanged;

            var frameTools = ToolbarRow();
            frameTools.Children.Add(ToolbarGroup("Frame",
                MakeButton("New blank frame", NewBlankFrame),
                MakeButton("Edit selected frame", EditSelectedFrame),
                MakeButton("Capture canvas", CaptureFrame),
                MakeButton("Animate effect…", () => _ = AnimateEffectAsync()),
                MakeButton("Line boil…", () => _ = OpenLineBoilAsync()),
                MakeMenu("Manage ▾",
                    ("Replace frame", ReplaceFrame), ("Remove frame", RemoveFrame), ("Duplicate frame", DuplicateFrame),
                    ("Move earlier", () => MoveFrame(-1)), ("Move later", () => MoveFrame(1)),
                    ("Duplicate linked", () => InvokeCommand("timeline.link")),
                    ("Make independent", () => InvokeCommand("timeline.unlink")),
                    ("Repeat range…", () => InvokeCommand("timeline.repeat")),
                    ("Advanced Edit…", () => InvokeCommand("timeline.advanced")),
                    ("Undo timing edit", () => InvokeCommand("timeline.undo")),
                    ("Redo timing edit", () => InvokeCommand("timeline.redo")),
                    ("Frame step…", () => InvokeCommand("timeline.step")),
                    ("Step back", () => InvokeCommand("timeline.previous")),
                    ("Step forward", () => InvokeCommand("timeline.next")))));
            frameTools.Children.Add(ToolbarGroup("Duration (ms)", delay));

            play = TransportButton("Play", "M 2,0 L 13,7 L 2,14 Z", StartPlayback);
            ThemeSurfaces.Mark(play, ThemeSurfaces.TimelinePlay);
            pause = TransportButton("Pause", "M 2,0 H 6 V 14 H 2 Z M 9,0 H 13 V 14 H 9 Z", PausePlayback);
            framePosition = ThemeSurfaces.Mark(new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0),
            }, ThemeSurfaces.TimelinePosition);
            var transport = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8) };
            transport.Children.Add(play);
            transport.Children.Add(pause);
            transport.Children.Add(framePosition);
            var playbackBar = ThemeSurfaces.Mark(new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Child = transport,
            }, ThemeSurfaces.TimelineTransport);

            list = new ListBox
            {
                Width = 178,
                SelectionMode = SelectionMode.Multiple,
                DisplayMemberBinding = new Avalonia.Data.ReflectionBinding(nameof(FrameCaption.Text)),
                BorderThickness = new Thickness(0),
            };
            ThemeSurfaces.Mark(list, ThemeSurfaces.TimelineFrames);
            AutomationProperties.SetName(list, "Timeline frames");
            ToolTip.SetTip(list, "Shift selects a range. Ctrl toggles frames. Play loops the selection. Manage offers timing edits and linked copies.");
            list.SelectionChanged += (_, _) => ShowSelected();

            preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(8) };
            AutomationProperties.SetName(preview, "Timeline preview");

            var root = new DockPanel();
            var projectControls = BuildProjectControls();
            DockPanel.SetDock(projectControls, Dock.Top);
            root.Children.Add(projectControls);
            DockPanel.SetDock(frameTools, Dock.Top);
            root.Children.Add(frameTools);
            DockPanel.SetDock(list, Dock.Left);
            root.Children.Add(list);
            var previewArea = new DockPanel();
            DockPanel.SetDock(playbackBar, Dock.Bottom);
            previewArea.Children.Add(playbackBar);
            previewArea.Children.Add(preview);
            root.Children.Add(previewArea);
            Content = root;

            // Sleep until the next frame boundary instead of polling at 125 Hz.
            // DispatcherTimer restarts after the handler, so deduct the preview
            // copy time. The absolute playback clock still accounts for late ticks.
            timer = new DispatcherTimer();
            timer.Tick += (_, _) =>
            {
                long elapsed = playbackClock.ElapsedMilliseconds;
                int remaining = AdvancePlayback(elapsed);
                if (remaining > 0)
                    timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1L,
                        remaining - (playbackClock.ElapsedMilliseconds - elapsed)));
            };
            RefreshList(timeline.Count > 0 ? 0 : -1);
            Closing += (_, args) =>
            {
                if (owner.AnimationOwnerClosed) return;
                try { owner.SyncEditedAnimationCel(); }
                catch (Exception error) { args.Cancel = true; ShowError("Close timeline", error.Message); }
            };
            Closed += (_, _) => Release();
        }

        private static Button MakeButton(string text, Action action)
        {
            var button = new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 4, 4),
            };
            button.Click += (_, _) => action();
            return button;
        }

        private static WrapPanel ToolbarRow() =>
            new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 0) };

        private static Panel ToolbarGroup(string caption, params Control[] controls)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var control in controls) row.Children.Add(control);
            var group = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 14, 3) };
            group.Children.Add(ThemeSurfaces.Mark(new TextBlock
            {
                Text = caption, FontSize = 11, Opacity = 0.8,
            }, ThemeSurfaces.Heading));
            group.Children.Add(row);
            return group;
        }

        private static Button MakeMenu(string caption, params (string Label, Action Run)[] entries)
        {
            var flyout = new MenuFlyout();
            foreach (var entry in entries)
            {
                var item = new MenuItem { Header = entry.Label };
                item.Click += (_, _) => entry.Run();
                flyout.Items.Add(item);
            }
            return new Button { Content = caption, Flyout = flyout, Margin = new Thickness(0, 0, 4, 4) };
        }

        private static Button TransportButton(string label, string path, Action action)
        {
            var contents = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            contents.Children.Add(new PathIcon { Data = Geometry.Parse(path), Width = 14, Height = 14 });
            contents.Children.Add(new TextBlock { Text = label });
            var button = new Button
            {
                Content = contents,
                MinHeight = 38,
                MinWidth = 96,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => action();
            return button;
        }

        private int DelayValue => (int)(delay.Value ?? AnimationTimeline.DefaultDelay);

        private void CaptureFrame()
        {
            try
            {
                owner.SyncEditedAnimationCel();
                int index = owner.CaptureEditableAnimationFrame(DelayValue);
                if (index >= 0) RefreshList(index);
            }
            catch (Exception error)
            {
                ShowError("Capture frame", error.Message);
            }
        }

        private void ReplaceFrame()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            try
            {
                owner.SyncEditedAnimationCel();
                if (owner.CaptureEditableAnimationFrame(DelayValue, index) >= 0) RefreshList(index);
            }
            catch (Exception error)
            {
                ShowError("Replace frame", error.Message);
            }
        }

        private void RemoveFrame()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            StopPlayback();
            Guid artwork = timeline[index].ArtworkId;
            timeline.Remove(index);
            owner.DetachDeletedAnimationCel(artwork);
            RefreshList(Math.Min(index, timeline.Count - 1));
        }

        private void DuplicateFrame()
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            try
            {
                owner.SyncEditedAnimationCel();
                int copy = timeline.Duplicate(index);
                RefreshList(copy);
            }
            catch (Exception error)
            {
                ShowError("Duplicate frame", error.Message);
            }
        }

        private void MoveFrame(int delta)
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            int moved = timeline.Move(index, delta);
            if (moved != index) RefreshList(moved);
        }

        private void OnDelayChanged(object sender, NumericUpDownValueChangedEventArgs e)
        {
            if (syncing) return;
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count) return;
            int value = (int)(e.NewValue ?? AnimationTimeline.DefaultDelay);
            if (!timeline.SetDelay(index, value)) return;

            // The selected frame's pixels and its neighbours have not changed.
            // Avoid rebuilding every row and recopying the preview and onion skins
            // for each spinner tick. Fall back if a cel was replaced or playback
            // has moved the preview away from the edited frame.
            if (timer.IsEnabled || previewedFrame != timeline[index].Image ||
                list.ItemsSource is not FrameCaption[] captions || captions.Length != timeline.Count)
            {
                RefreshList(index);
                return;
            }
            syncing = true;
            try
            {
                captions[index].Update(Caption(index));
                delay.Value = timeline[index].Delay;
            }
            finally { syncing = false; }
        }

        private void StartPlayback()
        {
            if (timer.IsEnabled || timeline.Count == 0) return;
            try { owner.SyncEditedAnimationCel(); }
            catch (Exception error) { ShowError("Play animation", error.Message); return; }

            current = Math.Clamp(current, 0, timeline.Count - 1);
            playbackCount = timeline.Count;
            var selected = SelectedFrames();
            playbackFrames = selected.Length > 1 ? selected : Enumerable.Range(0, timeline.Count).ToArray();
            int first = Math.Max(0, Array.IndexOf(playbackFrames, current));
            current = playbackFrames[first];
            frameEnds = new int[playbackFrames.Length];
            int total = 0;
            for (int index = 0; index < playbackFrames.Length; index++)
                frameEnds[index] = total += timeline[playbackFrames[index]].Delay;
            playbackOffset = first == 0 ? 0 : frameEnds[first - 1];
            SetPreview(timeline[current].Image);
            bool moveFocus = play.IsFocused;
            timer.Interval = TimeSpan.FromMilliseconds(timeline[current].Delay);
            playbackClock.Restart();
            timer.Start();
            UpdateTransport();
            if (moveFocus) pause.Focus();
        }

        private void PausePlayback()
        {
            if (!timer.IsEnabled) return;
            bool moveFocus = pause.IsFocused;
            StopPlayback();
            // Keep the frame the artist paused on selected for further edits.
            if (current >= 0 && current < timeline.Count && list.SelectedItems.Count <= 1)
            {
                syncing = true;
                try
                {
                    list.SelectedIndex = current;
                    delay.Value = timeline[current].Delay;
                }
                finally { syncing = false; }
            }
            if (moveFocus) play.Focus();
        }

        // Return the distance to the next deadline at the supplied clock reading.
        internal int AdvancePlayback(long elapsedMilliseconds)
        {
            if (!timer.IsEnabled) return 0;
            if (timeline.Count != playbackCount)
            {
                RefreshList(list.SelectedIndex);
                return 0;
            }
            int total = frameEnds[^1];
            int position = (int)((elapsedMilliseconds % total + playbackOffset) % total);
            int next = Array.BinarySearch(frameEnds, position + 1);
            if (next < 0) next = ~next;
            if (playbackFrames[next] != current)
            {
                current = playbackFrames[next];
                SetPreview(timeline[current].Image);
                UpdateTransport();
            }
            return frameEnds[next] - position;
        }

        private void StopPlayback()
        {
            timer.Stop();
            playbackClock.Reset();
            UpdateTransport();
        }

        private void UpdateTransport()
        {
            play.IsEnabled = timeline.Count > 0 && !timer.IsEnabled;
            pause.IsEnabled = timer.IsEnabled;
            framePosition.Text = timeline.Count == 0 ? "No frames" : $"Frame {current + 1} / {timeline.Count}";
        }

        private void RefreshList(int selected)
        {
            StopPlayback();
            syncing = true;
            try
            {
                list.ItemsSource = Captions();
                list.SelectedIndex = timeline.Count == 0 ? -1 : Math.Clamp(selected, 0, timeline.Count - 1);
            }
            finally
            {
                syncing = false;
            }
            ShowSelected();
            owner.RefreshOnionNeighbours();
        }

        private string Caption(int index) => $"Frame {index + 1} · {timeline[index].Delay} ms" +
            (timeline.IsLinked(index) ? $" · ↔{timeline.FindArtwork(timeline[index].ArtworkId) + 1}" : "");

        private FrameCaption[] Captions() =>
            Enumerable.Range(0, timeline.Count).Select(i => new FrameCaption(Caption(i))).ToArray();

        // Preserve the row and its selection instead of replacing a ListBox item.
        private sealed class FrameCaption(string text) : INotifyPropertyChanged
        {
            public string Text { get; private set; } = text;
            public override string ToString() => Text;
            public event PropertyChangedEventHandler PropertyChanged;
            public void Update(string caption)
            {
                Text = caption;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            }
        }

        private void ShowSelected()
        {
            if (syncing) return;
            StopPlayback();
            int index = list.SelectedIndex;
            if (index < 0 || index >= timeline.Count)
            {
                current = 0;
                SetPreview(null);
                UpdateTransport();
                return;
            }
            current = index;
            syncing = true;
            try
            {
                delay.Value = timeline[index].Delay;
            }
            finally
            {
                syncing = false;
            }
            SetPreview(timeline[index].Image);
            UpdateTransport();
        }

        private void SetPreview(SD.Bitmap image)
        {
            if (image == null)
            {
                preview.Source = null;
                previewSurface?.Dispose();
                previewSurface = null;
                previewedFrame = null;
                return;
            }

            var size = new PixelSize(image.Width, image.Height);
            if (previewSurface == null || previewSurface.PixelSize != size)
            {
                preview.Source = null;
                previewSurface?.Dispose();
                previewSurface = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            }
            DocumentView.CopyToSurface(previewSurface, image);
            previewedFrame = image;
            if (preview.Source != previewSurface) preview.Source = previewSurface;
            preview.InvalidateVisual();
        }

        private static AvaloniaBitmap ToAvalonia(SD.Bitmap image)
        {
            using var stream = new MemoryStream();
            image.Save(stream, SDI.ImageFormat.Png);
            stream.Position = 0;
            return new AvaloniaBitmap(stream);
        }

        private async void ImportGif()
        {
            try
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "Import GIF",
                    AllowMultiple = false,
                    FileTypeFilter = GifTypes(),
                });
                if (files.Count == 0) return;
                string path = files[0].TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) throw new IOException("Choose a GIF stored on this computer.");
                int start = timeline.Count;
                int added = AnimationTimeline.ImportGif(path, timeline);
                RefreshList(added > 0 ? start : list.SelectedIndex);
            }
            catch (Exception error)
            {
                ShowError("Import GIF", error.Message);
            }
        }

        private async void ExportGif()
        {
            if (timeline.Count == 0) return;
            long projectGeneration = timeline.ProjectGeneration;
            try
            {
                var file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
                {
                    Title = "Export GIF",
                    SuggestedFileName = "Animation",
                    DefaultExtension = "gif",
                    FileTypeChoices = GifTypes(),
                });
                if (file == null) return;
                string path = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) return;
                await owner.WritePickedAnimationAsync(this, timeline, projectGeneration, path, MainWindow.AnimationDestination.Gif);
            }
            catch (Exception error)
            {
                ShowError("Export GIF", error.Message);
            }
        }

        private static Avalonia.Platform.Storage.FilePickerFileType[] GifTypes() => new[]
        {
            new Avalonia.Platform.Storage.FilePickerFileType("Animated GIF") { Patterns = new[] { "*.gif" } },
        };

        private void ShowError(string title, string message)
        {
            _ = Dialogs.Info(this, title, message);
        }

        private void Release()
        {
            timer.Stop();
            playbackClock.Stop();
            SetPreview(null);
            owner.SetAnimationOnionVisible(false);
        }
    }

    public sealed partial class MainWindow
    {
        private AnimationTimeline animationTimeline;
        private AnimationTimelineWindow animationTimelineWindow;

        /// <summary>The editable frame list backing the Animation Timeline.</summary>
        public AnimationTimeline AnimationFrames => animationTimeline ??= new AnimationTimeline();

        public bool AnimationTimelineVisible => animationTimelineWindow != null;

        /// <summary>
        /// Shows the modeless Animation Timeline, reusing the existing window when one
        /// is already open (single-window parity with the original editor).
        /// </summary>
        public void ShowAnimationTimeline()
        {
            if (windowClosed) return;
            if (animationTimelineWindow != null)
            {
                animationTimelineWindow.Activate();
                return;
            }
            animationProjectActivated = true;
            var model = AnimationFrames;
            var window = new AnimationTimelineWindow(this, model);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(animationTimelineWindow, window)) animationTimelineWindow = null;
            };
            animationTimelineWindow = window;
            AttachTimelineShortcuts(window, window.FrameList);
            try
            {
                window.Show(this);
            }
            catch
            {
                animationTimelineWindow = null;
                throw;
            }
        }

        public void CloseAnimationTimeline()
        {
            var window = animationTimelineWindow;
            window?.Close();
            if (windowClosed)
            {
                animationTimeline?.Dispose();
                animationTimeline = null;
                ResetAnimationCelLink();
            }
        }

        /// <summary>Clones the active document's composite under the timeline boundaries.</summary>
        public SD.Bitmap CaptureAnimationSnapshot()
        {
            var document = doc;
            if (document == null) return null;
            if (document.W > AnimationTimeline.MaxSide || document.H > AnimationTimeline.MaxSide)
                throw new InvalidOperationException(
                    $"Timeline frames are limited to {AnimationTimeline.MaxSide} pixels per side.");
            return document.CopyExportComposite();
        }

        /// <summary>Captures the active canvas as the next timeline frame.</summary>
        public int CaptureAnimationFrame(int delayMilliseconds = AnimationTimeline.DefaultDelay)
        {
            using var bitmap = CaptureAnimationSnapshot();
            if (bitmap == null) return -1;
            return AnimationFrames.Add(bitmap, delayMilliseconds);
        }

        private MenuItem BuildAnimationMenu()
        {
            var menu = new MenuItem { Header = "A_nimation" };
            AutomationProperties.SetName(menu, "Animation");
            var timeline = new MenuItem { Header = "Animation _Timeline…" };
            AutomationProperties.SetName(timeline, "Animation Timeline");
            timeline.Click += (_, _) => ShowAnimationTimeline();

            var record = new MenuItem
            {
                Header = "_Record Timelapse",
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = TimelapseRecording,
            };
            AutomationProperties.SetName(record, "Record Edits");
            record.Click += (_, _) =>
            {
                ToggleTimelapseRecording();
                record.IsChecked = TimelapseRecording;
                record.IsEnabled = doc != null;
            };
            var export = new MenuItem { Header = "_Export Timelapse…" };
            AutomationProperties.SetName(export, "Export Timelapse");
            export.IsEnabled = CanExportTimelapse;
            export.Click += async (_, _) => await ExportTimelapseInteractiveAsync();

            menu.SubmenuOpened += (_, _) =>
            {
                record.IsChecked = TimelapseRecording;
                record.IsEnabled = doc != null;
                export.IsEnabled = doc != null;
            };
            menu.Items.Add(timeline);
            menu.Items.Add(new Separator());
            menu.Items.Add(record);
            menu.Items.Add(export);
            return menu;
        }
    }
}
