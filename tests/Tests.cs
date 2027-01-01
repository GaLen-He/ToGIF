using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using ToGif;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows;
using Image = System.Drawing.Image;
using Forms = System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;

static class Tests
{
    [STAThread]
    static void Main(string[] args)
    {
        try { Run(args); }
        catch (Exception ex) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    }
    static void Run(string[] args)
    {
        if (args.Length == 1 && args[0] == "screen") { ScreenTest(); Workflow(); return; }
        const int W = 480, H = 270;
        var pixels = Enumerable.Repeat(0x191925, W * H).ToArray();
        using (var stream = File.Create("build/test.gif"))
        using (var gif = new GifWriter(stream, W, H))
        {
            gif.Add(pixels, 0);
            gif.Add(pixels, 100);
            for (int i = 0; i < 25; i++)
            {
                for (int y = 85; y < 185; y++)
                    for (int x = 20; x < 460; x++)
                        pixels[y * W + x] = x >= 20 + i * 14 && x < 120 + i * 14 ? 0xff5864 : 0x191925;
                gif.Add(pixels, 200 + i * 100);
            }
            gif.Finish(2900);
            if (gif.Count != 26) throw new Exception("Merge");
        }
        var random = new Random(100);
        using (var stream = File.Create("build/stress.gif"))
        using (var gif = new GifWriter(stream, W, H))
        {
            for (int i = 0; i < 12; i++)
            {
                int colors = 1 << (i + 1);
                for (int j = 0; j < pixels.Length; j++)
                {
                    int c = random.Next(colors);
                    pixels[j] = ((c & 31) << 19) | (((c >> 5) & 31) << 11) | ((c >> 10) << 3);
                }
                gif.Add(pixels, i * 100);
            }
            gif.Finish(1200);
        }
        foreach (var path in new[] { "build/test.gif", "build/stress.gif" })
        {
            using (var bmp = (Bitmap)Image.FromFile(path))
            {
                int frames = bmp.GetFrameCount(FrameDimension.Time);
                for (int i = 0; i < frames; i++)
                {
                    bmp.SelectActiveFrame(FrameDimension.Time, i);
                    if (path.Contains("test") && i > 0 && (bmp.GetPixel(20 + (i-1)*14, 85).ToArgb() & 0xffffff) != 0xff5864)
                        throw new Exception("GDI+ pixel");
                }
                Console.WriteLine("GDI+ decoded " + path + " frames=" + frames);
            }
        }
        var rec = new Recorder(new Rectangle(0,0,640,360), 320, 15, false, "build/motion.gif");
        if (File.Exists(rec.Path)) File.Delete(rec.Path);
        int step = 0;
        var task = Task.Run(() => rec.Run(g => {
            g.Clear(Color.MidnightBlue);
            g.FillEllipse(Brushes.Orange, 20 * step++, 40, 100, 100);
        }));
        Thread.Sleep(550);
        rec.TogglePause();
        long pause = rec.Elapsed;
        Thread.Sleep(300);
        if (rec.Elapsed != pause) throw new Exception("Pause");
        rec.TogglePause();
        Thread.Sleep(450);
        rec.Stop();
        task.Wait();
        Console.WriteLine($"Recorder {rec.Frames} frames, {rec.Elapsed}ms, {rec.Output}");
        if (rec.Frames < 5 || rec.Elapsed > 1200 || rec.Output.Width != 320) throw new Exception("Recording");
        var application = new Application();
        var app = new App();
        var window = (Window)typeof(App).GetField("window",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(app);
        Render(window, "build/main.png");
        using (var player = new Preview("build/motion.gif", (System.Windows.Controls.Image)window.FindName("Preview")))
        {
            if (!player.Animated || !player.Playing) throw new Exception("Preview");
            player.Toggle();
            if (player.Playing) throw new Exception("Preview pause");
        }
        Console.WriteLine("WPF window and playback OK");
        window.Close();
    }
    static void Render(Window window, string path)
    {
        var root = (FrameworkElement)window.Content;
        root.Measure(new System.Windows.Size(window.Width, double.PositiveInfinity));
        root.Arrange(new Rect(0,0,window.Width,root.DesiredSize.Height));
        root.UpdateLayout();
        int w = (int)window.Width, h = (int)Math.Ceiling(root.DesiredSize.Height);
        var bitmap = new RenderTargetBitmap(w,h,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
    }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int message, int w, int l);
    static void Workflow()
    {
        var application = new Application();
        var app = new App();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object Field(string name) => typeof(App).GetField(name, flags).GetValue(app);
        var window = (Window)Field("window");
        var hwnd = (IntPtr)Field("handle");
        void Click(string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        using (var form = new Forms.Form { FormBorderStyle = Forms.FormBorderStyle.None, TopMost = true,
            BackColor = Color.FromArgb(25,25,37), StartPosition = Forms.FormStartPosition.CenterScreen,
            ClientSize = new System.Drawing.Size(680,400), ShowInTaskbar = false })
        using (var timer = new Forms.Timer { Interval = 100 })
        {
            int step = 0, x = 0, frames = 0;
            string path = null;
            form.Paint += (s,e) => e.Graphics.FillEllipse(Brushes.Coral, x, 145, 90, 90);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            timer.Tick += (s,e) =>
            {
                try
                {
                    if (watch.ElapsedMilliseconds > 12000) throw new Exception("Workflow timeout " + step);
                    if (step == 0)
                    {
                        form.Show();
                        form.Refresh();
                        ((ComboBox)window.FindName("Delays")).SelectedIndex = 1;
                        ((CheckBox)window.FindName("Pointer")).IsChecked = false;
                        step++;
                        Click("Record");
                    }
                    else if (step == 1)
                    {
                        var picker = Forms.Application.OpenForms.OfType<Picker>().FirstOrDefault();
                        if (picker == null) return;
                        var origin = picker.PointToClient(form.PointToScreen(new System.Drawing.Point(20,20)));
                        step++;
                        foreach (var m in new[] { "OnMouseDown", "OnMouseUp" })
                        {
                            int dx = m == "OnMouseDown" ? 0 : 640;
                            int dy = m == "OnMouseDown" ? 0 : 360;
                            typeof(Picker).GetMethod(m,flags).Invoke(picker, new object[] {
                                new Forms.MouseEventArgs(Forms.MouseButtons.Left,1,origin.X+dx,origin.Y+dy,0) });
                        }
                    }
                    else if (step == 2 && (bool)Field("running"))
                    {
                        frames++;
                        x += 26;
                        form.Refresh();
                        if (frames == 4 || frames == 7)
                        {
                            SendMessage(hwnd, 0x312, 802, 0);
                            if (((Recorder)Field("recorder")).Paused != (frames == 4)) throw new Exception("F7");
                        }
                        if (frames == 16)
                        {
                            path = (string)Field("temp");
                            Console.WriteLine("F7 registered=" + Field("pauseKey") + ", F8 registered=" + Field("hotkey"));
                            SendMessage(hwnd, 0x312, 801, 0);
                            step++;
                        }
                    }
                    else if (step == 3 && !(bool)Field("busy"))
                    {
                        if (Field("player") == null) throw new Exception("No preview");
                        Click("Play");
                        Render(window, "build/result.png");
                        typeof(App).GetMethod("SaveTo",flags).Invoke(app, new object[]{"build/saved.gif"});
                        if (!File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes("build/saved.gif"))) throw new Exception("Saved data");
                        Click("Again");
                        if (File.Exists(path) || !((Button)window.FindName("Record")).IsVisible) throw new Exception("Reset");
                        timer.Stop();
                        form.Close();
                        window.Close();
                        Console.WriteLine("WPF record, region, countdown, pause, stop, preview, save, cleanup OK");
                    }
                }
                catch(Exception ex) { Console.Error.WriteLine(ex); Environment.Exit(1); }
            };
            timer.Start();
            application.Run(window);
        }
    }
    static void ScreenTest()
    {
        using (var form = new System.Windows.Forms.Form {
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, TopMost = true,
            BackColor = Color.FromArgb(25,25,37), StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen,
            ClientSize = new System.Drawing.Size(640,360), ShowInTaskbar = false })
        {
            int x = 20;
            using (var brush = new SolidBrush(Color.FromArgb(255,88,100)))
            {
                form.Paint += (s,e) => e.Graphics.FillEllipse(brush, x, 160, 90, 90);
                form.Show();
                form.Refresh();
                System.Windows.Forms.Application.DoEvents();
                var area = form.RectangleToScreen(form.ClientRectangle);
                using (var bar = new ControlsBar(area, () => {}, () => {}))
                using (var outline = new Outline(area))
                {
                    outline.Show();
                    bar.UpdateState("●  00:00", false, false, true);
                    bar.Show();
                    System.Windows.Forms.Application.DoEvents();
                    bar.Location = new System.Drawing.Point(area.X+10,area.Y+10);
                    System.Windows.Forms.Application.DoEvents();
                    Console.WriteLine($"Test window: {area}, controls: {bar.Bounds}, excluded: {bar.CanExclude}");
                    if (!bar.CanExclude) bar.Hide();
                    Thread.Sleep(250);
                    var rec = new Recorder(area, 480, 10, false, "build/screen.gif");
                    if (File.Exists(rec.Path)) File.Delete(rec.Path);
                    var task = Task.Run(() => rec.Run());
                    for (int i = 0; i < 33; i++)
                    {
                        x += 15; form.Refresh();
                        System.Windows.Forms.Application.DoEvents();
                        Thread.Sleep(48);
                    }
                    rec.Stop();
                    task.Wait();
                    Console.WriteLine($"Capture: {rec.Frames} frames / {rec.Elapsed}ms");
                    if (rec.Frames < 5) throw new Exception("No animation");
                    using (var img = new Bitmap(rec.Path))
                    {
                        var color = img.GetPixel(75,25);
                        if (color.R != 25 || color.G != 25 || color.B != 37)
                            throw new Exception("Overlay pixel: " + color);
                    }
                }
            }
        }
        Console.WriteLine("Real screen recording and overlay exclusion OK");
    }
}
