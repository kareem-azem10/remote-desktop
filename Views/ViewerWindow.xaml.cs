using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using RemoteDesktop.Client;
using RemoteDesktop.Common;
using RemoteDesktop.Protocol;

namespace RemoteDesktop.Views
{
    public partial class ViewerWindow : Window
    {
        private readonly RemoteClient _client;
        private readonly string _hostName;
        private readonly ClipboardSync _clipboard = new ClipboardSync();
        private readonly DispatcherTimer _statsTimer;

        private WriteableBitmap _wb;
        private int _srcW, _srcH;
        private bool _fit = true;
        private bool _closed;

        private long _bytesAccum;
        private int _frameAccum;
        private long _latencyMs = -1;

        public ViewerWindow(RemoteClient client, string hostName)
        {
            InitializeComponent();
            _client = client;
            _hostName = hostName;
            HostLabel.Text = "Connected to " + hostName;

            _client.ScreenInfoReceived += OnScreenInfo;
            _client.FrameReceived += OnFrame;
            _client.ClipboardReceived += text => Dispatcher.Invoke(() => _clipboard.SetRemote(text));
            _client.FileReceived += OnFileReceived;
            _client.PongReceived += ticks =>
                Interlocked.Exchange(ref _latencyMs, (DateTime.UtcNow.Ticks - ticks) / TimeSpan.TicksPerMillisecond);
            _client.BytesReceived += n => Interlocked.Add(ref _bytesAccum, n);
            _client.Disconnected += OnDisconnected;

            _clipboard.LocalClipboardChanged += text => _client.SendClipboard(text);

            _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _statsTimer.Tick += OnStatsTick;

            Loaded += (_, _) =>
            {
                _clipboard.Start();
                _statsTimer.Start();
                Focus();
                Scroller.SizeChanged += (_, _) => ApplyLayout();
            };
        }

        // ---- Incoming screen ----
        private void OnScreenInfo(int w, int h)
        {
            Dispatcher.Invoke(() =>
            {
                _srcW = w;
                _srcH = h;
                _wb = new WriteableBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
                RemoteImage.Source = _wb;
                ApplyLayout();
            });
        }

        private void OnFrame(System.Collections.Generic.List<DecodedTile> tiles)
        {
            Interlocked.Increment(ref _frameAccum);
            Dispatcher.Invoke(() =>
            {
                if (_wb == null) return;
                foreach (var t in tiles)
                    _wb.WritePixels(new Int32Rect(0, 0, t.W, t.H), t.Pixels, t.Stride, t.X, t.Y);
            });
        }

        // ---- Stats bar ----
        private void OnStatsTick(object sender, EventArgs e)
        {
            _client.Ping();
            int fps = Interlocked.Exchange(ref _frameAccum, 0);
            long bytes = Interlocked.Exchange(ref _bytesAccum, 0);
            long latency = Interlocked.Read(ref _latencyMs);

            string lat = latency < 0 ? "—" : latency + " ms";
            StatsLabel.Text = $"{fps} fps   {lat}   {bytes / 1024} KB/s   {_srcW}x{_srcH}";
        }

        // ---- Layout / scaling ----
        private void ApplyLayout()
        {
            if (_srcW == 0) return;
            if (_fit)
            {
                Scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                Scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                double vw = Scroller.ViewportWidth > 0 ? Scroller.ViewportWidth : Scroller.ActualWidth;
                double vh = Scroller.ViewportHeight > 0 ? Scroller.ViewportHeight : Scroller.ActualHeight;
                ImageHost.Width = vw;
                ImageHost.Height = vh;
            }
            else
            {
                Scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                Scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                ImageHost.Width = _srcW;
                ImageHost.Height = _srcH;
            }
        }

        private void OnToggleFit(object sender, RoutedEventArgs e)
        {
            _fit = !_fit;
            ApplyLayout();
        }

        // ---- Map a mouse position on the image to source pixel coordinates ----
        private bool TryMapToSource(MouseEventArgs e, out int sx, out int sy)
        {
            sx = sy = 0;
            double ew = RemoteImage.ActualWidth, eh = RemoteImage.ActualHeight;
            if (ew <= 0 || eh <= 0 || _srcW == 0 || _srcH == 0) return false;

            double scale = Math.Min(ew / _srcW, eh / _srcH);
            double dispW = _srcW * scale, dispH = _srcH * scale;
            double offX = (ew - dispW) / 2, offY = (eh - dispH) / 2;

            Point p = e.GetPosition(RemoteImage);
            double x = (p.X - offX) / scale;
            double y = (p.Y - offY) / scale;
            if (x < 0 || y < 0 || x >= _srcW || y >= _srcH) return false;

            sx = (int)x;
            sy = (int)y;
            return true;
        }

        // ---- Mouse forwarding ----
        private void OnImageMouseMove(object sender, MouseEventArgs e)
        {
            if (TryMapToSource(e, out int x, out int y))
                _client.MouseMove(x, y);
        }

        private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
        {
            Focus();
            if (TryMapToSource(e, out int x, out int y))
            {
                _client.MouseButton(x, y, ButtonCode(e.ChangedButton), true);
                RemoteImage.CaptureMouse();
            }
        }

        private void OnImageMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (TryMapToSource(e, out int x, out int y))
                _client.MouseButton(x, y, ButtonCode(e.ChangedButton), false);
            RemoteImage.ReleaseMouseCapture();
        }

        private void OnImageMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (TryMapToSource(e, out int x, out int y))
                _client.MouseWheel(x, y, e.Delta);
        }

        private static byte ButtonCode(MouseButton b) => b switch
        {
            MouseButton.Left => 0,
            MouseButton.Right => 1,
            MouseButton.Middle => 2,
            _ => 255
        };

        // ---- Keyboard forwarding ----
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            int vk = ToVk(e);
            if (vk != 0) _client.Key(vk, true);
            e.Handled = true;
        }

        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            int vk = ToVk(e);
            if (vk != 0) _client.Key(vk, false);
            e.Handled = true;
        }

        private static int ToVk(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            return KeyInterop.VirtualKeyFromKey(key);
        }

        private void OnSendStart(object sender, RoutedEventArgs e)
        {
            const int VK_CONTROL = 0x11, VK_ESCAPE = 0x1B;
            _client.Key(VK_CONTROL, true);
            _client.Key(VK_ESCAPE, true);
            _client.Key(VK_ESCAPE, false);
            _client.Key(VK_CONTROL, false);
            Focus();
        }

        // ---- Files ----
        private void OnSendFile(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Title = "Choose a file to send to the host" };
            if (dlg.ShowDialog() != true) return;
            string path = dlg.FileName;
            Task.Run(() =>
            {
                try { _client.SendFile(path); }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => MessageBox.Show("Failed to send file:\n\n" + ex.Message,
                        "Remote Desktop", MessageBoxButton.OK, MessageBoxImage.Warning));
                }
            });
        }

        private void OnFileReceived(string path)
        {
            Dispatcher.Invoke(() => MessageBox.Show("File received and saved to:\n\n" + path,
                "Remote Desktop", MessageBoxButton.OK, MessageBoxImage.Information));
        }

        // ---- Disconnect / close ----
        private void OnDisconnected(string reason)
        {
            Dispatcher.Invoke(() =>
            {
                HostLabel.Text = "Disconnected — " + reason;
                StatsLabel.Text = "";
                _statsTimer.Stop();
            });
        }

        private void OnDisconnect(object sender, RoutedEventArgs e) => Close();

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closed) return;
            _closed = true;
            _statsTimer.Stop();
            _clipboard.Stop();
            _client.Disconnect();
        }
    }
}
