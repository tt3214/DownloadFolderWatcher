using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using DownloadFolderWatcher.Core;
using Microsoft.Win32;

namespace DownloadFolderWatcher.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();

        private static int Main(string[] args)
        {
            var live = args.Contains("--live");
            var root = args.FirstOrDefault(a => !a.StartsWith("--")) ?? Path.Combine(Path.GetTempPath(), "WUH_TEST_dfw");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

            Run("Partial names are recognised", () =>
            {
                foreach (var n in new[] { "a.crdownload", "A.PART", "b.partial", "c.download", "d.tmp", "~$report.docx", @"C:\x\y.CRDOWNLOAD" })
                    Assert(Rules.IsPartial(n), n);
                foreach (var n in new[] { "a.zip", "setup.exe", "partial.txt", "tmp", "photo.png", "download" })
                    Assert(!Rules.IsPartial(n), n);
                Assert(Rules.IsPartial("") && Rules.IsPartial(null));
            });
            Run("Stability needs unchanged size and time for 3 s (fake clock)", () =>
            {
                var s = new StabilityTracker(TimeSpan.FromSeconds(3));
                Assert(!s.Observe("f", 10, 1, t0));
                Assert(!s.Observe("f", 10, 1, t0.AddSeconds(2.9)));
                Assert(s.Observe("f", 10, 1, t0.AddSeconds(3)));
                Assert(!s.Observe("f", 20, 1, t0.AddSeconds(4)), "growth restarts the wait");
                Assert(!s.Observe("f", 20, 2, t0.AddSeconds(6)) , "a new write time restarts the wait");
                Assert(s.Observe("f", 20, 2, t0.AddSeconds(9)));
                s.Forget("f");
                Assert(s.Count == 0 && !s.Observe("f", 20, 2, t0.AddSeconds(10)));
            });
            Run("Zone.Identifier: full text", () =>
            {
                var z = ZoneInfo.Parse("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://a.example.org/page?token=SECRET\r\nHostUrl=https://dl.example.com/f/x.zip?sig=SECRET\r\n");
                Assert(z.HasStream && z.ZoneId == 3 && z.FromInternet);
                Assert(z.SourceHost == "dl.example.com", z.SourceHost);
                Assert(z.StatusText == "Downloaded from the internet (Mark of the Web)");
                Assert(ZoneInfo.HostFrom(z.ReferrerUrl) == "a.example.org");
            });
            Run("Zone.Identifier: missing fields and junk", () =>
            {
                var onlyZone = ZoneInfo.Parse("[ZoneTransfer]\nZoneId=3\n");
                Assert(onlyZone.SourceHost == null && onlyZone.FromInternet);
                var refOnly = ZoneInfo.Parse("[ZoneTransfer]\nZoneId=3\nReferrerUrl=https://r.example.net/x\n");
                Assert(refOnly.SourceHost == "r.example.net");
                var none = ZoneInfo.Parse("");
                Assert(!none.HasStream && !none.FromInternet && none.StatusText.StartsWith("No Mark of the Web"));
                var noId = ZoneInfo.Parse("[ZoneTransfer]\nHostUrl=about:internet\n");
                Assert(noId.HasStream && noId.ZoneId == null && noId.SourceHost == null && noId.StatusText.StartsWith("No Mark"));
                Assert(ZoneInfo.Parse("[ZoneTransfer]\nZoneId=abc\n").ZoneId == null);
                Assert(ZoneInfo.Parse("[ZoneTransfer]\nZoneId=0\n").StatusText == "Marked as from this PC" && !ZoneInfo.Parse("ZoneId=2").FromInternet);
                Assert(ZoneInfo.HostFrom("file:///C:/x/y.zip") == null && ZoneInfo.HostFrom("not a url") == null && ZoneInfo.HostFrom(null) == null);
                Assert(ZoneInfo.Parse("ZoneId=4").FromInternet);
            });
            Run("Rule classification", () =>
            {
                Assert(Rules.Classify("a.JPG") == "Images" && Rules.Classify("a.docx") == "Documents");
                Assert(Rules.Classify("setup.exe") == "Installers" && Rules.Classify("x.msi") == "Installers");
                Assert(Rules.Classify("a.7z") == "Archives" && Rules.Classify("os.iso") == "Archives");
                Assert(Rules.Classify("a.mkv") == "Video" && Rules.Classify("a.flac") == "Music");
                Assert(Rules.Classify("run.ps1") == "Other" && Rules.Classify("noext") == "Other" && Rules.Classify("x.unknown") == "Other");
                foreach (var f in Rules.Folders) Assert(f.Length > 0);
                foreach (var n in new[] { "a.exe", "a.msi", "a.zip", "a.7z", "a.rar", "a.iso", "a.bat", "a.cmd", "a.ps1", "a.js", "a.vbs", "a.scr", "a.lnk", "A.EXE" })
                    Assert(Rules.NeedsSafetyInfo(n), n);
                Assert(!Rules.NeedsSafetyInfo("a.png") && !Rules.NeedsSafetyInfo("a.pdf") && !Rules.NeedsSafetyInfo("exe"));
            });
            Run("Clash naming", () =>
            {
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D\a.txt", @"D\a (2).txt", @"D\b" };
                Assert(Rules.UniquePath("D", "c.txt", taken.Contains) == @"D\c.txt");
                Assert(Rules.UniquePath("D", "a.txt", taken.Contains) == @"D\a (3).txt");
                Assert(Rules.UniquePath("D", "b", taken.Contains) == @"D\b (2)");
            });
            Run("Size and type text", () =>
            {
                Assert(Rules.FormatSize(0) == "0 B" && Rules.FormatSize(1023) == "1023 B" && Rules.FormatSize(1024) == "1 KB");
                Assert(Rules.FormatSize(1536) == "1.5 KB".Replace('.', System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator[0]));
                Assert(Rules.FormatSize(5L * 1024 * 1024 * 1024) == "5 GB" && Rules.TypeText("a.zip") == "ZIP" && Rules.TypeText("a") == "File");
            });
            Run("Sorter: moves by type, never overwrites, undoes in order", () =>
            {
                var d = Path.Combine(root, "sort"); Directory.CreateDirectory(d);
                var log = Path.Combine(root, "sortlog", "moves.log");
                var s = new Sorter(log);
                File.WriteAllText(Path.Combine(d, "pic.png"), "one");
                var t1 = s.Move(Path.Combine(d, "pic.png"), d);
                Assert(t1 == Path.Combine(d, "Images", "pic.png") && File.Exists(t1) && !File.Exists(Path.Combine(d, "pic.png")));
                File.WriteAllText(Path.Combine(d, "pic.png"), "two");
                var t2 = s.Move(Path.Combine(d, "pic.png"), d);
                Assert(t2 == Path.Combine(d, "Images", "pic (2).png") && File.ReadAllText(t1) == "one" && File.ReadAllText(t2) == "two");
                Assert(s.MoveCount == 2 && s.LastMoveText == "pic (2).png");
                // the log survives a restart
                var s2 = new Sorter(log);
                Assert(s2.MoveCount == 2);
                // original name is taken again -> undo must not overwrite it
                File.WriteAllText(Path.Combine(d, "pic.png"), "three");
                Assert(s2.UndoLast(out var m1) && File.ReadAllText(Path.Combine(d, "pic.png")) == "three" && File.ReadAllText(Path.Combine(d, "pic (2).png")) == "two", m1);
                File.Delete(Path.Combine(d, "pic.png"));
                Assert(s2.UndoLast(out var m2) && File.ReadAllText(Path.Combine(d, "pic.png")) == "one", m2);
                Assert(!s2.UndoLast(out var m3) && m3.Contains("no move"));
            });
            Run("Sorter: undo when the moved file is gone", () =>
            {
                var d = Path.Combine(root, "sort2"); Directory.CreateDirectory(d);
                var s = new Sorter(Path.Combine(root, "sortlog2", "moves.log"));
                File.WriteAllText(Path.Combine(d, "x.zip"), "z");
                var t = s.Move(Path.Combine(d, "x.zip"), d);
                File.Delete(t);
                Assert(!s.UndoLast(out var m) && s.MoveCount == 0, m);
            });
            Run("Settings round trip and defaults", () =>
            {
                var f = Path.Combine(root, "cfg", "settings.txt");
                var d = Settings.Load(f);
                Assert(d.Notify && !d.AutoSort && d.Folder == "" && !d.TrayHintShown);
                new Settings { Folder = @"D:\Dl", Notify = false, AutoSort = true, TrayHintShown = true }.Save(f);
                var l = Settings.Load(f);
                Assert(l.Folder == @"D:\Dl" && !l.Notify && l.AutoSort && l.TrayHintShown);
                Assert(Settings.DefaultDirectory.EndsWith(Path.Combine("WindowsUtilityHub", "DownloadFolderWatcher")));
            });
            Run("Start with Windows uses only its own value (injected key)", () =>
            {
                var key = @"Software\WUH_TEST_dfw_" + Guid.NewGuid().ToString("N");
                try
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(key)) k.SetValue("Other", "keep");
                    var e = new StartupEntry(key);
                    Assert(!e.IsEnabled);
                    e.Enable(@"C:\Tools\DownloadFolderWatcher.exe");
                    Assert(e.IsEnabled);
                    using (var k = Registry.CurrentUser.OpenSubKey(key))
                        Assert((string)k.GetValue("WindowsUtilityHub.DownloadFolderWatcher") == "\"C:\\Tools\\DownloadFolderWatcher.exe\" --minimized");
                    e.Disable();
                    Assert(!e.IsEnabled);
                    using (var k = Registry.CurrentUser.OpenSubKey(key)) Assert((string)k.GetValue("Other") == "keep");
                    e.Disable(); // disabling twice is fine
                    Assert(StartupEntry.DefaultKeyPath.EndsWith(@"\Run") && StartupEntry.ValueName == "WindowsUtilityHub.DownloadFolderWatcher");
                }
                finally { Registry.CurrentUser.DeleteSubKeyTree(key, false); }
            });
            Run("SHA-256 of known content", () =>
            {
                var f = Path.Combine(root, "abc.txt");
                File.WriteAllBytes(f, new[] { (byte)'a', (byte)'b', (byte)'c' });
                Assert(Hashing.Sha256(f) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            });
            Run("Watcher (fake clock): reports once, only when stable, ignores partial and existing files", () =>
            {
                var d = Path.Combine(root, "w1"); Directory.CreateDirectory(d);
                File.WriteAllText(Path.Combine(d, "old.zip"), "already here");
                var now = t0;
                var w = new DownloadWatcher(d, () => now);
                var got = new List<string>();
                w.Finished += p => got.Add(Path.GetFileName(p));
                w.Start(false);
                try
                {
                    File.WriteAllText(Path.Combine(d, "new.zip.crdownload"), "partial");
                    w.Rescan(); w.Tick(now); now = now.AddSeconds(10); w.Tick(now);
                    Assert(got.Count == 0, "partial and existing files are not reported");
                    File.Move(Path.Combine(d, "new.zip.crdownload"), Path.Combine(d, "new.zip"));
                    w.Rescan();
                    w.Tick(now); Assert(got.Count == 0, "first sight");
                    now = now.AddSeconds(2.5); w.Tick(now); Assert(got.Count == 0, "not yet 3 s");
                    now = now.AddSeconds(1); w.Tick(now); Assert(got.SequenceEqual(new[] { "new.zip" }), string.Join(",", got));
                    now = now.AddSeconds(30); w.Rescan(); w.Tick(now); w.Tick(now.AddSeconds(5));
                    Assert(got.Count == 1, "not reported twice");
                    // overwritten with different content: a new download
                    File.WriteAllText(Path.Combine(d, "new.zip"), "different and longer");
                    w.Rescan(); w.Tick(now); now = now.AddSeconds(4); w.Tick(now);
                    Assert(got.Count == 2, "changed file is a new download");
                }
                finally { w.Dispose(); }
            });
            Run("Watcher (fake clock): file still being written is not reported; locked file waits", () =>
            {
                var d = Path.Combine(root, "w2"); Directory.CreateDirectory(d);
                var now = t0;
                var w = new DownloadWatcher(d, () => now);
                var got = new List<string>();
                w.Finished += p => got.Add(p);
                w.Start(false);
                try
                {
                    var f = Path.Combine(d, "big.iso");
                    using (var writer = new FileStream(f, FileMode.Create, FileAccess.Write, FileShare.Read))
                    {
                        for (var i = 0; i < 5; i++)
                        {
                            writer.Write(new byte[100], 0, 100); writer.Flush();
                            w.Rescan(); w.Tick(now); now = now.AddSeconds(2);
                        }
                        Assert(got.Count == 0, "growing file");
                        now = now.AddSeconds(5); w.Tick(now); // size is stable, but the writer still has it open
                        Assert(got.Count == 0, "still open for writing");
                    }
                    w.Tick(now);
                    Assert(got.Count == 1, "reported after the writer closed");
                }
                finally { w.Dispose(); }
            });
            Run("Watcher: pause skips files; resume does not report what arrived while paused", () =>
            {
                var d = Path.Combine(root, "w3"); Directory.CreateDirectory(d);
                var now = t0;
                var w = new DownloadWatcher(d, () => now);
                var got = new List<string>();
                w.Finished += p => got.Add(Path.GetFileName(p));
                w.Start(false);
                try
                {
                    w.Paused = true;
                    File.WriteAllText(Path.Combine(d, "paused.pdf"), "x");
                    w.Rescan(); w.Tick(now); now = now.AddSeconds(5); w.Tick(now);
                    w.Paused = false;
                    w.Rescan(); w.Tick(now); now = now.AddSeconds(5); w.Tick(now);
                    Assert(got.Count == 0, "arrived while paused");
                    File.WriteAllText(Path.Combine(d, "after.pdf"), "y");
                    w.Rescan(); w.Tick(now); now = now.AddSeconds(5); w.Tick(now);
                    Assert(got.SequenceEqual(new[] { "after.pdf" }));
                }
                finally { w.Dispose(); }
            });
            Run("Watcher: missing folder does not crash", () =>
            {
                var w = new DownloadWatcher(Path.Combine(root, "nope"), () => t0);
                w.Start(false); w.Rescan(); w.Tick(t0); w.Dispose();
            });
            Run("Known Downloads folder resolves", () =>
            {
                var p = KnownFolders.Downloads();
                Assert(!string.IsNullOrEmpty(p) && Path.IsPathRooted(p));
            });

            if (live) RunLive(root);

            try { Directory.Delete(root, true); } catch (IOException) { }
            Console.WriteLine();
            Console.WriteLine(_passed + " passed, " + Failures.Count + " failed.");
            foreach (var f in Failures) Console.WriteLine("  FAILED: " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void RunLive(string root)
        {
            Run("LIVE: Zone.Identifier stream written and read back", () =>
            {
                var f = Path.Combine(root, "zone.exe");
                File.WriteAllText(f, "MZ");
                Assert(AlternateStream.WriteText(f, "Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://dl.example.com/a/b.exe\r\n"));
                var z = ZoneInfo.Read(f);
                Assert(z.FromInternet && z.SourceHost == "dl.example.com", z.StatusText);
                var e = DownloadEntry.Describe(f, DateTime.Now);
                Assert(e.NeedsSafetyInfo && e.Source == "dl.example.com" && e.Size == 2 && e.TypeText == "EXE");
                var plain = Path.Combine(root, "plain.pdf"); File.WriteAllText(plain, "x");
                Assert(!ZoneInfo.Read(plain).HasStream);
                Assert(!ZoneInfo.Read(Path.Combine(root, "missing.bin")).HasStream);
            });
            Run("LIVE: slow .crdownload write, rename, detected exactly once and only when finished", () =>
            {
                var d = Path.Combine(root, "live1"); Directory.CreateDirectory(d);
                var got = new List<string>();
                var times = new List<DateTime>();
                var w = new DownloadWatcher(d, null, TimeSpan.FromSeconds(1)) { RescanEveryTicks = 1000 };
                w.Finished += p => { lock (got) { got.Add(Path.GetFileName(p)); times.Add(DateTime.UtcNow); } };
                w.Start(true);
                try
                {
                    var part = Path.Combine(d, "movie.mkv.crdownload");
                    var final = Path.Combine(d, "movie.mkv");
                    var started = DateTime.UtcNow;
                    using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.Read))
                        for (var i = 0; i < 8; i++) { fs.Write(new byte[4096], 0, 4096); fs.Flush(); Thread.Sleep(300); }
                    Thread.Sleep(1500);
                    lock (got) Assert(got.Count == 0, "nothing reported while it is a .crdownload");
                    var renamed = DateTime.UtcNow;
                    File.Move(part, final);
                    Wait(() => { lock (got) return got.Count > 0; }, 8000);
                    Thread.Sleep(2500);
                    lock (got)
                    {
                        Assert(got.SequenceEqual(new[] { "movie.mkv" }), string.Join(",", got));
                        Assert(times[0] >= renamed, "reported after the rename");
                    }
                    // written slowly straight to its final name, writer still open
                    var direct = Path.Combine(d, "direct.zip");
                    int before; lock (got) before = got.Count;
                    using (var fs = new FileStream(direct, FileMode.Create, FileAccess.Write, FileShare.Read))
                    {
                        for (var i = 0; i < 6; i++) { fs.Write(new byte[1000], 0, 1000); fs.Flush(); Thread.Sleep(500); }
                        Thread.Sleep(2000); // size unchanged, writer still open
                        lock (got) Assert(got.Count == before, "not reported while still open");
                    }
                    Wait(() => { lock (got) return got.Count > before; }, 8000);
                    Thread.Sleep(2500);
                    lock (got) Assert(got.Count == before + 1 && got.Last() == "direct.zip", string.Join(",", got));
                }
                finally { w.Dispose(); }
            });
            Run("LIVE: rescan alone finds a file the watcher never announced", () =>
            {
                var d = Path.Combine(root, "live2"); Directory.CreateDirectory(d);
                var w = new DownloadWatcher(d, null, TimeSpan.FromSeconds(1)) { RescanEveryTicks = 2 };
                var got = new List<string>();
                w.Finished += p => { lock (got) got.Add(Path.GetFileName(p)); };
                // Not started: no FileSystemWatcher, and no baseline, so only the periodic rescan path is used.
                File.WriteAllText(Path.Combine(d, "late.7z"), "data");
                var timer = new Timer(_ => { w.Rescan(); w.Tick(DateTime.UtcNow); }, null, 0, 500);
                try { Wait(() => { lock (got) return got.Count > 0; }, 8000); Thread.Sleep(2000); lock (got) Assert(got.SequenceEqual(new[] { "late.7z" }), string.Join(",", got)); }
                finally { timer.Dispose(); w.Dispose(); }
            });
        }

        private static void Wait(Func<bool> cond, int ms)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < end && !cond()) Thread.Sleep(100);
        }

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok    " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL  " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string message = "assertion failed")
        {
            if (!condition) throw new Exception(message);
        }
    }
}
