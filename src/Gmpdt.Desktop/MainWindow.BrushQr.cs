// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using QRCoder;

namespace PaintClone;

internal static class BrushQr
{
    private const string Prefix = "GMPDT-BRUSH:1:";
    private const int MaxText = 2100; // Byte mode, QR version 40, medium error correction.
    private const int MaxJson = 128 * 1024;

    internal static string Encode(BrushPreset brush)
    {
        if (!CustomBrushLibrary.TryValidate(brush, out var valid, out string error))
            throw new InvalidDataException(error);
        const string tooBig = "This preset is too large for one QR code. Export a brush file or a brush pack instead.";
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(valid);
        if (json.Length > MaxJson) throw new InvalidDataException(tooBig);
        using var stream = new MemoryStream();
        using (var compressor = new ZLibStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
            compressor.Write(json);
        string code = Prefix + Convert.ToBase64String(stream.ToArray());
        if (code.Length > MaxText) throw new InvalidDataException(tooBig);
        return code;
    }

    internal static BrushPreset Decode(string code)
    {
        const string invalid = "Paste the text from a GMPDT brush QR code.";
        if (code == null || code.Length > MaxText || !code.StartsWith(Prefix, StringComparison.Ordinal))
            throw new InvalidDataException(invalid);
        using var data = new MemoryStream(Convert.FromBase64String(code[Prefix.Length..]));
        using var reader = new ZLibStream(data, CompressionMode.Decompress);
        var json = new byte[MaxJson + 1];
        int length = reader.ReadAtLeast(json, json.Length, throwOnEndOfStream: false);
        if (length == 0 || length > MaxJson) throw new InvalidDataException(invalid);
        var preset = JsonSerializer.Deserialize<BrushPreset>(json.AsSpan(0, length));
        if (!CustomBrushLibrary.TryValidate(preset, out var valid, out string error))
            throw new InvalidDataException(error);
        return valid;
    }

    internal static byte[] Png(string code)
    {
        using var data = QRCodeGenerator.GenerateQrCode(code, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(data);
        return qr.GetGraphic(6);
    }
}

public sealed partial class MainWindow
{
    private async Task ShowBrushQrAsync(BrushPreset preset)
    {
        string code = BrushQr.Encode(preset);
        byte[] png = BrushQr.Png(code);
        using var stream = new MemoryStream(png);
        using var image = new Avalonia.Media.Imaging.Bitmap(stream);
        var save = new Button { Content = "Save PNG…" };
        var close = new Button { Content = "Close", IsCancel = true };
        var dialog = new Window
        {
            Title = preset.Name + " · Brush QR",
            Width = 494,
            Height = 572,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Spacing = 10,
                    Children =
                {
                    new Image { Source = image, Width = 404, Height = 404 },
                    new TextBox { Text = code, IsReadOnly = true, Watermark = "Brush code" },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { save, close } }
                }
                }
            }
        };
        InheritDialogSkin(this, dialog);
        close.Click += (_, _) => dialog.Close(false);
        save.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this) || windowClosed) return;
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save brush QR",
            SuggestedFileName = "Brush QR.png",
            DefaultExtension = "png",
            FileTypeChoices = new[] { FilePickerFileTypes.ImagePng },
            ShowOverwritePrompt = false
        });
        if (file == null || windowClosed) return;
        string path = file.TryGetLocalPath() ?? throw new IOException("Choose a local PNG file.");
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";
        bool replace = File.Exists(path);
        if (replace && !await Dialogs.Confirm(this, "Replace brush QR?", $"Replace {Path.GetFileName(path)}?")) return;
        if (!windowClosed) AtomicDocumentWrite.Write(path, temp => File.WriteAllBytes(temp, png), replace);
    }

    private async Task ImportBrushCodeAsync()
    {
        string code = await Dialogs.Prompt(this, "Import brush code", "Paste the text from a GMPDT brush QR code", "");
        if (code == null || windowClosed) return;
        var preset = BrushQr.Decode(code.Trim());
        if (!await Dialogs.Confirm(this, "Import brush?", $"Add “{preset.Name}” as a new custom preset?") || windowClosed) return;
        var imported = SaveNewCustomBrush(RequireBrushLibrary(), preset, "import");
        RememberCustomBrush(imported);
        SelectCustomBrushPreset(imported);
        RefreshBrushCatalog(showCustom: true);
    }
}
