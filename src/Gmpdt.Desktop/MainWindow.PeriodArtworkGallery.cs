// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using SkiaSharp;

namespace PaintClone;

public sealed partial class MainWindow
{
    // Only the period layout asks for thumbnails; the ordinary searchable
    // gallery still enumerates names without decoding any of the files.
    private sealed class PeriodArtworkGallery : IDisposable
    {
        private const int PageSize = 15;
        private readonly string directory;
        private readonly ListBox list;
        private readonly bool contactSheet;
        private readonly bool pale;
        private readonly IBrush ink;
        private readonly IBrush rule;
        private readonly IBrush matte;
        private readonly Image preview = new() { Stretch = Stretch.Uniform, MaxHeight = 308 };
        private readonly TextBlock detail = new()
        {
            FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        private readonly TextBlock detailType = new() { FontSize = 11 };
        private readonly TextBlock previewStatus = new()
        {
            Text = "No thumbnail available", HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
        };
        private readonly TextBlock position = new() { VerticalAlignment = VerticalAlignment.Center };
        private readonly Button previous = new() { Content = "Previous" };
        private readonly Button next = new() { Content = "Next" };
        private readonly SemaphoreSlim decoder = new(1, 1);
        private CancellationTokenSource pending;
        private string[] matches = Array.Empty<string>();
        private Entry[] pageEntries = Array.Empty<Entry>();
        private int page;
        private bool disposed;

        internal PeriodArtworkGallery(Window owner, Window dialog, string directory, ListBox list,
            TextBox search, TextBlock status, Button open, Button cancel)
        {
            this.directory = directory;
            this.list = list;
            var composition = ThemeSurfaces.PeriodGalleryLayout(owner);
            pale = composition == "pearl";
            contactSheet = composition == "contact-sheet";
            string text = pale ? "#183b3b" : contactSheet ? "#fff0e6" : "#ebf8ef";
            string accent = pale ? "#8e2e1e" : contactSheet ? "#b63324" : "#168f60";
            ink = PeriodSceneVisuals.Ink(text);
            rule = PeriodSceneVisuals.Ink(pale ? "#859a98" : contactSheet ? "#765044" : "#376b56");
            matte = PeriodSceneVisuals.Ink(pale ? "#eef1eb" : contactSheet ? "#170f0d" : "#111e18");
            dialog.Width = Math.Clamp(owner.Bounds.Width * .88, 480, 800);
            dialog.Height = Math.Clamp(Math.Min(dialog.Width * .75, owner.Bounds.Height * .92), 450, 600);
            dialog.MinWidth = 430;
            dialog.MinHeight = 325;
            dialog.WindowDecorations = WindowDecorations.BorderOnly;
            dialog.Background = matte;
            dialog.Foreground = ink;

            open.Content = "Open";
            cancel.Content = "Back";
            PeriodSceneVisuals.Word(open, "OPEN", text, accent, 23, dialog);
            PeriodSceneVisuals.Word(cancel, "BACK", text, accent, 23, dialog);
            previous.Click += (_, _) => ChangePage(page - 1);
            next.Click += (_, _) => ChangePage(page + 1);
            search.Background = matte;
            search.Foreground = ink;
            search.BorderBrush = rule;
            search.BorderThickness = new Thickness(0, 0, 0, 1);
            search.MinHeight = 27;
            search.FontSize = 12;
            search.CornerRadius = new CornerRadius(0);
            search.Padding = new Thickness(3, 1);
            status.Foreground = ink;
            position.Foreground = ink;
            position.FontSize = 11;
            list.Background = Brushes.Transparent;
            list.Foreground = ink;
            list.BorderThickness = new Thickness(0);
            list.Padding = new Thickness(0);
            list.Margin = new Thickness(0, 6);
            list.Styles.Add(new Style(s => s.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Setter(ListBoxItem.PaddingProperty, new Thickness(3, 2)),
                    new Setter(ListBoxItem.MarginProperty, new Thickness(0)),
                    new Setter(ListBoxItem.MinHeightProperty, 24d),
                    new Setter(ListBoxItem.CornerRadiusProperty, new CornerRadius(0)),
                },
            });

            if (contactSheet)
            {
                // This panel is deliberately limited to one page. A 5,000-file
                // folder never creates 5,000 native bitmap handles or visuals.
                list.ItemsPanel = new FuncTemplate<Panel>(() => new WrapPanel
                {
                    ItemWidth = 108, ItemHeight = 88, ItemSpacing = 3, LineSpacing = 2,
                });
                ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
                list.MaxWidth = 592;
                list.HorizontalAlignment = HorizontalAlignment.Stretch;
                list.ItemTemplate = new FuncDataTemplate<Entry>((entry, _) => Tile(entry));
            }
            else
            {
                list.ItemTemplate = new FuncDataTemplate<string>((file, _) => FileRow(file));
                previewStatus.Foreground = ink;
                detail.Foreground = ink;
                detailType.Foreground = ink;
                AutomationProperties.SetName(preview, "Selected artwork thumbnail");
            }

            var heading = PeriodSceneVisuals.Headline(contactSheet ? "ARTWORK GALLERY" : "OPEN ARTWORK",
                text, accent, dialog);
            var navigation = new StackPanel
            {
                HorizontalAlignment = contactSheet ? HorizontalAlignment.Center : HorizontalAlignment.Right,
                Orientation = Orientation.Horizontal, Children = { cancel, open }, Spacing = 8,
            };
            var pages = new StackPanel
            {
                IsVisible = contactSheet,
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { previous, position, next }, Spacing = 5,
            };
            var grid = new Grid
            {
                Margin = new Thickness(16, 15, 16, 17), RowSpacing = 4,
                RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto"),
            };
            if (contactSheet)
            {
                search.MaxWidth = 574;
                Add(grid, search, 1);
                Add(grid, list, 2);
            }
            else
            {
                var folder = new TextBlock
                {
                    Text = "FOLDER   " + new DirectoryInfo(directory).Name,
                    FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ink,
                };
                ToolTip.SetTip(folder, directory);
                var files = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 3 };
                Add(files, folder, 0);
                Add(files, search, 1);
                Add(files, list, 2);
                var imageBacking = new Grid
                {
                    Background = matte, Children = { previewStatus, preview }, ClipToBounds = true,
                };
                var inspector = new Grid
                {
                    RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), RowSpacing = 4,
                    Children = { new TextBlock { Text = "PREVIEW", Foreground = ink, FontSize = 11 } },
                };
                Add(inspector, detail, 1);
                Add(inspector, detailType, 2);
                Add(inspector, imageBacking, 3);
                var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 14 };
                columns.Children.Add(files);
                Grid.SetColumn(inspector, 1);
                columns.Children.Add(inspector);
                Add(grid, columns, 2);
            }
            Add(grid, heading, 0);
            Add(grid, status, 3);
            Add(grid, pages, 4);
            Add(grid, navigation, 5);
            var stage = new Grid
            {
                Children =
                {
                    new Border { Background = PeriodSceneVisuals.Ink(pale ? "#93eff2ec" : "#48010000"), IsHitTestVisible = false },
                    grid,
                },
            };
            PeriodSceneVisuals.FollowResources(dialog, stage, () =>
            {
                // If another variant (or the stock theme) replaces the current
                // package mid-picker, retain controls/selection and a readable
                // fallback. Never keep a brush backed by a retired package.
                stage.Background = ThemeSurfaces.PeriodGalleryLayout(dialog) == composition
                    ? ThemeSurfaces.PeriodArt(dialog, pale ? "title" : "gallery") ?? matte : matte;
            });
            dialog.Content = stage;

            list.SelectionChanged += (_, _) => { if (!contactSheet) ShowSelection(); };
            dialog.Closed += (_, _) => Dispose();
        }

        private static void Add(Grid grid, Control control, int row)
        {
            Grid.SetRow(control, row);
            grid.Children.Add(control);
        }

        private Control FileRow(string file)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 4 };
            row.Children.Add(new TextBlock
            {
                Text = Path.GetFileNameWithoutExtension(file), FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis, Foreground = ink,
            });
            var format = new TextBlock
            {
                Text = Path.GetExtension(file).TrimStart('.').ToUpperInvariant(), FontSize = 10,
                Foreground = ink, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(format, 1);
            row.Children.Add(format);
            ToolTip.SetTip(row, file);
            AutomationProperties.SetName(row, file);
            return new Border { BorderBrush = rule, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 2), Child = row };
        }

        private Control Tile(Entry entry)
        {
            var image = new Image { Stretch = Stretch.Uniform, Width = 101, Height = 63 };
            image.Bind(Image.SourceProperty, new Binding(nameof(Entry.Thumbnail)) { Source = entry });
            var fallback = new TextBlock
            {
                Text = Path.GetExtension(entry.File).TrimStart('.').ToUpperInvariant(), FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = ink,
            };
            fallback.Bind(IsVisibleProperty, new Binding(nameof(Entry.NoThumbnail)) { Source = entry });
            var art = new Grid { Background = matte, Children = { fallback, image } };
            var label = new TextBlock
            {
                Text = Path.GetFileNameWithoutExtension(entry.File), FontSize = 10, Foreground = ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var row = new StackPanel { Spacing = 2, Children = { art, label } };
            AutomationProperties.SetName(row, entry.File);
            ToolTip.SetTip(row, entry.File);
            return row;
        }

        internal static string SelectedFile(ListBox list) => list.SelectedItem switch
        {
            string file => file,
            Entry entry => entry.File,
            _ => null,
        };

        internal void ShowFiles(string[] files)
        {
            matches = files;
            if (contactSheet) ChangePage(0);
            else
            {
                list.ItemsSource = files;
                list.SelectedIndex = files.Length == 0 ? -1 : 0;
                if (files.Length == 0) ShowSelection();
            }
        }

        private async void ChangePage(int number)
        {
            if (disposed) return;
            page = Math.Clamp(number, 0, Math.Max(0, (matches.Length - 1) / PageSize));
            var token = NewRequest();
            list.ItemsSource = null;
            foreach (var old in pageEntries) old.Dispose();
            var entries = pageEntries = matches.Skip(page * PageSize).Take(PageSize).Select(file => new Entry(file)).ToArray();
            list.ItemsSource = entries;
            list.SelectedIndex = entries.Length > 0 ? 0 : -1;
            previous.IsEnabled = page > 0;
            next.IsEnabled = (page + 1) * PageSize < matches.Length;
            position.Text = matches.Length == 0 ? "0 files" : $"{page * PageSize + 1}–{page * PageSize + entries.Length} of {matches.Length}";
            try
            {
                foreach (var entry in entries)
                {
                    var bytes = await DecodeAsync(entry.File, 182, token);
                    if (token.IsCancellationRequested) return;
                    entry.SetThumbnail(ToBitmap(bytes));
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        private async void ShowSelection()
        {
            if (disposed) return;
            var token = NewRequest();
            var old = preview.Source as Bitmap;
            preview.Source = null;
            old?.Dispose();
            previewStatus.Text = "No thumbnail available";
            previewStatus.IsVisible = true;
            string file = SelectedFile(list);
            detail.Text = file;
            detailType.Text = file == null ? null : "TYPE   " + Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
            if (file == null) return;
            try
            {
                await Task.Delay(90, token);
                var bytes = await DecodeAsync(file, 480, token);
                if (!token.IsCancellationRequested)
                {
                    preview.Source = ToBitmap(bytes);
                    previewStatus.IsVisible = preview.Source == null;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        private CancellationToken NewRequest()
        {
            pending?.Cancel();
            pending?.Dispose();
            pending = new CancellationTokenSource();
            return pending.Token;
        }

        private async Task<byte[]> DecodeAsync(string file, int extent, CancellationToken token)
        {
            await decoder.WaitAsync(token);
            try { return await Task.Run(() => ReadArtworkThumbnail(Path.Combine(directory, file), extent), token); }
            finally { decoder.Release(); }
        }

        private static Bitmap ToBitmap(byte[] bytes)
        {
            if (bytes == null) return null;
            try { using var stream = new MemoryStream(bytes, writable: false); return new Bitmap(stream); }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException) { return null; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pending?.Cancel();
            pending?.Dispose();
            pending = null;
            list.ItemsSource = null;
            foreach (var old in pageEntries) old.Dispose();
            pageEntries = Array.Empty<Entry>();
            var image = preview.Source as Bitmap;
            preview.Source = null;
            image?.Dispose();
        }

        private sealed class Entry(string file) : INotifyPropertyChanged, IDisposable
        {
            public string File { get; } = file;
            public Bitmap Thumbnail { get; private set; }
            public bool NoThumbnail => Thumbnail == null;
            public event PropertyChangedEventHandler PropertyChanged;
            public override string ToString() => File;

            internal void SetThumbnail(Bitmap value)
            {
                var old = Thumbnail;
                Thumbnail = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NoThumbnail)));
                old?.Dispose();
            }

            public void Dispose() => SetThumbnail(null);
        }
    }

    // Always a bounded, read-only preview. For native/OpenRaster files, read the
    // already flattened PNG, not the layer, plugin or editing-history payloads.
    internal static byte[] ReadArtworkThumbnail(string path, int extent)
    {
        const int PreviewBytes = 22 * 1024 * 1024;
        const long PreviewPixels = 12_000_000;
        if (extent is < 1 or > 512) return null;
        try
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (NativeProjectFile.IsProject(path) || path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                if (file.Length > 512L * 1024 * 1024 || !BoundedPreviewArchive(file)) return null;
                using var archive = new ZipArchive(file, ZipArchiveMode.Read);
                var entry = archive.GetEntry("mergedimage.png");
                if (entry is not { Length: > 0 and <= PreviewBytes }) return null;
                using var source = entry.Open();
                using var buffer = new MemoryStream((int)entry.Length);
                int remaining = (int)entry.Length;
                var scratch = new byte[8192];
                while (remaining > 0)
                {
                    int read = source.Read(scratch, 0, Math.Min(scratch.Length, remaining));
                    if (read == 0) return null;
                    buffer.Write(scratch, 0, read);
                    remaining -= read;
                }
                if (source.ReadByte() != -1) return null;
                buffer.Position = 0;
                return EncodeArtworkThumbnail(buffer, extent, pngOnly: true);
            }
            return file.Length is > 0 and <= PreviewBytes ? EncodeArtworkThumbnail(file, extent) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }

        // Before ZipArchive builds an index, rule out huge or split central
        // directories. ZIP64 is simply not a source for this optional thumbnail.
        static bool BoundedPreviewArchive(FileStream file)
        {
            const int endSize = 22;
            if (file.Length < endSize) return false;
            int n = (int)Math.Min(file.Length, endSize + ushort.MaxValue);
            var tail = new byte[n];
            file.Seek(-n, SeekOrigin.End);
            file.ReadExactly(tail);
            file.Position = 0;
            for (int i = n - endSize; i >= 0; --i)
            {
                var entry = tail.AsSpan(i, endSize);
                if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 0x06054b50 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(entry[20..]) != n - i - endSize) continue;
                int entries = BinaryPrimitives.ReadUInt16LittleEndian(entry[10..]);
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
                uint start = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
                return BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]) == 0 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(entry[8..]) == entries &&
                    entries is > 0 and <= 8192 && length <= 4 * 1024 * 1024 &&
                    (long)start + length == file.Length - n + i;
            }
            return false;
        }

        static byte[] EncodeArtworkThumbnail(Stream stream, int extent, bool pngOnly = false)
        {
            using var codec = SKCodec.Create(stream);
            if (codec == null || (pngOnly && codec.EncodedFormat != SKEncodedImageFormat.Png)) return null;
            var original = codec.Info;
            if (original.Width < 1 || original.Height < 1 ||
                (long)original.Width * original.Height > PreviewPixels) return null;
            var info = new SKImageInfo(original.Width, original.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var input = new SKBitmap(info);
            if (input.GetPixels() == IntPtr.Zero || codec.GetPixels(info, input.GetPixels()) != SKCodecResult.Success)
                return null;
            double scale = Math.Min(1, (double)extent / Math.Max(info.Width, info.Height));
            int w = Math.Max(1, (int)Math.Round(info.Width * scale));
            int h = Math.Max(1, (int)Math.Round(info.Height * scale));
            using var target = input.Resize(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), SKFilterQuality.Medium);
            if (target == null) return null;
            using var image = SKImage.FromBitmap(target);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            return png?.ToArray();
        }
    }
}
