using System;
using System.Threading;
using DownloadFolderWatcher.UI;
using WUH.Shared;

namespace DownloadFolderWatcher
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // One copy only: two copies would show every download twice.
            using (var mutex = new Mutex(true, "WindowsUtilityHub.DownloadFolderWatcher.SingleInstance", out var first))
            {
                if (!first && Environment.GetEnvironmentVariable("WUH_SAMPLE") == null) return;
                UtilityForm.RunApp("Download Folder Watcher", () => new MainForm(args));
            }
        }
    }
}
