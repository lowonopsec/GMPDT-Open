// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
#if MAGICK_CODECS
using ImageMagick;
#endif
using SkiaSharp;

namespace System.Drawing.Imaging
{
    public enum ImageLockMode
    {
        ReadOnly = 1,
        WriteOnly = 2,
        ReadWrite = 3,
        UserInputBuffer = 4,
    }

    public sealed class BitmapData
    {
        public int Width;
        public int Height;
        public IntPtr Scan0;
        public int Stride;
        public PixelFormat PixelFormat;
        public int Reserved;
    }
}

namespace System.Drawing
{
    /// <summary>
    /// GDI+ Image/bitmap replacement backed by a straight-alpha (non-premultiplied) BGRA
    /// SkiaSharp bitmap, which matches the 32bpp ARGB pixel layout GMPDT manipulates.
    /// </summary>
    public class Image : IDisposable
    {
        internal SKBitmap Pixels;
        internal float DpiX = 96f, DpiY = 96f;
        private bool disposed;

        internal Image(SKBitmap pixels)
        {
            Pixels = pixels;
        }

        public int Width => Pixels?.Width ?? 0;
        public int Height => Pixels?.Height ?? 0;
        public Size Size => new Size(Width, Height);
        public PixelFormat PixelFormat => PixelFormat.Format32bppArgb;
        public float HorizontalResolution => DpiX;
        public float VerticalResolution => DpiY;
        public ImageFormat RawFormat => ImageFormat.Png;

        public static Image FromStream(Stream stream)
        {
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return new Image(Decode(memory.ToArray()));
        }

        public static Image FromStream(Stream stream, bool useEmbeddedColorManagement, bool validateImageData)
            => FromStream(stream);

        public static Image FromFile(string filename)
        {
            using var stream = File.OpenRead(filename);
            return FromStream(stream);
        }

        public object Clone() => new Image(CopyBitmap(Pixels));

        internal static SKBitmap CopyBitmap(SKBitmap source)
        {
            var info = new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            var copy = new SKBitmap(info, info.Width * 4);
            using (var canvas = new SKCanvas(copy))
            using (var paint = new SKPaint { BlendMode = SKBlendMode.Src, FilterQuality = SKFilterQuality.None })
                canvas.DrawBitmap(source, 0, 0, paint);
            return copy;
        }

        internal static SKImageInfo NewInfo(int width, int height) =>
            new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);

        internal static SKBitmap CreateBitmap(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException("Bitmap dimensions must be positive.");
            var bitmap = new SKBitmap(NewInfo(width, height), width * 4);
            bitmap.Erase(SKColors.Transparent);
            return bitmap;
        }

        internal static SKBitmap Decode(byte[] data)
        {
            var decoded = SKBitmap.Decode(data);
#if MAGICK_CODECS
            if (decoded == null)
            {
                try
                {
                    using var magick = new MagickImage(data);
                    magick.ColorSpace = ColorSpace.sRGB;
                    var png = magick.ToByteArray(MagickFormat.Png32);
                    decoded = SKBitmap.Decode(png);
                }
                catch (Exception error)
                {
                    throw new InvalidOperationException("The image could not be decoded by the native codec stack.", error);
                }
            }
#endif
            if (decoded == null) throw new InvalidOperationException("The image could not be decoded.");
            return NormalizeDecoded(decoded);
        }

        // Takes ownership of the decoded pixels, including if normalization fails.
        private protected static SKBitmap NormalizeDecoded(SKBitmap decoded)
        {
            if (decoded.Width > 0 && decoded.Height > 0 &&
                decoded.ColorType == SKColorType.Bgra8888 && decoded.AlphaType == SKAlphaType.Unpremul)
                return decoded;

            using (decoded)
            {
                if (decoded.Width == 0 || decoded.Height == 0) throw new InvalidOperationException("The image is empty.");
                var target = CreateBitmap(decoded.Width, decoded.Height);
                try
                {
                    using var canvas = new SKCanvas(target);
                    using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
                    canvas.DrawBitmap(decoded, 0, 0, paint);
                    return target;
                }
                catch { target.Dispose(); throw; }
            }
        }

