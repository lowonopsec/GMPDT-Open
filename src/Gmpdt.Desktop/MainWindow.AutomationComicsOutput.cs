// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.Json;
using SD = System.Drawing;

namespace PaintClone
{
    /// <summary>
    /// Small MCP surface for comic/illustration operations that already exist in the editor.
    /// These calls reuse the same document helper as the menu action instead of introducing
    /// a second renderer or file format.
    /// </summary>
    public sealed partial class MainWindow
    {
        internal bool TryExecuteAutomationComicsOutput(string command, JsonElement args, out object result)
        {
            result = null;
            if (command != "add_screentone") return false;

            RequireNoPendingAutomationDraft();
            var document = doc ?? throw new InvalidOperationException("Open or create an image first.");
            int spacing = Integer(args, "spacing", 2, 128, 12);
            int dotSizePercent = Integer(args, "dotSizePercent", 5, 100, 40);
            var color = SD.Color.FromArgb(ColorValue(args, "color", primary.ToArgb()));

            // InsertScreentoneLayer applies the active selection mask and commits exactly one
            // undoable layer. Refresh the same panels as the interactive menu action.
            InsertScreentoneLayer(document, color, spacing, dotSizePercent);
            RefreshAutomationUi();

            result = new
            {
                index = document.Cur,
                name = document.Active.Name,
                spacing,
                dotSizePercent,
                color = "#" + unchecked((uint)color.ToArgb()).ToString("X8"),
            };
            return true;
        }
    }
}
