using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DownloadFolderWatcher.Core
{
    /// <summary>What the Zone.Identifier stream ("Mark of the Web") of a downloaded file says.</summary>
    public sealed class ZoneInfo
    {
        public bool HasStream;
        public int? ZoneId;
        public string HostUrl;
        public string ReferrerUrl;

        /// <summary>Host name only (never the full URL, which can contain tokens), or null.</summary>
        public string SourceHost => HostFrom(HostUrl) ?? HostFrom(ReferrerUrl);

        /// <summary>Windows treats zone 3 (Internet) and 4 (Restricted) as "from the internet".</summary>
        public bool FromInternet => ZoneId.HasValue && ZoneId.Value >= 3;

        public string StatusText
        {
            get
            {
                if (!HasStream || !ZoneId.HasValue) return "No Mark of the Web: Windows does not know where it came from";
                if (ZoneId.Value >= 3) return "Downloaded from the internet (Mark of the Web)";
                switch (ZoneId.Value)
                {
                    case 0: return "Marked as from this PC";
                    case 1: return "Marked as from the local network";
                    default: return "Marked as from a trusted source";
                }
            }
        }

        public static ZoneInfo Parse(string text)
        {
            var z = new ZoneInfo();
            if (string.IsNullOrWhiteSpace(text)) return z;
            z.HasStream = true;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                var key = line.Substring(0, eq).Trim();
                var value = line.Substring(eq + 1).Trim();
                if (key.Equals("ZoneId", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out var id)) z.ZoneId = id;
                else if (key.Equals("HostUrl", StringComparison.OrdinalIgnoreCase)) z.HostUrl = value;
                else if (key.Equals("ReferrerUrl", StringComparison.OrdinalIgnoreCase)) z.ReferrerUrl = value;
            }
            return z;
        }

        public static string HostFrom(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return null;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeFtp) return null;
            return string.IsNullOrEmpty(u.Host) ? null : u.Host;
        }

        public static ZoneInfo Read(string path)
        {
            var text = AlternateStream.ReadText(path, "Zone.Identifier");
            return Parse(text);
        }
    }

    /// <summary>Reads and writes NTFS alternate data streams (plain FileStream rejects the "file:stream" syntax).</summary>
    public static class AlternateStream
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
        private const uint ShareAll = 7, OpenExisting = 3, CreateAlways = 2;

        public static string ReadText(string path, string stream)
        {
            try
            {
                using (var h = CreateFileW(path + ":" + stream, GenericRead, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return null;
                    using (var fs = new FileStream(h, FileAccess.Read))
                    using (var r = new StreamReader(fs, Encoding.UTF8))
                        return r.ReadToEnd();
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { return null; }
        }

        public static bool WriteText(string path, string stream, string text)
        {
            using (var h = CreateFileW(path + ":" + stream, GenericWrite, ShareAll, IntPtr.Zero, CreateAlways, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                using (var fs = new FileStream(h, FileAccess.Write))
                {
                    var bytes = new UTF8Encoding(false).GetBytes(text);
                    fs.Write(bytes, 0, bytes.Length);
                }
                return true;
            }
        }
    }
}
