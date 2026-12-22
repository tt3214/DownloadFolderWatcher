using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using DownloadFolderWatcher.Core;
using WUH.Shared;

namespace DownloadFolderWatcher.UI
{
    public sealed class MainForm : UtilityForm
    {
        private readonly string _dataDir = Settings.DefaultDirectory;
        private readonly Settings _settings;
        private readonly Sorter _sorter;
        private readonly bool _sample;
        private readonly bool _startHidden;
        private readonly StatusPanel _status;
        private readonly Label _folderLabel;
        private readonly ThemedListView _list;
        private readonly Label _detailTitle;
        private readonly Label _detailZone;
        private readonly TableLayoutPanel _hashRow;
        private readonly TextBox _hashBox;
        private readonly Button _copyHash;
        private readonly CheckBox _notify;
        private readonly CheckBox _sort;
        private readonly CheckBox _startup;
        private readonly Button _pause;
        private readonly Button _undo;
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _trayPause;
        private readonly StartupEntry _startupEntry = new StartupEntry();
        private DownloadWatcher _watcher;
        private bool _exiting;
        private bool _shownOnce;
        private bool _loadingChecks;
        private string _folder;

        private string SettingsFile => Path.Combine(_dataDir, "settings.txt");

        public MainForm(string[] args) : base("Download Folder Watcher", "Tells you when a download has finished, and where it came from.", 560)
        {
            _sample = Environment.GetEnvironmentVariable("WUH_SAMPLE") != null;
            _startHidden = args != null && args.Contains("--minimized") && !_sample;
            _settings = _sample ? new Settings() : Settings.Load(SettingsFile);
            _sorter = new Sorter(Path.Combine(_dataDir, "moves.log"));

            _status = NewStatusPanel();
            _status.Margin = new Padding(0, 0, 0, S(10));
            Root.Controls.Add(_status);

            var folderRow = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Margin = new Padding(0, 0, 0, S(10)), MinimumSize = new Size(ContentWidth, 0) };
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth - S(184)));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(100)));
            _folderLabel = new Label { AutoSize = false, AutoEllipsis = true, Size = new Size(ContentWidth - S(190), S(34)), TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, Margin = Padding.Empty };
            var change = SecondaryButton("Change\u2026", 78);
            change.Margin = new Padding(0, 0, S(6), 0);
            change.Click += (s, e) => ChooseFolder();
            var useDownloads = SecondaryButton("Downloads", 94);
            useDownloads.Margin = Padding.Empty;
            useDownloads.Click += (s, e) => SetFolder("");
            folderRow.Controls.Add(_folderLabel, 0, 0);
            folderRow.Controls.Add(change, 1, 0);
            folderRow.Controls.Add(useDownloads, 2, 0);
            Root.Controls.Add(folderRow);

            Root.Controls.Add(FieldLabel("Recent downloads"));
            _list = new ThemedListView(Theme) { Width = ContentWidth, Height = S(170), Margin = new Padding(0, S(2), 0, S(8)), Font = Font };
            var w = new[] { S(190), S(70), S(56), S(76) };
            _list.Columns.Add("Name", w[0]);
            _list.Columns.Add("Size", w[1]);
            _list.Columns.Add("Type", w[2]);
            _list.Columns.Add("Finished", w[3]);
            // Last column: the rest of the width, minus the scroll bar, so there is no horizontal scroll bar.
            _list.Columns.Add("From", Math.Max(S(80), ContentWidth - w.Sum() - SystemInformation.VerticalScrollBarWidth - S(4)));
            _list.SelectedIndexChanged += (s, e) => ShowDetail();
            _list.DoubleClick += (s, e) => { if (_list.SelectedItems.Count > 0) ShowInFolder((DownloadEntry)_list.SelectedItems[0].Tag); };
            Root.Controls.Add(_list);

            _detailTitle = new Label { AutoSize = true, MaximumSize = new Size(ContentWidth, 0), Font = new Font("Segoe UI Semibold", 9.75f), Margin = new Padding(0, 0, 0, S(2)), UseMnemonic = false };
            _detailZone = new Label { AutoSize = true, MaximumSize = new Size(ContentWidth, 0), ForeColor = Theme.MutedText, Margin = new Padding(0, 0, 0, S(4)), UseMnemonic = false };
            Root.Controls.Add(_detailTitle);
            Root.Controls.Add(_detailZone);
            _hashRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, S(8)), MinimumSize = new Size(ContentWidth, 0) };
            _hashRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth - S(130)));
            _hashRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(130)));
            _hashBox = new TextBox
            {
                ReadOnly = true, Multiline = true, WordWrap = true, Height = S(44), Width = ContentWidth - S(138),
                Font = new Font("Consolas", 9f), BackColor = Theme.InputBackground, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle, Margin = Padding.Empty,
            };
            _copyHash = SecondaryButton("Copy SHA-256", 124);
            _copyHash.Margin = Padding.Empty;
            _copyHash.Click += (s, e) => { if (!string.IsNullOrEmpty(_hashBox.Text) && _hashBox.Text.Length == 64) Clipboard.SetText(_hashBox.Text); };
            _hashRow.Controls.Add(_hashBox, 0, 0);
            _hashRow.Controls.Add(_copyHash, 1, 0);
            Root.Controls.Add(_hashRow);

            _notify = Option("Show a notification when a download finishes");
            _notify.CheckedChanged += (s, e) => { if (!_loadingChecks) { _settings.Notify = _notify.Checked; SaveSettings(); } };
            Root.Controls.Add(_notify);
            _sort = Option("Sort finished downloads into folders (Images, Documents, Installers\u2026)");
            _sort.CheckedChanged += (s, e) => { if (!_loadingChecks) { _settings.AutoSort = _sort.Checked; SaveSettings(); } };
            Root.Controls.Add(_sort);
            _startup = Option("Start with Windows");
            _startup.CheckedChanged += (s, e) => { if (!_loadingChecks) ToggleStartup(); };
            Root.Controls.Add(_startup);
            var hint = HintLabel("Sorting is off by default. Files are never overwritten or deleted, and \"Undo last move\" puts the latest one back.");
            hint.Margin = new Padding(0, S(2), 0, S(12));
            Root.Controls.Add(hint);

            _pause = PrimaryButton("Pause", 90);
            var open = SecondaryButton("Open folder", 110);
            _undo = SecondaryButton("Undo last move", 132);
            _pause.Click += (s, e) => TogglePause();
            open.Click += (s, e) => OpenFolder();
            _undo.Click += (s, e) => UndoLast();
            Root.Controls.Add(ButtonRow(_pause, open, _undo));
            Root.Controls.Add(FooterLabel("Version " + Version + "  \u00b7  Download Folder Watcher only looks at file names, sizes and the \"Mark of the Web\" note Windows adds. It never uploads or runs anything."));

            _tray = new NotifyIcon { Icon = LoadAppIcon(), Text = "Download Folder Watcher", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open", null, (s, e) => RestoreFromTray());
            _trayPause = new ToolStripMenuItem("Pause", null, (s, e) => TogglePause());
            menu.Items.Add(_trayPause);
            menu.Items.Add("Open Downloads", null, (s, e) => OpenFolder());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => { _exiting = true; Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => RestoreFromTray();

            _loadingChecks = true;
            _notify.Checked = _settings.Notify;
            _sort.Checked = _settings.AutoSort;
            _startup.Checked = !_sample && _startupEntry.IsEnabled;
            _loadingChecks = false;
            UpdateUndo();
            ShowDetail();

            if (_sample) LoadSample();
            else StartWatching();
        }

        // ---- window / tray behaviour ----

        protected override void SetVisibleCore(bool value)
        {
            if (_startHidden && !_shownOnce)
            {
                _shownOnce = true;
                if (!IsHandleCreated) CreateHandle();
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!_settings.TrayHintShown)
                {
                    _settings.TrayHintShown = true;
                    SaveSettings();
                    _tray.ShowBalloonTip(5000, "Download Folder Watcher is still running", "It keeps watching from the notification area. Right-click its icon and choose Exit to close it.", ToolTipIcon.Info);
                }
                return;
            }
            base.OnFormClosing(e);
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _watcher?.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            base.OnFormClosed(e);
        }

        // ---- watching ----

        private void StartWatching()
        {
            _watcher?.Dispose();
            _folder = string.IsNullOrWhiteSpace(_settings.Folder) ? KnownFolders.Downloads() : _settings.Folder;
            _folderLabel.Text = (string.IsNullOrWhiteSpace(_settings.Folder) ? "Downloads: " : "Folder: ") + _folder;
            if (!Directory.Exists(_folder))
            {
                _status.Show(StatusKind.Warning, "This folder does not exist.", "Choose another folder, or use your Downloads folder.");
                _tray.Text = "Download Folder Watcher: folder missing";
                return;
            }
            _watcher = new DownloadWatcher(_folder);
            _watcher.Finished += path => { try { BeginInvoke((Action)(() => OnFinished(path))); } catch (InvalidOperationException) { } };
            _watcher.Start();
            ShowWatching();
        }

        private void ShowWatching()
        {
            var paused = _watcher != null && _watcher.Paused;
            if (_sample) { _status.Show(StatusKind.Success, "Watching your Downloads folder.", "Nothing is uploaded and no file is run."); return; }
            if (_watcher == null) return;
            if (paused) _status.Show(StatusKind.Info, "Paused. New downloads are not reported.", "Select Resume to start again.");
            else _status.Show(StatusKind.Success, "Watching for downloads.", "A file counts as finished when it has stopped changing for 3 seconds.");
            _pause.Text = paused ? "Resume" : "Pause";
            _trayPause.Text = _pause.Text;
            _tray.Text = paused ? "Download Folder Watcher: paused" : "Download Folder Watcher: watching";
        }

        private void TogglePause()
        {
            if (_watcher == null) return;
            _watcher.Paused = !_watcher.Paused;
            ShowWatching();
        }

        private void ChooseFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose the folder to watch", SelectedPath = _folder ?? "" })
                if (d.ShowDialog(this) == DialogResult.OK) SetFolder(d.SelectedPath);
        }

        private void SetFolder(string folder)
        {
            _settings.Folder = folder;
            SaveSettings();
            StartWatching();
        }

        private void OpenFolder()
        {
            if (string.IsNullOrEmpty(_folder) || !Directory.Exists(_folder)) return;
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _folder + "\"") { UseShellExecute = true });
        }

        private static void ShowInFolder(DownloadEntry e)
        {
            if (e != null && File.Exists(e.Path))
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + e.Path + "\"") { UseShellExecute = true });
        }

        private void SaveSettings() { if (!_sample) _settings.Save(SettingsFile); }

        // ---- finished downloads ----

        private void OnFinished(string path)
        {
            var sortRoot = _folder;
            var sort = _settings.AutoSort;
            Task.Run(() =>
            {
                DownloadEntry entry;
                try { entry = DownloadEntry.Describe(path, DateTime.Now); }
                catch (IOException) { return; }
                if (sort)
                {
                    try
                    {
                        lock (_sorter)
                        {
                            var target = _sorter.Move(path, sortRoot);
                            entry.MovedFrom = path;
                            entry.Path = target;
                            entry.Name = Path.GetFileName(target);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                }
                try { BeginInvoke((Action)(() => AddEntry(entry))); } catch (InvalidOperationException) { }
            });
        }

        private void AddEntry(DownloadEntry e)
        {
            var item = new ListViewItem(e.Name) { Tag = e };
            item.SubItems.Add(Rules.FormatSize(e.Size));
            item.SubItems.Add(e.TypeText);
            item.SubItems.Add(e.Time.ToString("HH:mm"));
            item.SubItems.Add(e.Source);
            _list.Items.Insert(0, item);
            while (_list.Items.Count > 200) _list.Items.RemoveAt(_list.Items.Count - 1);
            item.Selected = true;
            UpdateUndo();
            if (_settings.Notify)
                _tray.ShowBalloonTip(5000, "Download finished", e.Name + " (" + Rules.FormatSize(e.Size) + ")" + (e.Source.Length > 0 ? " from " + e.Source : ""), ToolTipIcon.Info);
            if (e.NeedsSafetyInfo)
                Task.Run(() =>
                {
                    string hash = null;
                    try { hash = Hashing.Sha256(e.Path); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                    try { BeginInvoke((Action)(() => { e.Hash = hash; e.HashFailed = hash == null; ShowDetail(); })); } catch (InvalidOperationException) { }
                });
        }

        private void ShowDetail()
        {
            var e = _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as DownloadEntry : null;
            if (e == null)
            {
                _detailTitle.Text = "Select a download to see details.";
                _detailZone.Text = "Programs and archives also get a SHA-256 you can compare with the one on the download page.";
                _hashRow.Visible = false;
                return;
            }
            _detailTitle.Text = e.Name + (e.MovedFrom != null ? "  (sorted into " + Path.GetFileName(Path.GetDirectoryName(e.Path)) + ")" : "");
            _detailZone.Text = e.Zone.StatusText + (e.Source.Length > 0 ? "  \u00b7  from " + e.Source : "");
            _hashRow.Visible = e.NeedsSafetyInfo;
            if (e.NeedsSafetyInfo)
            {
                _hashBox.Text = e.Hash ?? (e.HashFailed ? "Could not read the file to calculate it." : "Calculating\u2026");
                _copyHash.Enabled = e.Hash != null;
            }
        }

        // ---- sorting undo / startup ----

        private void UpdateUndo()
        {
            _undo.Enabled = _sorter.MoveCount > 0;
        }

        private void UndoLast()
        {
            string message;
            bool ok;
            lock (_sorter) ok = _sorter.UndoLast(out message);
            _status.Show(ok ? StatusKind.Success : StatusKind.Warning, message);
            UpdateUndo();
        }

        private void ToggleStartup()
        {
            try
            {
                if (_startup.Checked) _startupEntry.Enable(Application.ExecutablePath);
                else _startupEntry.Disable();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                _loadingChecks = true;
                _startup.Checked = !_startup.Checked;
                _loadingChecks = false;
                _status.Show(StatusKind.Error, "Windows did not allow this change.", "Start with Windows was not changed.");
            }
        }

        // ---- sample data for screenshots (WUH_SAMPLE) ----

        private void LoadSample()
        {
            _folderLabel.Text = "Downloads: C:\\Users\\Sample\\Downloads";
            _sorter_Reset();
            var now = new DateTime(2026, 12, 21, 14, 32, 0);
            void Add(string name, long size, string zoneText, bool safety, string hash, int minutesAgo)
            {
                var z = ZoneInfo.Parse(zoneText);
                var e = new DownloadEntry { Path = "C:\\Users\\Sample\\Downloads\\" + name, Name = name, Size = size, TypeText = Rules.TypeText(name), Time = now.AddMinutes(-minutesAgo), Zone = z, NeedsSafetyInfo = safety, Hash = hash };
                var item = new ListViewItem(e.Name) { Tag = e };
                item.SubItems.Add(Rules.FormatSize(e.Size));
                item.SubItems.Add(e.TypeText);
                item.SubItems.Add(e.Time.ToString("HH:mm"));
                item.SubItems.Add(e.Source);
                _list.Items.Add(item);
            }
            Add("SampleInstaller-2.4.1.exe", 48_300_000, "[ZoneTransfer]\nZoneId=3\nHostUrl=https://downloads.example.com/files/setup.exe\n", true, "9f2c4e7a1b3d58e06a7c91d4b2f0e8a35c6d7e19f4a0b2c83d5e6f71a8b9c0d2", 0);
            Add("holiday-photos.zip", 212_000_000, "[ZoneTransfer]\nZoneId=3\nReferrerUrl=https://photos.example.org/album/12\n", true, "3b8d1f6a0c9e24d7a5b1c8e3f60a92d4c7e5b8a1d3f9062e4c7a5b8d1e0f3a6c", 6);
            Add("invoice-march.pdf", 182_000, "[ZoneTransfer]\nZoneId=3\nHostUrl=https://billing.example.net/get\n", false, null, 21);
            Add("wallpaper.png", 3_400_000, "[ZoneTransfer]\nZoneId=3\nHostUrl=https://images.example.com/w.png\n", false, null, 44);
            Add("notes.txt", 2_100, "", false, null, 73);
            _list.Items[0].Selected = true;
            _status.Show(StatusKind.Success, "Watching your Downloads folder.", "A file counts as finished when it has stopped changing for 3 seconds.");
        }

        private void _sorter_Reset() { _undo.Enabled = false; }
    }
}
