// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using SD = System.Drawing;
using SDI = System.Drawing.Imaging;

namespace PaintClone
{
    /// <summary>Subset of the MCP automation command set that maps onto the Avalonia editor.</summary>
    public sealed partial class MainWindow
    {
        internal void SetLocalMcpEnabled(bool enabled)
        {
            if (enabled)
                automation ??= new AutomationServer(this);
            else
            {
                automation?.Dispose();
                automation = null;
            }
            if (localMcpSettingsToggle != null) localMcpSettingsToggle.IsChecked = enabled;
        }

        public object ExecuteAutomation(string command, JsonElement args)
        {
            if (args.ValueKind != JsonValueKind.Object) throw new ArgumentException("Arguments must be an object.");
            if (command == "get_state") return AutomationState();
            if (command == "list_effects") return AutomationEffects(args);
            // Read or cancel an existing export even if the user started an unrelated draft.
            if (command == "animation" && args.TryGetProperty("action", out var videoAction) &&
                videoAction.ValueKind == JsonValueKind.String)
            {
                string requested = videoAction.GetString().ToLowerInvariant();
                if (requested is "video_status" or "video_cancel")
                    return AutomationVideoControl(args, requested == "video_cancel");
            }
            if (tabDialogOpen) throw new InvalidOperationException("Finish the open close confirmation first.");
            if (ActivePrecisionPane != null && command is not ("new_image" or "open_image" or "select_tab"))
                throw new NotSupportedException("The active document uses 16-bit precision. These automation commands only edit ordinary 8-bit tabs.");
            // Clipboard/paint/structural commands must not modify a stroke's live target
            // buffers or dispose its starting history snapshots between pointer samples.
            if (allLayerErase != null && command is not ("get_preview" or "sample_pixel"))
                FinishStroke();
            if (TryExecuteAutomationLibraries(command, args, out var libraryResult)) return libraryResult;
            if (TryExecuteAutomationWorkflow(command, args, out var workflowResult)) return workflowResult;
            if (TryExecuteAutomationLayerStudio(command, args, out var studioResult)) return studioResult;
            if (HasCanvasDraft && !(command == "draw_gradient" && gradient?.Automation != null && gradient.Pointer == null) && command is not ("get_preview" or "sample_pixel" or "finish_edit" or
                "cancel_edit" or "set_placement" or "update_text" or "close_tab" or "select_tab" or
                "new_image" or "open_image"))
                throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
            if (TryExecuteAutomationBrushMaterials(command, args, out var brushMaterialsResult)) return brushMaterialsResult;
            if (TryExecuteAutomationBrushAssets(command, args, out var brushAssetResult)) return brushAssetResult;
            if (TryExecuteAutomationBrushLab(command, args, out var brushLabResult)) return brushLabResult;
            if (command == "comic_project") return AutomationComicProject(args);
            if (command == "animation") return AutomationAnimation(args);
            if (command == "new_image")
            {
                return CreateAutomationImage(args);
            }
            if (command == "open_image")
            {
                string path = LocalPath(args);
                var opened = DocumentIo.Open(path);
                FinishPendingOperation();
                AddDocument(opened);
                return new { name = opened.Name, width = opened.W, height = opened.H,
                    psdImportNotes = LayeredPsd.GetImportReport(opened)?.Notes.ToArray() };
            }
            if (command is "select_tab" or "close_tab")
            {
                if (documents.Count == 0) throw new InvalidOperationException("There is no ordinary 8-bit image tab.");
                var tab = documents[Integer(args, "index", 0, documents.Count - 1)];
                if (command == "select_tab")
                {
                    if (tab != activeTab) FinishPendingOperation();
                    ActivateDocument(tab);
                }
                else
                {
                    if (tab == activeTab)
                    {
                        EndInteractions();
                        CommitLayerOpacity();
                    }
                    if ((tab.Document.Dirty || (tab == activeTab && HasCanvasDraft)) && !Boolean(args, "discard", false))
                        throw new InvalidOperationException("Save the tab first or pass discard=true.");
                    if (tab == activeTab) CancelCanvasDraft();
                    if (!Boolean(args, "discard", false)) CloseAnimationFrameDocument(tab.Document);
                    RemoveDocument(tab);
                }
                return new { ok = true };
            }

            if (doc == null) throw new InvalidOperationException("Open or create an image first.");
            if (command == "get_preview") return AutomationPreview(Integer(args, "maxSize", 32, 1600, 900));

