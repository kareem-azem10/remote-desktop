using System;
using System.Net.Sockets;

namespace RemoteDesktop.Net
{
    /// <summary>
    /// Length-prefixed message framing over a TCP stream.
    /// Wire format per message: [int32 total][byte type][payload...] where total = 1 + payload.Length.
    /// Writes are serialized; reads are meant to run on a single dedicated thread per connection.
    /// </summary>
    public sealed class FramedConnection : IDisposable
    {
        private const int MaxMessage = 64 * 1024 * 1024; // 64 MB safety cap

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly object _writeLock = new object();
        private readonly byte[] _lenBuf = new byte[4];
        private bool _disposed;

        public FramedConnection(TcpClient client)
        {
            _client = client;
            _client.NoDelay = true; // low latency for input events
            _stream = client.GetStream();
        }

        public void Write(byte type, byte[] payload)
        {
            int count = payload?.Length ?? 0;
            int total = count + 1;
            var outBuf = new byte[4 + total];
            outBuf[0] = (byte)(total >> 24);
            outBuf[1] = (byte)(total >> 16);
            outBuf[2] = (byte)(total >> 8);
            outBuf[3] = (byte)total;
            outBuf[4] = type;
            if (count > 0)
                Array.Copy(payload, 0, outBuf, 5, count);

            lock (_writeLock)
            {
                _stream.Write(outBuf, 0, outBuf.Length);
                _stream.Flush();
            }
        }

        public bool Read(out byte type, out byte[] payload)
        {
            type = 0;
            payload = null;

            if (!ReadExact(_lenBuf, 4))
                return false;

            int total = (_lenBuf[0] << 24) | (_lenBuf[1] << 16) | (_lenBuf[2] << 8) | _lenBuf[3];
            if (total < 1 || total > MaxMessage)
                return false;

            var frame = new byte[total];
            if (!ReadExact(frame, total))
                return false;

            type = frame[0];
            payload = new byte[total - 1];
            Array.Copy(frame, 1, payload, 0, total - 1);
            return true;
        }

        private bool ReadExact(byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int r;
                try { r = _stream.Read(buf, off, count - off); }
                catch { return false; }
                if (r <= 0) return false;
                off += r;
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _stream?.Dispose(); } catch { }
            try { _client?.Close(); } catch { }
        }
    }
}
