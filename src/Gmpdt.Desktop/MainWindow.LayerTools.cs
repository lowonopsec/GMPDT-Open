// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private void OnPickLayerTool(object sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            SelectTool((int)PaintTool.PickLayer);

        private void PickLayerAt(SD.PointF at)
        {
            FinishCanvasDraft();
            var document = doc;
            if (document == null) return;
            int x = Math.Clamp((int)at.X, 0, document.W - 1);
            int y = Math.Clamp((int)at.Y, 0, document.H - 1);
            int maskIndex = y * document.W + x;
            // Same walk as WinForms PickLayer: clipped pixels only count where
            // their backing raster is visible and nontransparent.
            for (int i = document.Layers.Count - 1; i >= 0; i--)
            {
                var layer = document.Layers[i];
                if (!layer.Visible || layer.Opacity <= 0 || layer.Settings.Adjustment != null || layer.HasClippedCoverage ||
                    layer.Bmp.GetPixel(x, y).A == 0 || layer.MaskCoverageAt(maskIndex) == 0) continue;
                int basis = i;
                while (basis > 0 && document.Layers[basis].IsClipped) basis--;
                var baseLayer = document.Layers[basis];
                if (!baseLayer.Visible || baseLayer.IsClipped || baseLayer.Bmp.GetPixel(x, y).A == 0 ||
                    baseLayer.MaskCoverageAt(maskIndex) == 0)
                    continue;
                int groupAlpha = baseLayer.Bmp.GetPixel(x, y).A;
                for (int next = basis + 1; next < document.Layers.Count && document.Layers[next].IsClipped; next++)
                {
                    var control = document.Layers[next];
                    if (!control.HasClippedCoverage || !control.Visible || control.Opacity <= 0) continue;
                    int strength = (int)MathF.Round(control.Opacity * control.MaskCoverageAt(maskIndex));
                    int keep = control.ClippedCoverageKeep(control.Bmp.GetPixel(x, y).ToArgb(), strength);
                    groupAlpha = (groupAlpha * keep + 127) / 255;
                }
                if (groupAlpha == 0) continue;
                document.Cur = i;
                RebuildLayerList();
                SyncLayerControls();
                view.Refresh();
                UpdateStatus();
                return;
            }
        }

        private void EraseFloodAt(SD.PointF at)
        {
            var document = doc;
            if (document == null || document.Active.Settings.Adjustment != null) return;
            if (document.Active.Settings.AlphaLock) return;
            var flood = CreateToolFloodMask(document, (int)Math.Floor(at.X), (int)Math.Floor(at.Y));
            if (flood != null && RasterRegion.Bucket(document, null, flood)) view.RefreshFromDocument();
        }
    }
}