            if (TryExecuteAutomationComicsOutput(command, args, out var comicsOutput)) return comicsOutput;
            if (command == "export_comic_print") return AutomationExportComicPrint(args);
            if (TryExecuteAutomationDraft(command, args, out var draftResult)) return draftResult;

            switch (command)
            {
                case "sample_pixel":
                {
                    var sample = Boolean(args, "merged", true) ? doc.Composite() : doc.Active.Bmp;
                    var color = sample.GetPixel(Integer(args, "x", 0, doc.W - 1), Integer(args, "y", 0, doc.H - 1));
                    return new { color = "#" + unchecked((uint)color.ToArgb()).ToString("X8") };
                }
                case "add_layer":
                    doc.AddLayer(false);
                    doc.Active.Name = String(args, "name", doc.Active.Name);
                    doc.Commit("Add New Layer");
                    return new { index = doc.Cur };
                case "select_layer":
                    doc.Cur = Integer(args, "index", 0, doc.Layers.Count - 1);
                    RefreshAutomationUi();
                    return new { index = doc.Cur };
                case "set_layer":
                {
                    var layer = doc.Active;
                    string name = String(args, "name", layer.Name);
                    float opacity = Number(args, "opacity", 0, 1, layer.Opacity);
                    bool visible = Boolean(args, "visible", layer.Visible);
                    string blend = String(args, "blend", layer.Blend.ToString());
                    if (!Enum.TryParse<BlendMode>(blend, true, out var mode) || !Enum.IsDefined(mode))
                        throw new ArgumentException("Unknown layer blend mode.");
                    bool alphaLock = Boolean(args, "alphaLock", layer.Settings.AlphaLock);
                    bool clipped = doc.Cur > 0 && Boolean(args, "clipped", layer.Settings.Clipped);
                    layer.Name = name;
                    layer.Opacity = opacity;
                    layer.Visible = visible;
                    layer.Blend = mode;
                    layer.Settings = layer.Settings with { AlphaLock = alphaLock, Clipped = clipped };
                    doc.Commit("Layer Properties", false);
                    RefreshAutomationUi();
                    return new { index = doc.Cur };
                }
                case "history":
                {
                    bool undoing = String(args, "action") switch
                    {
                        "undo" => true,
                        "redo" => false,
                        _ => throw new ArgumentException("Use undo or redo."),
                    };
                    bool changed = StepRasterHistory(undoing);
                    return new { index = doc.HI, changed, canUndo = doc.HI > 0, canRedo = doc.HI + 1 < doc.Hist.Count };
                }
                case "select_rectangle":
                {
                    var selected = SD.Rectangle.Intersect(SD.Rectangle.Ceiling(ReadBounds(args)), new SD.Rectangle(0, 0, doc.W, doc.H));
                    if (selected.IsEmpty) throw new ArgumentException("The rectangle does not intersect the canvas.");
                    byte[] mask = new byte[doc.W * doc.H];
                    for (int y = selected.Top; y < selected.Bottom; y++)
                        Array.Fill(mask, (byte)255, y * doc.W + selected.X, selected.Width);
                    doc.SetSelection(mask, SelMode.Replace);
                    doc.Commit("Rectangle Select", false, selectionOnly: true);
                    return new { ok = true };
                }
                case "clear_selection":
                    if (doc.HasSel)
                    {
                        doc.Mask = null;
                        doc.Commit("Deselect All", false, selectionOnly: true);
                    }
                    return new { ok = true };
                case "resize_canvas":
                    doc.CanvasSize(Integer(args, "width", 1, 20000), Integer(args, "height", 1, 20000), 0, 0);
                    view.Fit();
                    UpdateStatus();
                    return new { width = doc.W, height = doc.H };
                case "paint_stroke":
                    return AutomationStroke(args);
                case "draw_gradient":
                    return AutomationGradient(args);
                case "apply_effect":
                    return AutomationApplyEffect(args);
                case "save_as":
                    return AutomationSave(args);
                default:
                    throw new ArgumentException("Unknown editor command: " + command);
            }
        }