        internal static SKBitmap DecodeStream(Stream stream)
        {
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return Decode(memory.ToArray());
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Pixels?.Dispose();
            Pixels = null;
        }
    }

    public sealed class Bitmap : Image
    {
        public Bitmap(int width, int height) : base(CreateBitmap(width, height)) { }
        public Bitmap(int width, int height, PixelFormat format) : base(CreateBitmap(width, height)) { }

        public Bitmap(Stream stream) : base(DecodeStream(stream)) { }

        public Bitmap(string filename) : base(DecodeFile(filename)) { }

        public Bitmap(Image source) : base(CopyBitmap(source.Pixels)) { }

        private Bitmap(SKBitmap pixels, bool owned) : base(pixels) { }

        // Local photo import only. Use the same codec that decodes the pixels to
        // obtain the origin; never retain or transfer the EXIF data itself.
        internal static Bitmap TryReadLocalJpeg(Stream stream, Action<uint, uint> validateDimensions)
        {
            using var wrapper = new SKManagedStream(stream, disposeManagedStream: false);
            using var codec = SKCodec.Create(wrapper);
            if (codec?.EncodedFormat != SKEncodedImageFormat.Jpeg) return null;
            validateDimensions((uint)codec.Info.Width, (uint)codec.Info.Height);
            var decoded = SKBitmap.Decode(codec);
            if (decoded == null) return null;
            var bitmap = new Bitmap(NormalizeDecoded(decoded), true);
            try
            {
                bitmap.RotateFlip(codec.EncodedOrigin switch
                {
                    SKEncodedOrigin.TopRight => RotateFlipType.RotateNoneFlipX,
                    SKEncodedOrigin.BottomRight => RotateFlipType.Rotate180FlipNone,
                    SKEncodedOrigin.BottomLeft => RotateFlipType.RotateNoneFlipY,
                    SKEncodedOrigin.LeftTop => RotateFlipType.Rotate90FlipX,
                    SKEncodedOrigin.RightTop => RotateFlipType.Rotate90FlipNone,
                    SKEncodedOrigin.RightBottom => RotateFlipType.Rotate270FlipX,
                    SKEncodedOrigin.LeftBottom => RotateFlipType.Rotate270FlipNone,
                    _ => RotateFlipType.RotateNoneFlipNone,
                });
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        // Document history runs synchronously on the document owner thread. Prepare
        // all native accesses and destination wrappers before rewriting any rows.
        // Transfer the live allocation, never the frozen history pixels: obsolete
        // Bitmap references must still become unusable when a layer is restored.
        internal readonly unsafe struct RestorePixels
        {
            private readonly Bitmap live;
            private readonly byte* read;
            private readonly byte* write;
            private readonly int rowBytes, rows, readStride, writeStride;
            internal readonly Bitmap Destination;

            internal RestorePixels(Bitmap live, Bitmap frozen)
            {
                if (live.Size != frozen.Size || live.Width == 0 || live.Height == 0 ||
                    live.Pixels.IsImmutable || ReferenceEquals(live, frozen)) return;
                rowBytes = checked(live.Width * 4);
                rows = live.Height;
                readStride = frozen.Pixels.RowBytes;
                writeStride = live.Pixels.RowBytes;
                read = (byte*)frozen.Pixels.GetPixels();
                write = (byte*)live.Pixels.GetPixels();
                if (read == null || write == null || read == write ||
                    readStride < rowBytes || writeStride < rowBytes) return;
                this.live = live;
                Destination = new Bitmap(null, true);
            }

            internal Rectangle Apply()
            {
                if (Destination == null) return Rectangle.Empty;
                int left = rowBytes, right = -1, top = rows, bottom = -1;
                for (int y = 0; y < rows; y++)
                {
                    var from = new ReadOnlySpan<byte>(read + (long)y * readStride, rowBytes);
                    var to = new Span<byte>(write + (long)y * writeStride, rowBytes);
                    // Even a supposedly clean layer can contain an uncommitted preview.
                    if (from.SequenceEqual(to)) continue;
                    // Only search outside the horizontal bounds already found.
                    // These are byte offsets until the final pixel rounding.
                    left = from[..left].CommonPrefixLength(to[..left]);
                    for (int i = rowBytes - 1; i > right; --i)
                    {
                        if (from[i] == to[i]) continue;
                        right = i;
                        break;
                    }
                    top = Math.Min(top, y);
                    bottom = y;
                    from.CopyTo(to);
                }
                Destination.Pixels = live.Pixels;
                live.Pixels = null;
                if (bottom < 0) return Rectangle.Empty;
                Destination.Pixels.NotifyPixelsChanged();
                return Rectangle.FromLTRB(left / 4, top, right / 4 + 1, bottom + 1);
            }
        }

        private static SKBitmap DecodeFile(string filename)
        {
            using var stream = File.OpenRead(filename);
            return DecodeStream(stream);
        }

        public Bitmap Clone()
        {
            var clone = new Bitmap(CopyBitmap(Pixels), true) { DpiX = DpiX, DpiY = DpiY };
            return clone;
        }

        public object Clone(Rectangle rect, PixelFormat format)
        {
            var result = CreateBitmap(rect.Width, rect.Height);
            using (var canvas = new SKCanvas(result))
            using (var paint = new SKPaint { BlendMode = SKBlendMode.Src })
                canvas.DrawBitmap(Pixels, new SKRect(rect.X, rect.Y, rect.Right, rect.Bottom),
                    new SKRect(0, 0, rect.Width, rect.Height), paint);
            return new Bitmap(result, true);
        }

        public ColorPalette Palette => new ColorPalette(256);

        public void SetResolution(float xDpi, float yDpi) { DpiX = xDpi; DpiY = yDpi; }

        public Color GetPixel(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return Color.Transparent;
            var c = Pixels.GetPixel(x, y);
            return Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);
        }

        public void SetPixel(int x, int y, Color color)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            Pixels.SetPixel(x, y, new SKColor(color.R, color.G, color.B, color.A));
        }

        public BitmapData LockBits(Rectangle rect, ImageLockMode mode, PixelFormat format)
        {
            rect = Rectangle.Intersect(rect, new Rectangle(0, 0, Width, Height));
            if (rect.Width <= 0 || rect.Height <= 0) rect = new Rectangle(0, 0, 0, 0);
            var data = new BitmapData
            {
                Width = rect.Width,
                Height = rect.Height,
                Stride = Width * 4,
                PixelFormat = PixelFormat.Format32bppArgb,
            };
            if (rect.Width > 0 && rect.Height > 0)
                data.Scan0 = Pixels.GetPixels() + rect.Y * data.Stride + rect.X * 4;
            else
                data.Scan0 = Pixels.GetPixels();
            return data;
        }

        public void UnlockBits(BitmapData data) { }

        public IntPtr GetHbitmap() => Pixels.GetPixels();

        public void RotateFlip(RotateFlipType type)
        {
            // GDI+ packs quarter turns into the low two bits and a final X flip
            // into bit 2. Every combination is just a permutation of exact BGRA
            // pixels. SKCanvas would discard hidden RGB at zero alpha and a flip
            // used to require both a rotated intermediate and a result bitmap.
            int transform = (int)type & 7;
            if (transform == 0) return;
            bool transpose = (transform & 1) != 0;
            var result = transpose ? CreateBitmap(Height, Width) : CreateBitmap(Width, Height);
            try { CopyTransformed(Pixels, result, transform); }
            catch { result.Dispose(); throw; }
            Pixels.Dispose();
            Pixels = result;
        }

        private static unsafe void CopyTransformed(SKBitmap source, SKBitmap target, int transform)
        {
            int width = source.Width, height = source.Height;
            int srcStride = source.RowBytes / sizeof(int), dstStride = target.RowBytes / sizeof(int);
            int* src = (int*)source.GetPixels();
            int* dst = (int*)target.GetPixels();
            if ((transform & 1) == 0)
            {
                bool reverseX = transform is 2 or 4, reverseY = transform is 2 or 6;
                for (int y = 0; y < height; y++)
                {
                    int row = reverseY ? height - 1 - y : y;
                    var output = new Span<int>(dst + (long)row * dstStride, width);
                    new ReadOnlySpan<int>(src + (long)y * srcStride, width).CopyTo(output);
                    if (reverseX) output.Reverse();
                }
                return;
            }

            // Work across small strips so a transpose reuses source cache lines
            // even for very large canvases. Output row y corresponds to source x.
            bool reverseColumns = transform is 3 or 7, reverseRows = transform is 1 or 7;
            const int strip = 32;
            for (int top = 0; top < height; top += strip)
            {
                int end = Math.Min(top + strip, height);
                for (int x = 0; x < width; x++)
                {
                    int row = reverseColumns ? width - 1 - x : x;
                    int* output = dst + (long)row * dstStride;
                    for (int y = top; y < end; y++)
                        output[reverseRows ? height - 1 - y : y] = src[(long)y * srcStride + x];
                }
            }
        }

        // ------------------------------------------------------------- persistence
        public void Save(string filename) => Save(filename, ImageFormat.Png);

        public void Save(string filename, ImageFormat format)
        {
            using var stream = File.Create(filename);
            Save(stream, format);
        }

        public void Save(Stream stream, ImageFormat format)
        {
            if (format == null) throw new ArgumentNullException(nameof(format));
            if (format.Equals(ImageFormat.Png)) EncodePng(stream, Pixels, 100);
            else if (format.Equals(ImageFormat.Jpeg)) EncodeJpeg(stream, Pixels, 90);
            else if (format.Equals(ImageFormat.Bmp)) BmpWriter.Write(stream, Pixels);
#if MAGICK_CODECS
            else if (format.Equals(ImageFormat.Gif)) EncodeWithMagick(stream, Pixels, MagickFormat.Gif);
            else if (format.Equals(ImageFormat.Tiff)) EncodeWithMagick(stream, Pixels, MagickFormat.Tiff);
            else if (format.Equals(ImageFormat.Icon)) EncodeWithMagick(stream, Pixels, MagickFormat.Ico);
#else
            else if (format.Equals(ImageFormat.Gif)) PortableGifEncoder.Write(stream, Pixels);
#endif
            else throw new NotSupportedException("Saving to " + format + " is not supported by the native codec layer.");
        }

        public void Save(Stream stream, ImageCodecInfo encoder, EncoderParameters encoderParams)
        {
            if (encoder == null) throw new ArgumentNullException(nameof(encoder));
            long quality = 90;
            if (encoderParams?.Param != null)
                foreach (var parameter in encoderParams.Param)
                    if (parameter != null && parameter.Encoder == Encoder.Quality)
                        quality = Math.Clamp(parameter.Value, 1, 100);

            if (encoder.FormatID == ImageFormat.Jpeg.Guid) EncodeJpeg(stream, Pixels, (int)quality);
            else if (encoder.FormatID == ImageFormat.Png.Guid) EncodePng(stream, Pixels, (int)quality);
            else if (encoder.FormatID == ImageFormat.Bmp.Guid) BmpWriter.Write(stream, Pixels);
#if MAGICK_CODECS
            else if (encoder.FormatID == ImageFormat.Gif.Guid) EncodeWithMagick(stream, Pixels, MagickFormat.Gif);
            else if (encoder.FormatID == ImageFormat.Tiff.Guid) EncodeWithMagick(stream, Pixels, MagickFormat.Tiff);
#else
            else if (encoder.FormatID == ImageFormat.Gif.Guid) PortableGifEncoder.Write(stream, Pixels);
#endif
            else throw new NotSupportedException("The requested image encoder is not available.");
        }

        private static void EncodePng(Stream stream, SKBitmap bitmap, int quality)
        {
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, Math.Clamp(quality, 1, 100));
            data.SaveTo(stream);
        }

        private static void EncodeJpeg(Stream stream, SKBitmap bitmap, int quality)
        {
            var flat = CreateBitmap(bitmap.Width, bitmap.Height);
            try
            {
                using (var canvas = new SKCanvas(flat))
                {
                    canvas.Clear(SKColors.White);
                    using var paint = new SKPaint { BlendMode = SKBlendMode.SrcOver };
                    canvas.DrawBitmap(bitmap, 0, 0, paint);
                }
                using var image = SKImage.FromBitmap(flat);
                using var data = image.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 1, 100));
                data.SaveTo(stream);
            }
            finally { flat.Dispose(); }
        }

