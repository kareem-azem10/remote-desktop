using System.Windows;
using System.Windows.Threading;

namespace RemoteDesktop
{
    public partial class App : Application
    {
        public App()
        {
            // Never let an unexpected error kill the whole app silently during a demo.
            DispatcherUnhandledException += OnUnhandled;
            
        }

        private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("Unexpected error:\n\n" + e.Exception.Message,
                "Remote Desktop", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }
    }
}
