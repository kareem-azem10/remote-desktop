using System;
using System.Windows;
using System.Windows.Threading;

namespace RemoteDesktop.Common
{
    /// <summary>
    /// Polls the local clipboard for text changes and raises an event when the user copies
    /// something new. Setting text that arrived from the remote side is guarded so it does
    /// not echo back. Must be created and used on the UI (STA) thread.
    /// </summary>
    public sealed class ClipboardSync
    {
        private readonly DispatcherTimer _timer;
        private string _last = string.Empty;
        private bool _suppress;

        public event Action<string> LocalClipboardChanged;

        public ClipboardSync()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _timer.Tick += Tick;
        }

        public void Start()
        {
            _last = SafeGet();
            _timer.Start();
        }

        public void Stop() => _timer.Stop();

        private void Tick(object sender, EventArgs e)
        {
            if (_suppress) return;
            string cur = SafeGet();
            if (cur != null && cur != _last)
            {
                _last = cur;
                LocalClipboardChanged?.Invoke(cur);
            }
        }

        /// <summary>Applies clipboard text received from the remote peer without re-sending it.</summary>
        public void SetRemote(string text)
        {
            try
            {
                _suppress = true;
                Clipboard.SetText(text ?? string.Empty);
                _last = text ?? string.Empty;
            }
            catch { /* clipboard can be briefly locked by another app */ }
            finally { _suppress = false; }
        }

        private static string SafeGet()
        {
            try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch { return null; }
        }
    }
}
