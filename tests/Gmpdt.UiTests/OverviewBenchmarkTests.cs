// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class OverviewBenchmarkTests
{
    // Opt-in: run this class alone in Release with GMPDT_OVERVIEW_CSV
    // pointing at a new file. The baseline needs only this file added.
    [AvaloniaFact]
    public void MeasureOverview()
    {
        if (Environment.GetEnvironmentVariable("GMPDT_OVERVIEW_CSV") is not { Length: > 0 } path) return;
        using var output = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
        output.WriteLine("side,workload,sample,render_ms,view_bitmap_bytes,managed_allocated_bytes");
        foreach (int side in new[] { 4096, 8192, 12000 })
        {
            using var document = new Document(side, side);
            document.Layers.Add(new Layer(side, side, "Ink"));
            using (var graphics = System.Drawing.Graphics.FromImage(document.Active.Bmp))
                graphics.Clear(System.Drawing.Color.FromArgb(207, 93, 40, 228));
            var view = new DocumentView { Document = document };
            view.Measure(new Size(672, 672));
            view.Arrange(new Rect(0, 0, 672, 672));
            using var target = new RenderTargetBitmap(new PixelSize(672, 672));
            double fit = 640d / side;
            try
            {
                for (int i = -1; i < 5; i++)
                {
                    view.DisposeSurface();
                    view.RestoreViewport((fit, 16, 16));
                    Measure("first_fit", i);
                }
                for (int i = -2; i < 100; i++)
                {
                    double zoom = (i % 2 == 0 ? fit : fit * 1.1);
                    double pan = (672 - side * zoom) / 2;
                    view.RestoreViewport((zoom, pan, pan));
                    Measure("warm_zoom", i);
                }
            }
            finally { view.DisposeSurface(); }

            void Measure(string workload, int index)
            {
                long allocated = GC.GetTotalAllocatedBytes(true);
                long start = Stopwatch.GetTimestamp();
                using (var dc = target.CreateDrawingContext()) view.Render(dc);
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                allocated = GC.GetTotalAllocatedBytes(true) - allocated;
                if (index < 0) return;
                long bytes = BackingBytes("overview") + BackingBytes("surface");
                output.WriteLine(FormattableString.Invariant($"{side},{workload},{index},{ms:F5},{bytes},{allocated}"));
            }

            long BackingBytes(string name)
            {
                var field = typeof(DocumentView).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                return field!.GetValue(view) is WriteableBitmap bitmap
                    ? 4L * bitmap.PixelSize.Width * bitmap.PixelSize.Height : 0;
            }
        }
    }
}