        private object AutomationState() => new
        {
            activeTool = ToolValues[(int)tool].ToString(),
            activePrecision = ActivePrecisionPane?.CurrentProject is { } precision
                ? new
                {
                    bitDepth = 16, width = precision.Width, height = precision.Height,
                    layerCount = precision.Count,
                    enabledMaskCount = Enumerable.Range(0, precision.Count).Count(i => precision[i].HasEnabledMask),
                }
                : null,
            pendingEdit = AutomationPendingEditState(),
            gradientPending = gradient != null,
            tabs = documents.Select((tab, index) => new
            {
                index, name = tab.Document.Name, path = tab.Document.FilePath, width = tab.Document.W, height = tab.Document.H,
                dirty = tab.Document.Dirty, active = tab == activeTab,
            }).ToArray(),
            layers = doc?.Layers.Select((layer, index) => new
            {
                index, name = layer.Name, visible = layer.Visible, opacity = layer.Opacity,
                blend = layer.Blend.ToString(), active = index == doc.Cur,
                alphaLock = layer.Settings.AlphaLock, clipped = layer.Settings.Clipped,
                folder = layer.Settings.FolderName, text = layer.Settings.Text?.Content,
                vector = layer.Settings.Shape != null, adjustment = layer.Settings.Adjustment?.Effect,
                effectStack = layer.Settings.EffectStack,
                layerEffect = layer.Settings.LayerEffect?.Effect
            }).ToArray(),
            history = doc?.Hist.Select(snapshot => snapshot.Name).ToArray(),
            historyIndex = doc?.HI
        };

        private object AutomationEffects(JsonElement args) => Fx.AllEffects
            .Where(effect => effect.Run != null &&
                (!args.TryGetProperty("pluginId", out var pluginId) || effect.PluginPackageId == pluginId.GetString()))
            .Select(effect => new
            {
                id = effect.Key, name = effect.Name, category = effect.Cat, pluginId = effect.PluginPackageId,
                description = effect.Description, kind = effect.PluginKind, supportsLiveLayers = effect.SupportsLiveLayers,
                parameters = effect.Ps.Select(parameter => new
                {
                    name = parameter.Name, min = parameter.Min, max = parameter.Max,
                    defaultValue = EffectParameter(parameter).Def,
                    kind = parameter.Color ? "color" : parameter.Choices != null ? "choice" : parameter.Int ? "integer" : "number",
                    choices = parameter.Choices
                }).ToArray()
            }).ToArray();

        private object AutomationPreview(int maxSize)
        {
            var composite = doc.Composite();
            float scale = Math.Min(1f, (float)maxSize / Math.Max(doc.W, doc.H));
            int width = Math.Max(1, (int)(doc.W * scale));
            int height = Math.Max(1, (int)(doc.H * scale));
            using var preview = Px.Make(width, height);
            using (var g = SD.Graphics.FromImage(preview))
            {
                g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(composite, new SD.Rectangle(0, 0, width, height));
            }
            using var bytes = new MemoryStream();
            preview.Save(bytes, SDI.ImageFormat.Png);
            return new
            {
                data = Convert.ToBase64String(bytes.ToArray()), mimeType = "image/png",
                width, height
            };
        }

        private object AutomationStroke(JsonElement args)
        {
            var pointsElement = args.GetProperty("points");
            if (pointsElement.ValueKind != JsonValueKind.Array ||
                pointsElement.GetArrayLength() is < 1 or > 10000)
                throw new ArgumentException("Provide between 1 and 10,000 points.");
            // Pressure is optional for backwards compatibility: older callers that
            // send only x/y continue to produce their existing full-pressure stroke.
            // If any sample supplies pressure, use the same user/preset pressure
            // configuration as the native pen path and let omitted samples be 1.0.
            var samples = pointsElement.EnumerateArray().Select(point =>
            {
                if (point.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Each point must be an object with x and y coordinates.");
                float pressure = point.TryGetProperty("pressure", out var value)
                    ? ReadPressure(value)
                    : 1f;
                return (Point: PositionOf(point), Pressure: pressure,
                    HasPressure: point.TryGetProperty("pressure", out _));
            }).ToArray();
            bool hasPressure = samples.Any(sample => sample.HasPressure);
            float size = Number(args, "size", 0.25f, 500, (float)brushSize);
            int hardness = Integer(args, "hardness", 0, 100, (int)Math.Round(brushHardness));
            int spacing = Integer(args, "spacing", 1, 400, Math.Max(1, brushPreset.DefaultSpacing));
            bool erase = Boolean(args, "erase", false);
            bool antialias = Boolean(args, "antialias", this.FindControl<ToggleButton>("BrushAntialias")?.IsChecked == true);
            var color = SD.Color.FromArgb(ColorValue(args, "color", primary.ToArgb()));
            var options = new BrushPresetRaster.AutomationOptions(spacing, doc.Mask, erase, doc.Active.Settings.AlphaLock);
            var raster = new BrushPresetRaster(doc.Active.Bmp, doc.W, doc.H,
                erase ? BrushPreset.Builtins[0] : brushPreset, color, secondary, size, hardness, 1, antialias,
                automation: options, pressure: hasPressure ? penPressureSettings : default,
                usePresetPressure: hasPressure);
            foreach (var sample in samples) raster.Add(sample.Point, sample.Pressure);
            raster.Finish();
            if (raster.Modified) doc.Commit("Brush stroke", preserveLayerAlpha: false);
            return new { changed = raster.Modified };
        }

