using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using RemoteDesktop.Common;
using RemoteDesktop.Net;
using RemoteDesktop.Protocol;

namespace RemoteDesktop.Host
{
    /// <summary>Server-side state for a single connected viewer.</summary>
    public sealed class ClientSession
    {
        public TcpClient Tcp { get; }
        public FramedConnection Conn { get; set; }
        public bool Authed { get; set; }
        public string Remote { get; }

        private readonly HostServer _server;
        private readonly FileReceiver _fileRecv = new FileReceiver();

        public ClientSession(TcpClient tcp, HostServer server)
        {
            Tcp = tcp;
            _server = server;
            var ep = tcp.Client.RemoteEndPoint as IPEndPoint;
            Remote = ep?.Address?.ToString() ?? "unknown";
        }

        public void SendFrame(List<TileData> tiles)
        {
            var w = new Writer();
            w.Int(tiles.Count);
            foreach (var t in tiles)
            {
                w.Int(t.X); w.Int(t.Y); w.Int(t.W); w.Int(t.H);
                w.Int(t.Jpeg.Length);
                w.Bytes(t.Jpeg);
            }
            Conn.Write(Msg.Frame, w.ToArray());
        }

        public void SendFile(string path) => FileUtil.Send(Conn, path);

        public void FileBegin(byte[] payload) => _fileRecv.Begin(payload);
        public void FileChunk(byte[] payload) => _fileRecv.Chunk(payload);
        public string FileEnd() => _fileRecv.End();

        public void Dispose()
        {
            _fileRecv.End();
            Conn?.Dispose();
        }
    }
}
