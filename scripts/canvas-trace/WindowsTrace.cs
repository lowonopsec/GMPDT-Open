// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Rendering.Composition;
using SD = System.Drawing;

namespace PaintClone;

public sealed partial class MainWindow
{
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern nint Send(nint hwnd, int message, nint buttons, nint location);
    [DllImport("dwmapi.dll")]
    static extern int DwmFlush();

    internal static TaskCompletionSource Frame;
    internal async void RunTrace()
    {
        try
        {
            await Task.Delay(1000);
            var handle = this.TryGetPlatformHandle().Handle;
            var compositor = ElementComposition.GetElementVisual(view).Compositor;
            using var output = new StreamWriter("frames.jsonl") { AutoFlush = true };
            var document = new Document(12000, 12000, true);
            document.AddLayer(false);
            using (var g = SD.Graphics.FromImage(document.Active.Bmp))
                g.FillRectangle(SD.Brushes.Blue, 3500, 3000, 2400, 6200);
            document.Commit("Fixture");
            AddDocument(document);
            SelectTool((int)PaintTool.Brush);
            brushSize = 32;
            view.Fit();
            await Task.Delay(2000);
            var center = new Point(view.Bounds.Width / 2, view.Bounds.Height / 2);
            void Mouse(int message, int keys, int dx, int dy)
            {
                var p = view.TranslatePoint(center + new Vector(dx, dy), this).Value;
                int x = (int)Math.Round(p.X * RenderScaling), y = (int)Math.Round(p.Y * RenderScaling);
                Send(handle, message, keys, x | (y << 16));
            }
            async Task Sample(string action, Action input)
            {
                Frame = new(TaskCreationOptions.RunContinuationsAsynchronously);
                TraceClock.Times.Clear();
                var watch = Stopwatch.StartNew();
                input();
                double dispatch = watch.Elapsed.TotalMilliseconds;
                await Frame.Task.WaitAsync(TimeSpan.FromSeconds(30));
                double recorded = watch.Elapsed.TotalMilliseconds;
                await compositor.RequestCompositionBatchCommitAsync().Rendered.WaitAsync(TimeSpan.FromSeconds(30));
                double batch = watch.Elapsed.TotalMilliseconds;
                int dwm = await Task.Run(DwmFlush);
                double total = watch.Elapsed.TotalMilliseconds;
                output.WriteLine(JsonSerializer.Serialize(new { action, dispatch, recorded, batch, total, dwm,
                    view.Zoom, view.PanX, view.PanY, view.Bounds.Width, view.Bounds.Height, RenderScaling,
                    memory = Environment.WorkingSet, stages = TraceClock.Times }));
            }
            foreach (string mode in new[] { "fit", "edit" })
            {
                if (mode == "edit") await Sample("actual", () => view.SetActualSize(center));
                for (int i = 0; i < 8; i++)
                    await Sample(mode + "-zoom", () => view.ZoomAt(center, i % 2 == 0 ? 1.2 : 1 / 1.2));
                for (int i = 0; i < 8; i++)
                    await Sample(mode + "-pan", () => { view.PanX += i < 4 ? 45 : -45; view.RefreshCursor(); });
                for (int stroke = 0; stroke < 3; stroke++)
                {
                    int y = (stroke - 1) * 28;
                    long revision = doc.DisplayRevision;
                    await Sample(mode + "-down", () => Mouse(0x201, 1, -80, y));
                    if (!painting) throw new Exception("Missed brush down");
                    for (int i = 1; i <= 20; i++)
                        await Sample(mode + "-move", () => Mouse(0x200, 1, -80 + i * 8, y + (int)(12 * Math.Sin(i * .4))));
                    await Sample(mode + "-up", () => Mouse(0x202, 0, 80, y + 11));
                    if (painting || doc.DisplayRevision == revision || doc.Hist[doc.HI].Name != "Brush")
                        throw new Exception("Missing brush edit");
                }
                await Sample(mode + "-undo", Undo);
                await Sample(mode + "-redo", Redo);
                if (mode == "edit") await Sample("return-fit", () => view.Fit());
                for (int i = 0; i < 17; i++)
                    await Sample(mode + "-repair", view.RefreshCursor);
            }
            await Sample("flip", () => FlipActiveLayer(true));
            await Sample("invert", () => AutomationApplyEffect(JsonSerializer.SerializeToElement(new { effect = "Invert Colors" })));
            Environment.Exit(0);
        }
        catch (Exception e) { File.WriteAllText("trace-error.txt", e.ToString()); Environment.Exit(2); }
    }
}