        private static float ReadPressure(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out float pressure) ||
                !float.IsFinite(pressure) || pressure < 0 || pressure > 1)
                throw new ArgumentOutOfRangeException("pressure", "Point pressure must be a finite number from 0 to 1.");
            return pressure;
        }

        private object AutomationGradient(JsonElement args)
        {
            var start = PositionOf(args.GetProperty("start"));
            var end = PositionOf(args.GetProperty("end"));
            int mode = Integer(args, "mode", 0, 5, GradientModeIndex is >= 0 and <= 3 ? GradientModeIndex : 0);
            int first = ColorValue(args, "first", primary.ToArgb());
            int second = ColorValue(args, "second", secondary.ToArgb());
            int opacity = Integer(args, "opacity", 0, 100, 100);
            bool reverse = Boolean(args, "reverse", false);
            bool finish = Boolean(args, "finish", true);
            var spread = String(args, "spread", "clamp") switch
            {
                "clamp" => GradientRamp.Spread.Clamp,
                "repeat" => GradientRamp.Spread.Repeat,
                "mirror" => GradientRamp.Spread.Mirror,
                _ => throw new ArgumentException("Use clamp, repeat, or mirror for spread."),
            };
            GradientRamp ramp = null;
            if (args.TryGetProperty("stops", out var values))
            {
                if (args.TryGetProperty("first", out _) || args.TryGetProperty("second", out _))
                    throw new ArgumentException("Use either stops or first and second.");
                if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() is < 2 or > 16)
                    throw new ArgumentException("Provide 2 to 16 stops from 0 to 100 percent.");
                var stops = values.EnumerateArray().Select(stop =>
                {
                    if (!stop.TryGetProperty("color", out _)) throw new ArgumentException("Missing stop color.");
                    return new GradientRamp.Stop(Integer(stop, "percent", 0, 100), ColorValue(stop, "color", 0));
                }).ToArray();
                ramp = new GradientRamp(stops, spread, reverse, opacity);
            }
            else if (spread != GradientRamp.Spread.Clamp || opacity != 100)
                ramp = new GradientRamp(new[] { new GradientRamp.Stop(0, first), new GradientRamp.Stop(100, second) },
                    spread, reverse, opacity);
            else if (reverse) (first, second) = (second, first);

