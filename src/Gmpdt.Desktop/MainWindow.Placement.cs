// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// A clipboard/drop image that is being placed interactively. Nothing is written to the
        /// document until the placement is finished, matching the WinForms canvas edit lifecycle.
        /// </summary>
        private sealed class PendingPlacement
        {
            public Document Document { get; }
            public Layer Layer { get; }
            public SD.Bitmap Image { get; }
            public string Name { get; }
            public bool NewLayer { get; }
            public bool Expand { get; }

            public SD.RectangleF Bounds { get; set; }
            public bool FlipX, FlipY;
            public double Angle, InitialAngle, InitialPointerAngle;
            public bool Rotating;
            public SD.PointF ResizeGrabOffset;
            public SD2D.InterpolationMode Sampling = SD2D.InterpolationMode.HighQualityBicubic;

            public IPointer Pointer { get; set; }
            public PointerUpdateKind ReleaseButton { get; set; }
            public int Handle { get; set; } = -1;
            public SD.PointF Last { get; set; }
            public SD.PointF ResizeAnchor { get; set; }
            public SD.SizeF ResizeSize { get; set; }
            public bool ResizeFlipX, ResizeFlipY, ResizeFromLeft, ResizeFromTop;

            public PendingPlacement(Document document, SD.Bitmap image, string name, bool newLayer,
                bool expand, SD.PointF position)
            {
                Document = document;
                Layer = document.Active;
                Image = image;
                Name = string.IsNullOrEmpty(name) ? "Pasted image" : name;
                NewLayer = newLayer;
                Expand = expand;
                Bounds = new SD.RectangleF(position, image.Size);
                Last = position;
            }

            public SD.PointF[] Corners => FloatingRotation.Corners(Bounds, Angle);
        }

        private PendingPlacement placement;

        internal bool HasPlacement => placement != null;
        internal SD.RectangleF PlacementBounds => placement?.Bounds ?? SD.RectangleF.Empty;

        /// <summary>
        /// Stages a floating placement after any size confirmation. Does not wait for Finish.
        /// Ownership of <paramref name="bitmap"/> transfers to this method.
        /// </summary>
        internal async Task<bool> StagePlacedBitmapAsync(SD.Bitmap bitmap, string name, bool newLayer, SD.PointF position,
            string initialEdit = "Place Image")
        {
            if (bitmap == null) return false;
            if (windowClosed)
            {
                bitmap.Dispose();
                return false;
            }

            var document = doc;
            if (document == null)
            {
                AddDocument(new Document(bitmap, string.IsNullOrEmpty(name) ? "Pasted Image" : name, initialEdit: initialEdit));
                return true;
            }

            bool expand = false;
            if (bitmap.Width > document.W || bitmap.Height > document.H)
            {
                var targetLayer = document.Active;
                var targetSnapshot = document.Hist[document.HI];
                var decision = await AskPlacementSizeAsync(bitmap.Width, bitmap.Height, document.W, document.H);
                // A confirmation applies only to the layer and editing state that opened it.
                if (decision == PlacementSizeDecision.Cancel || windowClosed || doc != document ||
                    document.Active != targetLayer || document.Hist[document.HI] != targetSnapshot)
                {
                    bitmap.Dispose();
                    return false;
                }
                expand = decision == PlacementSizeDecision.Resize;
                if (expand) position = SD.PointF.Empty;
            }

            if (windowClosed || doc != document)
            {
                bitmap.Dispose();
                return false;
            }

            // Starting a placement replaces any in-progress draft, like BeginCanvasEdit did.
            CancelGradient();
            CancelShape();
            CancelPlacement();

            var current = new PendingPlacement(document, bitmap, name, newLayer, expand, position);
            int sampling = this.FindControl<ComboBox>("PlacementSampling")?.SelectedIndex ?? 0;
            current.Sampling = ImageResampling.At(Math.Clamp(sampling, 0, ImageResampling.Names.Length - 1));
            placement = current;
            SyncCanvasEditActions();
            RefreshPlacementPreview();
            view.Focus();
            return true;
        }

        private void OnPlacementSamplingChanged(object sender, SelectionChangedEventArgs e)
        {
            if (placement == null) return;
            placement.Sampling = ImageResampling.At(Math.Clamp(((ComboBox)sender).SelectedIndex, 0,
                ImageResampling.Names.Length - 1));
            RefreshPlacementPreview();
        }

        // ---------------------------------------------------------------- pointer
        private void BeginPlacementDrag(PointerPressedEventArgs e, SD.PointF at)
        {
            var current = placement;
            if (current == null || current.Pointer != null) return;

            float radius = (float)(8 / view.Zoom);
            var corners = current.Corners;
            var box = current.Bounds;
            var local = FloatingRotation.Around(at, FloatingRotation.Center(box), -current.Angle);
            box.Inflate(radius, radius);
            current.Handle = -1;
            current.Rotating = FloatingRotation.Hits(at, FloatingRotation.Handle(current.Bounds, current.Angle, view.Zoom), radius) ||
                (e.GetCurrentPoint(view).Properties.IsRightButtonPressed && box.Contains(local) && e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            if (current.Rotating)
            {
                current.InitialAngle = current.Angle;
                current.InitialPointerAngle = FloatingRotation.PointerAngle(at, current.Bounds);
            }
            else
            {
                var flat = FloatingRotation.Corners(current.Bounds, 0);
                for (int index = 0; index < corners.Length; index++)
                {
                    if (!FloatingRotation.Hits(at, corners[index], radius)) continue;
                    current.Handle = index;
                    current.ResizeAnchor = corners[(index + 2) % 4];
                    current.ResizeGrabOffset = FloatingRotation.Vector(
                        new SD.PointF(corners[index].X - at.X, corners[index].Y - at.Y), -current.Angle);
                    current.ResizeSize = current.Bounds.Size;
                    current.ResizeFlipX = current.FlipX;
                    current.ResizeFlipY = current.FlipY;
                    current.ResizeFromLeft = flat[index].X < flat[(index + 2) % 4].X;
                    current.ResizeFromTop = flat[index].Y < flat[(index + 2) % 4].Y;
                    break;
                }
                // Outside clicks are consumed without stamping or starting a drag.
                if (current.Handle < 0 && !box.Contains(local)) return;
            }

            var properties = e.GetCurrentPoint(view).Properties;
            current.Pointer = e.Pointer;
            current.ReleaseButton = properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed
                ? PointerUpdateKind.RightButtonReleased
                : PointerUpdateKind.LeftButtonReleased;
            current.Last = at;
            e.Pointer.Capture(view);
        }

        private void MovePlacement(Point point, KeyModifiers modifiers, bool releasing = false)
        {
            var current = placement;
            if (current == null) return;
            var at = view.ToImageUnclamped(point);

            if (current.Rotating)
            {
                double angle = FloatingRotation.Angle(current.InitialAngle, current.InitialPointerAngle,
                    FloatingRotation.PointerAngle(at, current.Bounds), modifiers.HasFlag(KeyModifiers.Shift));
                if (angle == current.Angle) return;
                current.Angle = angle;
                if (releasing && angle != current.InitialAngle) return; // Full-size commit follows instead.
            }
            else if (current.Handle >= 0)
            {
                var anchor = current.ResizeAnchor;
                var local = FloatingRotation.Vector(new SD.PointF(at.X - anchor.X, at.Y - anchor.Y), -current.Angle);
                float dx = local.X + current.ResizeGrabOffset.X, dy = local.Y + current.ResizeGrabOffset.Y;
                if (dx != 0) current.FlipX = current.ResizeFlipX ^ ((dx < 0) != current.ResizeFromLeft);
                if (dy != 0) current.FlipY = current.ResizeFlipY ^ ((dy < 0) != current.ResizeFromTop);
                var size = current.ResizeSize;
                if (modifiers.HasFlag(KeyModifiers.Shift) && size.Width > 0 && size.Height > 0)
                {
                    float factor = Math.Max(Math.Abs(dx) / size.Width, Math.Abs(dy) / size.Height);
                    dx = MathF.CopySign(size.Width * factor, dx);
                    dy = MathF.CopySign(size.Height * factor, dy);
                }
                current.Bounds = FloatingRotation.Resize(anchor, dx, dy, current.Angle);
            }
            else
            {
                float dx = at.X - current.Last.X, dy = at.Y - current.Last.Y;
                var bounds = current.Bounds;
                bounds.Offset(dx, dy);
                current.Bounds = bounds;
            }

            current.Last = at;
            RefreshPlacementPreview();
        }

        private bool EndPlacementDrag(PointerReleasedEventArgs e)
        {
            var current = placement;
            if (current == null || current.Pointer != e.Pointer) return false;
            if (e.GetCurrentPoint(view).Properties.PointerUpdateKind != current.ReleaseButton) return false;
            MovePlacement(e.GetPosition(view), e.KeyModifiers, releasing: true);
            bool applyRotation = current.Rotating && current.Angle != current.InitialAngle;
            current.Rotating = false;
            current.Pointer = null;
            e.Pointer.Capture(null);
            if (applyRotation) FinishPlacement();
            return true;
        }

        private bool NudgePlacement(KeyModifiers modifiers, Key key)
        {
            if (placement == null) return false;
            if (modifiers.HasFlag(KeyModifiers.Alt) || modifiers.HasFlag(KeyModifiers.Shift)) return false;
            SD.PointF direction = key switch
            {
                Key.Left => new SD.PointF(-1, 0),
                Key.Right => new SD.PointF(1, 0),
                Key.Up => new SD.PointF(0, -1),
                Key.Down => new SD.PointF(0, 1),
                _ => SD.PointF.Empty,
            };
            if (direction.IsEmpty) return false;
            float speed = modifiers.HasFlag(KeyModifiers.Control) ? 10 : 1;
            var bounds = placement.Bounds;
            bounds.Offset(direction.X * speed, direction.Y * speed);
            placement.Bounds = bounds;
            RefreshPlacementPreview();
            return true;
        }

        // ---------------------------------------------------------------- lifecycle
        private void FinishPlacement()
        {
            var current = TakePlacement();
            if (current == null) return;
            try
            {
                if (!windowClosed && doc == current.Document && doc.Active == current.Layer)
                    CommitPlacement(current);
            }
            finally { current.Image.Dispose(); }
        }

        private void CancelPlacement()
        {
            var current = TakePlacement();
            if (current == null) return;
            current.Image.Dispose();
        }

        private PendingPlacement TakePlacement()
        {
            var current = placement;
            if (current == null) return null;
            placement = null;
            UpdateSelectionStatus();
            view?.ClearEditFrame();
            SyncCanvasEditActions();
            if (current.Pointer?.Captured == view) current.Pointer.Capture(null);
            current.Pointer = null;
            return current;
        }

        private void CommitPlacement(PendingPlacement current)
        {
            var document = current.Document;
            int width = document.W, height = document.H;
            if (current.Expand)
            {
                var extent = FloatingRotation.Extent(current.Bounds, current.Angle);
                int w = Math.Max(document.W, Math.Clamp((int)Math.Ceiling(extent.Right), 1, 20000));
                int h = Math.Max(document.H, Math.Clamp((int)Math.Ceiling(extent.Bottom), 1, 20000));
                if (w != document.W || h != document.H) document.CanvasSize(w, h, 0, 0, commit: false);
            }

            bool clip = document.HasSel && !current.NewLayer && !current.Expand;
            var backup = clip ? Px.Get(document.Active.Bmp) : null;
            if (current.NewLayer)
            {
                document.AddLayer(false);
                document.Active.Name = current.Name;
            }

            using (var graphics = SD.Graphics.FromImage(document.Active.Bmp)) DrawPlacement(graphics, current);
            if (backup != null) document.ClipRestore(backup, new SD.Rectangle(0, 0, document.W, document.H));

            if (current.Angle != 0)
                SelectRotatedPlacement(current, clip ? document.Mask : null);
            document.Commit((current.Angle == 0 ? "Place " : "Place Rotated ") + current.Name);
            if (document.W != width || document.H != height) view.Fit(true);
        }

        // Committing consumes the floating handles, not the selection. Use the actual
        // rotated rectangle rather than the unrotated bounds or the full bounding box.
        private static void SelectRotatedPlacement(PendingPlacement current, byte[] clipMask)
        {
            var doc = current.Document;
            var bounds = current.Bounds;
            var extent = FloatingRotation.Extent(bounds, current.Angle);
            var target = SD.Rectangle.Intersect(SD.Rectangle.FromLTRB(
                (int)Math.Floor(extent.Left), (int)Math.Floor(extent.Top),
                (int)Math.Ceiling(extent.Right), (int)Math.Ceiling(extent.Bottom)),
                new SD.Rectangle(0, 0, doc.W, doc.H));
            if (target.IsEmpty) return;
            var mask = new byte[doc.W * doc.H];
            var center = FloatingRotation.Center(bounds);
            var (sin, cos) = Math.SinCos(current.Angle);
            bool any = false;
            for (int y = target.Top; y < target.Bottom; y++)
            {
                double dy = y + 0.5 - center.Y;
                int i = y * doc.W + target.Left;
                for (int x = target.Left; x < target.Right; x++, i++)
                {
                    double dx = x + 0.5 - center.X;
                    double localX = dx * cos + dy * sin + center.X;
                    double localY = -dx * sin + dy * cos + center.Y;
                    if (localX < bounds.Left || localX >= bounds.Right ||
                        localY < bounds.Top || localY >= bounds.Bottom) continue;
                    byte value = clipMask == null ? (byte)255 : clipMask[i];
                    mask[i] = value;
                    any |= value != 0;
                }
            }
            if (any) doc.Mask = mask;
        }

        // ---------------------------------------------------------------- preview
        private void RefreshPlacementPreview()
        {
            var current = placement;
            if (current == null || view == null) return;
            UpdateSelectionStatus();
            view.SetFloatingTransformGuide(current.Bounds, current.Angle);
            int budget = current.Rotating && (double)current.Bounds.Width * current.Bounds.Height >= 1_000_000 ? 98_304 : 262_144;
            if (!view.TryEditPreviewViewport(out var bounds, out var size, budget))
            {
                view.ClearEditFrame();
                view.SetFloatingTransformGuide(current.Bounds, current.Angle);
                return;
            }

            bool masked = current.Document.HasSel && !current.NewLayer && !current.Expand;
            var mask = masked ? GradientPreview.SampleMask(current.Document, bounds, size) : null;
            var layers = new List<Layer>();
            try
            {
                foreach (var layer in current.Document.Layers)
                {
                    var sample = CanvasViewport.Sample(layer.Bmp, bounds, size);
                    if (layer == current.Layer && !current.NewLayer)
                    {
                        var original = mask != null ? Px.Get(sample) : null;
                        DrawPlacementInto(sample, bounds, size, current);
                        if (original != null)
                        {
                            var after = Px.Get(sample);
                            for (int index = 0; index < after.Length; index++)
                                if (mask[index] != 255) after[index] = Px.Lerp(original[index], after[index], mask[index]);
                            Px.Set(sample, after);
                        }
                    }
                    layers.Add(layer.View(sample, bounds));
                    if (layer == current.Layer && current.NewLayer)
                    {
                        var blank = Px.Make(size.Width, size.Height);
                        DrawPlacementInto(blank, bounds, size, current);
                        layers.Add(new Layer(blank, current.Name));
                    }
                }

                using var frame = Document.Compose(layers, size.Width, size.Height);
                view.SetEditFrame(frame, bounds);
            }
            finally
            {
                foreach (var layer in layers) layer.Bmp.Dispose();
            }
        }

        private static void DrawPlacementInto(SD.Bitmap target, SD.Rectangle bounds, SD.Size size, PendingPlacement current)
        {
            using var graphics = SD.Graphics.FromImage(target);
            float sx = (float)size.Width / bounds.Width, sy = (float)size.Height / bounds.Height;
            using var mapping = new SD2D.Matrix(sx, 0, 0, sy, -bounds.X * sx, -bounds.Y * sy);
            graphics.Transform = mapping;
            DrawPlacement(graphics, current, pixelGridAligned: sx == 1 && sy == 1);
            graphics.ResetTransform();
        }

        private static void DrawPlacement(SD.Graphics graphics, PendingPlacement current, bool pixelGridAligned = true)
        {
            var bounds = current.Bounds;
            // The Skia bicubic sampler otherwise blurs native-size imports, even when
            // no sampling is needed: an opaque pixel can lose alpha to its neighbours.
            var oriented = FloatingRotation.Corners(bounds, current.Angle, current.FlipX, current.FlipY);
            var corners = new[] { oriented[0], oriented[1], oriented[3] };
            bool exactPixels = pixelGridAligned && bounds.Width == current.Image.Width &&
                bounds.Height == current.Image.Height && FloatingRotation.GridAligned(corners[0], current.Angle);
            graphics.InterpolationMode = exactPixels ? SD2D.InterpolationMode.NearestNeighbor : current.Sampling;
            graphics.PixelOffsetMode = SD2D.PixelOffsetMode.Half;
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            attributes.SetWrapMode(SD2D.WrapMode.TileFlipXY);
            graphics.DrawImage(current.Image, corners, new SD.RectangleF(SD.PointF.Empty, current.Image.Size),
                SD.GraphicsUnit.Pixel, attributes);
        }

        // ---------------------------------------------------------------- oversized prompt
        private enum PlacementSizeDecision { Cancel, Keep, Resize }

        private async Task<PlacementSizeDecision> AskPlacementSizeAsync(int width, int height, int canvasWidth, int canvasHeight)
        {
            var window = new Window
            {
                Title = "Image is larger than the canvas",
                Width = 460,
                Height = 190,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
            var resize = new Button { Content = "Resize canvas", MinWidth = 108, IsDefault = true };
            var keep = new Button { Content = "Keep size", MinWidth = 92 };
            var cancel = new Button { Content = "Cancel", MinWidth = 84, IsCancel = true };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(0, 8, 0, 0),
                Children = { resize, keep, cancel },
            };
            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock
            {
                Text = $"The image is {width} × {height}. The canvas is {canvasWidth} × {canvasHeight}.",
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(buttons);
            window.Content = panel;

            var result = PlacementSizeDecision.Cancel;
            resize.Click += (_, _) => { result = PlacementSizeDecision.Resize; window.Close(); };
            keep.Click += (_, _) => { result = PlacementSizeDecision.Keep; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(this);
            return result;
        }
    }
}
