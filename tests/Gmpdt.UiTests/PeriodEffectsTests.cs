// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PeriodEffectsTests
{
    [AvaloniaFact]
    public void PeriodEffectsKeepShiftApplyAndEscapeWithoutChangingTheDefaultMenu()
    {
        using var session = new Session();
        var window = session.Window;
        var effects = window.FindControl<MenuItem>("EffectsMenu")!;

        Press(window, effects);
        Assert.True(effects.IsSubMenuOpen);
        Assert.Null(Find<Grid>(window, "PeriodQuickEffects"));
        effects.IsSubMenuOpen = false;
        Render(window);

        EnablePeriod(window);
        Press(window, effects);
        var shell = Pump(window, () => Find<Grid>(window, "PeriodQuickEffects"));
        Assert.NotNull(shell);
        // The first use of a static editor command can precede the UI dispatcher.
        var heading = shell.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "EFFECTS");
        Assert.IsAssignableFrom<IImmutableBrush>(heading.Foreground);
        Assert.True(shell.Bounds.Width >= 750, $"Overlay width was {shell.Bounds.Width}");
        Assert.False(effects.IsSubMenuOpen);
        var categories = Find<ListBox>(window, "PeriodEffectCategories")!;
        var commands = Find<ListBox>(window, "PeriodEffectCommands")!;
        Assert.NotNull(categories);
        Assert.NotNull(commands);
        var blur = RenderedCommand(commands, "Gaussian Blur");
        var document = window.FindControl<DocumentView>("View")!.Document;
        int history = document.HI;
        Press(window, blur, RawInputModifiers.Shift);
        _ = Pump(window, () => document.HI == history + 1 ? document : null);
        Assert.Equal(history + 1, document.HI);
        Assert.Equal("Gaussian Blur", document.Hist[document.HI].Name);
        Assert.NotNull(Find<Grid>(window, "PeriodQuickEffects"));
        Assert.Empty(window.OwnedWindows);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Render(window);
        Assert.Null(Find<Grid>(window, "PeriodQuickEffects"));

        Press(window, effects);
        _ = Pump(window, () => Find<Grid>(window, "PeriodQuickEffects"));
        Press(window, RenderedCommand(Find<ListBox>(window, "PeriodEffectCommands")!, "Gaussian Blur"));
        var dialog = Pump(window, () => window.OwnedWindows.FirstOrDefault(child => child.Title == "Gaussian Blur"));
        Assert.NotNull(dialog);
        Assert.Null(Find<Grid>(window, "PeriodQuickEffects"));
        Assert.Equal(history + 1, document.HI);
        dialog.Close();
        document.MarkSaved();
    }

    [AvaloniaFact]
    public void PeriodLibraryOpensFromTheQuickOverlayAndShowsRealSampleChoices()
    {
        using var session = new Session();
        var window = session.Window;
        EnablePeriod(window);
        Press(window, window.FindControl<MenuItem>("EffectsMenu")!);
        var library = Pump(window, () => Find<Button>(window, "PeriodEffectLibrary"));
        Assert.NotNull(library);
        Press(window, library);
        var dialog = Pump(window, () => window.OwnedWindows.FirstOrDefault(child => child.Title == "Effects Library"));
        Assert.NotNull(dialog);
        Assert.NotNull(Find<Grid>(dialog, "PeriodEffectsLibrary"));
        var example = Pump(dialog, () => dialog.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => AutomationProperties.GetName(button) == "Select Gaussian Blur"));
        Assert.NotNull(example);
        Press(dialog, example);
        var results = Find<ListBox>(dialog, "PeriodEffectLibraryResults")!;
        var selected = Assert.IsType<EffectDiscoveryEntry>(results.SelectedItem);
        Assert.Equal("Gaussian Blur", selected.Name);
        int originalHistory = window.FindControl<DocumentView>("View")!.Document.HI;
        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Render(window);
        Assert.Empty(window.OwnedWindows);
        Assert.Equal(originalHistory, window.FindControl<DocumentView>("View")!.Document.HI);
    }

    private static void EnablePeriod(Window window) =>
        ThemeSurfaces.SetPeriodResources(window, "effects-fixture", new Dictionary<string, IBrush>(), null, null);

    private static Control RenderedCommand(ListBox list, string name) => list.GetVisualDescendants().OfType<ListBoxItem>()
        .First(item => item.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == name));

    private static T Find<T>(Visual root, string automationId) where T : Control => root.GetVisualDescendants()
        .OfType<T>().FirstOrDefault(control => AutomationProperties.GetAutomationId(control) == automationId);

    private static void Press(TopLevel window, Control item, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window);
        Assert.NotNull(point);
        window.MouseMove(point.Value, modifiers);
        window.MouseDown(point.Value, MouseButton.Left, modifiers);
        window.MouseUp(point.Value, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Pump<T>(Window window, Func<T> inspect) where T : class
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.ElapsedMilliseconds < 6000)
        {
            Render(window);
            if (inspect() is { } result) return result;
            Thread.Sleep(9);
        }
        throw new TimeoutException("Waiting for the period Effects surface or editor command.");
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Dispose();
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Session : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("gmpdt-period-effects-").FullName;
        internal MainWindow Window { get; }

        internal Session()
        {
            Window = new MainWindow(Path.Combine(root, "surround.txt")) { Width = 940, Height = 680 };
            Window.EffectRecentsPath = Path.Combine(root, "recents.json");
            Window.EffectFavoritesPath = Path.Combine(root, "favorites.json");
            Window.Show();
            Render(Window);
        }

        public void Dispose()
        {
            foreach (var child in Window.OwnedWindows.ToArray()) child.Close();
            Window.FindControl<DocumentView>("View")!.Document?.MarkSaved();
            Window.Close();
            Directory.Delete(root, true);
        }
    }
}
