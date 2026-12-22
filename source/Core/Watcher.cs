using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace DownloadFolderWatcher.Core
{
    /// <summary>
    /// Reports each download once, when it is finished. Events from FileSystemWatcher only say "look at this
    /// path"; a periodic rescan catches anything the watcher missed. A file counts as finished when it is not a
    /// temporary name, has not changed for the required time and can be opened for reading with FileShare.Read.
    /// Files that were already in the folder when watching started (or resumed) are not reported.
    /// </summary>
    public sealed class DownloadWatcher : IDisposable
    {
        private readonly string _folder;
        private readonly Func<DateTime> _clock;
        private readonly StabilityTracker _stability;
        private readonly object _gate = new object();
        private readonly HashSet<string> _pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private FileSystemWatcher _fsw;
        private Timer _timer;
        private int _busy;
        private int _ticks;
        private bool _paused;

        /// <summary>Raised on a background thread with the full path of a finished download.</summary>
        public event Action<string> Finished;

        public int RescanEveryTicks { get; set; } = 30;

        public DownloadWatcher(string folder, Func<DateTime> clock = null, TimeSpan? stableFor = null)
        {
            _folder = folder;
            _clock = clock ?? (() => DateTime.UtcNow);
            _stability = new StabilityTracker(stableFor ?? TimeSpan.FromSeconds(3));
        }

        public string Folder => _folder;

        public bool Paused
        {
            get { lock (_gate) return _paused; }
            set
            {
                lock (_gate)
                {
                    if (_paused == value) return;
                    _paused = value;
                    if (!value) Baseline(); // what arrived while paused is not reported
                }
            }
        }

        public int PendingCount { get { lock (_gate) return _pending.Count; } }

        public void Start(bool withTimer = true)
        {
            lock (_gate) Baseline();
            try
            {
                _fsw = new FileSystemWatcher(_folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                    InternalBufferSize = 64 * 1024,
                };
                _fsw.Created += (s, e) => Touch(e.FullPath);
                _fsw.Changed += (s, e) => Touch(e.FullPath);
                _fsw.Renamed += (s, e) => { Drop(e.OldFullPath); Touch(e.FullPath); };
                _fsw.Deleted += (s, e) => Drop(e.FullPath);
                _fsw.Error += (s, e) => { try { Rescan(); } catch (IOException) { } };
                _fsw.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is PlatformNotSupportedException)
            {
                _fsw = null; // the rescan alone still works, just slower
            }
            if (withTimer) _timer = new Timer(_ => OnTimer(), null, 1000, 1000);
        }

        private void OnTimer()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                Tick(_clock());
                if (++_ticks % Math.Max(1, RescanEveryTicks) == 0) Rescan();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private static string Signature(FileInfo f) => f.Length + "|" + f.LastWriteTimeUtc.Ticks;

        private void Baseline()
        {
            _pending.Clear();
            foreach (var p in Safe(_folder))
            {
                try { _known[p] = Signature(new FileInfo(p)); } catch (IOException) { }
            }
        }

        private static IEnumerable<string> Safe(string folder)
        {
            try { return Directory.Exists(folder) ? Directory.GetFiles(folder) : new string[0]; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new string[0]; }
        }

        private void Touch(string path)
        {
            if (Rules.IsPartial(path)) return;
            lock (_gate) { if (!_paused) _pending.Add(path); }
        }

        private void Drop(string path)
        {
            lock (_gate) { _pending.Remove(path); _stability.Forget(path); }
        }

        /// <summary>Looks at the whole folder for files the watcher did not announce.</summary>
        public void Rescan()
        {
            var files = Safe(_folder);
            lock (_gate)
            {
                if (_paused) return;
                foreach (var p in files)
                {
                    if (Rules.IsPartial(p)) continue;
                    try
                    {
                        if (_known.TryGetValue(p, out var sig) && sig == Signature(new FileInfo(p))) continue;
                        _pending.Add(p);
                    }
                    catch (IOException) { }
                }
            }
        }

        /// <summary>One check of everything that is waiting. Public so tests can drive it with a fake clock.</summary>
        public void Tick(DateTime now)
        {
            List<string> done = null;
            lock (_gate)
            {
                if (_paused || _pending.Count == 0) return;
                foreach (var p in _pending.ToList())
                {
                    FileInfo fi;
                    try { fi = new FileInfo(p); } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException) { Forget(p); continue; }
                    if (!fi.Exists || Rules.IsPartial(p)) { Forget(p); continue; }
                    string sig;
                    try { sig = Signature(fi); } catch (IOException) { continue; }
                    if (!_stability.Observe(p, fi.Length, fi.LastWriteTimeUtc.Ticks, now)) continue;
                    if (_known.TryGetValue(p, out var old) && old == sig) { Forget(p); continue; } // touched but unchanged
                    if (!CanRead(p)) continue;
                    _known[p] = sig;
                    Forget(p);
                    (done ?? (done = new List<string>())).Add(p);
                }
            }
            if (done != null)
                foreach (var p in done) Finished?.Invoke(p);
        }

        private void Forget(string p) { _pending.Remove(p); _stability.Forget(p); }

        /// <summary>No other program is still writing: opening with FileShare.Read fails while a writer has it open.</summary>
        public static bool CanRead(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
        }

        public void Dispose()
        {
            _timer?.Dispose();
            if (_fsw != null) { _fsw.EnableRaisingEvents = false; _fsw.Dispose(); }
        }
    }
}
