// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PaintClone;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType EffectRecipeFileType = new("GMPDT effect recipe")
    {
        Patterns = new[] { "*.gmpfx", "*.GMPFX" },
    };

    private enum RecipeFileAction { Open, Append, Save }

    internal static void SaveNewEffectRecipe(string path, EffectRecipe recipe) =>
        AtomicDocumentWrite.Write(path, staging =>
        {
            using var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            recipe.Write(output);
        }, overwrite: false);

    private async void OnEditLayerEffectStack(object sender, RoutedEventArgs e) => await EditLayerEffectStack();

    internal async Task EditLayerEffectStack()
    {
        if (doc?.Layers.Count is not > 0) return;
        EndInteractions();
        FinishCanvasDraft();
        var tab = activeTab;
        var document = tab?.Document;
        var layer = document?.Active;
        if (layer == null || layer.Settings.Adjustment != null || layer.HasClippedCoverage) return;
        int layerIndex = document.Cur;
        int previewWidth = document.W, previewHeight = document.H;
        var snapshot = document.Hist[document.HI];
        var previous = layer.Settings.EffectStack;
        var recipeEffects = AdjustmentChoices().Where(effect => effect.PluginEffectId == null).ToArray();
        var entries = previous?.Steps.ToList() ?? new List<LayerEffectStep>();
        if (previous == null && layer.Settings.LayerEffect is { } legacy)
        {
            var legacyStep = LayerEffectStep.FromAdjustment(legacy, 0);
            if (!legacyStep.IsValid())
            {
                await Dialogs.Info(this, "Layer Effect Stack",
                    "This layer has a legacy effect that cannot be converted to a recipe. Remove it or edit it with the single-effect command.");
                return;
            }
            entries.Add(legacyStep);
        }

        var window = new Window
        {
            Title = "Layer Effect Stack",
            Width = 580, Height = 460, MinWidth = 460, MinHeight = 420,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var name = new TextBox { Text = previous?.Name ?? "Custom Effects", MaxLength = EffectRecipe.MaximumNameLength };
        AutomationProperties.SetName(name, "Recipe name");
        var list = new ListBox();
        AutomationProperties.SetName(list, "Effect steps");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var preview = new CheckBox { Content = "Preview on canvas", IsChecked = true };
        var comparison = new Slider
        {
            Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 25,
            MinWidth = 100, IsEnabled = false,
        };
        const string comparisonName = "Before/after split";
        AutomationProperties.SetName(comparison, comparisonName);
        ToolTip.SetTip(comparison, "Left: committed canvas. Right: staged effects. Drag or use the arrow keys.");
        var previewStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var add = new Button { Content = "Add Effect" };
        var edit = new Button { Content = "Edit Parameters" };
        var duplicate = new Button { Content = "Duplicate" };
        ToolTip.SetTip(duplicate, "Insert an independent copy below the selected effect, keeping its settings and seed.");
        var toggle = new Button { Content = "Toggle Effect" };
        var remove = new Button { Content = "Remove" };
        var up = new Button { Content = "Move Up" };
        var down = new Button { Content = "Move Down" };
        var vhs = new Button { Content = "Load VHS Cover" };
        var open = new Button { Content = "Open Recipe…" };
        ToolTip.SetTip(open, "Replace the staged stack with a saved recipe.");
        var appendMenu = new MenuFlyout();
        var append = new Button { Content = "Append ▾", Flyout = appendMenu };
        ToolTip.SetTip(append, "Keep the staged effects and add a recipe or another layer’s effects after them.");
        var swap = new Button { Content = "A/B" };
        ToolTip.SetTip(swap, "Swap the staged stack with a second version initialized from the original.");
        var macros = new Button { Content = "Map controls…" };
        ToolTip.SetTip(macros, "Link effect parameters and export mappings as an editing sequence.");
        var save = new Button { Content = "Save Recipe…" };
        var apply = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        bool accepted = false, busy = false, opened = false, closed = false, rendering = false;
        int previewRevision = 0;
        CancellationTokenSource previewCancellation = null;
        int[] previewSource = null;
        EffectRecipe parameterPreview = null;
        var originalEntries = entries.ToArray();
        string originalName = name.Text;
        var alternate = originalEntries.ToList();
        string alternateName = originalName;
        EditStep mapped = null;

        EffectRecipe CurrentRecipe() => new(EffectRecipe.CurrentVersion, (name.Text ?? "").Trim(), entries.ToImmutableArray());

        void UpdateButtons()
        {
            int selected = list.SelectedIndex;
            var step = selected >= 0 && selected < entries.Count ? entries[selected] : null;
            add.IsEnabled = !busy && entries.Count < EffectRecipe.MaximumSteps;
            append.IsEnabled = add.IsEnabled;
            duplicate.IsEnabled = add.IsEnabled && step != null;
            edit.IsEnabled = !busy && step?.Resolve()?.Ps.Length > 0;
            toggle.IsEnabled = remove.IsEnabled = !busy && step != null;
            up.IsEnabled = !busy && selected > 0;
            down.IsEnabled = !busy && selected >= 0 && selected + 1 < entries.Count;
            vhs.IsEnabled = open.IsEnabled = !busy;
            swap.IsEnabled = !busy;
            macros.IsEnabled = !busy && entries.Count > 0;
            save.IsEnabled = !busy && entries.Count > 0;
            apply.IsEnabled = !busy;
        }

        bool PreviewTargetIsCurrent() =>
            EffectTargetIsCurrent(tab, document, layer, layerIndex, previewWidth, previewHeight, snapshot);

        void ClearStackPreview(string message)
        {
            comparison.IsEnabled = false;
            view.ClearEditFrame();
            previewStatus.Text = message;
        }

        void OnPreviewDocumentChanged()
        {
            if (closed || PreviewTargetIsCurrent()) return;
            previewRevision++;
            previewCancellation?.Cancel();
            ClearStackPreview("The preview target changed.");
        }

        EffectRecipe PreviewRecipe() => parameterPreview ?? CurrentRecipe() with { Name = "Preview" };

        bool CanRenderPreview()
        {
            if (closed) return false;
            if (preview.IsChecked != true)
            {
                ClearStackPreview("Showing the canvas before these edits.");
                return false;
            }
            if (!PreviewTargetIsCurrent())
            {
                ClearStackPreview("The preview target changed.");
                return false;
            }
            if ((long)previewWidth * previewHeight > 4_194_304)
            {
                ClearStackPreview("Live stack preview is limited to canvases up to 4 MP.");
                return false;
            }
            var recipe = PreviewRecipe();
            if (!recipe.Steps.IsEmpty && !recipe.IsValid())
            {
                ClearStackPreview("Preview unavailable: invalid effect settings.");
                return false;
            }
            return true;
        }

        // Keep the last valid overlay until the latest staged settings are ready.
        // Off, invalid, stale target, current failure, and close clear it immediately.
        async void QueuePreview()
        {
            previewRevision++;
            previewCancellation?.Cancel();
            if (!opened || !CanRenderPreview() || rendering) return;
            rendering = true;
            try
            {
                while (CanRenderPreview())
                {
                    int revision = previewRevision;
                    var recipe = PreviewRecipe();
                    previewStatus.Text = "Rendering stack preview…";
                    previewSource ??= Px.Get(layer.Bmp);
                    var source = previewSource;
                    var width = previewWidth;
                    var height = previewHeight;
                    using var work = new CancellationTokenSource();
                    previewCancellation = work;
                    int[] pixels;
                    try
                    {
                        pixels = await Task.Run(() => recipe.Steps.IsEmpty ? source :
                            recipe.RenderBackground(source, width, height, work.Token), work.Token);
                    }
                    catch (OperationCanceledException) when (work.IsCancellationRequested) { continue; }
                    catch (Exception) when (revision != previewRevision) { continue; }
                    finally { previewCancellation = null; }
                    if (closed) return;
                    if (revision != previewRevision) continue;
                    if (!CanRenderPreview()) return;
                    if (!view.TryEditPreviewViewport(out _, out _))
                    {
                        ClearStackPreview("The canvas is outside the visible area.");
                        return;
                    }
                    ShowEffectPreviewFrame(document, layer, pixels, width, height, pixelsIncludeLayerEffects: true);
                    // Publishing a new frame resets the wipe. Keep the artist's divider across edits.
                    view.SetEditFrameWipe(comparison.Value / comparison.Maximum);
                    comparison.IsEnabled = true;
                    previewStatus.Text = "Preview ready";
                    return;
                }
            }
            catch (Exception error)
            {
                if (!closed) ClearStackPreview("Preview unavailable: " + error.Message);
            }
            finally { rendering = false; }
        }

        void Refresh(int selected)
        {
            status.Text = entries.Count == EffectRecipe.MaximumSteps
                ? $"Stack full ({EffectRecipe.MaximumSteps} effects). Remove a step to add another." : "";
            list.ItemsSource = entries.Select((step, i) =>
                $"{i + 1}. {step.Resolve()?.Name ?? step.Effect}{(step.Enabled ? "" : " (disabled)")}").ToArray();
            list.SelectedIndex = entries.Count == 0 ? -1 : Math.Clamp(selected, 0, entries.Count - 1);
            UpdateButtons();
            QueuePreview();
        }

        void LoadRecipe(EffectRecipe recipe)
        {
            name.Text = recipe.Name;
            entries = recipe.Steps.ToList();
            Refresh(0);
            status.Text = "Recipe loaded into the editor. Apply to update the layer.";
        }

        void AppendRecipe(EffectRecipe recipe)
        {
            if (!PreviewTargetIsCurrent()) return;
            int start = entries.Count;
            if (start + recipe.Steps.Length > EffectRecipe.MaximumSteps)
            {
                status.Text = $"Cannot append {recipe.Steps.Length} effects. Only {EffectRecipe.MaximumSteps - start} slots left.";
                return;
            }
            if (start == 0 && name.Text == "Custom Effects") name.Text = recipe.Name;
            entries.AddRange(recipe.Steps);
            Refresh(start);
        }

        void Move(int direction)
        {
            int index = list.SelectedIndex, next = index + direction;
            if (index < 0 || next < 0 || next >= entries.Count) return;
            (entries[index], entries[next]) = (entries[next], entries[index]);
            Refresh(next);
        }

        async Task Configure(bool existing)
        {
            int selected = list.SelectedIndex;
            var step = existing && selected >= 0 && selected < entries.Count ? entries[selected] : null;
            if (busy || (existing && step == null) || (!existing && entries.Count >= EffectRecipe.MaximumSteps)) return;
            int seed = step?.Seed ?? Random.Shared.Next();
            LayerEffectStep Replacement(LiveAdjustment settings) =>
                LayerEffectStep.FromAdjustment(settings, seed) with { Enabled = step?.Enabled ?? true };
            void PreviewParameters(LiveAdjustment settings)
            {
                var pending = Replacement(settings);
                var steps = entries.ToImmutableArray();
                steps = step == null ? steps.Add(pending) : steps.SetItem(selected, pending);
                parameterPreview = new(EffectRecipe.CurrentVersion, "Preview", steps);
                QueuePreview();
            }
            busy = true;
            UpdateButtons();
            try
            {
                var result = await ChooseAdjustment("Add effect to stack",
                    step == null ? null : new LiveAdjustment(step.Effect, step.Values.ToArray()),
                    "Outer Glow", window, recipeEffects, step?.Resolve(), PreviewParameters);
                parameterPreview = null;
                if (result == null) { QueuePreview(); return; }
                var replacement = Replacement(result);
                if (!replacement.IsValid()) { QueuePreview(); return; }
                if (step != null) entries[selected] = replacement;
                else { entries.Add(replacement); selected = entries.Count - 1; }
                Refresh(selected);
            }
            finally { parameterPreview = null; busy = false; UpdateButtons(); }
        }

        async Task UseRecipeFile(RecipeFileAction action)
        {
            if (busy) return;
            busy = true;
            UpdateButtons();
            try
            {
                if (action == RecipeFileAction.Save)
                {
                    var recipe = CurrentRecipe();
                    if (!recipe.IsValid()) throw new InvalidDataException("Give the recipe a name and include at least one valid effect.");
                    using var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = "Save new GMPDT effect recipe",
                        SuggestedFileName = LayerOutputFileStem(recipe.Name),
                        DefaultExtension = "gmpfx",
                        FileTypeChoices = new[] { EffectRecipeFileType },
                        ShowOverwritePrompt = false,
                    });
                    if (file == null) return;
                    string path = file.TryGetLocalPath() ?? throw new IOException("Choose a file on this computer.");
                    if (Path.GetExtension(path).Length == 0) path += ".gmpfx";
                    if (!path.EndsWith(".gmpfx", StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Choose a file ending in .gmpfx.");
                    await Task.Run(() => SaveNewEffectRecipe(path, recipe));
                    status.Text = "Saved " + Path.GetFileName(path) + ".";
                }
                else
                {
                    var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    {
                        Title = action == RecipeFileAction.Append ? "Append GMPDT effect recipe" : "Open GMPDT effect recipe",
                        AllowMultiple = false,
                        FileTypeFilter = new[] { EffectRecipeFileType },
                    });
                    if (files.Count == 0) return;
                    using var file = files[0];
                    using var stream = await file.OpenReadAsync();
                    var imported = await Task.Run(() => EffectRecipe.Read(stream));
                    if (!PreviewTargetIsCurrent()) return;
                    if (action == RecipeFileAction.Append) AppendRecipe(imported);
                    else LoadRecipe(imported);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            { status.Text = error.Message; }
            finally { busy = false; UpdateButtons(); }
        }

        list.SelectionChanged += (_, _) => UpdateButtons();
        preview.IsCheckedChanged += (_, _) => QueuePreview();
        comparison.ValueChanged += (_, _) =>
        {
            if (comparison.IsEnabled && PreviewTargetIsCurrent())
                view.SetEditFrameWipe(comparison.Value / comparison.Maximum);
        };
        window.Opened += (_, _) => { opened = true; QueuePreview(); };
        add.Click += async (_, _) => await Configure(false);
        edit.Click += async (_, _) => await Configure(true);
        duplicate.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (busy || index < 0 || index >= entries.Count || entries.Count >= EffectRecipe.MaximumSteps) return;
            // Steps are immutable. Editing the copy replaces only its own slot.
            entries.Insert(index + 1, entries[index]);
            Refresh(index + 1);
        };
        toggle.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= entries.Count) return;
            entries[index] = entries[index] with { Enabled = !entries[index].Enabled };
            Refresh(index);
        };
        remove.Click += (_, _) =>
        {
            int index = list.SelectedIndex;
            if (index < 0 || index >= entries.Count) return;
            entries.RemoveAt(index);
            Refresh(index);
        };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        list.KeyDown += (_, e) =>
        {
            if (busy || list.SelectedIndex < 0) return;
            if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.Up or Key.Down)
                Move(e.Key == Key.Up ? -1 : 1);
            else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Space)
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Enter && edit.IsEnabled)
                _ = Configure(true);
            else return;
            e.Handled = true;
        };
        swap.Click += (_, _) =>
        {
            (entries, alternate) = (alternate, entries);
            (name.Text, alternateName) = (alternateName, name.Text);
            Refresh(0);
        };
        bool MatchesMapping()
        {
            if (mapped == null) return false;
            var resolved = mapped.Resolve();
            return resolved.Steps.Length == entries.Count &&
                entries.Zip(resolved.Steps).All(p => p.First.SameSettings(p.Second));
        }
        macros.Click += async (_, _) =>
        {
            if (busy || !CurrentRecipe().IsValid()) { status.Text = "Name the stack first."; return; }
            busy = true;
            UpdateButtons();
            try
            {
                var prior = MatchesMapping() ? mapped : new EditStep(EditAction.ReplaceStack, Recipe: CurrentRecipe(), Controls: []);
                var controls = await EditMacroControls(window, prior.Recipe, prior.Controls, recipe =>
                {
                    parameterPreview = recipe;
                    QueuePreview();
                });
                if (controls.HasValue && PreviewTargetIsCurrent())
                {
                    mapped = prior with { Controls = controls.Value };
                    entries = mapped.Resolve().Steps.ToList();
                }
            }
            finally
            {
                parameterPreview = null;
                busy = false;
                Refresh(list.SelectedIndex);
            }
        };
        vhs.Click += (_, _) => LoadRecipe(EffectRecipe.VhsCover);
        open.Click += async (_, _) => await UseRecipeFile(RecipeFileAction.Open);
        save.Click += async (_, _) => await UseRecipeFile(RecipeFileAction.Save);
        appendMenu.Opening += (_, _) =>
        {
            appendMenu.Items.Clear();
            var file = new MenuItem { Header = "Saved recipe…" };
            file.Click += async (_, _) => await UseRecipeFile(RecipeFileAction.Append);
            appendMenu.Items.Add(file);
            var vhsItem = new MenuItem { Header = "VHS Cover" };
            vhsItem.Click += (_, _) => AppendRecipe(EffectRecipe.VhsCover);
            appendMenu.Items.Add(vhsItem);
            appendMenu.Items.Add(new Separator());
            // Show sources in Layers panel order; the index disambiguates duplicate layer names.
            for (int i = document.Layers.Count - 1; i >= 0; i--)
            {
                var source = document.Layers[i];
                if (source == layer) continue;
                var recipe = source.Settings.EffectStack;
                if (recipe == null && source.Settings.LayerEffect is { } single)
                    recipe = new EffectRecipe(EffectRecipe.CurrentVersion, single.Effect,
                        [LayerEffectStep.FromAdjustment(single, 0)]);
                if (recipe?.IsValid() != true) continue;
                var item = new MenuItem { Header = $"Layer {i + 1}: {source.Name} ({recipe.Steps.Length})" };
                item.Click += (_, _) => AppendRecipe(recipe);
                appendMenu.Items.Add(item);
            }
            if (appendMenu.Items.Count == 3)
                appendMenu.Items.Add(new MenuItem { Header = "No other layers with compatible effects", IsEnabled = false });
        };
        apply.Click += (_, _) =>
        {
            if (busy) return;
            if (entries.Count > 0 && !CurrentRecipe().IsValid())
            {
                status.Text = "Give the recipe a name and include only valid effects.";
                return;
            }
            accepted = true;
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        window.Closing += (_, args) => { if (busy) args.Cancel = true; };

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"),
            RowSpacing = 8, Margin = new Thickness(16),
        };
        void Place(Control control, int row)
        {
            Grid.SetRow(control, row);
            layout.Children.Add(control);
        }
        static WrapPanel Buttons(params Button[] buttons)
        {
            var row = new WrapPanel { ItemHeight = 32 };
            foreach (var button in buttons)
            {
                button.Margin = new Thickness(0, 0, 5, 0);
                row.Children.Add(button);
            }
            return row;
        }

        Place(new TextBlock { Text = "Effects run top to bottom without changing the original layer pixels." }, 0);
        Place(new StackPanel { Spacing = 4, Children = { new TextBlock { Text = "Recipe name" }, name } }, 1);
        Place(list, 2);
        Place(Buttons(add, edit, duplicate, toggle, remove, up, down), 3);
        Place(Buttons(vhs, open, append, save, macros, swap), 4);
        var comparisonLabel = new TextBlock { Text = comparisonName, VerticalAlignment = VerticalAlignment.Center };
        var previewControls = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 9 };
        Grid.SetColumn(comparisonLabel, 1);
        Grid.SetColumn(comparison, 2);
        previewControls.Children.Add(preview);
        previewControls.Children.Add(comparisonLabel);
        previewControls.Children.Add(comparison);
        Place(new StackPanel
        {
            Spacing = 4,
            Children = { previewControls, previewStatus, status, new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8, Children = { cancel, apply },
            } },
        }, 5);
        window.Content = layout;
        Refresh(0);
        document.Changed += OnPreviewDocumentChanged;
        try { await window.ShowDialog(this); }
        finally
        {
            closed = true;
            document.Changed -= OnPreviewDocumentChanged;
            previewCancellation?.Cancel();
            view.ClearEditFrame();
        }
        if (!accepted || !PreviewTargetIsCurrent()) return;
        if (entries.Count == originalEntries.Length && (entries.Count == 0 || CurrentRecipe().Name == originalName) &&
            entries.Zip(originalEntries).All(pair => pair.First.SameSettings(pair.Second))) return;

        FinishCanvasDraft();
        if (!ActiveLayerStillCurrent(tab, document, layer, layerIndex)) return;
        layer.Settings = layer.Settings with
        {
            LayerEffect = null,
            EffectStack = entries.Count == 0 ? null : CurrentRecipe(),
        };
        document.Commit(entries.Count == 0 ? "Remove Layer Effect Stack" : "Edit Layer Effect Stack", pixels: false);
        if (entries.Count > 0)
            RememberLayerEdit(MatchesMapping() ? mapped : new EditStep(EditAction.ReplaceStack, Recipe: CurrentRecipe()));
        view.Refresh();
    }
}
