using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Collections.Generic;

namespace ToGif
{
    // Opaque local palettes allow a decoder to draw each changed rectangle in place.
    internal sealed class GifWriter : IDisposable
    {
        readonly BinaryWriter data;
        readonly int width, height;
        readonly int[] previous;
        readonly byte[] indices;
        readonly Palette palette = new Palette();
        readonly Lzw lzw = new Lzw();
        long delayOffset;
        int lastTime;
        public int Count { get; private set; }
        public long Length => data.BaseStream.Position;

        public GifWriter(Stream stream, int w, int h)
        {
            width = w;
            height = h;
            previous = new int[w * h];
            indices = new byte[w * h];
            data = new BinaryWriter(stream, Encoding.ASCII, true);
            data.Write(Encoding.ASCII.GetBytes("GIF89a"));
            data.Write((ushort)w);
            data.Write((ushort)h);
            data.Write(new byte[] { 0x70, 0, 0, 0x21, 0xff, 11 });
            data.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            data.Write(new byte[] { 3, 1, 0, 0, 0 });
        }

        public void Add(int[] pixels, long milliseconds)
        {
            int left = 0, right = width - 1, top = 0, bottom = height - 1;
            if (Count > 0)
            {
                left = width; right = bottom = -1; top = height;
                for (int y = 0, p = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++, p++)
                    {
                        if (((pixels[p] ^ previous[p]) & 0xffffff) == 0) continue;
                        if (x < left) left = x;
                        if (x > right) right = x;
                        if (y < top) top = y;
                        bottom = y;
                    }
                }
                if (right < 0) return;
            }
            int w = right - left + 1, h = bottom - top + 1;
            var rect = new Rectangle(left, top, w, h);
            int colors = palette.Map(pixels, width, rect, indices);
            int bits = 1;
            while ((1 << bits) < colors) bits++;
            UpdateDelay(milliseconds);
            data.Write(new byte[] { 0x21, 0xf9, 4, 4 });
            delayOffset = Length;
            data.Write((ushort)10);
            data.Write(new byte[] { 0, 0, 0x2c });
            data.Write((ushort)left); data.Write((ushort)top);
            data.Write((ushort)w); data.Write((ushort)h);
            data.Write((byte)(0x80 | (bits - 1)));
            data.Write(palette.Rgb, 0, 3 << bits);
            lzw.Write(data, indices, w * h, Math.Max(bits, 2));
            Array.Copy(pixels, previous, pixels.Length);
            Count++;
        }

        void UpdateDelay(long milliseconds)
        {
            if (Count == 0) return;
            int time = (int)((milliseconds + 5) / 10);
            int delay = Math.Max(2, Math.Min(65535, time - lastTime));
            long end = Length;
            data.BaseStream.Position = delayOffset;
            data.Write((ushort)delay);
            data.BaseStream.Position = end;
            lastTime += delay;
        }

        public void Finish(long milliseconds)
        {
            UpdateDelay(milliseconds);
            data.Write((byte)0x3b);
            data.Flush();
        }
        public void Dispose() => data.Dispose();

        // Weighted median cut over a sparse RGB555 histogram. Keep full precision for averages.
        sealed class Palette
        {
            readonly int[] freq = new int[32768], keys = new int[32768];
            readonly long[] r = new long[32768], g = new long[32768], b = new long[32768];
            readonly byte[] map = new byte[32768];
            readonly Box[] boxes = new Box[256];
            readonly int[] bins = new int[32];
            public readonly byte[] Rgb = new byte[768];
            struct Box { public int Start, End, Shift; public double Score; }
            static int Key(int c) => ((c >> 9) & 0x7c00) | ((c >> 6) & 0x3e0) | ((c >> 3) & 31);

            Box Measure(int start, int end)
            {
                int r0 = 31, g0 = 31, b0 = 31, r1 = 0, g1 = 0, b1 = 0, weight = 0;
                for (int i = start; i < end; i++)
                {
                    int k = keys[i], x = k >> 10, y = (k >> 5) & 31, z = k & 31;
                    r0 = Math.Min(r0, x); r1 = Math.Max(r1, x);
                    g0 = Math.Min(g0, y); g1 = Math.Max(g1, y);
                    b0 = Math.Min(b0, z); b1 = Math.Max(b1, z);
                    weight += freq[k];
                }
                int red = (r1 - r0) * 3, green = (g1 - g0) * 4, blue = (b1 - b0) * 2;
                int range = Math.Max(red, Math.Max(green, blue));
                return new Box { Start = start, End = end, Shift = green == range ? 5 : red == range ? 10 : 0,
                    Score = range * Math.Sqrt(weight) };
            }

