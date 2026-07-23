using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using RemoteDesktop.Common;
using RemoteDesktop.Host;

namespace RemoteDesktop.Views
{
    public partial class HostWindow : Window
    {
        private readonly HostServer _server;
        private readonly ClipboardSync _clipboard = new ClipboardSync();
        private bool _stopped;

        public HostWindow(HostServer server)
        {
            InitializeComponent();
            _server = server;

            HeaderSub.Text = $"Screen {server.ScreenWidth}×{server.ScreenHeight}  •  port {server.Port}";
            QualityLabel.Text = "JPEG quality: 70";
            FpsLabel.Text = "Up to 15 frames/sec";

            _server.Log += OnLog;
            _server.ClientCountChanged += OnClientCount;
            _server.ClipboardFromRemote += text => Dispatcher.Invoke(() => _clipboard.SetRemote(text));
            _server.FileReceived += path => Dispatcher.Invoke(() =>
                OnLog("Received file → " + path));

            _clipboard.LocalClipboardChanged += text => _server.SendClipboardToAll(text);
            Loaded += (_, _) => _clipboard.Start();
        }

        private void OnLog(string message)
        {
            Dispatcher.Invoke(() =>
            {
                LogText.Text += $"[{DateTime.Now:HH:mm:ss}] {message}\n";
                LogScroll.ScrollToEnd();
            });
        }

        private void OnClientCount(int count)
        {
            Dispatcher.Invoke(() =>
            {
                StatusLine.Text = count == 0
                    ? "Waiting for a connection…"
                    : $"{count} viewer{(count == 1 ? "" : "s")} connected.";
            });
        }

        private void OnQualityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            int q = (int)e.NewValue;
            if (QualityLabel != null) QualityLabel.Text = "JPEG quality: " + q;
            _server?.SetQuality(q);
        }

        private void OnFpsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            int fps = (int)e.NewValue;
            if (FpsLabel != null) FpsLabel.Text = $"Up to {fps} frames/sec";
            if (_server != null) _server.Fps = fps;
        }

        private void OnAllowControl(object sender, RoutedEventArgs e)
        {
            if (_server != null)
                _server.AllowControl = AllowControlCheck.IsChecked == true;
        }

        private void OnSendFile(object sender, RoutedEventArgs e)
        {
            if (_server.ClientCount == 0)
            {
                MessageBox.Show("No viewer is connected yet.", "Remote Desktop",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new OpenFileDialog { Title = "Choose a file to send to the viewer" };
            if (dlg.ShowDialog() == true)
                _server.SendFileToAll(dlg.FileName);
        }

        private void OnStop(object sender, RoutedEventArgs e) => Close();

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_stopped) return;
            _stopped = true;
            _clipboard.Stop();
            _server.Stop();
        }
    }
}
