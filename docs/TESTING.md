# Download Folder Watcher: testing record

Only results that were actually observed are recorded here.

## Environment
| | |
|---|---|
| OS | Windows 11 Home 26H2 (build 26300) |
| Date | 2026-12-21 |

## Automated tests
`cd tests; dotnet run -c Release -- --live <scratch folder>`: 20 passed, 0 failed (17 unit, 3 live).
- Unit: partial-name detection, stability logic with a fake clock, Zone.Identifier parsing (full, missing fields, junk, zone numbers),
  rule classification, clash naming, size text, sorter moves/clashes/undo (also after restart, original name taken, file gone),
  settings, Start with Windows on an injected test registry key (other values untouched), SHA-256 of known text,
  watcher with a fake clock (once only, after 3 s, ignores partial and existing files, writer still open, pause/resume, missing folder).
- Live (temp folder only): Zone.Identifier written and read back; a file written slowly as `.crdownload`, renamed, and detected once and only after
  the rename; a file written slowly under its final name and detected only after the writer closed; rescan-only detection.

## Real app (release exe)
- [x] Started against a temp folder with auto-sort on: a `.crdownload` renamed to `pic.png` was moved to `Images\pic.png` and logged.
- [x] `Process.Responding` polled every 100 ms for 6 s: never "not responding". CPU while idle: 47 ms over 6 s, then 0 ms over 5 s. About 39 MB memory.
- [x] Light and dark screenshots (made-up sample data).

## Not tested
- [ ] The notification balloon text and the tray menu items (Open, Pause, Open Downloads, Exit) were not clicked.
- [ ] First-time "still running" balloon when closing the window; `--minimized` start.
- [ ] Start with Windows ticked in the real app (only the registry logic was tested, on a test key), and a real sign-in.
- [ ] Real browsers (Edge, Chrome, Firefox) downloading; only simulated writes were used.
- [ ] Undo last move from the button. Changing the folder from the dialog. A folder on a network share or removable drive.
- [ ] Very large downloads and thousands of files in the folder. Windows 10. High DPI (150 % and above).
