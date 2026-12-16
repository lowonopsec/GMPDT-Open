// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private ComboBoxItem floodReferenceMode;
        private ComboBoxItem lineArtMode;
        private NumericUpDown expandFill;
        private TextBlock expandLabel;
        private bool lineArtSelected, restoreLineArt;
        private int regularSampling;
        private (decimal? Tolerance, decimal? Gaps, decimal? Expansion, int Range) otherBucketSettings = (0, 2, 2, 0);
        private StackPanel floodOptions;
        private NumericUpDown closeGaps;
        private Button designateFloodReference;
        private Button designateFloodFolder;
        private TextBlock closeGapsLabel;
        private TextBlock floodReferenceLabel;
        private bool restoreReferenceSampling;

        private bool IsFloodTool => tool is PaintTool.PaintBucket or PaintTool.EraserBucket or PaintTool.MagicWand;

        private bool CanSampleReference => IsFloodTool || tool == PaintTool.ColorPicker;
        private bool SamplesReference => floodReferenceMode != null &&
            ReferenceEquals(this.FindControl<ComboBox>("SamplingMode")?.SelectedItem, floodReferenceMode);

        private void UpdateFloodOptionsForTool()
        {
            var panel = this.FindControl<StackPanel>("SamplingOptions");
            var mode = this.FindControl<ComboBox>("SamplingMode");
            panel.IsVisible = CanSampleReference;

            if (floodOptions == null)
            {
                floodReferenceMode = new ComboBoxItem { Content = "Reference layer/folder" };
                lineArtMode = new ComboBoxItem { Content = "Line art above" };
                ToolTip.SetTip(lineArtMode, "Fill on this layer using the opacity of all visible layers above it. Put the ink on transparent layers.");
                expandLabel = new TextBlock { Text = "Expand (px):", VerticalAlignment = VerticalAlignment.Center };
                expandFill = new NumericUpDown
                {
                    Minimum = 0, Maximum = 8, Value = 0, Increment = 1, Width = 104, Padding = new Thickness(4, 0),
                    FormatString = "0", Height = 26, MinHeight = 26, ClipValueToMinMax = true,
                };
                AutomationProperties.SetName(expandFill, "Expand fill (pixels)");
                ToolTip.SetTip(expandFill, "Reach under anti-aliased line edges. Use 0 for exact pixel boundaries.");
                closeGaps = new NumericUpDown
                {
                    Minimum = 0, Maximum = 32, Value = 0, Increment = 1, Width = 110, Padding = new Thickness(4, 0),
                    FormatString = "0", Height = 26, MinHeight = 26, ClipValueToMinMax = true,
                };
                AutomationProperties.SetName(closeGaps, "Close gaps (pixels)");
                ToolTip.SetTip(closeGaps, "Bridge short breaks in line art when finding a contiguous region. 0 keeps normal behavior.");
                designateFloodReference = new Button { Content = "Use Active as Reference", Height = 26, MinHeight = 26 };
                designateFloodReference.Click += (_, _) => ToggleActiveFloodReference();
                designateFloodFolder = new Button { Content = "Use Active Folder", Height = 26, MinHeight = 26 };
                AutomationProperties.SetName(designateFloodFolder, "Use active layer folder as reference");
                designateFloodFolder.Click += (_, _) => SetActiveFloodReference(folder: true);
                closeGapsLabel = new TextBlock { Text = "Close gaps (px):", VerticalAlignment = VerticalAlignment.Center };
                floodReferenceLabel = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 160,
                    TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                };
                floodOptions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        closeGapsLabel, closeGaps, expandLabel, expandFill,
                    },
                };
                panel.Children.Add(floodOptions);
                // The reference actions can wrap independently on narrow windows.
                var toolbar = (WrapPanel)panel.Parent;
                toolbar.Children.Insert(toolbar.Children.IndexOf(panel) + 1, new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 5,
                    Children = { designateFloodReference, designateFloodFolder, floodReferenceLabel },
                });
                AddFlatColorTools(toolbar, toolbar.Children.IndexOf(panel) + 2);
                mode.SelectionChanged += (_, _) =>
                {
                    bool next = ReferenceEquals(mode.SelectedItem, lineArtMode);
                    if (next != lineArtSelected)
                    {
                        // Keep the line-art preset independent of Wand, Recolor and regular fills.
                        var tolerance = this.FindControl<NumericUpDown>("Tolerance");
                        var range = this.FindControl<ComboBox>("ContiguousMode");
                        var previous = (tolerance.Value, closeGaps.Value, expandFill.Value, range.SelectedIndex);
                        lineArtSelected = next;
                        (tolerance.Value, closeGaps.Value, expandFill.Value, range.SelectedIndex) = otherBucketSettings;
                        otherBucketSettings = previous;
                    }
                    if (!next && mode.SelectedIndex >= 0) regularSampling = mode.SelectedIndex;
                    SyncFloodOptions();
                };
                this.FindControl<ComboBox>("ContiguousMode").SelectionChanged += (_, _) => SyncFloodOptions();
            }

            if (tool != PaintTool.PaintBucket && mode.Items.Contains(lineArtMode))
            {
                restoreLineArt = lineArtSelected;
                if (restoreLineArt) mode.SelectedIndex = regularSampling;
                mode.Items.Remove(lineArtMode);
            }

            if (CanSampleReference && !mode.Items.Contains(floodReferenceMode))
            {
                mode.Items.Add(floodReferenceMode);
                mode.Width = 185;
                if (restoreReferenceSampling) mode.SelectedItem = floodReferenceMode;
            }
            else if (!CanSampleReference && mode.Items.Contains(floodReferenceMode))
            {
                restoreReferenceSampling = ReferenceEquals(mode.SelectedItem, floodReferenceMode);
                if (restoreReferenceSampling) mode.SelectedIndex = 0;
                mode.Items.Remove(floodReferenceMode);
                mode.Width = 110;
            }

            if (tool == PaintTool.PaintBucket && !mode.Items.Contains(lineArtMode))
            {
                mode.Items.Add(lineArtMode);
                if (restoreLineArt) mode.SelectedItem = lineArtMode;
            }
            SyncFloodOptions();
        }

        private Layer FindFloodReference(Document document) =>
            document?.Layers.LastOrDefault(layer => layer.Settings.FloodReference && layer.Settings.Adjustment == null);

        private void SyncFloodOptions()
        {
            if (floodOptions == null) return;
            floodOptions.IsVisible = CanSampleReference;
            closeGapsLabel.IsVisible = closeGaps.IsVisible = IsFloodTool;
            closeGaps.IsEnabled = FloodContiguous;
            expandLabel.IsVisible = expandFill.IsVisible = tool == PaintTool.PaintBucket;
            bool useReference = CanSampleReference && SamplesReference;
            SyncFlatColorTools();
            var reference = FindFloodReference(doc);
            var active = doc?.Active;
            var activeFolder = active?.Settings.Folder;
            bool useFolder = reference?.Settings.FloodReferenceFolder == true && reference.Settings.FolderId != null;
            designateFloodReference.IsVisible = useReference;
            designateFloodFolder.IsVisible = useReference && activeFolder != null;
            floodReferenceLabel.IsVisible = useReference;
            if (!useReference) return;

            designateFloodReference.IsEnabled = active != null && active.Settings.Adjustment == null;
            designateFloodFolder.IsEnabled = designateFloodReference.IsEnabled && activeFolder != null;
            designateFloodReference.Content = !useFolder && reference != null && ReferenceEquals(reference, active)
                ? "Clear Reference" : "Use Active as Reference";
            designateFloodFolder.Content = useFolder && reference.Settings.Folder == activeFolder
                ? "Clear Folder Reference" : "Use Active Folder";
            floodReferenceLabel.Text = reference == null ? "No reference selected" : useFolder
                ? reference.Settings.FolderPath ?? "Reference folder" : reference.Name;
            ToolTip.SetTip(floodReferenceLabel, floodReferenceLabel.Text);
        }

        internal void ToggleActiveFloodReference() => SetActiveFloodReference(folder: false);

        internal void SetActiveFloodReference(bool folder)
        {
            if (doc == null || doc.Active.Settings.Adjustment != null || folder && doc.Active.Settings.FolderId == null) return;
            EndInteractions();
            FinishCanvasDraft();
            var active = doc.Active;
            var current = FindFloodReference(doc);
            var targetFolder = folder ? active.Settings.Folder : null;
            bool marked = current != null && (folder
                ? current.Settings.FloodReferenceFolder && current.Settings.Folder == targetFolder
                : ReferenceEquals(current, active) && !current.Settings.FloodReferenceFolder);
            foreach (var layer in doc.Layers)
            {
                bool next = !marked && ReferenceEquals(layer, active);
                bool nextFolder = next && folder;
                if (layer.Settings.FloodReference != next || layer.Settings.FloodReferenceFolder != nextFolder)
                    layer.Settings = layer.Settings with { FloodReference = next, FloodReferenceFolder = nextFolder };
            }
            doc.Commit(marked ? "Clear Flood Reference" : folder ? "Set Folder as Flood Reference" : "Set Flood Reference", pixels: false);
            SyncFloodOptions();
        }

        private System.Drawing.Color? SampleReferencePixel(Document document, int x, int y)
        {
            var reference = FindFloodReference(document);
            if (reference == null) return null;
            if (reference.Settings.FloodReferenceFolder && reference.Settings.Folder is { } folder)
            {
                using var composite = Document.Compose(document.Layers.Where(layer => layer.Settings.IsInFolder(folder)), document.W, document.H);
                return composite.GetPixel(x, y);
            }
            return reference.Bmp.GetPixel(x, y);
        }

        private int[] GetReferencePixels(Document document)
        {
            var reference = FindFloodReference(document);
            if (reference == null) return null;
            if (reference.Settings.FloodReferenceFolder && reference.Settings.Folder is { } folder)
            {
                using var composite = Document.Compose(document.Layers.Where(layer => layer.Settings.IsInFolder(folder)), document.W, document.H);
                return Px.Get(composite);
            }
            return Px.Get(reference.Bmp);
        }

        private int[] GetLineArtAbove(Document document)
        {
            var above = document.Layers.Skip(document.Cur + 1).ToArray();
            if (!above.Any(layer => layer.Visible && layer.Opacity > 0 && !layer.IsClipped)) return null;
            using var composite = Document.Compose(above, document.W, document.H);
            return Px.Get(composite);
        }

        // Never fall back to the empty destination if a reference is missing.
        private byte[] CreateToolFloodMask(Document document, int x, int y) =>
            CreateToolFloodMask(document, x, y, out _);

        private byte[] CreateToolFloodMask(Document document, int x, int y, out int? layerBackground)
        {
            layerBackground = null;
            bool paint = tool == PaintTool.PaintBucket;
            bool above = paint && lineArtSelected;
            int[] pixels = above ? GetLineArtAbove(document)
                : SamplesReference ? GetReferencePixels(document)
                : SampleImage ? Px.Get(document.Composite()) : Px.Get(document.Active.Bmp);
            int expansion = paint ? (int)(expandFill.Value ?? 0) : 0;
            if (pixels != null && expansion > 0 && !above)
            {
                bool sameLayer = SamplesReference
                    ? FindFloodReference(document) == document.Active && !document.Active.Settings.FloodReferenceFolder
                    : !SampleImage || document.Layers.All(layer =>
                        layer == document.Active || !layer.Visible || layer.Opacity <= 0);
                if (sameLayer) layerBackground = pixels[y * document.W + x];
            }

            var region = pixels == null ? null : FloodGapClosing.FindRegion(pixels, document.W, document.H, x, y,
                FloodTolerance, FloodContiguous, (int)(closeGaps?.Value ?? 0m), expansion, above, paint);
            if (region == null)
                this.FindControl<TextBlock>("StatusLeft").Text = above
                    ? "Click a clear area below visible ink on transparent layers. Check the layer order and tolerance."
                    : "Choose an ink layer or folder as the reference first.";
            return region;
        }
    }
}