            int Split(Box box)
            {
                Array.Clear(bins, 0, 32);
                int sum = 0, max = 0;
                for (int i = box.Start; i < box.End; i++)
                {
                    int k = keys[i], bin = (k >> box.Shift) & 31;
                    bins[bin] += freq[k]; sum += freq[k];
                    max = Math.Max(bin, max);
                }
                int cut = 0;
                while (cut < max - 1 && (sum -= 2 * bins[cut]) > 0) cut++;
                int mid = box.Start;
                for (int i = box.Start; i < box.End; i++)
                    if (((keys[i] >> box.Shift) & 31) <= cut)
                    {
                        int k = keys[i]; keys[i] = keys[mid]; keys[mid++] = k;
                    }
                return mid;
            }

            public int Map(int[] pixels, int stride, Rectangle rect, byte[] result)
            {
                int n = 0;
                for (int y = rect.Top; y < rect.Bottom; y++)
                    for (int p = y * stride + rect.Left, end = p + rect.Width; p < end; p++)
                    {
                        int c = pixels[p], k = Key(c);
                        if (freq[k]++ == 0) keys[n++] = k;
                        r[k] += (c >> 16) & 255; g[k] += (c >> 8) & 255; b[k] += c & 255;
                    }

                int colors = Math.Min(n, 256);
                if (n <= 256)
                {
                    for (int i = 0; i < n; i++) boxes[i] = new Box { Start = i, End = i + 1 };
                }
                else
                {
                    boxes[0] = Measure(0, n);
                    for (int i = 1; i < colors; i++)
                    {
                        int best = 0;
                        for (int j = 1; j < i; j++) if (boxes[j].Score > boxes[best].Score) best = j;
                        var box = boxes[best];
                        int mid = Split(box);
                        boxes[best] = Measure(box.Start, mid);
                        boxes[i] = Measure(mid, box.End);
                    }
                }
                for (int i = 0; i < colors; i++)
                {
                    long red = 0, green = 0, blue = 0, total = 0;
                    for (int j = boxes[i].Start; j < boxes[i].End; j++)
                    {
                        int k = keys[j];
                        map[k] = (byte)i;
                        total += freq[k]; red += r[k]; green += g[k]; blue += b[k];
                        freq[k] = 0; r[k] = g[k] = b[k] = 0;
                    }
                    Rgb[3*i] = (byte)((red + total/2) / total);
                    Rgb[3*i+1] = (byte)((green + total/2) / total);
                    Rgb[3*i+2] = (byte)((blue + total/2) / total);
                }
                int offset = 0;
                for (int y = rect.Top; y < rect.Bottom; y++)
                    for (int p = y * stride + rect.Left, end = p + rect.Width; p < end; p++)
                        result[offset++] = map[Key(pixels[p])];
                return colors;
            }
        }

        sealed class Lzw
        {
            readonly int[] table = new int[8192];
            readonly byte[] block = new byte[255];
            int pending, bits, size, used;
            BinaryWriter output;

            void Flush()
            {
                output.Write((byte)used);
                if (used > 0) output.Write(block, 0, used);
                used = 0;
            }

            void Emit(int code)
            {
                pending |= code << bits;
                bits += size;
                while (bits >= 8)
                {
                    block[used++] = (byte)pending;
                    if (used == 255) Flush();
                    bits -= 8; pending >>= 8;
                }
            }

            public void Write(BinaryWriter writer, byte[] pixels, int length, int minimum)
            {
                output = writer;
                output.Write((byte)minimum);
                bits = pending = used = 0;
                size = minimum + 1;
                int clear = 1 << minimum, next = clear + 2;
                Array.Clear(table, 0, table.Length);
                Emit(clear);
                int prefix = pixels[0];
                for (int i = 1; i < length; i++)
                {
                    int key = (prefix << 8) | pixels[i];
                    int pos = (int)((uint)key * 2654435761u >> 19);
                    while (table[pos] != 0 && (int)((uint)table[pos] >> 12) != key)
                        pos = (pos + 1) & 8191;
                    if (table[pos] != 0) { prefix = table[pos] & 4095; continue; }
                    Emit(prefix);
                    if (next == 1 << size && size < 12) size++;
                    if (next < 4096) table[pos] = (key << 12) | next++;
                    else
                    {
                        Emit(clear);
                        Array.Clear(table, 0, table.Length);
                        next = clear + 2; size = minimum + 1;
                    }
                    prefix = pixels[i];
                }
                Emit(prefix);
                if (next == 1 << size && size < 12) size++;
                Emit(clear + 1);
                if (bits > 0) block[used++] = (byte)pending;
                if (used > 0) Flush();
                Flush();
            }
        }
    }
}
