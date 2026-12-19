// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;

namespace PaintClone;

public sealed partial class MainWindow
{
    partial void InvokeTimelineCommand(string id);
    partial void InvokeWorkflowEdit(string id);

    private ListBox timelineFrameList;

    internal void AttachTimelineShortcuts(Window window, ListBox list)
    {
        timelineFrameList = list;
        InstallPanelKeys(window);
        window.Closed += (_, _) =>
        {
            if (timelineFrameList == list) timelineFrameList = null;
        };
    }

    partial void InstallPanelKeys(Window window);
}
