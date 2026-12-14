// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia.Controls;

namespace PaintClone;

public sealed partial class MainWindow
{
    private string smoothZoomPath;

    private void InitializeSmoothZoom(string neighborPreference)
    {
        if (!string.IsNullOrWhiteSpace(neighborPreference))
            smoothZoomPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(neighborPreference)), "smooth-zoom.txt");
        view.SmoothZoom = EditorOptInPreference.Load(smoothZoomPath);
        view.AnimatedZoomChanged += SyncZoom;
    }

    private Control BuildSmoothZoomSetting(Window owner)
    {
        var check = new CheckBox { Name = "SmoothCanvasZoom", Content = "Animate canvas zoom", IsChecked = view.SmoothZoom };
        ToolTip.SetTip(check, "Ease between canvas zoom levels instead of jumping instantly.");
        check.Click += async (_, _) =>
        {
            bool enabled = check.IsChecked == true;
            try
            {
                EditorOptInPreference.Save(smoothZoomPath, enabled);
                view.SmoothZoom = enabled;
            }
            catch (Exception error) when (EditorThemePreferences.IsFileError(error))
            {
                check.IsChecked = view.SmoothZoom;
                await Dialogs.Info(owner, "Could not save zoom preference", error.Message);
            }
        };
        return check;
    }
}

internal static class EditorOptInPreference
{
    internal static bool Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            using var file = File.OpenRead(path);
            return file.ReadByte() == '1' && file.ReadByte() == -1;
        }
        catch (Exception error) when (EditorThemePreferences.IsFileError(error)) { return false; }
    }

    internal static void Save(string path, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("No GMPDT settings directory is available.");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        AtomicDocumentWrite.Write(path, staging => File.WriteAllText(staging, enabled ? "1" : "0"));
    }
}
