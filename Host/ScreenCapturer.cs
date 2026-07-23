using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using RemoteDesktop.Native;
using RemoteDesktop.Protocol;

namespace RemoteDesktop.Host
{
    /// <summary>
    /// Captures the primary screen and produces only the tiles that changed since the last
    /// frame, JPEG-encoded. Keeps a cache of the latest JPEG per tile so a newly connected
    /// client can be handed a complete frame immediately.
    /// </summary>
    public sealed class ScreenCapturer : IDisposable
    {
        private const int Tile = 128;

        public int Width { get; }
        public int Height { get; }

        private readonly int _cols, _rows, _tileCount, _stride;
        private readonly Bitmap _bmp;
        private byte[] _cur, _prev;
        private readonly byte[][] _cache;
        private readonly ImageCodecInfo _jpegCodec;
        private EncoderParameters _encParams;
        private int _quality = 70;
        private bool _first = true;
        private readonly object _lock = new object();
        private bool _disposed;

        public ScreenCapturer()
        {
            Width = Math.Max(1, Win32.GetSystemMetrics(Win32.SM_CXSCREEN));
            Height = Math.Max(1, Win32.GetSystemMetrics(Win32.SM_CYSCREEN));
            _cols = (Width + Tile - 1) / Tile;
            _rows = (Height + Tile - 1) / Tile;
            _tileCount = _cols * _rows;
            _stride = Width * 4;
            _bmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            _cur = new byte[_stride * Height];
            _prev = new byte[_stride * Height];
            _cache = new byte[_tileCount][];
            _jpegCodec = GetEncoder(ImageFormat.Jpeg);
            SetQuality(_quality);
        }

        public int Quality => _quality;

        public void SetQuality(int q)
        {
            lock (_lock)
            {
                _quality = Math.Clamp(q, 10, 95);
                _encParams = new EncoderParameters(1);
                _encParams.Param[0] = new EncoderParameter(Encoder.Quality, (long)_quality);
                // Force a full resend so the new quality is applied everywhere.
                _first = true;
            }
        }

        /// <summary>Captures a frame and returns the tiles that changed.</summary>
        public List<TileData> CaptureChanged()
        {
            lock (_lock)
            {
                if (_disposed) return new List<TileData>();

                using (var g = Graphics.FromImage(_bmp))
                {
                    g.CopyFromScreen(0, 0, 0, 0, new Size(Width, Height), CopyPixelOperation.SourceCopy);
                }

                var data = _bmp.LockBits(new Rectangle(0, 0, Width, Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    Marshal.Copy(data.Scan0, _cur, 0, _cur.Length);
                }
                finally
                {
                    _bmp.UnlockBits(data);
                }

                var result = new List<TileData>();
                for (int ty = 0; ty < _rows; ty++)
                {
                    for (int tx = 0; tx < _cols; tx++)
                    {
                        int x = tx * Tile, y = ty * Tile;
                        int w = Math.Min(Tile, Width - x);
                        int h = Math.Min(Tile, Height - y);
                        if (_first || TileChanged(x, y, w, h))
                        {
                            byte[] jpg = EncodeTile(x, y, w, h);
                            _cache[ty * _cols + tx] = jpg;
                            result.Add(new TileData { X = x, Y = y, W = w, H = h, Jpeg = jpg });
                        }
                    }
                }

                _first = false;
                // Swap: current frame becomes the reference for the next diff.
                (_prev, _cur) = (_cur, _prev);
                return result;
            }
        }

        /// <summary>Returns every cached tile so a new client gets a complete picture.</summary>
        public List<TileData> GetFullFrame()
        {
            lock (_lock)
            {
                var list = new List<TileData>();
                for (int ty = 0; ty < _rows; ty++)
                {
                    for (int tx = 0; tx < _cols; tx++)
                    {
                        byte[] jpg = _cache[ty * _cols + tx];
                        if (jpg == null) continue;
                        int x = tx * Tile, y = ty * Tile;
                        int w = Math.Min(Tile, Width - x);
                        int h = Math.Min(Tile, Height - y);
                        list.Add(new TileData { X = x, Y = y, W = w, H = h, Jpeg = jpg });
                    }
                }
                return list;
            }
        }

        private bool TileChanged(int x, int y, int w, int h)
        {
            int rowBytes = w * 4;
            for (int row = 0; row < h; row++)
            {
                int off = (y + row) * _stride + x * 4;
                var a = new ReadOnlySpan<byte>(_cur, off, rowBytes);
                var b = new ReadOnlySpan<byte>(_prev, off, rowBytes);
                if (!a.SequenceEqual(b))
                    return true;
            }
            return false;
        }

        private byte[] EncodeTile(int x, int y, int w, int h)
        {
            using var tile = _bmp.Clone(new Rectangle(x, y, w, h), PixelFormat.Format24bppRgb);
            using var ms = new MemoryStream();
            tile.Save(ms, _jpegCodec, _encParams);
            return ms.ToArray();
        }

        private static ImageCodecInfo GetEncoder(ImageFormat format)
        {
            foreach (var codec in ImageCodecInfo.GetImageEncoders())
                if (codec.FormatID == format.Guid)
                    return codec;
            throw new InvalidOperationException("JPEG encoder not available on this system.");
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                _bmp.Dispose();
            }
        }
    }
}
