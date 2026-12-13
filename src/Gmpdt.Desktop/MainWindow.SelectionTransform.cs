// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        /// <summary>
        /// A pending Move Selected Pixels / Move Selection transform. Pixels live only in the
        /// preview and are written on Finish, matching the WinForms SelectionCanvasEdit lifecycle.
        /// </summary>
        private sealed class PendingSelectionTransform
        {
            internal Document Document { get; }
            internal Layer Layer { get; }
            internal bool Pixels { get; }
            internal bool Copy { get; }
            internal string Name { get; }
            internal SD.Rectangle Source { get; }
            internal SD.RectangleF SourceBounds { get; }
            internal byte[] OriginalMask { get; }
            internal SD.Bitmap Floating { get; }
            internal SD.Bitmap Cleared { get; }

            internal SD.RectangleF Bounds { get; set; }
            internal bool FlipX, FlipY;
            internal double Angle, InitialAngle, InitialPointerAngle;
            internal bool Rotating;
            internal IPointer Pointer { get; set; }
            internal PointerUpdateKind ReleaseButton { get; set; }
            internal int Handle { get; set; } = -1;
            internal SD.PointF Last { get; set; }
            internal SD.PointF ResizeAnchor { get; set; }
            internal SD.PointF ResizeGrabOffset { get; set; }
            internal SD.SizeF ResizeSize { get; set; }
            internal bool ResizeFlipX, ResizeFlipY, ResizeFromLeft, ResizeFromTop;

            internal bool HasContent => Bounds != SourceBounds || FlipX || FlipY || Angle != 0;

            internal SD.PointF[] Corners => FloatingRotation.Corners(Bounds, Angle);

            internal SD.PointF[] ImageCorners
            {
                get
                {
                    var corners = FloatingRotation.Corners(Bounds, Angle, FlipX, FlipY);
                    return new[] { corners[0], corners[1], corners[3] };
                }
            }

            internal PendingSelectionTransform(Document document, bool pixels, bool copy, SD.Rectangle? source = null)
            {
                Document = document;
                Layer = document.Active;
                Pixels = pixels;
                Copy = copy;
                Source = source ?? document.SelBounds();
                SourceBounds = new SD.RectangleF(Source.X, Source.Y, Source.Width, Source.Height);
                Bounds = SourceBounds;
                OriginalMask = document.Mask;
                Name = pixels
                    ? copy ? "Transform Copy of Selected Pixels" : "Transform Selected Pixels"
                    : "Transform Selection";
                if (!pixels) return;

                using var selection = CanvasViewport.Sample(Layer.Bmp, Source, Source.Size);
                int[] data = Px.Get(selection);
                int[] lifted = new int[data.Length];
                for (int y = 0; y < Source.Height; y++)
                    for (int x = 0; x < Source.Width; x++)
                    {
                        int index = y * Source.Width + x, color = data[index];
                        int m = SelectionAt(x, y);
                        int alpha = color >>> 24;
                        int rgb = color & 0xFFFFFF;
                        lifted[index] = rgb | ((alpha * m / 255) << 24);
                        if (!copy) data[index] = rgb | ((alpha * (255 - m) / 255) << 24);
                    }

                Floating = Px.Make(Source.Width, Source.Height);
                Px.Set(Floating, lifted);
                if (copy) return;
                Cleared = Px.Make(Source.Width, Source.Height);
                Px.Set(Cleared, data);
            }

            internal byte SelectionAt(int x, int y) => OriginalMask == null
                ? (byte)255 : OriginalMask[(Source.Y + y) * Document.W + Source.X + x];

            /// <summary>Rasterizes the transformed selection mask with the WinForms nearest mapping.</summary>
            internal void ApplyMask()
            {
                if (OriginalMask == null) return;
                byte[] result = new byte[Document.W * Document.H];
                var extent = FloatingRotation.Extent(Bounds, Angle);
                var destination = SD.Rectangle.Intersect(SD.Rectangle.FromLTRB(
                    (int)Math.Floor(extent.Left), (int)Math.Floor(extent.Top),
                    (int)Math.Ceiling(extent.Right), (int)Math.Ceiling(extent.Bottom)),
                    new SD.Rectangle(0, 0, Document.W, Document.H));
                bool any = false;
                var center = FloatingRotation.Center(Bounds);
                (double sin, double cos) = Math.SinCos(Angle);
                for (int y = destination.Top; y < destination.Bottom; y++)
                {
                    double py = y + 0.5 - center.Y;
                    for (int x = destination.Left; x < destination.Right; x++)
                    {
                        double px = x + 0.5 - center.X;
                        double imageX = Angle == 0 ? x + 0.5 : px * cos + py * sin + center.X;
                        double imageY = Angle == 0 ? y + 0.5 : -px * sin + py * cos + center.Y;
                        int sx = (int)Math.Floor((imageX - Bounds.X) * Source.Width / Bounds.Width);
                        int sy = (int)Math.Floor((imageY - Bounds.Y) * Source.Height / Bounds.Height);
                        if (sy < 0 || sy >= Source.Height) continue;
                        if (sx < 0 || sx >= Source.Width) continue;
                        byte m = SelectionAt(FlipX ? Source.Width - 1 - sx : sx, FlipY ? Source.Height - 1 - sy : sy);
                        if (m == 0) continue;
                        any = true;
                        result[y * Document.W + x] = m;
                    }
                }
                Document.Mask = any ? result : null;
            }

            internal void Dispose()
            {
                Floating?.Dispose();
                Cleared?.Dispose();
            }
        }

        private PendingSelectionTransform selectionTransform;

        internal bool HasSelectionTransform => selectionTransform != null;
        private bool IsMoveTool => tool is PaintTool.MoveSelectedPixels or PaintTool.MoveSelection;

        private SD2D.InterpolationMode SelectionTransformSampling => ImageResampling.At(
            Math.Clamp(this.FindControl<ComboBox>("SelectionTransformSampler")?.SelectedIndex ?? 0,
                0, ImageResampling.Names.Length - 1));

        private void StartSelectionTransform(PointerPressedEventArgs e, SD.PointF at, bool rightButton, bool pixels)
        {
            var document = doc;
            if (document == null) return;
            // Pixels mode works on the whole layer when nothing is selected; selection mode
            // requires a real, non-empty selection like StartSelectionTransform in App.cs.
            if (!pixels && !document.HasSel) return;
            var source = document.SelBounds();
            if (source.IsEmpty) return;

            CancelCanvasDraft();
            bool copy = pixels && e.KeyModifiers.HasFlag(KeyModifiers.Control);
            var current = new PendingSelectionTransform(document, pixels, copy, source);
            selectionTransform = current;
            BeginSelectionTransformManipulation(e, at, rightButton);
            SyncCanvasEditActions();
            RefreshSelectionTransformPreview();
        }

        private void BeginSelectionTransformManipulation(PointerPressedEventArgs e, SD.PointF at, bool rightButton)
        {
            var current = selectionTransform;
            if (current == null) return;
            current.Last = at;
            current.Pointer = e.Pointer;
            current.ReleaseButton = rightButton
                ? PointerUpdateKind.RightButtonReleased
                : PointerUpdateKind.LeftButtonReleased;
            e.Pointer.Capture(view);
        }

        /// <summary>Mirrors BeginCanvasEditDrag for an already pending selection transform.</summary>
        private bool BeginSelectionTransformDrag(PointerPressedEventArgs e, SD.PointF at, bool rightButton)
        {
            var current = selectionTransform;
            if (current == null) return false;
            if (current.Layer != doc?.Active) { CancelSelectionTransform(); return true; }

            float radius = (float)(8 / view.Zoom);
            var corners = current.Corners;
            var local = FloatingRotation.Around(at, FloatingRotation.Center(current.Bounds), -current.Angle);
            var box = current.Bounds;
            box.Inflate(radius, radius);
            current.Handle = -1;
            current.Rotating = FloatingRotation.Hits(at, FloatingRotation.Handle(current.Bounds, current.Angle, view.Zoom), radius) ||
                (rightButton && box.Contains(local) && e.KeyModifiers.HasFlag(KeyModifiers.Alt));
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
                    var grab = FloatingRotation.Vector(new SD.PointF(corners[index].X - at.X, corners[index].Y - at.Y), -current.Angle);
                    current.ResizeGrabOffset = grab;
                    current.ResizeSize = current.Bounds.Size;
                    current.ResizeFlipX = current.FlipX;
                    current.ResizeFlipY = current.FlipY;
                    current.ResizeFromLeft = flat[index].X < flat[(index + 2) % 4].X;
                    current.ResizeFromTop = flat[index].Y < flat[(index + 2) % 4].Y;
                    break;
                }
                // Clicking outside commits, preserving the existing draft behavior.
                if (current.Handle < 0 && !box.Contains(local))
                {
                    FinishSelectionTransform();
                    return false;
                }
            }

            BeginSelectionTransformManipulation(e, at, rightButton);
            return true;
        }

        private void MoveSelectionTransform(Point point, KeyModifiers modifiers, bool releasing = false)
        {
            var current = selectionTransform;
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
                var offset = current.ResizeGrabOffset;
                var local = FloatingRotation.Vector(new SD.PointF(at.X - anchor.X, at.Y - anchor.Y), -current.Angle);
                float dx = local.X + offset.X, dy = local.Y + offset.Y;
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
            RefreshSelectionTransformPreview();
        }

        private bool NudgeSelectionTransform(KeyModifiers modifiers, Key key)
        {
            var current = selectionTransform;
            if (current == null) return false;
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
            var bounds = current.Bounds;
            bounds.Offset(direction.X * speed, direction.Y * speed);
            current.Bounds = bounds;
            RefreshSelectionTransformPreview();
            return true;
        }

        private void RefreshSelectionTransformPreview()
        {
            var current = selectionTransform;
            if (current == null) return;
            if (current.Document != doc || current.Layer != doc?.Active) { CancelSelectionTransform(); return; }

            // WinForms previews the outline without changing the committed document mask.
            UpdateSelectionStatus();
            var source = current.Source;
            var target = current.Bounds;
            double sx = target.Width / source.Width * (current.FlipX ? -1 : 1);
            double sy = target.Height / source.Height * (current.FlipY ? -1 : 1);
            var transform = Matrix.CreateScale(sx, sy) * Matrix.CreateTranslation(
                (current.FlipX ? target.Right : target.Left) - source.X * sx,
                (current.FlipY ? target.Bottom : target.Top) - source.Y * sy) * FloatingRotation.MatrixAt(target, current.Angle);
            int budget = current.Rotating && (double)target.Width * target.Height >= 1_000_000 ? 98_304 : 262_144;
            if (!current.Pixels || !current.HasContent || !view.TryEditPreviewViewport(out var bounds, out var size, budget))
            {
                view.ClearEditFrame();
                view.SetSelectionTransformGuide(transform, target, current.Angle);
                return;
            }
            view.SetSelectionTransformGuide(transform, target, current.Angle);

            var sampling = SelectionTransformSampling;
            var layers = new List<Layer>();
            try
            {
                bool includeHidden = current.Document.Layers.Any(candidate => candidate.Settings.Clipped);
                foreach (var layer in current.Document.Layers)
                {
                    if (!includeHidden && !(layer.Visible && layer.Opacity > 0)) continue;
                    var copy = CanvasViewport.Sample(layer.Bmp, bounds, size);
                    layers.Add(layer.View(copy, bounds));
                    if (layer == current.Layer) DrawSelectionTransformInto(copy, bounds, size, current, sampling);
                }

                using var frame = Document.Compose(layers, size.Width, size.Height);
                view.SetEditFrame(frame, bounds);
            }
            finally
            {
                foreach (var layer in layers) layer.Bmp.Dispose();
            }
        }

        private void OnSelectionTransformSamplingChanged(object sender, SelectionChangedEventArgs e) =>
            RefreshSelectionTransformPreview();

        private static void DrawSelectionTransformInto(SD.Bitmap target, SD.Rectangle bounds, SD.Size size,
            PendingSelectionTransform current, SD2D.InterpolationMode sampling)
        {
            using var graphics = SD.Graphics.FromImage(target);
            float sx = (float)size.Width / bounds.Width, sy = (float)size.Height / bounds.Height;
            using var mapping = new SD2D.Matrix(sx, 0, 0, sy, -bounds.X * sx, -bounds.Y * sy);
            graphics.Transform = mapping;
            DrawSelectionTransform(graphics, current, sampling);
            graphics.ResetTransform();
        }

        // Mirrors SelectionCanvasEdit.Draw: erase the lifted source coverage, then draw the
        // transformed pixels with the chosen sampling and any flip from the crossed anchor.
        private static void DrawSelectionTransform(SD.Graphics graphics, PendingSelectionTransform current,
            SD2D.InterpolationMode sampling)
        {
            if (!current.Pixels || !current.HasContent) return;
            var state = graphics.Save();
            try
            {
                graphics.PixelOffsetMode = SD2D.PixelOffsetMode.Half;
                if (!current.Copy)
                {
                    graphics.CompositingMode = SD2D.CompositingMode.SourceCopy;
                    graphics.InterpolationMode = SD2D.InterpolationMode.NearestNeighbor;
                    graphics.DrawImage(current.Cleared, current.Source, 0, 0,
                        current.Source.Width, current.Source.Height, SD.GraphicsUnit.Pixel);
                }
                graphics.CompositingMode = SD2D.CompositingMode.SourceOver;
                // Integer translations and flips map the centers exactly. Some cubic kernels
                // still mix adjacent pixels at those positions, softening art during a move.
                var bounds = current.Bounds;
                var corners = current.ImageCorners;
                bool gridAligned = bounds.Size == current.SourceBounds.Size && FloatingRotation.GridAligned(corners[0], current.Angle);
                graphics.InterpolationMode = gridAligned ? SD2D.InterpolationMode.NearestNeighbor : sampling;
                graphics.DrawImage(current.Floating, corners,
                    new SD.RectangleF(0, 0, current.Source.Width, current.Source.Height), SD.GraphicsUnit.Pixel);
            }
            finally { graphics.Restore(state); }
        }

        private bool FinishSelectionTransform()
        {
            var current = TakeSelectionTransform();
            if (current == null) return false;
            try
            {
                if (current.Document != doc || current.Layer != doc.Active || !current.HasContent)
                    return true;

                if (current.Pixels)
                {
                    using var graphics = SD.Graphics.FromImage(current.Layer.Bmp);
                    DrawSelectionTransform(graphics, current, SelectionTransformSampling);
                }
                current.ApplyMask();
                string name = current.Angle == 0 ? current.Name
                    : current.Pixels ? current.Copy ? "Rotate Copy of Selected Pixels" : "Rotate Selected Pixels"
                    : "Rotate Selection";
                current.Document.Commit(name, pixels: current.Pixels,
                    selectionOnly: !current.Pixels, preserveLayerAlpha: false);
                return true;
            }
            finally { current.Dispose(); }
        }

        private void CancelSelectionTransform()
        {
            var current = TakeSelectionTransform();
            if (current == null) return;
            current.Dispose();
        }

        private PendingSelectionTransform TakeSelectionTransform()
        {
            var current = selectionTransform;
            if (current == null) return null;
            selectionTransform = null;
            UpdateSelectionStatus();
            view?.ClearEditFrame();
            SyncCanvasEditActions();
            if (current.Pointer?.Captured == view) current.Pointer.Capture(null);
            current.Pointer = null;
            return current;
        }
    }
}
