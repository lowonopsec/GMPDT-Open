// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class FieldLabInteractionTests
{
    [AvaloniaFact]
    public void PaintAcrossDonorsNavigateHistoryAndCommitOnlyThroughCustomFilter()
    {
        var window = new MainWindow();
        window.Show();
        var view = window.FindControl<DocumentView>("View")!;
        var doc = view.Document;
        try
        {
            Realize(window);
            view.Fit();
            var source = FieldLabSearchTests.Coast(doc.W, doc.H);
            Px.Set(doc.Active.Bmp, source);
            doc.Touch();
            doc.Commit("Coast", preserveLayerAlpha: false);
            doc.MarkSaved();
            int history = doc.HI;
            var editing = window.EditCustomPixelFilterAsync();
            Wait(() => window.OwnedWindows.Any(w => w.Title == "Custom Pixel Filter"));
            var editor = window.OwnedWindows.Single(w => w.Title == "Custom Pixel Filter");
            Realize(editor);
            var formula = Find<TextBox>(editor, "Pixel filter formulas");
            string before = formula.Text;
            Click(editor, "Field Lab…");
            Wait(() => editor.OwnedWindows.Any());
            var first = Assert.Single(editor.OwnedWindows);
            first.Close();
            Wait(() => !editor.OwnedWindows.Any());
            Assert.Equal(before, formula.Text);

            Click(editor, "Field Lab…");
            Wait(() => editor.OwnedWindows.Any());
            var lab = Assert.IsType<FieldLabWindow>(Assert.Single(editor.OwnedWindows));
            Realize(lab);
            Wait(() => Button(lab, "Use formula").IsEnabled);
            Realize(lab);
            var stage = Find<Image>(lab, "Paint examples");
            var status = Find<TextBlock>(lab, "Field Lab status");
            var marks = Find<TextBlock>(lab, "Marked samples");
            var keys = Enumerable.Range(1, 9).Where(n => Find<Button>(lab, $"Variation {n}").IsEnabled).ToArray();
            Assert.True(keys.Length >= 3);
            lab.KeyPressQwerty(Enum.Parse<PhysicalKey>("Digit" + keys.First()), RawInputModifiers.None);
            Drag(.28);
            Assert.NotEqual("0 marked", marks.Text);
            lab.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal("0 marked", marks.Text);
            Drag(.28);
            var count = marks.Text;
            Find<Button>(lab, $"Variation {keys.Last()}").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Drag(.72);
            Assert.NotEqual(count, marks.Text);
            string both = marks.Text;
            Click(lab, "Suggest spot");
            Assert.Equal(both, marks.Text);
            Realize(lab);
            using (var frame = lab.CaptureRenderedFrame())
            {
                Assert.NotNull(frame);
                if (Environment.GetEnvironmentVariable("GMPDT_FIELD_LAB_CAPTURE") is { Length: > 0 } file)
                {
                    using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                    frame.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                }
            }

            Click(lab, "Mark spot");
            Assert.NotEqual(both, marks.Text);
            Click(lab, "Undo mark");
            Assert.Equal(both, marks.Text);
            Click(lab, "Evolve");
            Wait(() => status.Text.StartsWith("Round 2"));
            Assert.Equal(both, marks.Text);
            Click(lab, "Clear");
            Assert.Equal("0 marked", marks.Text);
            Click(lab, "Back");
            Assert.StartsWith("Round 1", status.Text);
            Assert.Equal(both, marks.Text);
            Click(lab, "Evolve");
            Wait(() => status.Text.StartsWith("Round 2"));
            Click(lab, "Use formula");
            Wait(() => !editor.OwnedWindows.Any() && formula.Text.StartsWith("# Field Lab") && Button(editor, "Apply").IsEnabled);
            Assert.False(doc.Dirty);
            Assert.Equal(history, doc.HI);
            Assert.Equal(source, Px.Get(doc.Active.Bmp));
            var values = new[] { "p", "q", "t" }.Select(key => Find<Slider>(editor, "Pixel filter " + key).Value).ToArray();
            var expected = CustomPixelFilter.Parse(formula.Text).Render(source, doc.W, doc.H, values, TestContext.Current.CancellationToken);
            Assert.NotEqual(source, expected);
            Click(editor, "Apply");
            Wait(() => editing.IsCompleted);
            Assert.True(editing.IsCompletedSuccessfully);
            Assert.Equal(history + 1, doc.HI);
            Assert.Equal(expected, Px.Get(doc.Active.Bmp));
            doc.Undo();
            Assert.Equal(source, Px.Get(doc.Active.Bmp));

            void Drag(double y)
            {
                Point Position(double x) => stage.TranslatePoint(new Point(stage.Bounds.Width * x, stage.Bounds.Height * y), lab)!.Value;
                lab.MouseDown(Position(.24), MouseButton.Left, RawInputModifiers.None);
                lab.MouseMove(Position(.76), RawInputModifiers.LeftMouseButton);
                lab.MouseUp(Position(.76), MouseButton.Left, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            foreach (var child in window.OwnedWindows.ToArray()) child.Close();
            doc.MarkSaved();
            window.Close();
        }
    }

    private static void Realize(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        using (window.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetName(c) == name);

    private static Button Button(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));

    private static void Click(Window window, string label) =>
        Button(window, label).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));

    private static void Wait(Func<bool> predicate)
    {
        var watch = Stopwatch.StartNew();
        while (!predicate() && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Assert.True(predicate(), "Field Lab timed out");
    }
}
