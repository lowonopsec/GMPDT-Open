// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private const string AboutEditor = "GMPDT is a layered raster editor for Windows and Linux, built with Avalonia and SkiaSharp.";

    // Keep the pointer tip and the accessible description in sync. The shortcut
    // editor owns the rail's tooltip and updates its gesture when keys change.
    internal static string ToolGuidance(PaintTool current) => current switch
    {
        PaintTool.Brush => "Drag to paint. With a mouse on a raster layer, Alt+click samples color and Alt+right-drag changes size.",
        PaintTool.Eraser => "Drag to erase to transparency. On editable ink, click a stroke to trim it to intersections.",
        PaintTool.Pencil => "Drag for a crisp one-pixel line. Right-drag uses the secondary color.",
        PaintTool.PaintBucket => "Click to fill with the primary color, or right-click for secondary. Adjust tolerance to control the color range.",
        PaintTool.EraserBucket => "Click to erase a matching region. Check Alpha Lock if the layer stays opaque.",
        PaintTool.ColorPicker => "Click to set the primary color. Choose the active layer or the visible image as the sampling source.",
        PaintTool.RectSelect or PaintTool.EllipseSelect or PaintTool.LassoSelect =>
            "Drag to select. Hold Ctrl to add to the selection or Alt to subtract.",
        PaintTool.MagicWand => "Click to select matching pixels. Change tolerance to widen the range. Ctrl adds and Alt subtracts.",
        PaintTool.SelectionBrush => "Paint to add to the selection. Right-drag or Alt+drag to subtract.",
        PaintTool.MoveSelectedPixels => "Drag inside the selection to move pixels. Ctrl+drag starts a copy. Drag the round handle to rotate.",
        PaintTool.MoveSelection => "Drag to move just the outline. Choose Move Selected Pixels to move artwork too.",
        PaintTool.Gradient => "Drag to set the gradient. Hold Shift to snap to 45° steps. Adjust either endpoint, then press Enter to apply or Esc to cancel.",
        PaintTool.Line => "Drag to draw a line. Hold Shift to constrain the angle. Press Enter to finish or Esc to cancel.",
        PaintTool.FreeformShape => "Draw the outline. Enable Quick Shape and hold still at the end to snap a line or ellipse.",
        PaintTool.Zoom => "Click to zoom in or right-click to zoom out. View → Best Fit shows the whole canvas.",
        PaintTool.Pan => "Drag to move the view without changing any pixels.",
        PaintTool.PickLayer => "Click artwork to select the top visible layer contributing pixels there.",
        PaintTool.Smudge => "Drag across an edge to pull nearby color along the stroke.",
        PaintTool.BlurBrush => "Brush over edges to soften them without blurring the whole layer.",
        PaintTool.LiquifyPush => "Drag to reshape pixels locally. Choose the distortion mode above the canvas.",
        PaintTool.LassoFill => "Draw around a shadow or flat and release to fill. Right-drag uses the secondary color.",
        PaintTool.LassoEraser => "Draw around the area to erase. Release to close the outline and remove the enclosed pixels.",
        PaintTool.CloneStamp => "Ctrl+click a clean source, then paint over the target. Enable Heal to match the surrounding color.",
        PaintTool.Text => "Click and type. Shift+Enter starts a new line. Press Enter to apply or Esc to cancel.",
        PaintTool.Recolor => "Brush over the secondary color to replace it with the primary color. Right-drag reverses the colors.",
        PaintTool.RulerAnchor => "Click to place the ruler anchor and return to the Paintbrush.",
        _ when ShapeKind(current) >= 0 => "Drag to set the shape. Hold Shift for equal sides. Press Enter to finish or Esc to cancel.",
        _ => "",
    };

    private (string Title, string Hint) CurrentHelp()
    {
        if (ActivePrecisionPane != null)
            return ("16-bit workspace", "Use the tools in this tab. Save a .gmp16 project to continue editing at full precision.");
        if (doc == null)
            return ("Start drawing", "Choose File → New to create a canvas, or File → Open to work on an existing picture.");
        if (placement != null)
            return ("Place artwork", "Drag to position, use a corner to resize, or drag the round handle to rotate. Enter applies the placement; Esc cancels it.");
        if (HasWarp)
            return ("Warp", "Drag the handles to reshape the layer. Press Enter to apply or Esc to cancel.");
        if (EditingLayerMask)
            return ("Editing the layer mask", "Paint black to hide areas or white to reveal them. Turn off mask editing before painting the layer itself.");
        if (tool == PaintTool.Brush && (EditableInkBrush || doc.Active.Settings.VectorInk != null))
            return ("Editable ink", InkWidthPicker ? "Click a stroke to apply the current brush width." :
                "Draw an editable stroke. Clear any selection first. Use the eraser to trim a stroke to intersections.");
        return (ToolNames[(int)tool], ToolGuidance(tool));
    }

    private async void OnQuickHelp(object sender, RoutedEventArgs e)
    {
        var (title, hint) = CurrentHelp();
        var dialog = new Window
        {
            Title = "Quick Help", Width = 465, Height = 375, MinWidth = 330, MinHeight = 200,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Foreground,
        };
        var content = new StackPanel { Spacing = 8 };
        void Section(string heading, string body)
        {
            content.Children.Add(new TextBlock { Text = heading, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        }
        Section(title, hint);
        bool raster = ActivePrecisionPane == null;
        if (raster)
        {
            if (doc?.HasSel == true)
                Section("Selection active", "Edits may be limited to the selection. Use Edit → Deselect All" + Shortcut("deselect") + " to clear it.");
            if (doc != null)
                Section("On the canvas", "Hold Space and drag to pan. View → Best Fit" + Shortcut("fit") +
                    " shows the whole image. Edit → Undo" + Shortcut("undo") + " reverses a committed edit.");
            Section("Keyboard workflow", "Move to the next panel" + Shortcut("focus-next") +
                " or previous panel" + Shortcut("focus-previous") + ". Return to the canvas" + Shortcut("focus-canvas") +
                ". Edit the current parameter" + Shortcut("edit-parameter") + " or a focused slider" + Shortcut("slider-value") +
                ". In Find Command" + Shortcut("find-command") + ", try size 12, layer opacity -=10, layer 2 or frame 3.");
            Section("Repeated edits", "Open Advanced Edit" + Shortcut("advanced-edit") +
                " for layer sequences. Use Repeat Last Edit" + Shortcut("repeat-edit") +
                " to apply the last eligible edit to a new target. Focus the timeline frame list for timing commands.");
            Section("Keep a working copy", "File → Save As" + Shortcut("save-as") +
                " → .gmpdt keeps layers, history and recorded timelapse. Use File → Export for a finished picture.");
        }
        Section("About GMPDT", AboutEditor);
        var scroll = new ScrollViewer { Content = content, Focusable = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true };
        close.Click += (_, _) => dialog.Close();
        if (raster)
        {
            var find = new Button { Content = "Find Command…", Name = "HelpFindCommand" };
            ToolTip.SetTip(find, "Search available commands" + Shortcut("find-command"));
            find.Click += (_, _) => dialog.Close(true);
            footer.Children.Add(find);
        }
        footer.Children.Add(close);
        var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(14), RowSpacing = 10 };
        Grid.SetRow(footer, 1);
        panel.Children.Add(scroll);
        panel.Children.Add(footer);
        dialog.Content = panel;
        InheritDialogSkin(this, dialog);
        dialog.Opened += (_, _) => scroll.Focus();
        if (await dialog.ShowDialog<bool>(this)) await ShowCommandSearchAsync();

        string Shortcut(string id)
        {
            var command = EditorShortcuts.Commands.First(c => c.Id == id);
            return EditorShortcuts.Effective(command, shortcutOverrides) is { } key ? $" ({key})" : "";
        }
    }
}