#if PORTABLE_AVALONIA_CODECS
        internal void SaveWebP(string filename)
        {
            using var image = SKImage.FromBitmap(Pixels);
            using var data = image.Encode(SKEncodedImageFormat.Webp, 100);
            if (data == null) throw new NotSupportedException("The WebP encoder is unavailable.");
            using var stream = File.Create(filename);
            data.SaveTo(stream);
        }
#endif

#if MAGICK_CODECS
        private static void EncodeWithMagick(Stream stream, SKBitmap bitmap, MagickFormat format)
        {
            byte[] png;
            using (var image = SKImage.FromBitmap(bitmap))
            using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
                png = data.ToArray();
            using var magick = new MagickImage(png) { Format = format };
            if (format == MagickFormat.Gif)
            {
                magick.ColorSpace = ColorSpace.sRGB;
                // Default GIF dithering can merge adjacent colors even when every
                // pixel fits the palette. Leave photos and alpha handling to Magick.
                if (FitsOpaqueGifPalette(bitmap))
                    magick.Quantize(new QuantizeSettings { Colors = 256, TreeDepth = 8, DitherMethod = DitherMethod.No });
            }
            magick.Write(stream, format);
        }

        private static unsafe bool FitsOpaqueGifPalette(SKBitmap bitmap)
        {
            var colors = new System.Collections.Generic.HashSet<uint>(257);
            var pixels = (byte*)bitmap.GetPixels();
            for (int y = 0; y < bitmap.Height; y++)
            {
                var row = new ReadOnlySpan<uint>(pixels + (long)y * bitmap.RowBytes, bitmap.Width);
                foreach (uint pixel in row)
                    if ((pixel >> 24) != 255 || (colors.Add(pixel) && colors.Count > 256))
                        return false;
            }
            return true;
        }
