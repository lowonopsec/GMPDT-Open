// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone;

internal sealed partial class AnimationTimelineWindow
{
    private Panel BuildProjectControls()
    {
        var row = ToolbarRow();
        row.Children.Add(ToolbarGroup("Project",
            MakeButton("Open project…", () => _ = OpenProjectAsync()),
            MakeButton("Save project…", () => _ = owner.SaveAnimationProjectInteractiveAsync(this))));
        row.Children.Add(ToolbarGroup("Media",
            MakeMenu("Import ▾", ("GIF…", ImportGif), ("APNG…", () => _ = ImportApngAsync())),
            MakeMenu("Export ▾", ("GIF…", ExportGif), ("APNG…", () => _ = ExportApngAsync()),
                ("Video…", () => _ = ShowVideoExportAsync()))));
        var onion = onionToggle = new CheckBox
        {
            Content = "Onion skin",
            IsChecked = false,
            Margin = new Thickness(0, 0, 4, 4),
        };
        AutomationProperties.SetName(onion, "Show previous and next frames as onion skin while editing");
        onion.IsCheckedChanged += (_, _) => owner.SetAnimationOnionVisible(onion.IsChecked == true);
        row.Children.Add(ToolbarGroup("Drawing aids", onion,
            MakeButton("Onion settings…", () => _ = owner.ConfigureAnimationOnionAsync(this))));
        return row;
    }

    private void EditSelectedFrame()
    {
        int index = list.SelectedIndex;
        if (index < 0 || index >= timeline.Count) return;
        try
        {
            owner.EditAnimationCel(index);
            RefreshList(index);
        }
        catch (Exception error) { ShowError("Edit frame", error.Message); }
    }

    private void NewBlankFrame()
    {
        try { RefreshList(owner.CreateBlankAnimationCel(DelayValue)); }
        catch (Exception error) { ShowError("New blank frame", error.Message); }
    }

    private async Task OpenProjectAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open animation project",
                AllowMultiple = false,
                FileTypeFilter = MainWindow.AnimationProjectTypes(),
            });
            if (files.Count == 0) return;
            string path = files[0].TryGetLocalPath()
                ?? throw new IOException("Choose an animation project stored on this computer.");
            if (!await owner.ConfirmAnimationTimelineCloseAsync(this)) return;
            using var staged = AnimationTimeline.LoadProject(path);
            owner.ResetAnimationCelLink();
            timeline.AdoptProject(staged);
            RefreshList(0);
        }
        catch (Exception error) { ShowError("Open animation project", error.Message); }
    }

    private async Task ImportApngAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import animated PNG (APNG)",
                AllowMultiple = false,
                FileTypeFilter = ApngTypes(),
            });
            if (files.Count == 0) return;
            string path = files[0].TryGetLocalPath() ?? throw new IOException("Choose a file stored on this computer.");
            int start = timeline.Count;
            int added = AnimationTimeline.ImportApng(path, timeline);
            if (added > 0) RefreshList(start);
        }
        catch (Exception error) { ShowError("Import APNG", error.Message); }
    }

    private static FilePickerFileType[] ApngTypes() =>
        new[] { new FilePickerFileType("Animated PNG") { Patterns = new[] { "*.png", "*.apng" } } };

    private async Task ExportApngAsync()
    {
        if (timeline.Count == 0) return;
        long projectGeneration = timeline.ProjectGeneration;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export animated PNG (APNG)",
                SuggestedFileName = "Animation",
                DefaultExtension = "png",
                FileTypeChoices = ApngTypes(),
            });
            if (file == null) return;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a destination on this computer.");
            await owner.WritePickedAnimationAsync(this, timeline, projectGeneration, path, MainWindow.AnimationDestination.Apng);
        }
        catch (Exception error) { ShowError("Export APNG", error.Message); }
    }
}

public sealed partial class MainWindow
{
    private sealed record OpenAnimationCel(Document Document, long Revision, Guid Exposure);
    private readonly Dictionary<Guid, OpenAnimationCel> animationCels = new();
    private bool animationOnionVisible;
    private bool animationProjectActivated;
    private Bitmap previousCelGhost;
    private Bitmap nextCelGhost;
    private Bitmap firstCelGhost;
    private OnionViewOptions onionViewOptions = OnionViewOptions.Default;