            // Validate completely before replacing any existing MCP gradient draft.
            if (gradient != null) CancelGradient();
            if (finish)
            {
                if (opacity > 0) GradientRaster.Commit(doc, start, end, mode, first, second, ramp);
            }
            else
            {
                gradient = new PendingGradient(doc, start, false)
                {
                    End = end,
                    Automation = new(mode, first, second, ramp, opacity),
                };
                RefreshGradientPreview();
                SyncCanvasEditActions();
            }
            return new { ok = true, pending = !finish };
        }

        private object AutomationApplyEffect(JsonElement args)
        {
            var layer = doc.Active;
            if (layer.Settings.Adjustment != null)
                throw new InvalidOperationException("Select a raster layer.");
            var settings = ReadAutomationEffectSettings(args, requireLive: false);
            var effect = settings.Resolve();
            var values = settings.Values;
            var result = Fx.RenderEffect(effect, Px.Get(layer.Bmp), doc.W, doc.H, values, doc.Mask, default);
            if (result == null || result.Length != (long)doc.W * doc.H)
                throw new InvalidOperationException("The effect did not produce a full-size image.");

            // A no-op must not rasterize editable content, discard redo, or replace the
            // repeat target. Compare against the still-untouched bitmap: an effect may
            // return its input array, and keeping a second full canvas would be expensive.
            bool changed = PrepareAutomationEffectOutput(layer.Bmp, result, layer.Settings.AlphaLock);
            if (changed)
            {
                Px.Set(layer.Bmp, result);
                doc.Commit(effect.Name, preserveLayerAlpha: false);
                RememberCommittedEffect(effect, values);
            }
            return new { effect = effect.Name, id = effect.Key, changed };
        }

        private static unsafe bool PrepareAutomationEffectOutput(SD.Bitmap bitmap, int[] result, bool alphaLocked)
        {
            int width = bitmap.Width, height = bitmap.Height;
            var locked = bitmap.LockBits(new SD.Rectangle(0, 0, width, height), SDI.ImageLockMode.ReadOnly, SDI.PixelFormat.Format32bppArgb);
            try
            {
                bool changed = false;
                for (int y = 0; y < height; y++)
                {
                    var row = new ReadOnlySpan<int>((byte*)locked.Scan0 + (long)y * locked.Stride, width);
                    var output = result.AsSpan(y * width, width);
                    // Match the interactive preview/quick/repeat path: alpha lock preserves
                    // the original straight-ARGB pixel wherever opacity is zero.
                    if (alphaLocked)
                        for (int x = 0; x < width; x++) output[x] = Px.WithOriginalAlpha(row[x], output[x]);
                    if (!changed && !row.SequenceEqual(output))
                    {
                        if (!alphaLocked) return true;
                        changed = true;
                    }
                }
                return changed;
            }
            finally { bitmap.UnlockBits(locked); }
        }

        private object AutomationSave(JsonElement args)
        {
            string path = LocalPath(args);
            bool overwrite = Boolean(args, "overwrite", false);
            string extension = Path.GetExtension(path).ToLowerInvariant();
            bool layered = DocumentIo.IsLayeredFormat(extension);
            if (!DocumentIo.CanSave(extension))
                throw new ArgumentException("Choose GMPDT Project, OpenRaster, a layered RGB PSD, or a supported raster export format.");
            if (!overwrite && File.Exists(path))
                throw new IOException("Destination already exists. Use overwrite=true to replace it.");
            if (layered)
            {
                DocumentIo.Save(doc, path, overwrite);
            }
            else
            {
                using var export = doc.CopyExportComposite();
                DocumentIo.Export(doc, export, path, overwrite: overwrite);
            }
            RefreshAutomationUi();
            bool exported = !layered && (doc.Layers.Count > 1 || doc.Active.RasterMask != null);
            if (AnimatedSourceProtection.Applies(doc)) return new { path, exported, metadataWarning = AnimatedSourceProtection.CopyWarning };
            if (JpegSourceProtection.Applies(doc)) return new { path, exported, metadataWarning = JpegSourceProtection.CopyWarning };
            return new { path, exported };
        }

        private void RefreshAutomationUi()
        {
            if ((gradient != null && gradient.Layer != doc?.Active) || (shapeDraft != null && shapeDraft.Layer != doc?.Active))
                CancelCanvasDraft();
            view.Refresh();
            RebuildLayerList();
            SyncLayerControls();
            UpdateTitle();
            UpdateStatus();
        }

        private static string LocalPath(JsonElement args) => AutomationFilePath.Normalize(String(args, "path"));

        private static SD.PointF PositionOf(JsonElement args) => new(
            Number(args, "x", -20000, 20000, 0), Number(args, "y", -20000, 20000, 0));

        private static SD.RectangleF ReadBounds(JsonElement args) => new(PositionOf(args),
            new SD.SizeF(Number(args, "width", 1, 20000), Number(args, "height", 1, 20000)));

        private static string String(JsonElement args, string name, string fallback = null) =>
            args.TryGetProperty(name, out var value)
                ? value.GetString() ?? throw new ArgumentException(name + " must be text.")
                : fallback ?? throw new ArgumentException("Missing " + name + ".");

        private static bool Boolean(JsonElement args, string name, bool fallback) =>
            args.TryGetProperty(name, out var value) ? value.GetBoolean() : fallback;

        private static int Integer(JsonElement args, string name, int min, int max, int? fallback = null)
        {
            int result = args.TryGetProperty(name, out var value)
                ? value.GetInt32()
                : fallback ?? throw new ArgumentException("Missing " + name + ".");
            if (result < min || result > max) throw new ArgumentOutOfRangeException(name, result, $"Use {min} to {max}.");
            return result;
        }

        private static float Number(JsonElement args, string name, float min, float max, float? fallback = null)
        {
            float result = args.TryGetProperty(name, out var value)
                ? value.GetSingle()
                : fallback ?? throw new ArgumentException("Missing " + name + ".");
            if (!float.IsFinite(result) || result < min || result > max)
                throw new ArgumentOutOfRangeException(name, result, $"Use {min} to {max}.");
            return result;
        }

        private static int ColorValue(JsonElement args, string name, int fallback)
        {
            if (!args.TryGetProperty(name, out _)) return fallback;
            string hex = String(args, name).TrimStart('#');
            if (hex.Length is not (6 or 8) ||
                !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint value))
                throw new ArgumentException(name + " must be #RRGGBB or #AARRGGBB.");
            if (hex.Length == 6) value |= 0xFF000000;
            return unchecked((int)value);
        }
    }
}
