// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class StudioProfileVersionTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-profile-version-");
    private string FilePath => Path.Combine(directory.FullName, "studio-profiles.json");
    public void Dispose() => directory.Delete(recursive: true);

    [Theory]
    [InlineData("""{"Version":2,"Profiles":[{"Name":"Ink","ToolsWidth":150}],"futureSettings":{"cels":true}}""")]
    [InlineData("""{"profiles":{"Ink":{"groups":["ink"]}},"version":2}""")]
    public void OlderEditorCannotReplaceRenameOrDeleteANewerProfileFile(string futureJson)
    {
        File.WriteAllText(FilePath, futureJson);
        var store = new StudioProfileStore(FilePath);
        var added = new StudioProfile("New", true, true, 100, 276);
        Assert.Throws<NotSupportedException>(() => store.Save(added));
        Assert.Throws<NotSupportedException>(() => store.Rename("Ink", "Art"));
        Assert.Throws<NotSupportedException>(() => store.Delete("Ink"));
        Assert.Empty(store.Load());
        Assert.Equal(futureJson, File.ReadAllText(FilePath));
    }

    [AvaloniaFact]
    public void SavingFromTheStudioMenuExplainsTheVersionMismatchWithoutReplacingTheFile()
    {
        const string futureJson = """{"version":2,"profiles":[{"name":"Color desk","spaces":[1,2]}]}""";
        File.WriteAllText(FilePath, futureJson);
        var owner = new MainWindow { StudioProfiles = new StudioProfileStore(FilePath) };
        owner.InitializeStudioLayout();
        owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var studio = Menu(owner.FindControl<Menu>("EditorMenu"));
            var layouts = Item(studio, "Workspace Layouts");
            Item(layouts, "Save Layout").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(owner.OwnedWindows, w => w.Title == "Save Layout");
            Assert.Single(dialog.GetLogicalDescendants().OfType<TextBox>()).Text = "Local layout";
            Press(dialog, "OK");
            var error = Assert.Single(owner.OwnedWindows, w => w.Title == "Save Layout Failed");
            Assert.Contains(error.GetLogicalDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("newer", StringComparison.OrdinalIgnoreCase) == true);
            Assert.Equal(futureJson, File.ReadAllText(FilePath));
            Assert.DoesNotContain(layouts.Items.OfType<MenuItem>(), item => AutomationProperties.GetName(item) == "Local layout");
            Press(error, "OK");
        }
        finally
        {
            foreach (var dialog in owner.OwnedWindows.ToArray()) dialog.Close();
            owner.Close();
        }
    }

    private static MenuItem Menu(Menu top) =>
        top.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == "Studio");

    private static MenuItem Item(MenuItem parent, string name) =>
        parent.Items.OfType<MenuItem>().Single(item => AutomationProperties.GetName(item) == name);

    private static void Press(Window owner, string caption)
    {
        var button = Assert.Single(owner.GetLogicalDescendants().OfType<Button>(), item => Equals(item.Content, caption));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
