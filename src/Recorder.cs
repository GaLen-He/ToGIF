using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace ToGif
{
    internal sealed class Recorder
    {
        public readonly Rectangle Area;
        public readonly Size Output;
        public readonly string Path;
        public readonly int Fps;
        public readonly bool Cursor;
        readonly object sync = new object();
        readonly Stopwatch clock = new Stopwatch();
        bool paused, stopped;
        public bool Paused { get { lock (sync) return paused; } }
        public long Elapsed { get { lock (sync) return clock.ElapsedMilliseconds; } }
        public int Frames { get; private set; }
        public string Limit { get; private set; }
        public Recorder(Rectangle area, int maxWidth, int fps, bool cursor, string path)
        {
            Area = area; Path = path; Fps = fps; Cursor = cursor;
            double scale = Math.Min(1.0, maxWidth / (double)area.Width);
            Output = new Size(Math.Max(1, (int)Math.Round(area.Width * scale)),
                              Math.Max(1, (int)Math.Round(area.Height * scale)));
        }

        public void TogglePause()
        {
            lock (sync)
            {
                if (stopped) return;
                paused = !paused;
                if (paused) clock.Stop(); else clock.Start();
                Monitor.PulseAll(sync);
            }
        }
        public void Stop()
        {
            lock (sync)
            {
                stopped = true;
                clock.Stop();
                Monitor.PulseAll(sync);
            }
        }

        public void Run(Action<Graphics> source = null)
        {
            int w = Output.Width, h = Output.Height;
            var pixels = new int[w * h];
            using (var file = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
            using (var gif = new GifWriter(file, w, h))
            using (var screen = new Bitmap(Area.Width, Area.Height, PixelFormat.Format32bppRgb))
            using (var canvas = Graphics.FromImage(screen))
            using (var small = Output == Area.Size ? null : new Bitmap(w, h, PixelFormat.Format32bppRgb))
            using (var shrink = small == null ? null : Graphics.FromImage(small))
            {
                if (shrink != null)
                {
                    shrink.CompositingMode = CompositingMode.SourceCopy;
                    shrink.InterpolationMode = InterpolationMode.Bilinear;
                    shrink.PixelOffsetMode = PixelOffsetMode.Half;
                }
                lock (sync) if (!paused && !stopped) clock.Start();
                long due = 0, frameIndex = 0;
                while (true)
                {
                    long stamp;
                    lock (sync)
                    {
                        while (!stopped && (paused || clock.ElapsedMilliseconds < due))
                            Monitor.Wait(sync, paused ? Timeout.Infinite : (int)Math.Max(1, due - clock.ElapsedMilliseconds));
                        if (stopped) break;
                        stamp = clock.ElapsedMilliseconds;
                        if (stamp >= 180000 || gif.Length >= 150L * 1024 * 1024)
                        {
                            Limit = stamp >= 180000 ? "已达到 3 分钟录制上限" : "文件已达到 150 MB";
                            Stop();
                            break;
                        }
                        // Serialize the capture with pause/stop, never the slower compression.
                        if (source != null) source(canvas);
                        else
                        {
                            canvas.CopyFromScreen(Area.Location, Point.Empty, Area.Size, CopyPixelOperation.SourceCopy);
                            if (Cursor) DrawCursor(canvas, Area);
                        }
                    }
                    if (shrink != null)
                        shrink.DrawImage(screen, new Rectangle(0, 0, w, h), 0, 0, Area.Width, Area.Height, GraphicsUnit.Pixel);
                    var frame = small ?? screen;
                    var bits = frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try { Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length); }
                    finally { frame.UnlockBits(bits); }
                    gif.Add(pixels, stamp);
                    Frames = gif.Count;
                    // Keep the cadence anchored to the first frame despite scheduler jitter.
                    frameIndex = Math.Max(frameIndex + 1, (stamp * Fps + 500) / 1000 + 1);
                    due = (frameIndex * 1000 + Fps / 2) / Fps;
                }
                gif.Finish(Elapsed);
            }
        }

        [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int size, flags; public IntPtr handle; public Point position; }
        [StructLayout(LayoutKind.Sequential)] struct IconInfo { public int icon, x, y; public IntPtr mask, color; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr handle, out IconInfo info);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);

        static void DrawCursor(Graphics g, Rectangle area)
        {
            var info = new CursorInfo { size = Marshal.SizeOf(typeof(CursorInfo)) };
            if (!GetCursorInfo(ref info) || (info.flags & 1) == 0 || !GetIconInfo(info.handle, out var icon)) return;
            try
            {
                IntPtr dc = g.GetHdc();
                try { DrawIconEx(dc, info.position.X - area.X - icon.x, info.position.Y - area.Y - icon.y,
                                 info.handle, 0, 0, 0, IntPtr.Zero, 3); }
                finally { g.ReleaseHdc(dc); }
            }
            finally
            {
                if (icon.color != IntPtr.Zero) DeleteObject(icon.color);
                if (icon.mask != IntPtr.Zero) DeleteObject(icon.mask);
            }
        }
    }
}
