using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using System.Diagnostics;

[assembly: AssemblyTitle("ToGIF")]
[assembly: AssemblyProduct("ToGIF")]
[assembly: AssemblyDescription("屏幕录制与 GIF 导出")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace ToGif
{
    internal sealed class App
    {
        const int StopId = 801, PauseId = 802;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
        readonly Window window;
        readonly IntPtr handle;
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        readonly int[] widths = { 480, 640, 800, 960, 1280, 1600, 1920, 0 };
        readonly int[] rates = { 5, 8, 10, 12, 15, 20, 25 };
        readonly int[] delays = { 0, 1, 3, 5 };
        readonly Drawing.Icon icon;
        readonly Stopwatch countdown = new Stopwatch();
        ControlsBar bar;
        Outline outline;
        Forms.NotifyIcon tray;
        Forms.ToolStripMenuItem pauseMenu;
        bool hotkey, pauseKey, busy, cancel, running, saved;
        Recorder recorder;
        Preview player;
        string temp;
        int seconds;

        [STAThread]
        public static void Main()
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            try { application.Run(new App().window); }
            catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "ToGIF", MessageBoxButton.OK, MessageBoxImage.Error); }
        }

        internal static Window LoadWindow()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                return (Window)XamlReader.Load(stream);
        }

        T Get<T>(string name) where T : class => (T)window.FindName(name);
        Button Button(string name) => Get<Button>(name);
        TextBlock Text(string name) => Get<TextBlock>(name);
        ComboBox Combo(string name) => Get<ComboBox>(name);
        bool Full => Get<RadioButton>("FullMode").IsChecked == true;

        internal App()
        {
            window = LoadWindow();
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ToGIF.ico"))
                icon = new Drawing.Icon(stream, 64, 64);
            window.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            Get<Image>("Logo").Source = window.Icon;
            handle = new WindowInteropHelper(window).EnsureHandle();
            HwndSource.FromHwnd(handle).AddHook(Hook);
            Get<Grid>("TitleBar").MouseLeftButtonDown += (s,e) => { if (!e.Handled) window.DragMove(); };
            Button("Exit").Click += (s,e) => window.Close();
            Button("Min").Click += (s,e) => window.WindowState = WindowState.Minimized;
            Button("Help").Click += (s,e) => MessageBox.Show(window,
                "框选区域　拖动鼠标，松开后开始倒计时。按 Esc 或右键取消选区。\n\n全屏录制　录制 ToGIF 所在的显示器。可先把窗口拖到目标屏幕。\n\n录制期间　F7 暂停或继续，F8 停止。也可点击浮条，或右键单击任务栏托盘中的 ToGIF 图标。\n\n最大宽度只缩小画面。每次最长录制 3 分钟，约 150 MB 时自动停止。GIF 无声并循环播放。", "ToGIF  使用帮助");
            foreach (int w in widths) Combo("Widths").Items.Add(w == 0 ? "原始尺寸" : w + " px");
            foreach (int fps in rates) Combo("Rates").Items.Add(fps + " fps");
            foreach (int s in delays) Combo("Delays").Items.Add(s == 0 ? "无" : s + " 秒");
            Combo("Widths").SelectedIndex = 3;
            Combo("Rates").SelectedIndex = 2;
            Combo("Delays").SelectedIndex = 2;
            Get<RadioButton>("FullMode").Checked += Mode;
            Get<RadioButton>("RegionMode").Checked += Mode;
            Button("Record").Click += async (s,e) => await Start();
            Button("Play").Click += (s,e) => { player?.Toggle(); Button("Play").Content = player?.Playing == true ? "暂停预览" : "继续预览"; };
            Button("Again").Click += (s,e) => { if (MayDiscard()) { Clear(); ResultMode(false); } };
            Button("Save").Click += (s,e) => Save();
            tick.Tick += (s,e) => UpdateBar();
            window.Closing += (s,e) => { if (busy) { Stop(); e.Cancel = true; } else e.Cancel = !MayDiscard(); };
            window.Closed += (s,e) => { Clear(); icon.Dispose(); };
        }

        void Mode(object sender, RoutedEventArgs args)
        {
            Text("IntroTitle").Text = Full ? "录制整个屏幕" : "框选屏幕，录制动图";
            Text("IntroHint").Text = Full ? "将窗口移到要录制的显示器，然后开始录制" : "点击开始录制后，拖动鼠标选择区域";
        }

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x312)
            {
                if (w.ToInt32() == StopId) { Stop(); handled = true; }
                if (w.ToInt32() == PauseId) { Pause(); handled = true; }
            }
            return IntPtr.Zero;
        }

        void Stop() { cancel = true; recorder?.Stop(); }
        void Pause()
        {
            if (!running || cancel) return;
            recorder.TogglePause();
            UpdateBar();
        }
        void UpdateBar()
        {
            bool paused = recorder.Paused;
            string text = running ? (paused ? "已暂停  " : "●  ") + TimeSpan.FromMilliseconds(recorder.Elapsed).ToString(@"mm\:ss") :
                "准备录制  " + Math.Max(1, seconds - (int)countdown.Elapsed.TotalSeconds);
            bar.UpdateState(text, !running, paused, hotkey);
            pauseMenu.Enabled = running;
            pauseMenu.Text = (paused ? "继续" : "暂停") + (pauseKey ? "   F7" : "");
            tray.Text = "ToGIF   " + text + (hotkey ? "   F8 停止" : "   单击停止");
        }

        async Task Start()
        {
            if (busy) return;
            busy = true;
            cancel = false;
            string error = null;
            bool complete = false;
            try
            {
                var area = Forms.Screen.FromHandle(handle).Bounds;
                window.Hide();
                await Task.Delay(180);
                if (!Full)
                {
                    using (var picker = new Picker())
                    {
                        if (picker.ShowDialog() != Forms.DialogResult.OK) return;
                        area = picker.Selection;
                    }
                }
                if (cancel) return;
                int width = widths[Combo("Widths").SelectedIndex];
                if (width == 0) width = area.Width;
                seconds = delays[Combo("Delays").SelectedIndex];
                temp = Path.Combine(Path.GetTempPath(), "ToGIF-" + Guid.NewGuid().ToString("N") + ".gif");
                recorder = new Recorder(area, width, rates[Combo("Rates").SelectedIndex], Get<CheckBox>("Pointer").IsChecked == true, temp);
                hotkey = RegisterHotKey(handle, StopId, 0x4000, 0x77);
                pauseKey = RegisterHotKey(handle, PauseId, 0x4000, 0x76);
                tray = new Forms.NotifyIcon { Icon = icon, Visible = true, Text = "ToGIF", ContextMenuStrip = new Forms.ContextMenuStrip() };
                pauseMenu = new Forms.ToolStripMenuItem("暂停", null, (s,e) => Pause());
                tray.ContextMenuStrip.Items.Add(pauseMenu);
                tray.ContextMenuStrip.Items.Add("停止录制", null, (s,e) => Stop());
                tray.MouseClick += (s,e) => { if (e.Button == Forms.MouseButtons.Left) Stop(); };
                if (!Full) { outline = new Outline(area); outline.Show(); }
                bar = new ControlsBar(area, Pause, Stop);
                countdown.Restart();
                UpdateBar();
                bar.Show();
                tick.Start();
                while (!cancel && countdown.ElapsedMilliseconds < seconds * 1000) await Task.Delay(40);
                if (cancel) return;
                if (!bar.CanExclude)
                {
                    bar.Hide();
                    if (!hotkey) tray.ShowBalloonTip(3000, "ToGIF", "F8 已被占用，请单击托盘图标停止录制。", Forms.ToolTipIcon.Info);
                }
                await Task.Delay(120);
                if (cancel) return;
                running = true;
                UpdateBar();
                await Task.Run(() => recorder.Run());
                complete = recorder.Frames > 0;
            }
            catch (Exception ex) { error = ex.GetBaseException().Message; }
            finally
            {
                tick.Stop();
                countdown.Stop();
                running = false;
                if (hotkey) UnregisterHotKey(handle, StopId);
                if (pauseKey) UnregisterHotKey(handle, PauseId);
                if (tray != null) { tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); tray = null; }
                bar?.Dispose(); bar = null;
                outline?.Dispose(); outline = null;
                if (!complete) Clear();
                busy = false;
                window.Show();
                window.Activate();
            }
            if (error != null) { MessageBox.Show(window, error, "无法录制"); return; }
            if (complete) ShowResult();
        }

        void ShowResult()
        {
            ResultMode(true);
            long length = new FileInfo(temp).Length;
            string size = length < 1048576 ? (length / 1024.0).ToString("0.#") + " KB" : (length / 1048576.0).ToString("0.##") + " MB";
            Text("Summary").Text = recorder.Limit ?? "录制完成";
            Text("Info").Text = $"{recorder.Output.Width} × {recorder.Output.Height}   ·   {recorder.Elapsed / 1000.0:0.0} 秒   ·   {size}";
            try
            {
                player = new Preview(temp, Get<Image>("Preview"));
                Button("Play").Visibility = player.Animated ? Visibility.Visible : Visibility.Collapsed;
                Button("Play").Content = "暂停预览";
            }
            catch (Exception)
            {
                Text("Summary").Text = "暂时无法预览，仍可保存 GIF";
                Button("Play").Visibility = Visibility.Collapsed;
            }
        }
        void ResultMode(bool result)
        {
            Get<StackPanel>("Settings").Visibility = Get<Grid>("Intro").Visibility = result ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("Result").Visibility = Get<Image>("Preview").Visibility = result ? Visibility.Visible : Visibility.Collapsed;
            Get<Border>("Viewport").Height = result ? 335 : 222;
            Button("Save").Content = "保存 GIF";
        }

        bool MayDiscard()
        {
            if (temp == null || saved) return true;
            var answer = MessageBox.Show(window, "这段录制尚未保存。要先保存 GIF 吗？", "ToGIF",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Yes) Save();
            return answer == MessageBoxResult.No || saved;
        }

        void Save()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "ToGIF_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".gif",
                DefaultExt = ".gif", Filter = "GIF 动图 (*.gif)|*.gif", AddExtension = true, OverwritePrompt = true };
            if (dialog.ShowDialog(window) != true) return;
            SaveTo(dialog.FileName);
        }
        void SaveTo(string destination)
        {
            try
            {
                File.Copy(temp, destination, true);
                saved = true;
                Text("Summary").Text = "已保存 GIF";
                Text("Summary").ToolTip = destination;
                Button("Save").Content = "另存为…";
            }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "保存失败，请换个位置重试"); }
        }
        void Clear()
        {
            Text("Summary").ToolTip = null;
            player?.Dispose(); player = null;
            if (temp != null) { try { File.Delete(temp); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
            recorder = null; temp = null; saved = false;
        }
    }
}