    internal bool AnimationOwnerClosed => windowClosed;
    private bool IsOpenAnimationCel(OpenAnimationCel cel) =>
        documents.Any(tab => tab.Document == cel.Document);
    private bool IsAnimationFrameDocument(Document document) =>
        animationCels.Values.Any(cel => ReferenceEquals(cel.Document, document));
    private static bool CelChanged(OpenAnimationCel cel) =>
        cel.Document.Hist[cel.Document.HI].Revision != cel.Revision;
    private bool HasUnsavedAnimationProject => animationProjectActivated &&
        (animationTimeline?.IsModified == true ||
        animationCels.Values.Any(cel => IsOpenAnimationCel(cel) && CelChanged(cel)));

    internal int CaptureEditableAnimationFrame(int delay, int index = -1)
    {
        if (doc == null) return -1;
        animationProjectActivated = true;
        FinishCanvasDraft();
        EndInteractions();
        CommitLayerOpacity();
        int result = AnimationFrames.CaptureCel(doc, delay, index);
        if (index >= 0 && animationCels.TryGetValue(AnimationFrames[index].ArtworkId, out var cel) &&
            !ReferenceEquals(cel.Document, doc)) animationCels.Remove(AnimationFrames[index].ArtworkId);
        return result;
    }

    internal int CreateBlankAnimationCel(int delay)
    {
        SyncEditedAnimationCel();
        int width = AnimationFrames.Count > 0 ? AnimationFrames[0].Image.Width : doc?.W ?? 800;
        int height = AnimationFrames.Count > 0 ? AnimationFrames[0].Image.Height : doc?.H ?? 600;
        if (width > AnimationTimeline.MaxSide || height > AnimationTimeline.MaxSide)
            throw new InvalidOperationException($"Timeline frames are limited to {AnimationTimeline.MaxSide} pixels per side.");
        using var blank = new Document(width, height, white: false);
        int index = AnimationFrames.CaptureCel(blank, delay);
        EditAnimationCel(index);
        return index;
    }

    internal void EditAnimationCel(int index)
    {
        animationProjectActivated = true;
        Guid id = AnimationFrames[index].ArtworkId;
        if (animationCels.TryGetValue(id, out var existing) && IsOpenAnimationCel(existing))
        {
            animationCels[id] = existing with { Exposure = AnimationFrames[index].Id };
            ActivateDocument(documents.First(tab => tab.Document == existing.Document));
            RefreshOnionNeighbours();
            return;
        }
        SyncEditedAnimationCel();
        var cel = AnimationFrames.OpenCel(index);
        animationCels[id] = new OpenAnimationCel(cel, cel.Hist[cel.HI].Revision, AnimationFrames[index].Id);
        AddDocument(cel);
    }

    internal void SyncEditedAnimationCel()
    {
        if (doc != null && IsAnimationFrameDocument(doc))
        {
            FinishCanvasDraft();
            EndInteractions();
            CommitLayerOpacity();
        }
        foreach (var item in animationCels.ToArray())
        {
            if (!IsOpenAnimationCel(item.Value)) animationCels.Remove(item.Key);
            else SyncCel(item.Key, item.Value);
        }
        RefreshOnionNeighbours();
    }

    private void SyncCel(Guid id, OpenAnimationCel cel)
    {
        if (!CelChanged(cel)) return;
        int index = AnimationFrames.FindArtwork(id);
        if (index < 0) return;
        AnimationFrames.CaptureCel(cel.Document, AnimationFrames[index].Delay, index, linkedEdit: true);
        animationCels[id] = cel with { Revision = cel.Document.Hist[cel.Document.HI].Revision };
    }

    private bool CloseAnimationFrameDocument(Document document)
    {
        foreach (var item in animationCels)
        {
            if (!ReferenceEquals(item.Value.Document, document)) continue;
            SyncCel(item.Key, item.Value);
            animationCels.Remove(item.Key);
            return true;
        }
        return false;
    }

    internal void DetachDeletedAnimationCel(Guid id)
    {
        if (AnimationFrames.FindArtwork(id) < 0 && animationCels.Remove(id)) RefreshOnionNeighbours();
    }

    internal void ResetAnimationCelLink()
    {
        animationCels.Clear();
        RefreshOnionNeighbours();
    }

    internal void SetAnimationOnionVisible(bool enabled)
    {
        animationOnionVisible = enabled;
        RefreshOnionNeighbours();
    }

