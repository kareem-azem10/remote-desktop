using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using RemoteDesktop.Client;
using RemoteDesktop.Host;
using RemoteDesktop.Views;

namespace RemoteDesktop
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            IpList.ItemsSource = GetLocalIps();
        }

        private static List<string> GetLocalIps()
        {
            var list = new List<string>();
            try
            {
                foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                        list.Add(ip.ToString());
            }
            catch { }
            if (list.Count == 0) list.Add("(no network address found)");
            return list;
        }

        private async void OnConnect(object sender, RoutedEventArgs e)
        {
            string host = ConnHost.Text?.Trim();
            if (string.IsNullOrWhiteSpace(host))
            {
                ConnStatus.Text = "Enter the host computer's IP address.";
                return;
            }
            if (!int.TryParse(ConnPort.Text, out int port)) port = 5555;
            string password = ConnPassword.Password;

            ConnectBtn.IsEnabled = false;
            ConnStatus.Text = "Connecting…";

            var client = new RemoteClient();
            string error = null;
            bool ok = await Task.Run(() => client.Connect(host, port, password, out error));

            ConnectBtn.IsEnabled = true;
            if (!ok)
            {
                ConnStatus.Text = "Failed: " + error;
                return;
            }

            ConnStatus.Text = "Connected.";
            var viewer = new ViewerWindow(client, host);
            viewer.Show();
        }

        private void OnStartHost(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(HostPort.Text, out int port)) port = 5555;
            string password = HostPassword.Password;

            HostServer server;
            try
            {
                server = new HostServer(password, port);
                server.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not start hosting:\n\n" + ex.Message,
                    "Remote Desktop", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            var win = new HostWindow(server);
            win.Show();
        }
    }
}
