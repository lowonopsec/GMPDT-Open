// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PaintClone;

public sealed partial class MainWindow
{
    private CheckBox unpaintedOnly;
    private Button fillInkEnclosures, flatsFromHints;
    private bool fillingEnclosures;

    private void AddFlatColorTools(WrapPanel toolbar, int index)
    {
        unpaintedOnly = new CheckBox { Content = "Unpainted only", MinHeight = 26 };
        ToolTip.SetTip(unpaintedOnly, "Bucket and Fill enclosed only change fully transparent destination pixels. Use Line art above or Reference layer/folder for enclosed regions.");
        fillInkEnclosures = new Button { Content = "Fill enclosed", Height = 26, MinHeight = 26 };
        ToolTip.SetTip(fillInkEnclosures, "Fill all closed shapes with the primary color. Use transparent ink and select around whole shapes to limit the fill.");
        flatsFromHints = new Button { Content = "Flats from hints", Height = 26, MinHeight = 26 };
        ToolTip.SetTip(flatsFromHints, "Dab colors on a clear layer below transparent ink. Fill closed shapes from the nearest dab on a new layer below the marks. Unmarked shapes stay clear.");
        AutomationProperties.SetName(unpaintedOnly, "Unpainted only");
        AutomationProperties.SetName(fillInkEnclosures, "Fill enclosed");
        AutomationProperties.SetName(flatsFromHints, "Flats from hints");
        fillInkEnclosures.Click += async (_, _) => await FillInkEnclosuresAsync(false);
        flatsFromHints.Click += async (_, _) => await FillInkEnclosuresAsync(true);
        toolbar.Children.Insert(index, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5,
            Children = { unpaintedOnly, fillInkEnclosures, flatsFromHints },
        });
    }

    private void SyncFlatColorTools()
    {
        bool paint = tool == PaintTool.PaintBucket;
        unpaintedOnly.IsVisible = paint;
        fillInkEnclosures.IsVisible = flatsFromHints.IsVisible = paint && (lineArtSelected || SamplesReference);
        fillInkEnclosures.IsEnabled = flatsFromHints.IsEnabled = !fillingEnclosures;
    }

    internal async Task FillInkEnclosuresAsync(bool fromHints)
    {
        if (fillingEnclosures || tool != PaintTool.PaintBucket || (!lineArtSelected && !SamplesReference)) return;
        EndInteractions();
        FinishCanvasDraft();
        if (CaptureSpecialTarget() is not { } target || target.Layer.Settings.Adjustment != null) return;
        var document = target.Document;
        var status = this.FindControl<TextBlock>("StatusLeft");
        if (EditingLayerMask)
        {
            status.Text = "Finish editing the layer mask before filling closed shapes.";
            return;
        }
        if (SamplesReference && FindFloodReference(document) is { } reference &&
            (reference == target.Layer || reference.Settings.FloodReferenceFolder &&
                reference.Settings.Folder is { } folder && target.Layer.Settings.IsInFolder(folder)))
        {
            status.Text = "Choose a separate paint layer outside the ink reference.";
            return;
        }
        if (fromHints && target.Layer.IsClipped)
        {
            status.Text = "Put your color hints on an unclipped layer below the ink.";
            return;
        }
        if (fromHints && (long)document.W * document.H * (document.Layers.Count + 1) > Ora.ImportLimits.Default.MaxExpandedPixels)
        {
            status.Text = "A new Flats layer would exceed the .gmpdt and .ora pixel limit.";
            return;
        }
        fillingEnclosures = true;
        SyncFlatColorTools();
        try
        {
            int[] ink = lineArtSelected ? GetLineArtAbove(document) : GetReferencePixels(document);
            if (ink == null)
            {
                status.Text = "Choose visible line art above or designate a transparent ink layer or folder.";
                return;
            }
            int[] hints = fromHints ? Px.Get(target.Layer.Bmp) : null;
            int tolerance = FloodTolerance, gaps = FloodContiguous ? (int)(closeGaps.Value ?? 0) : 0;
            int expand = (int)(expandFill.Value ?? 0);
            bool onlyEmpty = unpaintedOnly.IsChecked == true;
            int color = System.Drawing.Color.FromArgb((int)Math.Round(255 * opacity), primary.R, primary.G, primary.B).ToArgb();
            var selection = document.Mask;
            status.Text = "Finding closed shapes…";
            var region = await Task.Run(() => FloodGapClosing.FindEnclosed(ink, target.Width, target.Height,
                tolerance, gaps, expand, selection, hints));
            if (!TargetStillCurrent(target) || !ReferenceEquals(selection, document.Mask) ||
                EditingLayerMask || CanvasGestureActive || HasCanvasDraft) return;
            if (region == null)
            {
                status.Text = fromHints
                    ? "No hints inside closed shapes. Check the ink, selection, tolerance and gap size."
                    : "No closed shapes. Check the transparent ink, selection, tolerance and gap size.";
                return;
            }
            if (fromHints)
            {
                var bitmap = Px.Make(target.Width, target.Height);
                try
                {
                    Px.Set(bitmap, hints);
                    // Insert below the marks so they remain editable and visible.
                    document.Layers.Insert(document.Cur, new Layer(bitmap, "Flats")
                        { Settings = target.Layer.Settings.InheritFolder() });
                }
                catch { bitmap.Dispose(); throw; }
                document.Commit("Flats from Hints");
            }
            else if (!RasterRegion.FillEnclosed(document, color, region, onlyEmpty))
            {
                status.Text = "No pixels changed. Check Unpainted only and alpha lock.";
                return;
            }
            view.RefreshFromDocument();
            view.Focus();
            UpdateStatus();
        }
        catch (OutOfMemoryException)
        {
            if (!windowClosed) status.Text = "Insufficient memory to process this canvas.";
        }
        finally
        {
            fillingEnclosures = false;
            if (!windowClosed) SyncFlatColorTools();
        }
    }
}