    internal void RefreshOnionNeighbours()
    {
        previousCelGhost?.Dispose();
        nextCelGhost?.Dispose();
        firstCelGhost?.Dispose();
        previousCelGhost = nextCelGhost = firstCelGhost = null;
        var id = animationOnionVisible && doc != null
            ? animationCels.FirstOrDefault(item => ReferenceEquals(doc, item.Value.Document)).Key
            : Guid.Empty;
        int index = -1;
        if (id != Guid.Empty && animationTimeline != null)
        {
            index = animationTimeline.FindFrame(animationCels[id].Exposure);
            if (index < 0 || animationTimeline[index].ArtworkId != id)
                index = animationTimeline.FindArtwork(id);
        }
        if (index >= 0)
        {
            if (index > 0 && onionViewOptions.Previous)
                previousCelGhost = MakeOnionGhost(animationTimeline[index - 1].Image, onionViewOptions.PreviousRgb);
            if (index + 1 < animationTimeline.Count && onionViewOptions.Next)
                nextCelGhost = MakeOnionGhost(animationTimeline[index + 1].Image, onionViewOptions.NextRgb);
            if (index > 0 && onionViewOptions.FirstFrame)
                firstCelGhost = MakeOnionGhost(animationTimeline[0].Image, onionViewOptions.FirstRgb);
        }
        view.RenderOnionBackground = firstCelGhost != null ? DrawAnimationOnionBackground : null;
        view.RenderOnionSkin = index >= 0 ? DrawAnimationOnions : null;
        view.InvalidateVisual();
    }

    internal static int OnionPixel(int source, int rgb, int opacity, bool removeWhite)
    {
        int alpha = source >>> 24;
        int level = removeWhite
            ? 255 - Math.Min((source >>> 16) & 255, Math.Min((source >>> 8) & 255, source & 255))
            : 255;
        return ((alpha * level * opacity / (255 * 255)) << 24) | (rgb & 0xFFFFFF);
    }

    internal unsafe Bitmap MakeOnionGhost(SD.Bitmap image, int tint)
    {
        // Write the display-only overlay directly. The former PNG round trip
        // allocated two full-size intermediates and ran a codec on the UI thread.
        int w = image.Width, h = image.Height;
        int opacity = onionViewOptions.Opacity;
        bool removeWhite = onionViewOptions.RemoveWhite;
        var ghost = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        try
        {
            // Match the premultiplied tint produced by Skia's PNG decoder.
            Span<int> colours = stackalloc int[256];
            for (int a = 0; a < colours.Length; a++)
            {
                int red = (((tint >> 16) & 255) * a + 127) / 255;
                int green = (((tint >> 8) & 255) * a + 127) / 255;
                int blue = ((tint & 255) * a + 127) / 255;
                colours[a] = (a << 24) | (red << 16) | (green << 8) | blue;
            }
            using var target = ghost.Lock();
            var source = image.LockBits(new SD.Rectangle(0, 0, w, h),
                SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = checked(w * sizeof(int));
                if (source.Width != w || source.Height != h || Math.Abs((long)source.Stride) < rowBytes ||
                    target.Size != new PixelSize(w, h) || target.RowBytes < rowBytes ||
                    source.Scan0 == IntPtr.Zero || target.Address == IntPtr.Zero)
                    throw new InvalidOperationException("Invalid onion skin bitmap layout.");
                for (int y = 0; y < h; y++)
                {
                    var src = new ReadOnlySpan<int>((byte*)source.Scan0 + (long)y * source.Stride, w);
                    var dst = new Span<int>((byte*)target.Address + (long)y * target.RowBytes, w);
                    for (int x = 0; x < w; x++)
                        dst[x] = colours[OnionPixel(src[x], tint, opacity, removeWhite) >>> 24];
                }
            }
            finally { image.UnlockBits(source); }
            return ghost;
        }
        catch { ghost.Dispose(); throw; }
    }

    private void DrawAnimationOnionBackground(DrawingContext context, Rect bounds)
    {
        if (firstCelGhost != null && doc != null && IsAnimationFrameDocument(doc))
            context.DrawImage(firstCelGhost, bounds);
    }

    private void DrawAnimationOnions(DrawingContext context, Rect bounds)
    {
        if (doc == null || !IsAnimationFrameDocument(doc)) return;
        if (previousCelGhost != null) context.DrawImage(previousCelGhost, bounds);
        if (nextCelGhost != null) context.DrawImage(nextCelGhost, bounds);
    }

