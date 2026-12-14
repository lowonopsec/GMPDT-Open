// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SD = System.Drawing;

namespace PaintClone;

internal sealed partial class AnimationTimelineWindow
{
    private bool openingLineBoil;

    private async Task OpenLineBoilAsync()
    {
        if (openingLineBoil || openingEffectTween) return;
        openingLineBoil = true;
        try
        {
            StopPlayback();
            owner.SyncEditedAnimationCel();
            using var canvas = list.SelectedIndex < 0 ? owner.CaptureEffectAnimationSource() : null;
            int index = list.SelectedIndex;
            var image = canvas ?? timeline[index].Image;
            int maximum = Math.Min(12, timeline.MaximumTweenFrames(image.Width, image.Height));
            if (maximum < 2) throw new InvalidOperationException("There is not enough room for a two-frame loop.");
            var dialog = new LineBoilDialog(image, canvas != null ? "Active canvas composite" : $"Selected timeline frame {index + 1}", maximum);
            using var staged = await dialog.ShowDialog<AnimationTimeline>(this);
            if (staged != null && IsVisible && !owner.AnimationOwnerClosed)
                RefreshList(timeline.AppendLineBoil(staged));
        }
        catch (Exception error)
        {
            if (IsVisible && !owner.AnimationOwnerClosed) ShowError("Line boil", error.Message);
        }
        finally { openingLineBoil = false; }
    }

    private sealed class LineBoilDialog : Window
    {
        private readonly EffectTweenSource full;
        private readonly EffectTweenSource small;
        private readonly double scale;
        private readonly NumericUpDown count, fps, amount, wavelength, seed;
        private readonly CheckBox outline;
        private readonly Image preview = new() { Stretch = Stretch.Uniform };
        private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
        private readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(120) };
        private readonly DispatcherTimer playback = new();
        private readonly CancellationTokenSource lifetime = new();
        private readonly StackPanel options;
        private readonly Button add;
        private Bitmap[] frames = Array.Empty<Bitmap>();
        private CancellationTokenSource previewCancellation;
        private Task previewJob = Task.CompletedTask;
        private int position;
        private bool pending, generating, closed;

