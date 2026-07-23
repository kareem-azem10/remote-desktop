using System;
using System.IO;
using RemoteDesktop.Net;
using RemoteDesktop.Protocol;

namespace RemoteDesktop.Common
{
    /// <summary>Shared helpers for the (bi-directional) file transfer feature.</summary>
    public static class FileUtil
    {
        private const int ChunkSize = 64 * 1024;

        public static string DownloadDir
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                    "RemoteDesktopFiles");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string SafeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "file";
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return Path.GetFileName(name);
        }

        /// <summary>Sends a file as FileMeta + FileChunk* + FileEnd over the connection.</summary>
        public static void Send(FramedConnection conn, string path)
        {
            var fi = new FileInfo(path);
            var meta = new Writer();
            meta.Str(fi.Name);
            meta.Long(fi.Length);
            conn.Write(Msg.FileMeta, meta.ToArray());

            using var fs = File.OpenRead(path);
            var buffer = new byte[ChunkSize];
            int read;
            while ((read = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                var chunk = new byte[read];
                Array.Copy(buffer, chunk, read);
                conn.Write(Msg.FileChunk, chunk);
            }
            conn.Write(Msg.FileEnd, Array.Empty<byte>());
        }
    }

    /// <summary>Reassembles an incoming file. One instance per connection/direction.</summary>
    public sealed class FileReceiver
    {
        private FileStream _stream;
        private string _path;

        public void Begin(byte[] payload)
        {
            var r = new Reader(payload);
            string name = FileUtil.SafeName(r.Str());
            _ = r.Long(); // declared size (unused; framing bounds each chunk)
            _path = Path.Combine(FileUtil.DownloadDir, name);
            CloseSilently();
            _stream = File.Create(_path);
        }

        public void Chunk(byte[] payload)
        {
            _stream?.Write(payload, 0, payload.Length);
        }

        /// <summary>Finishes the current file and returns the saved path (or null).</summary>
        public string End()
        {
            if (_stream == null) return null;
            CloseSilently();
            return _path;
        }

        private void CloseSilently()
        {
            try { _stream?.Dispose(); } catch { }
            _stream = null;
        }
    }
}