    internal static FilePickerFileType[] AnimationProjectTypes() =>
        new[] { new FilePickerFileType("GMPDT layered animation project") { Patterns = new[] { "*.gmpanim" } } };

    internal async Task<bool> SaveAnimationProjectInteractiveAsync(Window dialogOwner)
    {
        if (windowClosed) return false;
        var timeline = AnimationFrames;
        long projectGeneration = timeline.ProjectGeneration;
        try
        {
            if (timeline.Count == 0)
                throw new InvalidOperationException("Create at least one frame before saving an animation project.");
            var file = await dialogOwner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save animation project",
                SuggestedFileName = "Animation",
                DefaultExtension = "gmpanim",
                FileTypeChoices = AnimationProjectTypes(),
            });
            if (file == null) return false;
            string path = file.TryGetLocalPath() ?? throw new IOException("Choose a destination on this computer.");
            return await WritePickedAnimationAsync(dialogOwner, timeline, projectGeneration, path, AnimationDestination.Project);
        }
        catch (Exception error)
        {
            if (!windowClosed) await Dialogs.Info(dialogOwner, "Save animation project", error.Message);
            return false;
        }
    }

    internal enum AnimationDestination { Project, Gif, Apng }

    // File pickers can return a typed suffix even when it differs from the filter.
    // Never offer to replace an editable project with flattened animation bytes.
    private static string AnimationOutputPath(string path, string extension, string alternative = null)
    {
        string suffix = Path.GetExtension(path);
        if (string.IsNullOrEmpty(suffix)) return path + extension;
        if (suffix.Equals(extension, StringComparison.OrdinalIgnoreCase) ||
            suffix.Equals(alternative, StringComparison.OrdinalIgnoreCase)) return path;
        string choices = alternative == null ? extension : $"{extension} or {alternative}";
        throw new ArgumentException($"Choose a filename ending in {choices}. No file was written.");
    }

    internal async Task<bool> WritePickedAnimationAsync(Window dialogOwner, AnimationTimeline timeline,
        long projectGeneration, string path, AnimationDestination destination)
    {
        bool IsCurrentProject() => !windowClosed && dialogOwner.IsVisible &&
            ReferenceEquals(timeline, animationTimeline) && timeline.ProjectGeneration == projectGeneration;
        if (!IsCurrentProject()) return false;

        (string extension, string kind, string errorTitle) = destination switch
        {
            AnimationDestination.Project => (".gmpanim", "animation project", "Save animation project"),
            AnimationDestination.Gif => (".gif", "GIF", "Export GIF"),
            AnimationDestination.Apng => (".png", "animated PNG", "Export APNG"),
            _ => throw new ArgumentOutOfRangeException(nameof(destination)),
        };

        try
        {
            path = AnimationOutputPath(path, extension, destination == AnimationDestination.Apng ? ".apng" : null);
            bool overwrite = File.Exists(path);
            if (overwrite && !await Dialogs.Confirm(dialogOwner, $"Replace existing {kind}?",
                $"Replace {Path.GetFileName(path)}?")) return false;
            if (!IsCurrentProject()) return false;

            SyncEditedAnimationCel();
            switch (destination)
            {
                case AnimationDestination.Gif:
                    AnimationTimeline.ExportGif(path, timeline, overwrite);
                    return true;
                case AnimationDestination.Apng:
                    AnimationTimeline.ExportApng(path, timeline, overwrite);
                    return true;
            }

            AnimationTimeline.SaveProject(path, timeline, overwrite: overwrite);
            MarkAnimationCelsSaved();
            return true;
        }
        catch (Exception error)
        {
            if (!windowClosed && dialogOwner.IsVisible) await Dialogs.Info(dialogOwner, errorTitle, error.Message);
            return false;
        }
    }

    private void MarkAnimationCelsSaved()
    {
        foreach (var cel in animationCels.Values.Where(IsOpenAnimationCel))
        {
            cel.Document.MarkSaved();
            RefreshDocumentTab(documents.First(tab => tab.Document == cel.Document));
        }
        UpdateTitle();
    }

    internal async Task<bool> ConfirmAnimationTimelineCloseAsync(Window dialogOwner = null)
    {
        if (!HasUnsavedAnimationProject) return true;
        dialogOwner ??= this;
        var decision = await Dialogs.ConfirmSave(dialogOwner, "the animation project");
        return decision == SaveDecision.Discard ||
            (decision == SaveDecision.Save && await SaveAnimationProjectInteractiveAsync(dialogOwner));
    }
}
