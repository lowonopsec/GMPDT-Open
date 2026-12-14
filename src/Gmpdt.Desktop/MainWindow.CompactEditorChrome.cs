// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia.Controls;

namespace PaintClone;

public sealed partial class MainWindow
{
    private const string CompactChromeClass = "compactChrome";
    private string compactEditorChromePath;
    private bool compactEditorChrome;

    private void InitializeCompactEditorChrome(string neighborPreference)
    {
        if (!string.IsNullOrWhiteSpace(neighborPreference))
            compactEditorChromePath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(neighborPreference)), "compact-editor-chrome.txt");
        ApplyCompactEditorChrome(EditorOptInPreference.Load(compactEditorChromePath));
    }

    private void ApplyCompactEditorChrome(bool enabled)
    {
        compactEditorChrome = enabled;
        this.FindControl<Menu>("EditorMenu").Classes.Set(CompactChromeClass, enabled);
        this.FindControl<Border>("EditorActionBar").Classes.Set(CompactChromeClass, enabled);
    }

    private Control BuildCompactEditorChromeSetting(Window owner)
    {
        var check = new CheckBox
        {
            Name = "CompactEditorChrome",
            Content = "Compact menu and toolbar",
            IsChecked = compactEditorChrome,
        };
        ToolTip.SetTip(check, "Use narrower menus and shorter top rows without changing the canvas or panels.");
        check.Click += async (_, _) =>
        {
            bool enabled = check.IsChecked == true;
            try
            {
                EditorOptInPreference.Save(compactEditorChromePath, enabled);
                ApplyCompactEditorChrome(enabled);
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                check.IsChecked = compactEditorChrome;
                await Dialogs.Info(owner, "Could not save compact layout preference", error.Message);
            }
        };
        return check;
    }
}
