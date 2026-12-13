// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ColorPickerDialogTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void DialogKeepsActionsVisibleAndAcceptsFocusedHex(bool alpha)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var result = Dialogs.ColorPicker(owner, System.Drawing.Color.FromArgb(77, 10, 20, 30), allowAlpha: alpha);
            var dialog = Assert.Single(owner.OwnedWindows);
            Assert.True(dialog.CanResize);
            dialog.Width = dialog.MinWidth;
            dialog.Height = dialog.MinHeight;
            dialog.UpdateLayout();
            var picker = dialog.GetVisualDescendants().OfType<HsvColorPicker>().Single();
            var sliders = dialog.GetVisualDescendants().OfType<Slider>().ToArray();
            Assert.Equal(alpha ? 4 : 3, sliders.Length);
            sliders[0].Value = 55;
            Assert.Equal(Color.FromArgb(alpha ? (byte)77 : (byte)255, 55, 20, 30), picker.Color);
            var hex = dialog.GetVisualDescendants().OfType<TextBox>().Single();
            var ok = ActionButton(dialog, "OK");
            foreach (var button in new[] { ok, ActionButton(dialog, "Cancel") })
            {
                var p = button.TranslatePoint(new Point(), dialog).Value;
                Assert.True(button.Bounds.Height > 0);
                Assert.InRange(p.Y + button.Bounds.Height, 1, dialog.Bounds.Height);
                Assert.InRange(p.X + button.Bounds.Width, 1, dialog.Bounds.Width);
            }
            hex.Focus();
            hex.Text = "#bad";
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(dialog.IsVisible);
            hex.Text = "#80FF1100";
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(result.IsCompleted);
            var chosen = result.GetAwaiter().GetResult();
            Assert.Equal(System.Drawing.Color.FromArgb(alpha ? 128 : 255, 255, 17, 0), chosen.Value);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void CancelDiscardsEditedChannels()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var result = Dialogs.ColorPicker(owner, System.Drawing.Color.Red);
            var dialog = Assert.Single(owner.OwnedWindows);
            dialog.GetVisualDescendants().OfType<Slider>().First().Value = 20;
            ActionButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(result.IsCompleted);
            Assert.Null(result.GetAwaiter().GetResult());
        }
        finally { owner.Close(); }
    }

    private static Button ActionButton(Window dialog, string text) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, text));
}
