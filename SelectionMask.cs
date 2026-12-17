using System;

namespace PaintClone
{
    internal static class SelectionMask
    {
        internal const int MaxFeatherRadius = 127;

        // A separable box filter produces a linear edge transition, with samples at the
        // image edge extended outwards. Keep exact horizontal sums to round only once.
        internal static byte[] Feather(byte[] source, int width, int height, int radius)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (width < 1 || height < 1 || (long)width * height != source.Length)
                throw new ArgumentException("Selection dimensions do not match the canvas.", nameof(source));
            if (radius < 1 || radius > MaxFeatherRadius) throw new ArgumentOutOfRangeException(nameof(radius));
            if (source.AsSpan().IndexOfAnyExcept(source[0]) < 0) return source;

            var (firstX, lastX, firstY, lastY) = Bounds(source, width, height);
            int left = Math.Max(0, firstX - radius), right = Math.Min(width - 1, lastX + radius);
            int top = Math.Max(0, firstY - radius), bottom = Math.Min(height - 1, lastY + radius);
            var result = new byte[source.Length];
            // Recompute the entering and leaving horizontal row sums instead of storing
            // another canvas-sized buffer. Repeated edge rows count with their weight.
            var sums = new int[right - left + 1];
            for (int y = Math.Max(0, top - radius); y <= Math.Min(height - 1, top + radius); y++)
            {
                int weight = 1;
                if (y == 0) weight += Math.Max(0, radius - top);
                if (y == height - 1) weight += Math.Max(0, top + radius - (height - 1));
                AccumulateRow(y, weight);
            }

            int diameter = radius * 2 + 1, divisor = diameter * diameter;
            bool hasCoverage = false;
            for (int y = top; y <= bottom; y++)
            {
                int output = y * width + left;
                for (int x = 0; x < sums.Length; x++)
                {
                    byte coverage = (byte)((sums[x] + divisor / 2) / divisor);
                    result[output + x] = coverage;
                    hasCoverage |= coverage != 0;
                }
                int leaving = Math.Max(0, y - radius);
                int entering = Math.Min(height - 1, y + radius + 1);
                if (y < bottom && leaving != entering)
                {
                    AccumulateRow(leaving, -1);
                    AccumulateRow(entering, 1);
                }
            }

            // An empty mask means unrestricted editing in an 8-bit document. If a
            // tiny selection rounds to zero everywhere, keep it instead of clearing it.
            return !hasCoverage || result.AsSpan().SequenceEqual(source) ? source : result;

            void AccumulateRow(int y, int weight)
            {
                if (y < firstY || y > lastY) return;
                int input = y * width;
                int sum = 0;
                for (int x = left - radius; x <= left + radius; x++)
                    sum += source[input + Math.Clamp(x, 0, width - 1)];
                for (int x = 0; x < sums.Length; x++)
                {
                    int column = left + x;
                    sums[x] += sum * weight;
                    sum += source[input + Math.Min(width - 1, column + radius + 1)] -
                        source[input + Math.Max(0, column - radius)];
                }
            }
        }

        private static (int FirstX, int LastX, int FirstY, int LastY) Bounds(byte[] source, int width, int height)
        {
            int firstX = width, lastX = -1, firstY = height, lastY = -1;
            for (int y = 0; y < height; y++)
            {
                if ((y & 63) == 0) Fx.CheckRenderCancellation();
                var row = source.AsSpan(y * width, width);
                int first = row.IndexOfAnyExcept((byte)0);
                if (first < 0) continue;
                firstX = Math.Min(firstX, first);
                lastX = Math.Max(lastX, row.LastIndexOfAnyExcept((byte)0));
                firstY = Math.Min(firstY, y);
                lastY = y;
            }
            return (firstX, lastX, firstY, lastY);
        }

        internal static byte[] Morph(byte[] source, int w, int h, int radius, bool expand)
        {
            Fx.CheckRenderCancellation();
            var result = new byte[source.Length];
            var (firstX, lastX, firstY, lastY) = Bounds(source, w, h);
            if (lastX < 0) return result;

            // Dilation can only reach one radius beyond nonzero coverage. For
            // erosion, everything outside the input bounds stays at zero.
            int pad = expand ? radius : 0;
            int left = Math.Max(0, firstX - pad), right = Math.Min(w - 1, lastX + pad);
            int top = Math.Max(0, firstY - pad), bottom = Math.Min(h - 1, lastY + pad);
            int width = right - left + 1, height = bottom - top + 1;
            if (!expand && Math.Min(width, height) <= 2 * radius) return result;
            int[] deque = new int[Math.Max(width, height)];
            byte[] samples = new byte[deque.Length];
            Scan(source, height, width, w, 1);
            Scan(result, width, height, 1, w);
            return result;

            void Scan(byte[] input, int lines, int length, int lineStride, int sampleStride)
            {
                for (int line = 0; line < lines; line++)
                {
                    if ((line & 15) == 0) Fx.CheckRenderCancellation();
                    int origin = top * w + left + line * lineStride, first = 0, tail = 0;
                    for (int i = 0; i < length; i++)
                    {
                        // Retain each queued value so the second pass can write
                        // in place without reading already-filtered pixels.
                        byte value = input[origin + i * sampleStride];
                        while (first < tail && (expand ? samples[tail - 1] <= value : samples[tail - 1] >= value)) tail--;
                        samples[tail] = value;
                        deque[tail++] = i;
                        while (deque[first] < i - radius * 2) first++;
                        if (i >= radius)
                            result[origin + (i - radius) * sampleStride] = !expand && i < radius * 2 ? (byte)0 : samples[first];
                    }
                    // Beyond this edge dilation just drains the remaining queue;
                    // contraction sees zero outside the mask and must clear the tail.
                    for (int i = Math.Max(0, length - radius); i < length; i++)
                    {
                        while (deque[first] < i - radius) first++;
                        result[origin + i * sampleStride] = expand ? samples[first] : (byte)0;
                    }
                }
            }
        }
    }
}
