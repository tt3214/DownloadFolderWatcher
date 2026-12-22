using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace DownloadFolderWatcher.Core
{
    public sealed class Settings
    {
        public string Folder = "";          // empty = the user's Downloads folder
        public bool Notify = true;
        public bool AutoSort;
        public bool TrayHintShown;

        public static string DefaultDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsUtilityHub", "DownloadFolderWatcher");

        public static Settings Load(string file)
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(file)) return s;
                foreach (var line in File.ReadAllLines(file))
                {
                    var eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    var k = line.Substring(0, eq).Trim();
                    var v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "folder": s.Folder = v; break;
                        case "notify": s.Notify = v != "0"; break;
                        case "autosort": s.AutoSort = v == "1"; break;
                        case "trayhint": s.TrayHintShown = v == "1"; break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return s;
        }

        public void Save(string file)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, new[]
                {
                    "folder=" + Folder, "notify=" + (Notify ? "1" : "0"),
                    "autosort=" + (AutoSort ? "1" : "0"), "trayhint=" + (TrayHintShown ? "1" : "0"),
                });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    /// <summary>The user's Downloads folder, asked from Windows (it can be moved to another drive).</summary>
    public static class KnownFolders
    {
        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        public static string Downloads()
        {
            try
            {
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0)
                {
                    var s = System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p);
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    /// <summary>"Start with Windows": one value in HKCU Run, owned by this app. The key path is injectable for tests.</summary>
    public sealed class StartupEntry
    {
        public const string DefaultKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string ValueName = "WindowsUtilityHub.DownloadFolderWatcher";
        private readonly string _keyPath;

        public StartupEntry(string keyPath = DefaultKeyPath) { _keyPath = keyPath; }

        public static string CommandFor(string exePath) => "\"" + exePath + "\" --minimized";

        public bool IsEnabled
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(_keyPath)) return k?.GetValue(ValueName) != null;
            }
        }

        public void Enable(string exePath)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(_keyPath)) k.SetValue(ValueName, CommandFor(exePath), RegistryValueKind.String);
        }

        public void Disable()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(_keyPath, true)) k?.DeleteValue(ValueName, false);
        }
    }
}
