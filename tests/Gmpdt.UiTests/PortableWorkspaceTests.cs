// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PortableWorkspaceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("gmpdt-portable-workspace-");
    private string FilePath => Path.Combine(folder.FullName, "settings.json");
    public void Dispose() => folder.Delete(recursive: true);

    [Fact]
    public void ShortcutConflictNamesTheOtherActionRegardlessOfListOrder()
    {
        var brush = EditorShortcuts.Commands.Single(c => c.Id == "brush");
        Assert.False(EditorShortcuts.TryStage(new(), brush, new EditorChord(Key.P, KeyModifiers.None), out var error));
        Assert.Contains("Tool: Pencil", error);
    }

    [Fact]
    public void ShortcutSetRoundTripsRemapsUnassignedAndFreedBindings()
    {
        var edited = new Dictionary<string, EditorChord?>
        {
            ["brush"] = null, ["pencil"] = new(Key.B, KeyModifiers.None),
            ["eraser"] = new(Key.D1, KeyModifiers.Control | KeyModifiers.Shift),
        };
        File.WriteAllBytes(FilePath, PortableWorkspace.ExportKeys(edited));
        var copy = PortableWorkspace.ReadKeys(FilePath);
        Assert.Equal(edited, copy);
        Assert.Throws<InvalidDataException>(() => PortableWorkspace.ReadLayout(FilePath));
        File.WriteAllBytes(FilePath, new byte[16 * 1024 + 1]);
        Assert.Throws<InvalidDataException>(() => PortableWorkspace.ReadKeys(FilePath));
    }

    [Theory]
    [InlineData("""{"version":2,"overrides":{}}""")]
    [InlineData("""{"version":1,"overrides":{"missing":null}}""")]
    [InlineData("""{"version":1,"overrides":{"brush":{"key":"P","modifiers":"None"}}}""")]
    [InlineData("""{"version":1,"overrides":{"brush":{"key":"F6","modifiers":"None"}}}""")]
    [InlineData("""{"version":1,"overrides":{"brush":null,"brush":null}}""")]
    [InlineData("""{"version":1,"overrides":{"brush":{"key":"A"}}}""")]
    [InlineData("""{"version":1,"overrides":{},"other":true}""")]
    public void RejectInvalidShortcutSetsRatherThanResettingToDefaults(string json)
    {
        File.WriteAllText(FilePath, json);
        Assert.Throws<InvalidDataException>(() => PortableWorkspace.ReadKeys(FilePath));
    }

    [AvaloniaFact]
    public void SearchImportAndCancelUseTheDialogWithoutOverwritingTheCurrentKeys()
    {
        File.WriteAllBytes(FilePath, PortableWorkspace.ExportKeys(new() { ["brush"] = new(Key.F8, KeyModifiers.None) }));
        var owner = new MainWindow { PickWorkspaceProfile = (_, _, _) => Task.FromResult(FilePath) };
        owner.Show();
        owner.ApplyEditorShortcuts(new());
        Dictionary<string, EditorChord?> saved = null;
        var dialog = owner.BuildEditorShortcutsDialog(values => saved = values);
        _ = dialog.ShowDialog(owner);
        try
        {
            Pump();
            var list = dialog.GetLogicalDescendants().OfType<ListBox>().Single();
            var search = dialog.GetLogicalDescendants().OfType<TextBox>().Single();
            Assert.True(search.Focus());
            search.Text = "Ctrl+B";
            Pump();
            Assert.Equal("fit", ((ListBoxItem)Assert.Single(list.Items)).Tag);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();
            Assert.True(dialog.IsVisible);
            dialog.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
            Pump();
            dialog.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
            Assert.True(search.IsKeyboardFocusWithin);
            search.Text = "F9";
            Pump();
            Assert.Equal("fit", ((ListBoxItem)Assert.Single(list.Items)).Tag);
            search.Text = "=B";
            Pump();
            Assert.Equal("brush", ((ListBoxItem)Assert.Single(list.Items)).Tag);
            search.Text = "no such brush";
            Pump();
            Assert.Empty(list.Items);
            Assert.False(Button(dialog, "Record shortcut").IsEnabled);
            Click(dialog, "Import…");
            dialog.GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked = true;
            Pump();
            Assert.Equal("brush", ((ListBoxItem)Assert.Single(list.Items)).Tag);
            search.Text = "f8";
            Pump();
            Assert.Single(list.Items);
            Click(dialog, "Cancel");
            Assert.Null(saved);
            var reopened = owner.BuildEditorShortcutsDialog(values => saved = values);
            _ = reopened.ShowDialog(owner);
            Pump();
            Click(reopened, "Save");
            Assert.Empty(saved);
        }
        finally { if (dialog.IsVisible) dialog.Close(); owner.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImportShowsShortcutsThatReturnToDefaultAndDoesNotApplyUntilSave(bool save)
    {
        File.WriteAllBytes(FilePath, PortableWorkspace.ExportKeys(new()));
        var owner = new MainWindow { PickWorkspaceProfile = (_, _, _) => Task.FromResult(FilePath) };
        var current = new Dictionary<string, EditorChord?> { ["brush"] = new(Key.F8, KeyModifiers.None), ["pencil"] = null };
        owner.Show();
        owner.ApplyEditorShortcuts(current);
        Dictionary<string, EditorChord?> saved = null;
        var dialog = owner.BuildEditorShortcutsDialog(values =>
        {
            saved = values;
            owner.ApplyEditorShortcuts(values);
        });
        _ = dialog.ShowDialog(owner);
        try
        {
            Pump();
            Click(dialog, "Import…");
            var list = dialog.GetLogicalDescendants().OfType<ListBox>().Single();
            var review = dialog.GetLogicalDescendants().OfType<CheckBox>().Single();
            Assert.Equal("Changes from current", review.Content);
            Assert.True(review.IsChecked == true);
            Assert.Equal(new[] { "brush", "pencil" }, list.Items.Cast<ListBoxItem>().Select(item => item.Tag));
            Assert.Equal("Tool: Paintbrush, F8 → B", AutomationProperties.GetName((ListBoxItem)list.Items[0]));
            Assert.Equal("Tool: Pencil, Unassigned → P", AutomationProperties.GetName((ListBoxItem)list.Items[1]));
            Assert.Null(saved);

            var search = dialog.GetLogicalDescendants().OfType<TextBox>().Single();
            search.Text = "=F8";
            Pump();
            Assert.Equal("brush", ((ListBoxItem)Assert.Single(list.Items)).Tag);
            search.Text = "=B";
            Pump();
            Assert.Equal("brush", ((ListBoxItem)Assert.Single(list.Items)).Tag);

            Click(dialog, save ? "Save" : "Cancel");
            if (save) Assert.Empty(saved);
            else Assert.Null(saved);
            var reopen = owner.BuildEditorShortcutsDialog(values => saved = values);
            _ = reopen.ShowDialog(owner);
            Pump();
            Click(reopen, "Save");
            if (save) Assert.Empty(saved);
            else Assert.Equal(current, saved);
        }
        finally { if (dialog.IsVisible) dialog.Close(); owner.Close(); }
    }

    [Fact]
    public void LayoutCapacityNeverSilentlyDropsAnOlderSetup()
    {
        var store = new StudioProfileStore(FilePath);
        var layout = new StudioProfile("Paint", true, true, 150, 330);
        for (int i = 0; i < StudioProfileStore.MaxProfiles; i++) store.Save(layout.WithName("Paint " + i));
        byte[] before = File.ReadAllBytes(FilePath);
        Assert.Throws<InvalidOperationException>(() => store.Save(layout, replace: false));
        Assert.Equal(before, File.ReadAllBytes(FilePath));
        Assert.True(store.Save(layout.WithName("Paint 0")));
    }

    [Fact]
    public void InvalidLayoutCannotHideAndFloatSamePanel()
    {
        var layout = new StudioProfile("Draw", true, true, 130, 270, floatingPanels: 2) { HiddenPanels = 2 };
        File.WriteAllBytes(FilePath, PortableWorkspace.ExportLayout(layout));
        Assert.Throws<InvalidDataException>(() => PortableWorkspace.ReadLayout(FilePath));
    }

    [AvaloniaFact]
    public void ImportLayoutAsCopyKeepsCurrentWorkspaceAndAllPanelSettingsAfterRename()
    {
        var store = new StudioProfileStore(Path.Combine(folder.FullName, "local.json"));
        store.Save(new StudioProfile("Ink", true, true, 140, 300));
        var source = new StudioProfile("Ink", false, true, 151, 340, true, "CLH", 1)
            { HiddenPanels = 2, IllustrationShortcuts = true, IllustrationBrushControls = true };
        File.WriteAllBytes(FilePath, PortableWorkspace.ExportLayout(source));
        Assert.Throws<InvalidDataException>(() => PortableWorkspace.ReadKeys(FilePath));
        var owner = new MainWindow { StudioProfiles = store, PickWorkspaceProfile = (_, _, _) => Task.FromResult(FilePath) };
        owner.InitializeStudioLayout();
        owner.Show();
        try
        {
            Pump();
            var studio = owner.GetLogicalDescendants().OfType<Menu>().First().Items.OfType<MenuItem>().Single(m => AutomationProperties.GetName(m) == "Studio");
            var layouts = studio.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetName(m) == "Workspace Layouts");
            layouts.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetName(m) == "Manage Layouts")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Pump();
            var dialog = Assert.Single(owner.OwnedWindows);
            Click(dialog, "Import…");
            var prompt = Assert.Single(dialog.OwnedWindows);
            Assert.Single(prompt.GetLogicalDescendants().OfType<TextBox>()).Text = "Comic";
            Click(prompt, "OK");
            Assert.True(owner.StudioToolsVisible);
            Assert.Equal(140, store.Find("Ink").ToolsWidth);
            Click(dialog, "Rename…");
            prompt = Assert.Single(dialog.OwnedWindows);
            Assert.Single(prompt.GetLogicalDescendants().OfType<TextBox>()).Text = "Comic copy";
            Click(prompt, "OK");
            var copy = store.Find("Comic copy");
            Assert.NotNull(copy);
            Assert.Equal(PortableWorkspace.ExportLayout(source.WithName("Comic copy")), PortableWorkspace.ExportLayout(copy));
            Assert.Contains(layouts.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Comic copy");
            Click(dialog, "Close");
        }
        finally { owner.Close(); }
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static Button Button(Window owner, string title) =>
        owner.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, title));

    private static void Click(Window owner, string title)
    {
        Button(owner, title).RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Pump();
    }
}
