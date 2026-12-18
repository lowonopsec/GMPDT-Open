// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;

namespace PaintClone;

public sealed partial class MainWindow
{
    private readonly Dictionary<IPointer, Point> navigationTouches = new();
    private string touchNavigationPath;
    private bool touchNavigation;
    private MenuItem toolWheelMenu;
    private bool toolWheelOpen;

    internal void InstallArtistWorkspace()
    {
        if (toolWheelMenu != null) return;
        if (smoothZoomPath != null)
            touchNavigationPath = Path.Combine(Path.GetDirectoryName(smoothZoomPath), "touch-navigation.txt");
        touchNavigation = EditorOptInPreference.Load(touchNavigationPath);

        // Intercept before the mask, guide and warp handlers on the canvas. Never
        // consume a finger press on a toolbar, dialog or another editing surface.
        AddHandler(PointerPressedEvent, OnNavigationPress, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnNavigationMove, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnNavigationRelease, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => ResetNavigationTouches();
        toolWheelMenu = new MenuItem { Header = "Tool Wheel…" };
        toolWheelMenu.Click += async (_, _) => await ShowToolWheelAsync();
        RegisterArtistShortcut("tool-wheel", toolWheelMenu);
        this.GetLogicalDescendants().OfType<MenuItem>().First(item => Equals(item.Header, "_View"))
            .Items.Add(toolWheelMenu);
    }

    private Control BuildTouchNavigationSetting(Window owner)
    {
        var check = new CheckBox
        {
            Name = "TouchNavigation", Content = "Reserve touch for two-finger pan and zoom",
            IsChecked = touchNavigation,
        };
        ToolTip.SetTip(check, "On the regular canvas, draw with a pen or mouse. A single finger or resting palm leaves no mark.");
        check.Click += async (_, _) =>
        {
            bool enabled = check.IsChecked == true;
            try
            {
                EditorOptInPreference.Save(touchNavigationPath, enabled);
                ResetNavigationTouches();
                touchNavigation = enabled;
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                check.IsChecked = touchNavigation;
                await Dialogs.Info(owner, "Could not save touch preference", error.Message);
            }
        };
        return check;
    }

    private bool CanvasGestureActive => painting || selecting || panning || maskStroke != null ||
        areaPainting != null || vectorInkDraft != null || retouchStroke != null || recolorStroke != null ||
        CloneStampActive || brushSizeDragPointer != null || bezierDragPointer != null ||
        placement?.Pointer != null || selectionTransform?.Pointer != null || textDraft?.Pointer != null ||
        shapeDraft?.Pointer != null || gradient?.Pointer != null || warpDraft?.Pointer != null;

    private void OnNavigationPress(object sender, PointerPressedEventArgs e)
    {
        if (!touchNavigation || e.Source != view) return;
        if (e.Pointer.Type != PointerType.Touch)
        {
            // Pen takes priority. Contacts left down during a stroke cannot
            // resume navigation until lifted and pressed again.
            ResetNavigationTouches();
            return;
        }
        e.Handled = true;
        e.PreventGestureRecognition();
        if (doc == null || CanvasGestureActive || navigationTouches.Count >= 2) return;
        navigationTouches[e.Pointer] = e.GetPosition(view);
        e.Pointer.Capture(view);
        if (navigationTouches.Count == 2) view.StopZoomAnimation();
    }

    private void OnNavigationMove(object sender, PointerEventArgs e)
    {
        if (!touchNavigation || e.Source != view || e.Pointer.Type != PointerType.Touch) return;
        e.Handled = true;
        if (!navigationTouches.TryGetValue(e.Pointer, out var previous)) return;
        var current = e.GetPosition(view);
        navigationTouches[e.Pointer] = current;
        if (navigationTouches.Count != 2 || CanvasGestureActive || doc == null) return;

        // Each event moves one of the two fingers. Preserve the image point
        // under their midpoint, even when zoom hits the renderer's limits.
        var other = navigationTouches.First(pair => pair.Key != e.Pointer).Value;
        double oldSpan = new Vector(previous.X - other.X, previous.Y - other.Y).Length;
        double newSpan = new Vector(current.X - other.X, current.Y - other.Y).Length;
        if (oldSpan < 4 || newSpan < 4) return;
        view.ZoomAt((previous + other) * .5, newSpan / oldSpan);
        view.PanX += (current.X - previous.X) * .5;
        view.PanY += (current.Y - previous.Y) * .5;
        RefreshDraftAfterNavigation();
        view.RefreshCursor();
        SyncZoom();
    }

    private void OnNavigationRelease(object sender, PointerReleasedEventArgs e)
    {
        if (!touchNavigation || e.Source != view || e.Pointer.Type != PointerType.Touch) return;
        e.Handled = true;
        navigationTouches.Remove(e.Pointer);
        if (e.Pointer.Captured == view) e.Pointer.Capture(null);
    }

    private bool ReleaseNavigationTouch(IPointer pointer)
    {
        if (!touchNavigation || pointer.Type != PointerType.Touch) return false;
        navigationTouches.Remove(pointer);
        return true;
    }

    private void ResetNavigationTouches()
    {
        if (navigationTouches.Count == 0) return;
        foreach (var pointer in navigationTouches.Keys.ToArray())
            if (pointer.Captured == view) pointer.Capture(null);
        navigationTouches.Clear();
    }

    private void RefreshDraftAfterNavigation()
    {
        if (selectionTransform != null) RefreshSelectionTransformPreview();
        else if (placement != null) RefreshPlacementPreview();
        else if (HasTextDraft) RefreshTextDraft();
        else if (HasWarp) RefreshWarpPreview();
        // These two previews cache a cropped composite of the visible layers.
        // Discard that cache only, keeping the draft's image-space coordinates.
        else if (shapeDraft != null)
        {
            shapeDraft.Preview?.Dispose();
            shapeDraft.Preview = null;
            RefreshShapePreview();
        }
        else if (gradient != null)
        {
            gradient.Preview?.Dispose();
            gradient.Preview = null;
            RefreshGradientPreview();
        }
    }

    private void RegisterArtistShortcut(string id, MenuItem item)
    {
        shortcutMenus[id] = item;
        var command = EditorShortcuts.Commands.Single(c => c.Id == id);
        item.InputGesture = EditorShortcuts.Effective(command, shortcutOverrides)?.Gesture;
    }

    private async Task ShowToolWheelAsync()
    {
        if (toolWheelOpen || windowClosed || doc == null || ActivePrecisionPane != null || CanvasGestureActive) return;
        var document = doc;
        var layer = doc.Active;
        var choices = new (PaintTool Tool, string Label)[]
        {
            (PaintTool.Brush, "Brush"), (PaintTool.Eraser, "Eraser"),
            (PaintTool.ColorPicker, "Pick color"), (PaintTool.PaintBucket, "Bucket"),
            (PaintTool.LassoFill, "Lasso fill"), (PaintTool.LassoEraser, "Lasso erase"),
            (PaintTool.SelectionBrush, "Select"), (PaintTool.Smudge, "Smudge"),
        };
        var ring = new Canvas { Width = 384, Height = 324 };
        var wheel = new Window
        {
            Title = "Tool Wheel", CanResize = false, ShowInTaskbar = false,
            SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = ring,
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => wheel.Close();
        Place(cancel, 0, 0);
        for (int i = 0; i < choices.Length; i++)
        {
            var (choice, label) = choices[i];
            string name = ToolNames[(int)choice];
            var button = new Button
            {
                Tag = choice, Padding = new Thickness(2), CornerRadius = new CornerRadius(18),
                Content = new StackPanel
                {
                    Spacing = 3,
                    Children =
                    {
                        new SkinGlyph { Width = 22, Height = 22, Source = workspaceIcons[name], HorizontalAlignment = HorizontalAlignment.Center },
                        new TextBlock { Text = label, FontSize = 13 },
                    },
                },
            };
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => { PlayClick(); wheel.Close(choice); };
            double angle = i * Math.PI / 4;
            Place(button, 134 * Math.Sin(angle), -120 * Math.Cos(angle));
        }

        toolWheelOpen = true;
        try
        {
            var selected = await wheel.ShowDialog<PaintTool?>(this);
            if (windowClosed || doc != document || doc.Active != layer || ActivePrecisionPane != null) return;
            if (selected.HasValue && !CanvasGestureActive) SelectTool((int)selected.Value);
            view.Focus();
        }
        finally { toolWheelOpen = false; }

        void Place(Button button, double x, double y)
        {
            button.Width = 94;
            button.Height = 62;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            Canvas.SetLeft(button, (ring.Width - button.Width) * .5 + x);
            Canvas.SetTop(button, (ring.Height - button.Height) * .5 + y);
            ring.Children.Add(button);
        }
    }
}
