// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using SD = System.Drawing;
using SD2D = System.Drawing.Drawing2D;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private const string DefaultLayerFolderName = "Layer Folder";

        private async void OnCreateLayerFolder(object sender, RoutedEventArgs e) => await CreateLayerFolderAsync();
        private async void OnOffsetLayerFolder(object sender, RoutedEventArgs e) => await OffsetLayerFolderAsync();
        private void OnUngroupLayerFolder(object sender, RoutedEventArgs e) => UngroupLayerFolder();
        private async void OnMoveLayerFolderUp(object sender, RoutedEventArgs e) => await MoveLayerFolderAsync(1);
        private async void OnMoveLayerFolderDown(object sender, RoutedEventArgs e) => await MoveLayerFolderAsync(-1);
        private void OnToggleFolderVisibility(object sender, RoutedEventArgs e) => ToggleFolderVisibility();

        private async void OnCreateLayerSubfolder(object sender, RoutedEventArgs e) => await CreateLayerFolderAsync(true);

        internal Task CreateLayerFolderAsync() => CreateLayerFolderAsync(false);

        private async Task CreateLayerFolderAsync(bool nested)
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null || document.Cur <= 0) return;

            int index = document.Cur;
            var selected = document.Active;
            var below = document.Layers[index - 1];
            var parent = selected.Settings.Folder;
            if (nested && (parent == null || below.Settings.Folder != parent))
            {
                await Dialogs.Info(this, "Create subfolder", "Select two adjacent layers in the same folder.");
                return;
            }
            string folderId = Guid.NewGuid().ToString("N");
            if (nested && !new LayerSettings(FolderId: folderId, FolderName: DefaultLayerFolderName)
                { FolderParent = parent }.ValidFolderAncestry())
            {
                await Dialogs.Info(this, "Create subfolder", "Choose a valid folder less than eight levels deep.");
                return;
            }
            if (!nested && (parent != null || below.Settings.FolderId != null))
            {
                await Dialogs.Info(this, "Create folder", "Select two adjacent layers outside an existing folder.");
                return;
            }

            var name = new TextBox { Text = DefaultLayerFolderName, MaxLength = 100, MinWidth = 220 };
            var accepted = await ShowLayerFolderDialog(nested ? "New subfolder" : "New layer folder", ("Name", name));
            if (!accepted || !OriginalPairStillCurrent()) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!OriginalPairStillCurrent()) return;

            string folderName = name.Text?.Trim();
            if (string.IsNullOrEmpty(folderName)) folderName = DefaultLayerFolderName;
            var child = new LayerFolderAncestor(folderId, folderName, parent);
            selected.Settings = selected.Settings.WithFolder(child);
            below.Settings = below.Settings.WithFolder(child);
            document.Commit(nested ? "Create Layer Subfolder" : "Create Layer Folder", false);
            view.Refresh();

            bool OriginalPairStillCurrent() =>
                ActiveLayerStillCurrent(tab, document, selected, index) &&
                ReferenceEquals(document.Layers[index - 1], below) &&
                selected.Settings.Folder == parent && below.Settings.Folder == parent;
        }

        private static Layer[] LayerFolderMembers(Document document)
        {
            var folder = document?.Active.Settings.Folder;
            return folder == null ? Array.Empty<Layer>() : document.Layers.Where(layer => layer.Settings.IsInFolder(folder)).ToArray();
        }

        private async void OnLayerFolderAppearance(object sender, RoutedEventArgs e) =>
            await EditLayerFolderAppearanceAsync();

        internal async Task EditLayerFolderAppearanceAsync()
        {
            EndInteractions();
            FinishCanvasDraft();
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null) return;
            int index = document.Cur;
            var selected = document.Active;
            var original = selected.Settings.Folder;
            if (original == null)
            {
                await Dialogs.Info(this, "Folder appearance", "Select a layer inside a folder first.");
                return;
            }
            var layers = document.Layers.ToArray();
            var revision = document.DisplayRevision;
            var chain = new List<LayerFolderAncestor>();
            for (var node = original; node != null; node = node.Parent) chain.Add(node);
            var target = new ComboBox { ItemsSource = chain.Select((n, i) =>
                i == 0 ? n.Name : $"Parent {i}: {n.Name}").ToArray(), SelectedIndex = 0 };
            var modes = Enum.GetValues<BlendMode>();
            var mode = new ComboBox { ItemsSource = new[] { "Pass through" }.Concat(modes.Select(b => b.ToString())).ToArray() };
            var opacity = new NumericUpDown { Minimum = 0, Maximum = 100, Increment = 1, FormatString = "0.##" };
            void LoadFolder()
            {
                if (target.SelectedIndex < 0) return;
                var current = chain[target.SelectedIndex].Appearance;
                mode.SelectedIndex = current == null ? 0 : Array.IndexOf(modes, current.Blend) + 1;
                opacity.Value = (decimal)(current?.Opacity ?? 1f) * 100;
                opacity.IsEnabled = current != null;
            }
            target.SelectionChanged += (_, _) => LoadFolder();
            mode.SelectionChanged += (_, _) => opacity.IsEnabled = mode.SelectedIndex > 0;
            LoadFolder();
            if (!await ShowLayerFolderDialog("Folder appearance", ("Folder", target), ("Blend mode", mode),
                ("Opacity (%)", opacity)) || target.SelectedIndex < 0 || mode.SelectedIndex < 0 ||
                !ActiveLayerStillCurrent(tab, document, selected, index) || selected.Settings.Folder != original ||
                document.DisplayRevision != revision || !document.Layers.SequenceEqual(layers)) return;

            var folder = chain[target.SelectedIndex];
            if (mode.SelectedIndex > 0 && opacity.Value == null) return;
            var appearance = mode.SelectedIndex == 0 ? null :
                new LayerFolderAppearance((float)(opacity.Value.Value / 100m), modes[mode.SelectedIndex - 1]);
            if (appearance == folder.Appearance) return;
            var members = layers.Where(l => l.Settings.IsInFolder(folder)).ToArray();
            int first = Array.IndexOf(layers, members[0]);
            int last = Array.IndexOf(layers, members[^1]);
            if (appearance != null && (last - first + 1 != members.Length ||
                layers[first].IsClipped || (last + 1 < layers.Length && layers[last + 1].IsClipped)))
            {
                await Dialogs.Info(this, "Folder appearance",
                    "Keep the folder's layers adjacent and each clipping chain entirely inside or outside the folder.");
                return;
            }
            foreach (var layer in members)
                layer.Settings = layer.Settings.WithFolderAppearance(folder, appearance);
            document.Commit("Layer Folder Appearance", false);
            view.Refresh();
        }

        internal void UngroupLayerFolder()
        {
            EndInteractions();
            FinishCanvasDraft();
            var document = doc;
            var members = LayerFolderMembers(document);
            if (members.Length == 0) return;

            var folder = document.Active.Settings.Folder;
            foreach (var layer in members)
                layer.Settings = layer.Settings.RemoveFolder(folder);
            document.Commit("Ungroup Layer Folder", false);
            view.Refresh();
        }

        internal void ToggleFolderVisibility()
        {
            EndInteractions();
            FinishCanvasDraft();
            var document = doc;
            var members = LayerFolderMembers(document);
            if (members.Length == 0) return;

            bool show = !members.Any(layer => layer.Visible);
            foreach (var layer in members) layer.Visible = show;
            document.Commit("Layer Folder Visibility", false);
            view.Refresh();
        }

        internal async Task MoveLayerFolderAsync(int direction)
        {
            if (direction is not (-1 or 1)) return;
            EndInteractions();
            FinishCanvasDraft();
            var document = doc;
            var members = LayerFolderMembers(document);
            if (members.Length == 0) return;

            int first = document.Layers.IndexOf(members[0]);
            int last = document.Layers.IndexOf(members[^1]);
            if (last - first + 1 != members.Length)
            {
                await Dialogs.Info(this, "Move folder", "Make the folder's layers adjacent before reordering the folder.");
                return;
            }

            int adjacent = direction > 0 ? last + 1 : first - 1;
            if (adjacent < 0 || adjacent >= document.Layers.Count) return;

            // Move across a single sibling layer or the entire neighboring subtree.
            // Never silently reparent a child by dragging it past its parent's edge.
            var parent = document.Active.Settings.FolderParent;
            var neighbor = document.Layers[adjacent].Settings;
            if (parent != null && !neighbor.IsInFolder(parent)) return;
            var group = neighbor.Folder;
            int count = 1;
            if (group != parent)
            {
                while (group.Parent != parent) group = group.Parent;
                while (adjacent + direction * count >= 0 && adjacent + direction * count < document.Layers.Count &&
                    document.Layers[adjacent + direction * count].Settings.IsInFolder(group))
                    count++;
                if (count != document.Layers.Count(layer => layer.Settings.IsInFolder(group)))
                {
                    await Dialogs.Info(this, "Move folder", "Make the neighboring folder's layers adjacent first.");
                    return;
                }
            }

            var selected = document.Active;
            document.Layers.RemoveRange(first, members.Length);
            document.Layers.InsertRange(first + direction * count, members);
            document.Cur = document.Layers.IndexOf(selected);
            document.Commit("Move Layer Folder", false);
            view.Refresh();
        }

        internal async Task OffsetLayerFolderAsync()
        {
            var tab = activeTab;
            var document = tab?.Document;
            var originalMembers = LayerFolderMembers(document);
            if (originalMembers.Length == 0) return;
            int index = document.Cur;
            var selected = document.Active;
            var group = selected.Settings.Folder;

            static NumericUpDown OffsetNumber() => new()
            {
                Minimum = -20000, Maximum = 20000, Value = 0, Increment = 1, FormatString = "0", MinWidth = 100,
            };
            var x = OffsetNumber();
            var y = OffsetNumber();
            var accepted = await ShowLayerFolderDialog("Offset layer folder", ("Horizontal pixels", x), ("Vertical pixels", y));
            if (!accepted || !OriginalFolderStillCurrent()) return;

            EndInteractions();
            FinishCanvasDraft();
            if (!OriginalFolderStillCurrent()) return;
            int dx = (int)(x.Value ?? 0), dy = (int)(y.Value ?? 0);
            if (dx == 0 && dy == 0) return;

            // Prepare all replacements first. If any allocation or render fails, the folder
            // and the current history remain untouched. Adjustment layers have no raster.
            var prepared = new List<(Layer Layer, SD.Bitmap Bitmap, LayerSettings Settings, byte[] Mask)>();
            try
            {
                if (originalMembers.Any(layer => LayerGroupTransform.WouldClipOffset(layer, dx, dy)))
                {
                    long revision = document.DisplayRevision;
                    if (!await Dialogs.Confirm(this, "Move outside canvas?",
                        "This offset will crop painted pixels or mask details at the edge of the canvas. Continue?") ||
                        !OriginalFolderStillCurrent() || document.DisplayRevision != revision) return;
                }
                foreach (var layer in originalMembers)
                {
                    var mask = Document.OffsetRasterMask(layer, dx, dy);
                    if (layer.Settings.Adjustment != null)
                    {
                        if (mask != null) prepared.Add((layer, null, layer.Settings, mask));
                        continue;
                    }
                    var settings = OffsetFolderLayerSettings(layer.Settings, dx, dy);
                    if (settings.ComicPanels is { } borders)
                    {
                        var translated = borders with { Panels = borders.Panels
                            .Select(panel => panel with { X = panel.X + dx, Y = panel.Y + dy }).ToArray() };
                        if (!translated.IsValid(document.W, document.H))
                            throw new InvalidOperationException("This offset would cut off an editable comic panel border.");
                        settings = settings with { ComicPanels = translated };
                    }
                    var bitmap = settings.VectorInk?.Render(document.W, document.H) ?? Px.Make(document.W, document.H);
                    prepared.Add((layer, bitmap, settings, mask));
                    if (settings.VectorInk != null) continue;
                    using var graphics = SD.Graphics.FromImage(bitmap);
                    graphics.CompositingMode = SD2D.CompositingMode.SourceCopy;
                    graphics.DrawImageUnscaled(layer.Bmp, dx, dy);
                }
            }
            catch (Exception error)
            {
                foreach (var entry in prepared) entry.Bitmap?.Dispose();
                await Dialogs.Info(this, "Offset layer folder", error.Message);
                return;
            }

            foreach (var entry in prepared)
            {
                if (entry.Bitmap != null)
                {
                    entry.Layer.Bmp.Dispose();
                    entry.Layer.Bmp = entry.Bitmap;
                    entry.Layer.Dirty = true;
                }
                entry.Layer.Settings = entry.Settings;
                entry.Layer.RasterMask = entry.Mask;
            }
            document.Commit("Offset Layer Folder", false);
            view.Refresh();

            bool OriginalFolderStillCurrent() =>
                ActiveLayerStillCurrent(tab, document, selected, index) &&
                selected.Settings.Folder == group &&
                LayerFolderMembers(document).SequenceEqual(originalMembers);
        }

        private static LayerSettings OffsetFolderLayerSettings(LayerSettings settings, int dx, int dy)
        {
            if (settings.HasArtworkFrame)
                settings = settings.MapArtwork((x, y) => (x + dx, y + dy));
            var text = settings.Text;
            if (text != null) settings = settings with { Text = text with { X = text.X + dx, Y = text.Y + dy } };
            if (settings.VectorInk is { } ink)
                settings = settings with { VectorInk = ink.Offset(dx, dy) ??
                    throw new InvalidOperationException("The editable ink offset is out of range.") };
            var shape = settings.Shape;
            if (shape == null) return settings;

            var geometry = (float[])shape.Geometry?.Clone();
            if (geometry != null)
            {
                for (int i = 0; i + 1 < geometry.Length; i += 2)
                {
                    if (i == 10) continue; // Saved source bounds size is a length, not a point.
                    geometry[i] += dx;
                    geometry[i + 1] += dy;
                }
            }
            return settings with { Shape = shape with { X = shape.X + dx, Y = shape.Y + dy, Geometry = geometry } };
        }

        private async Task<bool> ShowLayerFolderDialog(string title,
            params (string Label, Control Input)[] fields)
        {
            var dialog = new Window
            {
                Title = title, Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
                ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            var panel = new StackPanel { Spacing = 12, Margin = new Thickness(18) };
            foreach (var (label, input) in fields)
            {
                AutomationProperties.SetName(input, label);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("135,8,*") };
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
                Grid.SetColumn(input, 2);
                row.Children.Add(input);
                panel.Children.Add(row);
            }
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84 };
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 84 };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            panel.Children.Add(buttons);
            dialog.Content = panel;
            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; dialog.Close(); };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Opened += (_, _) => fields[0].Input.Focus();
            dialog.KeyDown += (_, e) =>
            {
                if (e.Key != Avalonia.Input.Key.Escape) return;
                e.Handled = true;
                dialog.Close();
            };
            await dialog.ShowDialog(this);
            return accepted;
        }
    }
}
