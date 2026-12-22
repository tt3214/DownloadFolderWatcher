using System;
using System.IO;

namespace DownloadFolderWatcher.Core
{
    /// <summary>One finished download as shown in the list.</summary>
    public sealed class DownloadEntry
    {
        public string Path;
        public string Name;
        public long Size;
        public string TypeText;
        public DateTime Time;
        public ZoneInfo Zone = new ZoneInfo();
        public bool NeedsSafetyInfo;
        public string Hash;          // null while it is being calculated
        public bool HashFailed;
        public string MovedFrom;     // set when auto-sort moved it

        public string Source => Zone.SourceHost ?? "";

        /// <summary>Reads the facts about a finished file. Throws IOException if it vanished.</summary>
        public static DownloadEntry Describe(string path, DateTime now)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) throw new FileNotFoundException();
            return new DownloadEntry
            {
                Path = path,
                Name = fi.Name,
                Size = fi.Length,
                TypeText = Rules.TypeText(fi.Name),
                Time = now,
                Zone = ZoneInfo.Read(path),
                NeedsSafetyInfo = Rules.NeedsSafetyInfo(fi.Name),
            };
        }
    }
}
