using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RemoteDesktop.Native;
using RemoteDesktop.Net;
using RemoteDesktop.Protocol;

namespace RemoteDesktop.Host
{
    /// <summary>
    /// Hosts the local screen: accepts viewers, authenticates them, streams changed tiles,
    /// and applies the mouse/keyboard they send. Also relays clipboard text and files.
    /// </summary>
    public sealed class HostServer
    {
        private readonly string _password;
        private readonly ScreenCapturer _cap;
        private readonly List<ClientSession> _clients = new List<ClientSession>();
        private readonly object _clientsLock = new object();

        private TcpListener _listener;
        private Thread _acceptThread, _captureThread;
        private volatile bool _running;

        public int Port { get; }
        public int ScreenWidth => _cap.Width;
        public int ScreenHeight => _cap.Height;
        public int Fps { get; set; } = 15;
        public bool AllowControl { get; set; } = true;

        public event Action<string> Log;
        public event Action<int> ClientCountChanged;
        public event Action<string> ClipboardFromRemote;   // text
        public event Action<string> FileReceived;          // saved path

        public HostServer(string password, int port)
        {
            _password = password ?? string.Empty;
            Port = port;
            _cap = new ScreenCapturer();
        }

        public int ClientCount
        {
            get { lock (_clientsLock) return _clients.Count; }
        }

        public void SetQuality(int q) => _cap.SetQuality(q);

        public void Start()
        {
            _running = true;
            _listener = new TcpListener(IPAddress.Any, Port);
            _listener.Start();
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "rd-accept" };
            _acceptThread.Start();
            _captureThread = new Thread(CaptureLoop) { IsBackground = true, Name = "rd-capture" };
            _captureThread.Start();
            Log?.Invoke($"Hosting on port {Port}. Waiting for a connection…");
        }

        public void Stop()
        {
            _running = false;
            try { _listener?.Stop(); } catch { }
            List<ClientSession> snapshot;
            lock (_clientsLock) { snapshot = _clients.ToList(); _clients.Clear(); }
            foreach (var c in snapshot) c.Dispose();
            _cap.Dispose();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient tc;
                try { tc = _listener.AcceptTcpClient(); }
                catch { break; }
                var session = new ClientSession(tc, this);
                new Thread(() => HandleClient(session)) { IsBackground = true, Name = "rd-client" }.Start();
            }
        }

        private void HandleClient(ClientSession s)
        {
            try
            {
                s.Conn = new FramedConnection(s.Tcp);

                // Handshake: first message must be Auth.
                if (!s.Conn.Read(out byte t, out byte[] p) || t != Msg.Auth)
                {
                    s.Dispose();
                    return;
                }

                string pw = new Reader(p).Str();
                if (_password.Length > 0 && pw != _password)
                {
                    s.Conn.Write(Msg.AuthFail, Array.Empty<byte>());
                    Log?.Invoke($"Rejected {s.Remote} (wrong password).");
                    s.Dispose();
                    return;
                }

                s.Conn.Write(Msg.AuthOk, Array.Empty<byte>());

                // Make sure at least one frame exists, then send screen info + full frame.
                _cap.CaptureChanged();
                var info = new Writer();
                info.Int(_cap.Width);
                info.Int(_cap.Height);
                s.Conn.Write(Msg.ScreenInfo, info.ToArray());
                s.SendFrame(_cap.GetFullFrame());

                s.Authed = true;
                lock (_clientsLock) _clients.Add(s);
                ClientCountChanged?.Invoke(ClientCount);
                Log?.Invoke($"Connected: {s.Remote}");

                while (_running && s.Conn.Read(out byte mt, out byte[] mp))
                    HandleMessage(s, mt, mp);
            }
            catch (Exception ex)
            {
                Log?.Invoke($"Client error ({s.Remote}): {ex.Message}");
            }
            finally
            {
                lock (_clientsLock) _clients.Remove(s);
                ClientCountChanged?.Invoke(ClientCount);
                Log?.Invoke($"Disconnected: {s.Remote}");
                s.Dispose();
            }
        }

        private void HandleMessage(ClientSession s, byte type, byte[] payload)
        {
            switch (type)
            {
                case Msg.Input:
                    if (AllowControl) ApplyInput(payload);
                    break;
                case Msg.Clipboard:
                    ClipboardFromRemote?.Invoke(new Reader(payload).Str());
                    break;
                case Msg.Ping:
                    s.Conn.Write(Msg.Pong, payload);
                    break;
                case Msg.FileMeta:
                    s.FileBegin(payload);
                    break;
                case Msg.FileChunk:
                    s.FileChunk(payload);
                    break;
                case Msg.FileEnd:
                    string saved = s.FileEnd();
                    if (saved != null) FileReceived?.Invoke(saved);
                    break;
            }
        }

        private void ApplyInput(byte[] payload)
        {
            var r = new Reader(payload);
            byte kind = r.Byte();
            switch (kind)
            {
                case InputKind.MouseMove:
                    InputInjector.MouseMove(r.Int(), r.Int(), _cap.Width, _cap.Height);
                    break;
                case InputKind.MouseDown:
                    InputInjector.MouseButton(r.Int(), r.Int(), _cap.Width, _cap.Height, r.Byte(), true);
                    break;
                case InputKind.MouseUp:
                    InputInjector.MouseButton(r.Int(), r.Int(), _cap.Width, _cap.Height, r.Byte(), false);
                    break;
                case InputKind.Wheel:
                    InputInjector.MouseWheel(r.Int(), r.Int(), _cap.Width, _cap.Height, r.Int());
                    break;
                case InputKind.KeyDown:
                    InputInjector.Key(r.Int(), true);
                    break;
                case InputKind.KeyUp:
                    InputInjector.Key(r.Int(), false);
                    break;
            }
        }

        private void CaptureLoop()
        {
            var sw = new Stopwatch();
            while (_running)
            {
                sw.Restart();
                List<ClientSession> snapshot;
                lock (_clientsLock) snapshot = _clients.Where(c => c.Authed).ToList();

                if (snapshot.Count > 0)
                {
                    try
                    {
                        var tiles = _cap.CaptureChanged();
                        if (tiles.Count > 0)
                            foreach (var c in snapshot)
                                try { c.SendFrame(tiles); } catch { }
                    }
                    catch (Exception ex)
                    {
                        Log?.Invoke("Capture error: " + ex.Message);
                    }
                }

                int target = 1000 / Math.Clamp(Fps, 1, 30);
                int sleep = target - (int)sw.ElapsedMilliseconds;
                Thread.Sleep(sleep > 0 ? sleep : 1);
            }
        }

        public void SendClipboardToAll(string text)
        {
            var w = new Writer();
            w.Str(text ?? string.Empty);
            byte[] data = w.ToArray();
            Broadcast(Msg.Clipboard, data);
        }

        public void SendFileToAll(string path)
        {
            List<ClientSession> snapshot;
            lock (_clientsLock) snapshot = _clients.Where(c => c.Authed).ToList();
            foreach (var c in snapshot)
                try { c.SendFile(path); } catch (Exception ex) { Log?.Invoke("Send file failed: " + ex.Message); }
            Log?.Invoke("Sent file: " + Path.GetFileName(path));
        }

        private void Broadcast(byte type, byte[] payload)
        {
            List<ClientSession> snapshot;
            lock (_clientsLock) snapshot = _clients.Where(c => c.Authed).ToList();
            foreach (var c in snapshot)
                try { c.Conn.Write(type, payload); } catch { }
        }
    }
}
