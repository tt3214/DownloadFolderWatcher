using System;
using System.Collections.Generic;

namespace DownloadFolderWatcher.Core
{
    /// <summary>
    /// Decides when a file has stopped changing: its size and last-write time must stay the same for a
    /// set time. The clock is passed in, so tests can use a fake one.
    /// </summary>
    public sealed class StabilityTracker
    {
        private sealed class State { public long Size; public long WriteTicks; public DateTime StableSince; }

        private readonly Dictionary<string, State> _files = new Dictionary<string, State>(StringComparer.OrdinalIgnoreCase);
        public TimeSpan Required { get; }

        public StabilityTracker(TimeSpan required) { Required = required; }

        /// <summary>Records what the file looks like now. True once it has looked the same for the required time.</summary>
        public bool Observe(string path, long size, long lastWriteTicks, DateTime now)
        {
            if (!_files.TryGetValue(path, out var s) || s.Size != size || s.WriteTicks != lastWriteTicks)
            {
                _files[path] = new State { Size = size, WriteTicks = lastWriteTicks, StableSince = now };
                return Required <= TimeSpan.Zero;
            }
            return now - s.StableSince >= Required;
        }

        public void Forget(string path) => _files.Remove(path);

        public int Count => _files.Count;
    }
}
