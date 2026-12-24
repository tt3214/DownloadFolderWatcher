# Download Folder Watcher

Tells you when a download has finished, where it came from, and (for programs and archives) gives you its
SHA-256 to compare with the download page. Part of Windows Utility Hub. One small `.exe`, no administrator rights.

## How it works
- Watches the Downloads folder (asked from Windows with `SHGetKnownFolderPath`, so a moved Downloads folder works) or
  a folder you pick, with `FileSystemWatcher` plus a rescan every 30 seconds in case Windows drops an event.
- A file is **finished** when its name is not temporary (`.crdownload`, `.part`, `.partial`, `.download`, `.tmp`, `~$*`),
  its size and write time have not changed for 3 seconds, and it can be opened for reading with `FileShare.Read`
  (a program still writing it makes that fail). Each file is reported once.
- Files already in the folder at start, or that arrived while paused, are not reported.
- Source: the `Zone.Identifier` stream ("Mark of the Web"). Only the **host name** from `HostUrl`/`ReferrerUrl` is shown,
  never the full address.
- Safety info for .exe .msi .zip .7z .rar .iso .bat .cmd .ps1 .js .vbs .scr .lnk: SHA-256 (calculated in the background)
  and the Mark of the Web status. Files are only read. They are never run or uploaded.
- Auto-sort (off by default): moves a finished file into `Images`, `Documents`, `Installers`, `Archives`, `Video`, `Music`
  or `Other` under the watched folder. A name clash gives `name (2).ext`; nothing is overwritten or deleted. Moves are logged
  in `moves.log`, and **Undo last move** puts the latest one back (also after a restart).
- Start with Windows (off by default) writes one value, `WindowsUtilityHub.DownloadFolderWatcher`, to
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, only when you tick the box. Unticking removes it.
- Closing the window keeps it running in the notification area. Use the tray menu's Exit to quit.
- Settings: `%LOCALAPPDATA%\WindowsUtilityHub\DownloadFolderWatcher\settings.txt`.

## Build and test
```powershell
cd source; dotnet build -c Release       # bin\Release\net48\DownloadFolderWatcher.exe
cd ..\tests; dotnet run -c Release       # unit tests
dotnet run -c Release -- --live <scratch folder>   # also writes real files in that folder
```
Tests never touch your real Downloads folder or the real Run key.

## Download and verify
- Download `DownloadFolderWatcher.exe` and `SHA256.txt` from the [latest release](https://github.com/tt3214/DownloadFolderWatcher/releases/latest).
- Check the file before running it: `(Get-FileHash .\DownloadFolderWatcher.exe -Algorithm SHA256).Hash` must equal the value in `SHA256.txt`.
- Or build it yourself from this source with the .NET SDK: `dotnet build source -c Release`, and run the tests with `dotnet run -c Release --project tests`.
- The exe is not code-signed yet, so Windows SmartScreen may warn on first run.

## Repository layout
- `source/`: the app. `tests/`: dependency-free test runner. `docs/`: testing notes. `assets/`: icon and screenshots.
- `shared/`: the window, theme and button code that every NeatExe tool compiles into its exe (an identical copy is in each tool's repository).

## More free Windows tools
Part of **[NeatExe](https://neatexe.com)**, a collection of free, portable Windows tools. See the [full list of tools](https://github.com/tt3214/windows-utility-hub), each open source with checksummed releases.

Tool page with download and checksum: https://neatexe.com/tools/download-folder-watcher

## Licence
[MIT](LICENSE).
