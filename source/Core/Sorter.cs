using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DownloadFolderWatcher.Core
{
    /// <summary>Moves a finished file into a type folder under the watched folder and remembers each move so it can be undone.</summary>
    public sealed class Sorter
    {
        private readonly string _logPath;
        private readonly List<string[]> _log = new List<string[]>(); // [from, to]
        private const int MaxEntries = 200;

        public Sorter(string logPath)
        {
            _logPath = logPath;
            try
            {
                if (File.Exists(logPath))
                    foreach (var line in File.ReadAllLines(logPath))
                    {
                        var parts = line.Split('\t');
                        if (parts.Length == 2) _log.Add(parts);
                    }
            }
            catch (IOException) { }
        }

        public int MoveCount => _log.Count;

        public string LastMoveText => _log.Count == 0 ? null : Path.GetFileName(_log[_log.Count - 1][1]);

        /// <summary>Moves the file into root\&lt;type&gt;\. Returns the new path. Never overwrites: a clash gives "name (2).ext".</summary>
        public string Move(string path, string root)
        {
            var folder = Path.Combine(root, Rules.Classify(path));
            Directory.CreateDirectory(folder);
            var target = Rules.UniquePath(folder, Path.GetFileName(path));
            File.Move(path, target); // File.Move itself refuses to overwrite
            _log.Add(new[] { path, target });
            Save();
            return target;
        }

        /// <summary>Puts the most recent moved file back. Returns a plain-English result and whether it worked.</summary>
        public bool UndoLast(out string message)
        {
            if (_log.Count == 0) { message = "There is no move to undo."; return false; }
            var entry = _log[_log.Count - 1];
            var from = entry[0];
            var to = entry[1];
            if (!File.Exists(to))
            {
                _log.RemoveAt(_log.Count - 1);
                Save();
                message = Path.GetFileName(to) + " is no longer where it was moved, so there is nothing to undo.";
                return false;
            }
            try
            {
                var dir = Path.GetDirectoryName(from);
                Directory.CreateDirectory(dir);
                var back = Rules.UniquePath(dir, Path.GetFileName(from));
                File.Move(to, back);
                _log.RemoveAt(_log.Count - 1);
                Save();
                message = "Moved " + Path.GetFileName(back) + " back to " + dir + ".";
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                message = "Could not move the file back: it may be in use.";
                return false;
            }
        }

        private void Save()
        {
            try
            {
                while (_log.Count > MaxEntries) _log.RemoveAt(0);
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath));
                File.WriteAllLines(_logPath, _log.Select(e => e[0] + "\t" + e[1]));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }
}