#endif
    }

    internal static class BmpWriter
    {
        public static void Write(Stream stream, SKBitmap bitmap)
        {
            int width = bitmap.Width, height = bitmap.Height;
            int stride = width * 4;
            int imageSize = stride * height;
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write((byte)'B');
            writer.Write((byte)'M');
            writer.Write(14 + 40 + imageSize);
            writer.Write((short)0);
            writer.Write((short)0);
            writer.Write(14 + 40);
            writer.Write(40);
            writer.Write(width);
            writer.Write(height);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(3); // BI_BITFIELDS
            writer.Write(imageSize);
            writer.Write(2835);
            writer.Write(2835);
            writer.Write(0x00FF0000);
            writer.Write(0x0000FF00);
            writer.Write(0x000000FF);
            writer.Write(unchecked((int)0xFF000000));
            writer.Flush();

            IntPtr pointer = bitmap.GetPixels();
            int rowBytes = bitmap.RowBytes;
            var row = new byte[stride];
            for (int y = height - 1; y >= 0; y--)
            {
                Marshal.Copy(pointer + y * rowBytes, row, 0, Math.Min(stride, rowBytes));
                if (rowBytes < stride) Array.Clear(row, rowBytes, stride - rowBytes);
                stream.Write(row, 0, stride);
            }
        }
    }
}
