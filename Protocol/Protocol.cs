using System.Collections.Generic;
using System.Text;

namespace RemoteDesktop.Protocol
{
    /// <summary>Message type identifiers used on the wire (1 byte each).</summary>
    public static class Msg
    {
        public const byte Auth = 1;        // client -> host : password
        public const byte AuthOk = 2;      // host -> client
        public const byte AuthFail = 3;    // host -> client
        public const byte ScreenInfo = 4;  // host -> client : width,height
        public const byte Frame = 5;       // host -> client : changed tiles
        public const byte Input = 6;       // client -> host : mouse/keyboard
        public const byte Clipboard = 7;   // both ways : text
        public const byte FileMeta = 8;    // both ways : name,size
        public const byte FileChunk = 9;   // both ways : raw bytes
        public const byte FileEnd = 10;    // both ways
        public const byte Ping = 11;       // client -> host : ticks
        public const byte Pong = 12;       // host -> client : echoed ticks
    }

    /// <summary>Sub-type for <see cref="Msg.Input"/> payloads.</summary>
    public static class InputKind
    {
        public const byte MouseMove = 1;
        public const byte MouseDown = 2;
        public const byte MouseUp = 3;
        public const byte Wheel = 4;
        public const byte KeyDown = 5;
        public const byte KeyUp = 6;
    }

    /// <summary>A changed screen region encoded as JPEG (host side).</summary>
    public sealed class TileData
    {
        public int X, Y, W, H;
        public byte[] Jpeg;
    }

    /// <summary>A decoded tile ready to be blitted into a WriteableBitmap (client side).</summary>
    public sealed class DecodedTile
    {
        public int X, Y, W, H;
        public byte[] Pixels;   // Bgra32
        public int Stride;
    }

    /// <summary>Big-endian payload builder.</summary>
    public sealed class Writer
    {
        private readonly List<byte> _b = new List<byte>(256);

        public void Int(int v)
        {
            _b.Add((byte)(v >> 24));
            _b.Add((byte)(v >> 16));
            _b.Add((byte)(v >> 8));
            _b.Add((byte)v);
        }

        public void Long(long v)
        {
            for (int i = 7; i >= 0; i--)
                _b.Add((byte)(v >> (i * 8)));
        }

        public void Byte(byte v) => _b.Add(v);

        public void Bytes(byte[] d) => _b.AddRange(d);

        public void Str(string s)
        {
            var d = Encoding.UTF8.GetBytes(s ?? string.Empty);
            Int(d.Length);
            _b.AddRange(d);
        }

        public byte[] ToArray() => _b.ToArray();
    }

    /// <summary>Big-endian payload reader.</summary>
    public sealed class Reader
    {
        private readonly byte[] _b;
        private int _p;

        public Reader(byte[] b) { _b = b ?? System.Array.Empty<byte>(); }

        public int Remaining => _b.Length - _p;

        public int Int()
        {
            int v = (_b[_p] << 24) | (_b[_p + 1] << 16) | (_b[_p + 2] << 8) | _b[_p + 3];
            _p += 4;
            return v;
        }

        public long Long()
        {
            long v = 0;
            for (int i = 0; i < 8; i++)
                v = (v << 8) | _b[_p++];
            return v;
        }

        public byte Byte() => _b[_p++];

        public byte[] Bytes(int n)
        {
            var r = new byte[n];
            System.Array.Copy(_b, _p, r, 0, n);
            _p += n;
            return r;
        }

        public byte[] RemainingBytes() => Bytes(Remaining);

        public string Str()
        {
            int n = Int();
            string s = Encoding.UTF8.GetString(_b, _p, n);
            _p += n;
            return s;
        }
    }
}
