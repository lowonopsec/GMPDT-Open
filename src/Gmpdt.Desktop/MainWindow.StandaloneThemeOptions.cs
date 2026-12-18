// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone;

public sealed partial class MainWindow
{
    private Control standaloneThemeSettings;

    private Control BuildStandaloneThemeSettings(Window owner)
    {
        var action = SettingsAction("Theme Options…", () => ShowStandaloneThemeOptions(owner));
        standaloneThemeSettings = action;
        RefreshStandaloneThemeSettingsVisibility();
        owner.Closed += (_, _) =>
        {
            if (ReferenceEquals(standaloneThemeSettings, action)) standaloneThemeSettings = null;
        };
        return action;
    }

    private void RefreshStandaloneThemeSettingsVisibility()
    {
        if (standaloneThemeSettings != null) standaloneThemeSettings.IsVisible = _standaloneTheme != null;
    }

    private async Task ShowStandaloneThemeOptions(Window owner)
    {
        var active = _standaloneTheme;
        if (active == null) return;
        var current = CurrentStandaloneThemeOptions;
        var variants = active.Variants.Select(pair => (Id: pair.Key, Name: pair.Value.Name)).ToArray();
        if (variants.Length == 0) return;
        var variant = new ComboBox
        {
            Name = "StandaloneThemeVariant", ItemsSource = variants.Select(x => x.Name).ToArray(),
            SelectedIndex = Math.Max(0, Array.FindIndex(variants, x => x.Id == current.Variant)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(variant, "Theme visual variant");
        var decoration = Percent("StandaloneThemeDecoration", "Decoration intensity", current.Decoration);
        var reduceMotion = new CheckBox
        {
            Name = "StandaloneThemeReducedMotion", Content = "Reduce theme motion", IsChecked = current.ReducedMotion,
        };
        var audio = new CheckBox
        {
            Name = "StandaloneThemeAudioEnabled", Content = "Play this theme’s interface sounds", IsChecked = current.AudioEnabled,
        };
        var volume = Percent("StandaloneThemeAudioVolume", "Theme sound volume", current.AudioVolume);
        volume.Slider.IsEnabled = audio.IsChecked == true;
        audio.IsCheckedChanged += (_, _) => volume.Slider.IsEnabled = audio.IsChecked == true;

        var apply = new Button { Content = "Apply", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var restore = new Button { Content = "Restore Previous Theme" };
        var uninstall = new Button { Content = "Uninstall Theme…" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var window = new Window
        {
            Title = $"{active.Name} — Theme Options", Width = 440, Height = 370, MinWidth = 300, MinHeight = 255,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Children = { cancel, apply },
        };
        var content = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                new TextBlock { Text = "Appearance", Classes = { "workspaceHeader" } },
                new TextBlock { Text = "Visual variant" }, variant, decoration.Row, reduceMotion,
                new TextBlock { Text = "Sound", Classes = { "workspaceHeader" }, Margin = new Thickness(0, 8, 0, 0) },
                audio, volume.Row,
                new TextBlock { Text = "The global interface sound toggle still takes priority.", TextWrapping = TextWrapping.Wrap },
                new WrapPanel
                {
                    Margin = new Thickness(0, 8, 0, 0), ItemSpacing = 8, LineSpacing = 6,
                    Children = { restore, uninstall },
                },
                status,
            },
        };
        var scroll = new ScrollViewer
        {
            Content = content,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(16), RowSpacing = 14 };
        layout.Children.Add(scroll);
        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);
        window.Content = layout;
        InheritDialogSkin(owner, window);

        cancel.Click += (_, _) => window.Close();
        void ShowFailure(string message)
        {
            status.Text = message;
            status.IsVisible = true;
            ReportThemeAudioError(window);
        }
        bool StillActive()
        {
            if (ReferenceEquals(_standaloneTheme, active)) return true;
            ShowFailure("The active theme changed. Reopen Theme Options to edit it.");
            return false;
        }
        restore.Click += (_, _) =>
        {
            if (!StillActive()) return;
            try
            {
                DeactivateStandaloneTheme();
                if (_standaloneTheme == null) window.Close();
                else ShowFailure("Could not restore the previous theme.");
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error)) { ShowFailure(error.Message); }
        };
        uninstall.Click += async (_, _) =>
        {
            if (!StillActive()) return;
            if (!await Dialogs.Confirm(window, "Uninstall standalone theme?",
                $"Remove the installed copy of {active.Name}? This does not delete your original theme package.")) return;
            if (!window.IsVisible || !StillActive()) return;
            try
            {
                UninstallActiveStandaloneTheme();
                if (_standaloneTheme == null) window.Close();
                else ShowFailure("Could not uninstall the theme.");
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error)) { ShowFailure(error.Message); }
        };
        apply.Click += (_, _) =>
        {
            if (!StillActive() || variant.SelectedIndex is < 0 || variant.SelectedIndex >= variants.Length) return;
            var next = new StandaloneThemeOptions(variants[variant.SelectedIndex].Id, decoration.Slider.Value / 100,
                reduceMotion.IsChecked == true, audio.IsChecked == true, volume.Slider.Value / 100);
            try
            {
                if (ApplyStandaloneThemeOptions(next)) { window.Close(); return; }
                ShowFailure("Could not apply these theme options.");
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                ShowFailure(error.Message);
            }
        };
        await window.ShowDialog(owner);
    }

    private static (Control Row, Slider Slider) Percent(string name, string label, double value)
    {
        var slider = new Slider
        {
            Name = name, Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10,
            Value = Math.Round(Math.Clamp(value, 0, 1) * 100),
        };
        slider.Classes.Add("skinRuler");
        var amount = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, label);
        void Refresh() => amount.Text = $"{slider.Value:0}%";
        slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) Refresh(); };
        Refresh();
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(amount, 2);
        row.Children.Add(slider);
        row.Children.Add(amount);
        return (row, slider);
    }
}
