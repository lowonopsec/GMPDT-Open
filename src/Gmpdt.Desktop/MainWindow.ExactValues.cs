// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private sealed record ExactValue(string Name, double Current, double Minimum, double Maximum, Action<double> Apply);
    private static IDisposable exactSliderKeys;

    // Effect windows are separate input roots. Resolve the editor via the actual
    // owner chain at keypress time, without retaining an editor or its documents.
    private static void InstallExactSliderEditing()
    {
        exactSliderKeys ??= KeyDownEvent.AddClassHandler<Slider>((slider, e) =>
        {
            if (e.Handled || TopLevel.GetTopLevel(slider) is not Window owner) return;
            var root = owner;
            while (root is not MainWindow && root.Owner is Window parent) root = parent;
            if (root is not MainWindow editor || editor.ActivePrecisionPane != null ||
                !editor.editorKeys.TryGetValue(new(e.Key, e.KeyModifiers), out var command) ||
                command.Id is not ("slider-value" or "edit-parameter")) return;
            e.Handled = true;
            if (editor.CanNavigatePanels) editor.EnterParameterValue(slider);
        }, RoutingStrategies.Tunnel);
    }

    private Slider FocusedSlider()
    {
        var active = floatingStudioPanels.Values.FirstOrDefault(host => host.IsActive) ?? this;
        return active.FocusManager?.GetFocusedElement() as Slider;
    }

    private ExactValue NamedParameter(string name)
    {
        if (doc == null) return null;
        if (name == "size" && HasWidthOptions && this.FindControl<NumericUpDown>("BrushSize") is { } size)
            return new("Brush size (px)", brushSize, (double)size.Minimum, (double)size.Maximum,
                value => size.SetCurrentValue(NumericUpDown.ValueProperty, (decimal)value));
        if (name == "zoom")
            return new("Zoom (%)", view.Zoom * 100, 2, 6400, value => Zoom(value / 100 / view.Zoom));
        if (name == "layer opacity")
        {
            var opacity = this.FindControl<Slider>("LayerOpacity");
            return new("Layer opacity (%)", opacity.Value, 0, 100, value =>
            {
                opacity.SetCurrentValue(Slider.ValueProperty, value);
                CommitLayerOpacity();
            });
        }
        if (name == "opacity" && this.FindControl<Slider>("OpacitySlider") is { IsEffectivelyVisible: true } paint)
            return new("Paint opacity (%)", paint.Value, paint.Minimum, paint.Maximum,
                value => paint.SetCurrentValue(Slider.ValueProperty, value));
        return null;
    }

    private ExactValue SliderParameter(Slider slider)
    {
        if (slider == null)
            return NamedParameter(this.FindControl<ListBox>("LayerList").IsKeyboardFocusWithin ? "layer opacity" : "size")
                ?? NamedParameter("opacity") ?? NamedParameter("layer opacity");
        return slider.Name switch
        {
            "BrushSizeSlider" => NamedParameter("size"),
            "ZoomSlider" => NamedParameter("zoom"),
            "LayerOpacity" => NamedParameter("layer opacity"),
            "OpacitySlider" => NamedParameter("opacity"),
            _ => new(AutomationProperties.GetName(slider) ?? slider.Name ?? "Value", slider.Value, slider.Minimum,
                slider.Maximum, value => slider.SetCurrentValue(Slider.ValueProperty, value)),
        };
    }

    internal static bool TryExactValue(string input, double current, double minimum, double maximum, out double value)
    {
        value = current;
        string text = input?.Trim() ?? "";
        string operation = text.Length > 1 && text[1] == '=' ? text[..2] : "";
        if (operation.Length > 0) text = text[2..];
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) &&
            !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return false;
        value = operation switch
        {
            "" => number,
            "+=" => current + number,
            "-=" => current - number,
            "*=" => current * number,
            "/=" when number != 0 => current / number,
            _ => double.NaN,
        };
        return double.IsFinite(value) && value >= minimum && value <= maximum;
    }

    private async void EnterParameterValue(Slider slider = null)
    {
        slider ??= FocusedSlider();
        if (SliderParameter(slider) is not { } target || doc == null) return;
        var owner = slider == null ? this : TopLevel.GetTopLevel(slider) as Window;
        if (owner == null || !owner.IsVisible) return;
        var previous = owner.FocusManager?.GetFocusedElement();
        var document = doc;
        var layer = doc.Active;
        var originalTool = tool;
        var dialog = new Window
        {
            Title = "Exact value", Width = 365, SizeToContent = SizeToContent.Height, MinWidth = 310,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var entry = new TextBox { Text = target.Current.ToString("G12", CultureInfo.CurrentCulture), MaxLength = 48 };
        AutomationProperties.SetName(entry, target.Name);
        var hint = new TextBlock { Text = "Type a value or use +=, -=, *= or /= for relative changes.", TextWrapping = TextWrapping.Wrap };
        var accept = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(14), Spacing = 8, Children =
            {
                new TextBlock { Text = $"{target.Name}   {target.Minimum:G8} – {target.Maximum:G8}", TextWrapping = TextWrapping.Wrap },
                entry, hint,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { accept, cancel } },
            },
        };
        dialog.Opened += (_, _) => { entry.Focus(); entry.SelectAll(); };
        cancel.Click += (_, _) => dialog.Close();
        accept.Click += (_, _) =>
        {
            if (TryExactValue(entry.Text, target.Current, target.Minimum, target.Maximum, out double result))
                dialog.Close(result);
            else
            {
                hint.Text = $"Enter a value from {target.Minimum} to {target.Maximum}.";
                entry.Focus();
                entry.SelectAll();
            }
        };
        InheritDialogSkin(this, dialog);
        double? value = await dialog.ShowDialog<double?>(owner);
        if (!owner.IsVisible || !CanNavigatePanels || doc != document || doc.Active != layer || tool != originalTool ||
            (slider != null && (TopLevel.GetTopLevel(slider) != owner || !slider.IsEffectivelyEnabled))) return;
        if (value.HasValue && SliderParameter(slider)?.Current == target.Current) target.Apply(value.Value);
        previous?.Focus(NavigationMethod.Tab);
    }
}
