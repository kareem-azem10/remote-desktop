using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RemoteDesktop.Common;
using RemoteDesktop.Net;
using RemoteDesktop.Protocol;

namespace RemoteDesktop.Client
{
    /// <summary>
    /// Client (viewer) side. Connects to a host, authenticates, receives and decodes tiles,
    /// and forwards mouse/keyboard, clipboard and files. JPEG decoding happens on the network
    /// thread so the UI thread only has to blit finished pixels.
    /// </summary>
    public sealed class RemoteClient
    {
        private TcpClient _tcp;
        private FramedConnection _conn;
        private volatile bool _running;
        private readonly FileReceiver _fileRecv = new FileReceiver();

        public event Action<int, int> ScreenInfoReceived;        // width, height
        public event Action<List<DecodedTile>> FrameReceived;    // decoded tiles
        public event Action<string> ClipboardReceived;           // text
        public event Action<string> FileReceived;                // saved path
        public event Action<long> PongReceived;                  // echoed ticks
        public event Action<int> BytesReceived;                  // per-message byte count
        public event Action<string> Disconnected;                // reason

        public bool IsConnected => _running;

        public bool Connect(string host, int port, string password, out string error)
        {
            error = null;
            try
            {
                _tcp = new TcpClient();
                _tcp.Connect(host, port);
                _conn = new FramedConnection(_tcp);

                var w = new Writer();
                w.Str(password ?? string.Empty);
                _conn.Write(Msg.Auth, w.ToArray());

                if (!_conn.Read(out byte t, out byte[] _))
                {
                    error = "No response from host.";
                    return false;
                }
                if (t == Msg.AuthFail) { error = "Wrong password."; return false; }
                if (t != Msg.AuthOk) { error = "Unexpected response from host."; return false; }

                _running = true;
                new Thread(RecvLoop) { IsBackground = true, Name = "rd-recv" }.Start();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private void RecvLoop()
        {
            string reason = "Connection closed.";
            try
            {
                while (_running && _conn.Read(out byte t, out byte[] p))
                {
                    BytesReceived?.Invoke(p.Length);
                    switch (t)
                    {
                        case Msg.ScreenInfo:
                        {
                            var r = new Reader(p);
                            ScreenInfoReceived?.Invoke(r.Int(), r.Int());
                            break;
                        }
                        case Msg.Frame:
                            FrameReceived?.Invoke(DecodeFrame(p));
                            break;
                        case Msg.Clipboard:
                            ClipboardReceived?.Invoke(new Reader(p).Str());
                            break;
                        case Msg.Pong:
                            PongReceived?.Invoke(new Reader(p).Long());
                            break;
                        case Msg.FileMeta:
                            _fileRecv.Begin(p);
                            break;
                        case Msg.FileChunk:
                            _fileRecv.Chunk(p);
                            break;
                        case Msg.FileEnd:
                            string saved = _fileRecv.End();
                            if (saved != null) FileReceived?.Invoke(saved);
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                reason = ex.Message;
            }
            finally
            {
                _running = false;
                Disconnected?.Invoke(reason);
            }
        }

        private static List<DecodedTile> DecodeFrame(byte[] payload)
        {
            var r = new Reader(payload);
            int count = r.Int();
            var tiles = new List<DecodedTile>(count);
            for (int i = 0; i < count; i++)
            {
                int x = r.Int(), y = r.Int(), w = r.Int(), h = r.Int();
                int len = r.Int();
                byte[] jpeg = r.Bytes(len);
                tiles.Add(DecodeTile(x, y, w, h, jpeg));
            }
            return tiles;
        }

        private static DecodedTile DecodeTile(int x, int y, int w, int h, byte[] jpeg)
        {
            using var ms = new MemoryStream(jpeg);
            var frame = BitmapFrame.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            BitmapSource src = frame;
            if (src.Format != PixelFormats.Bgra32)
                src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);

            int stride = w * 4;
            var pixels = new byte[stride * h];
            src.CopyPixels(pixels, stride, 0);
            return new DecodedTile { X = x, Y = y, W = w, H = h, Pixels = pixels, Stride = stride };
        }

        // ---- Outgoing input ----
        private void SendInput(Writer w)
        {
            if (!_running) return;
            try { _conn.Write(Msg.Input, w.ToArray()); } catch { }
        }

        public void MouseMove(int x, int y)
        {
            var w = new Writer(); w.Byte(InputKind.MouseMove); w.Int(x); w.Int(y);
            SendInput(w);
        }

        public void MouseButton(int x, int y, byte button, bool down)
        {
            var w = new Writer();
            w.Byte(down ? InputKind.MouseDown : InputKind.MouseUp);
            w.Int(x); w.Int(y); w.Byte(button);
            SendInput(w);
        }

        public void MouseWheel(int x, int y, int delta)
        {
            var w = new Writer(); w.Byte(InputKind.Wheel); w.Int(x); w.Int(y); w.Int(delta);
            SendInput(w);
        }

        public void Key(int vk, bool down)
        {
            var w = new Writer(); w.Byte(down ? InputKind.KeyDown : InputKind.KeyUp); w.Int(vk);
            SendInput(w);
        }

        public void SendClipboard(string text)
        {
            if (!_running) return;
            var w = new Writer(); w.Str(text ?? string.Empty);
            try { _conn.Write(Msg.Clipboard, w.ToArray()); } catch { }
        }

        public void SendFile(string path)
        {
            if (!_running) return;
            FileUtil.Send(_conn, path);
        }

        public void Ping()
        {
            if (!_running) return;
            var w = new Writer(); w.Long(DateTime.UtcNow.Ticks);
            try { _conn.Write(Msg.Ping, w.ToArray()); } catch { }
        }

        public void Disconnect()
        {
            _running = false;
            _conn?.Dispose();
        }
    }
}