        internal LineBoilDialog(SD.Bitmap source, string label, int maxFrames)
        {
            Title = "Line boil";
            Width = 635;
            Height = 535;
            MinWidth = 420;
            MinHeight = 385;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            full = EffectTweenSource.Capture(source);
            scale = Math.Min(1, 320d / Math.Max(source.Width, source.Height));
            if (scale == 1) small = full;
            else
            {
                using var reduced = CanvasViewport.Sample(source, new SD.Rectangle(0, 0, source.Width, source.Height),
                    new SD.Size(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale))));
                small = EffectTweenSource.Capture(reduced);
            }
            count = Number("Frames", 2, maxFrames, Math.Min(3, maxFrames), 1);
            fps = Number("FPS", 1, 30, 8, 1);
            amount = Number("Wobble (px)", 0, 12, 2.3m, .1m);
            wavelength = Number("Spacing (px)", 6, 180, 36, 1);
            seed = Number("Seed", 0, 999999, 2026, 1);
            outline = new CheckBox { Content = "Favor outlines (keep flat areas steady)", IsChecked = true };
            var playPreview = new CheckBox { Content = "Play loop preview", IsChecked = true };
            var fields = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 5 };
            foreach (var input in new[] { count, fps, amount, wavelength, seed })
                fields.Children.Add(new StackPanel { Children = { new TextBlock { Text = AutomationProperties.GetName(input) }, input } });
            options = new StackPanel
            {
                Spacing = 7,
                Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, fields, outline, playPreview },
            };
            add = new Button { Name = "AddLineBoilFrames", Content = "Add frames", IsDefault = true };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            add.Click += async (_, _) => await GenerateAsync();
            cancel.Click += (_, _) => Close();
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                Children = { cancel, add },
            };
            var root = new DockPanel { Margin = new Thickness(14) };
            var scroll = new ScrollViewer { Content = options, MaxHeight = 215 };
            var surface = new Border { Child = preview, Background = Brushes.DimGray, Margin = new Thickness(0, 8) };
            AutomationProperties.SetName(preview, "Line boil loop preview");
            DockPanel.SetDock(scroll, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            DockPanel.SetDock(status, Dock.Bottom);
            root.Children.Add(scroll);
            root.Children.Add(buttons);
            root.Children.Add(status);
            root.Children.Add(surface);
            Content = root;

            debounce.Tick += (_, _) =>
            {
                debounce.Stop();
                if (previewJob.IsCompleted) previewJob = RefreshPreviewAsync();
            };
            playback.Tick += (_, _) =>
            {
                if (frames.Length == 0 || playPreview.IsChecked != true) return;
                position = (position + 1) % frames.Length;
                preview.Source = frames[position];
            };
            foreach (var input in new[] { count, fps, amount, wavelength, seed })
                input.ValueChanged += (_, _) => QueuePreview();
            outline.IsCheckedChanged += (_, _) => QueuePreview();
            Opened += (_, _) => QueuePreview();
            Closed += (_, _) =>
            {
                closed = true;
                lifetime.Cancel();
                lifetime.Dispose();
                debounce.Stop();
                playback.Stop();
                DisposeFrames();
            };
        }

        private static NumericUpDown Number(string label, decimal min, decimal max, decimal value, decimal increment)
        {
            var input = new NumericUpDown
            {
                Minimum = min, Maximum = max, Value = value, Increment = increment,
                Width = 87, FormatString = increment == 1 ? "0" : "0.0", ClipValueToMinMax = true,
            };
            AutomationProperties.SetName(input, label);
            return input;
        }

        private LineBoilSettings Read() => new((int)(count.Value ?? 3), (int)(fps.Value ?? 8),
            (double)(amount.Value ?? 2.3m), (double)(wavelength.Value ?? 36),
            (int)(seed.Value ?? 2026), outline.IsChecked == true);

        private void QueuePreview()
        {
            if (closed || generating || !IsVisible) return;
            pending = true;
            previewCancellation?.Cancel();
            debounce.Stop();
            debounce.Start();
        }

        private async Task RefreshPreviewAsync()
        {
            if (!pending || generating || closed) return;
            pending = false;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            previewCancellation = cancellation;
            try
            {
                var settings = Read();
                var reduced = settings with { Amount = settings.Amount * scale, Scale = Math.Max(6, settings.Scale * scale) };
                using var staged = await Task.Run(() => AnimationTimeline.RenderLineBoil(small, reduced, cancellation.Token), cancellation.Token);
                if (closed || cancellation.IsCancellationRequested) return;
                var next = new Bitmap[staged.Count];
                try
                {
                    for (int i = 0; i < next.Length; i++)
                    {
                        var bitmap = new WriteableBitmap(new PixelSize(small.Width, small.Height), new Vector(96, 96),
                            PixelFormat.Bgra8888, AlphaFormat.Unpremul);
                        next[i] = bitmap;
                        DocumentView.CopyToSurface(bitmap, staged[i].Image);
                    }
                }
                catch
                {
                    foreach (var bitmap in next) bitmap?.Dispose();
                    throw;
                }
                playback.Stop();
                DisposeFrames();
                frames = next;
                position = 0;
                preview.Source = frames[0];
                playback.Interval = TimeSpan.FromMilliseconds(settings.Delay);
                playback.Start();
                status.Text = scale < 1 ? "Scaled preview. Frames are added at full size." : "";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) { if (!closed) status.Text = error.Message; }
            finally
            {
                previewCancellation = null;
                if (pending && !closed && !generating) QueuePreview();
            }
        }

        private async Task GenerateAsync()
        {
            if (closed || generating) return;
            generating = true;
            debounce.Stop();
            playback.Stop();
            previewCancellation?.Cancel();
            add.IsEnabled = options.IsEnabled = false;
            status.Text = "Generating frames…";
            var token = lifetime.Token;
            try
            {
                var settings = Read();
                await previewJob;
                token.ThrowIfCancellationRequested();
                var staged = await Task.Run(() => AnimationTimeline.RenderLineBoil(full, settings, token), token);
                if (closed || token.IsCancellationRequested) staged.Dispose();
                else Close(staged);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) { if (!closed) status.Text = error.Message; }
            finally
            {
                generating = false;
                if (!closed)
                {
                    add.IsEnabled = options.IsEnabled = true;
                    if (frames.Length > 0) playback.Start();
                }
            }
        }

        private void DisposeFrames()
        {
            preview.Source = null;
            foreach (var bitmap in frames) bitmap.Dispose();
            frames = Array.Empty<Bitmap>();
        }
    }
}
