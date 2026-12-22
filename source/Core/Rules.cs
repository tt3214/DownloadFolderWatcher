using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DownloadFolderWatcher.Core
{
    /// <summary>File-name rules: unfinished downloads, type folders, "worth a look" types, naming.</summary>
    public static class Rules
    {
        private static readonly string[] PartialExtensions = { ".crdownload", ".part", ".partial", ".download", ".tmp" };

        /// <summary>True for browser temp files that are still being written (and Office lock files).</summary>
        public static bool IsPartial(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return true;
            var name = Path.GetFileName(fileName);
            if (name.StartsWith("~$", StringComparison.Ordinal)) return true;
            var ext = Path.GetExtension(name);
            return PartialExtensions.Any(p => string.Equals(p, ext, StringComparison.OrdinalIgnoreCase));
        }

        public static readonly string[] Folders = { "Images", "Documents", "Installers", "Archives", "Video", "Music", "Other" };

        private static readonly Dictionary<string, string> ByExtension = Build();

        private static Dictionary<string, string> Build()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Add(string folder, string list) { foreach (var e in list.Split(' ')) d["." + e] = folder; }
            Add("Images", "jpg jpeg png gif bmp webp svg heic heif tif tiff ico avif");
            Add("Documents", "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp csv md epub");
            Add("Installers", "exe msi msix msixbundle appx appxbundle msu");
            Add("Archives", "zip 7z rar tar gz tgz bz2 xz cab iso img");
            Add("Video", "mp4 mkv avi mov wmv webm flv m4v mpg mpeg");
            Add("Music", "mp3 wav flac aac ogg opus m4a wma");
            return d;
        }

        /// <summary>The auto-sort folder for a file name. Unknown types go to "Other".</summary>
        public static string Classify(string fileName)
        {
            var ext = Path.GetExtension(fileName ?? "");
            return !string.IsNullOrEmpty(ext) && ByExtension.TryGetValue(ext, out var f) ? f : "Other";
        }

        private static readonly HashSet<string> SafetyExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".msi", ".zip", ".7z", ".rar", ".iso", ".bat", ".cmd", ".ps1", ".js", ".vbs", ".scr", ".lnk" };

        /// <summary>Types that can run code or hide it: they get a SHA-256 and a Mark of the Web status.</summary>
        public static bool NeedsSafetyInfo(string fileName) => SafetyExtensions.Contains(Path.GetExtension(fileName ?? ""));

        /// <summary>"name (2).ext" when "name.ext" is taken. Nothing is ever overwritten.</summary>
        public static string UniquePath(string folder, string fileName, Func<string, bool> exists = null)
        {
            exists = exists ?? (p => File.Exists(p) || Directory.Exists(p));
            var first = Path.Combine(folder, fileName);
            if (!exists(first)) return first;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            for (var n = 2; n < 100000; n++)
            {
                var candidate = Path.Combine(folder, stem + " (" + n + ")" + ext);
                if (!exists(candidate)) return candidate;
            }
            throw new IOException("No free name found.");
        }

        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            string[] units = { "KB", "MB", "GB", "TB" };
            double v = bytes;
            var i = -1;
            do { v /= 1024; i++; } while (v >= 1024 && i < units.Length - 1);
            return (v >= 100 ? v.ToString("0") : v.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture)) + " " + units[i];
        }

        public static string TypeText(string fileName)
        {
            var ext = Path.GetExtension(fileName ?? "").TrimStart('.');
            return ext.Length == 0 ? "File" : ext.ToUpperInvariant();
        }
    }
}
