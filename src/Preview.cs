using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ToGif
{
    internal sealed class Preview : IDisposable
    {
        readonly System.Windows.Controls.Image target;
        readonly Bitmap source;
        readonly Bitmap buffer;
        readonly Graphics canvas;
        readonly WriteableBitmap output;
        readonly byte[] delays;
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly int count;
        int frame;

        public bool Playing => timer.IsEnabled;
        public bool Animated => count > 1;
        public Preview(string path, System.Windows.Controls.Image image)
        {
            target = image;
            source = (Bitmap)System.Drawing.Image.FromFile(path);
            try
            {
                count = source.GetFrameCount(FrameDimension.Time);
                if (count > 1) delays = source.GetPropertyItem(0x5100).Value;
                double scale = Math.Min(1, Math.Min(1100.0 / source.Width, 760.0 / source.Height));
                int w = Math.Max(1, (int)Math.Round(source.Width * scale)), h = Math.Max(1, (int)Math.Round(source.Height * scale));
                buffer = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                canvas = Graphics.FromImage(buffer);
                canvas.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                output = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                image.Source = output;
                Draw();
                timer.Tick += (s, e) =>
                {
                    frame = (frame + 1) % count;
                    try { Draw(); }
                    catch { timer.Stop(); }
                };
                if (Animated) timer.Start();
            }
            catch { Dispose(); throw; }
        }
        void Draw()
        {
            if (Animated)
            {
                source.SelectActiveFrame(FrameDimension.Time, frame);
                timer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, BitConverter.ToInt32(delays, frame * 4) * 10));
            }
            int w = buffer.Width, h = buffer.Height;
            canvas.DrawImage(source, new Rectangle(0,0,w,h), 0,0,source.Width,source.Height,GraphicsUnit.Pixel);
            var bits = buffer.LockBits(new Rectangle(0,0,w,h), ImageLockMode.ReadOnly, buffer.PixelFormat);
            try { output.WritePixels(new Int32Rect(0,0,w,h), bits.Scan0, bits.Stride * h, bits.Stride); }
            finally { buffer.UnlockBits(bits); }
        }
        public void Toggle() { if (Playing) timer.Stop(); else if (Animated) timer.Start(); }
        public void Dispose()
        {
            timer.Stop();
            target.Source = null;
            canvas?.Dispose();
            buffer?.Dispose();
            source?.Dispose();
        }
    }
}
