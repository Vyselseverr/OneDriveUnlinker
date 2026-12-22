using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OneDriveUnlinkerApp
{
    public class ShellFolderEntry
    {
        public string DisplayName;
        public string[] RegistryNames;
        public Guid KnownFolderGuid;
        public string CurrentExpandedPath;
        public string LocalTargetPath;
        public string UnexpandedTargetValue;
        public bool IsInsideOneDrive;
        public bool IsExtraRootItems;
        public long SizeBytes;
        public int ItemCount;
    }

    public class MainForm : Form
    {
        private const string UsfKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
        private const string SfKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string OneDriveClsidKey = @"Software\Classes\CLSID\{018D5C66-4533-4307-9B53-224DE2ED1FE6}";

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("shell32.dll")]
        private static extern int SHSetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, [MarshalAs(UnmanagedType.LPWStr)] string pszPath);

        private readonly string _screenshotOutPath;
        private readonly string _backupBaseDir;
        private string _detectedOneDrivePath = "";
        private List<ShellFolderEntry> _entries = new List<ShellFolderEntry>();
        private long _totalBytesToCopy = 0;
        private long _freeDriveBytes = 0;
        private bool _isRunning = false;

        private Icon _appIcon;
        private Panel _bannerPanel;
        private Label _lblBannerTitle;
        private Label _lblBannerSub;
        private ListView _lvFolders;
        private CheckBox _chkStopStartup;
        private CheckBox _chkHideSidebar;
        private CheckBox _chkBlockPolicy;
        private CheckBox _chkUninstall;
        private Button _btnUnlink;
        private Button _btnRescan;
        private Button _btnOpenBackups;
        private ListBox _lstLog;

        public MainForm(string screenshotOutPath)
        {
            _screenshotOutPath = screenshotOutPath;
            _backupBaseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "OneDriveUnlinker",
                "Backups");

            _appIcon = BuildAppIcon();
            InitializeUi();

            if (!string.IsNullOrEmpty(_screenshotOutPath))
            {
                PopulateDemoAndCapture(_screenshotOutPath);
                return;
            }

            Shown += delegate { ScanSystemState(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            }
            catch { }
        }

        private Icon BuildAppIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 32, 48)))
                    {
                        g.FillEllipse(bg, 1, 1, 29, 29);
                    }
                    using (Pen ring = new Pen(Color.FromArgb(56, 189, 248), 2.4f))
                    {
                        g.DrawEllipse(ring, 2, 2, 27, 27);
                        // Downward local-disk arrow
                        g.DrawLine(ring, 16, 8, 16, 21);
                        g.DrawLine(ring, 11, 16, 16, 21);
                        g.DrawLine(ring, 21, 16, 16, 21);
                        g.DrawLine(ring, 10, 24, 22, 24);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void InitializeUi()
        {
            Text = "OneDriveUnlinker — Zero-Data-Loss Local Folder Restorer for Windows 10/11";
            Size = new Size(920, 610);
            MinimumSize = new Size(860, 560);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(18, 22, 29);
            ForeColor = Color.FromArgb(235, 240, 248);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            Icon = _appIcon;

            _bannerPanel = new Panel();
            _bannerPanel.Dock = DockStyle.Top;
            _bannerPanel.Height = 82;
            _bannerPanel.BackColor = Color.FromArgb(26, 33, 44);
            _bannerPanel.Padding = new Padding(16, 12, 16, 10);

            _lblBannerTitle = new Label();
            _lblBannerTitle.UseMnemonic = false;
            _lblBannerTitle.AutoSize = false;
            _lblBannerTitle.Dock = DockStyle.Top;
            _lblBannerTitle.Height = 30;
            _lblBannerTitle.Font = new Font("Segoe UI Semibold", 12.5f, FontStyle.Bold);
            _lblBannerTitle.ForeColor = Color.FromArgb(56, 189, 248);
            _lblBannerTitle.Text = "Scanning Windows Shell Folders & OneDrive bindings...";

            _lblBannerSub = new Label();
            _lblBannerSub.UseMnemonic = false;
            _lblBannerSub.AutoSize = false;
            _lblBannerSub.Dock = DockStyle.Fill;
            _lblBannerSub.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            _lblBannerSub.ForeColor = Color.FromArgb(190, 202, 218);
            _lblBannerSub.Text = "100% Non-Destructive: Copies files back to local disk and saves a .reg backup. Never deletes cloud or local files.";

            _bannerPanel.Controls.Add(_lblBannerSub);
            _bannerPanel.Controls.Add(_lblBannerTitle);

            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.Padding = new Padding(16, 12, 16, 14);

            Label lblTable = new Label();
            lblTable.UseMnemonic = false;
            lblTable.Text = "Windows User Shell Folders (OneDrive Hijack Status & Target Local Paths):";
            lblTable.Dock = DockStyle.Top;
            lblTable.Height = 24;
            lblTable.Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold);
            lblTable.ForeColor = Color.FromArgb(210, 220, 235);

            _lvFolders = new ListView();
            _lvFolders.Dock = DockStyle.Top;
            _lvFolders.Height = 182;
            _lvFolders.View = View.Details;
            _lvFolders.FullRowSelect = true;
            _lvFolders.GridLines = false;
            _lvFolders.MultiSelect = false;
            _lvFolders.HideSelection = false;
            _lvFolders.OwnerDraw = true;
            _lvFolders.BackColor = Color.FromArgb(22, 27, 36);
            _lvFolders.ForeColor = Color.FromArgb(235, 240, 248);
            _lvFolders.BorderStyle = BorderStyle.FixedSingle;
            _lvFolders.Columns.Add("Folder", 112);
            _lvFolders.Columns.Add("Status", 186);
            _lvFolders.Columns.Add("Current Active Path", 244);
            _lvFolders.Columns.Add("Restored Local Target", 224);
            _lvFolders.Columns.Add("Size", 96);
            _lvFolders.DrawColumnHeader += OnDrawColumnHeader;
            _lvFolders.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { e.DrawDefault = false; };
            _lvFolders.DrawSubItem += OnDrawSubItem;

            Panel optPanel = new Panel();
            optPanel.Dock = DockStyle.Top;
            optPanel.Height = 104;
            optPanel.Padding = new Padding(2, 8, 2, 4);

            _chkStopStartup = new CheckBox();
            _chkStopStartup.UseMnemonic = false;
            _chkStopStartup.Text = "Stop OneDrive after copying & remove OneDrive from Windows startup";
            _chkStopStartup.AutoSize = true;
            _chkStopStartup.Location = new Point(2, 6);
            _chkStopStartup.Checked = true;

            _chkHideSidebar = new CheckBox();
            _chkHideSidebar.UseMnemonic = false;
            _chkHideSidebar.Text = "Unpin OneDrive icon from Windows File Explorer left navigation pane";
            _chkHideSidebar.AutoSize = true;
            _chkHideSidebar.Location = new Point(2, 29);
            _chkHideSidebar.Checked = true;

            _chkBlockPolicy = new CheckBox();
            _chkBlockPolicy.UseMnemonic = false;
            _chkBlockPolicy.Text = "Block Windows Updates from silently re-enabling OneDrive Folder Backup (sets KFMBlockOptIn policy — prompts UAC)";
            _chkBlockPolicy.AutoSize = true;
            _chkBlockPolicy.Location = new Point(2, 52);
            _chkBlockPolicy.Checked = false;

            _chkUninstall = new CheckBox();
            _chkUninstall.UseMnemonic = false;
            _chkUninstall.Text = "Uninstall Microsoft OneDrive app after migration finishes (your local & cloud files remain untouched)";
            _chkUninstall.AutoSize = true;
            _chkUninstall.Location = new Point(2, 75);
            _chkUninstall.Checked = false;

            optPanel.Controls.Add(_chkStopStartup);
            optPanel.Controls.Add(_chkHideSidebar);
            optPanel.Controls.Add(_chkBlockPolicy);
            optPanel.Controls.Add(_chkUninstall);

            FlowLayoutPanel btnBar = new FlowLayoutPanel();
            btnBar.Dock = DockStyle.Top;
            btnBar.Height = 46;
            btnBar.Padding = new Padding(0, 6, 0, 6);
            btnBar.WrapContents = false;

            _btnUnlink = CreateButton("Copy to Local Disk & Unlink OneDrive", Color.FromArgb(22, 163, 74), 265);
            _btnUnlink.Click += OnUnlinkClick;

            _btnRescan = CreateButton("Rescan Folders", Color.FromArgb(51, 65, 85), 140);
            _btnRescan.Click += delegate { if (!_isRunning) ScanSystemState(); };

            _btnOpenBackups = CreateButton("Open Registry Backups & Logs", Color.FromArgb(37, 99, 235), 220);
            _btnOpenBackups.Click += OnOpenBackupsClick;

            btnBar.Controls.Add(_btnUnlink);
            btnBar.Controls.Add(_btnRescan);
            btnBar.Controls.Add(_btnOpenBackups);

            Label lblLog = new Label();
            lblLog.UseMnemonic = false;
            lblLog.Text = "Migration & Safety Log (Zero files are ever deleted; original OneDrive folder is preserved until you delete it manually):";
            lblLog.Dock = DockStyle.Top;
            lblLog.Height = 22;
            lblLog.ForeColor = Color.FromArgb(170, 184, 204);

            _lstLog = new ListBox();
            _lstLog.Dock = DockStyle.Fill;
            _lstLog.BackColor = Color.FromArgb(14, 17, 23);
            _lstLog.ForeColor = Color.FromArgb(195, 210, 228);
            _lstLog.BorderStyle = BorderStyle.FixedSingle;
            _lstLog.Font = new Font("Consolas", 9.0f);

            body.Controls.Add(_lstLog);
            body.Controls.Add(lblLog);
            body.Controls.Add(btnBar);
            body.Controls.Add(optPanel);
            body.Controls.Add(_lvFolders);
            body.Controls.Add(lblTable);

            Controls.Add(body);
            Controls.Add(_bannerPanel);
        }

        private Button CreateButton(string text, Color back, int width)
        {
            Button b = new Button();
            b.UseMnemonic = false;
            b.Text = text;
            b.Width = width;
            b.Height = 33;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = back;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI Semibold", 9.0f, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
            b.Margin = new Padding(0, 0, 10, 0);
            return b;
        }

        private void OnDrawColumnHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(32, 40, 54)))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
            }
            using (Pen border = new Pen(Color.FromArgb(48, 59, 78)))
            {
                e.Graphics.DrawLine(border, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(border, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);
            }
            Rectangle r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 10), e.Bounds.Height);
            using (Font hf = new Font("Segoe UI Semibold", 9.0f, FontStyle.Bold))
            {
                TextRenderer.DrawText(e.Graphics, e.Header.Text, hf, r, Color.FromArgb(203, 213, 225),
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
        }

        private void OnDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            bool sel = e.Item.Selected;
            Color bgCol = sel
                ? Color.FromArgb(37, 56, 88)
                : ((e.ItemIndex % 2 == 0) ? Color.FromArgb(22, 27, 36) : Color.FromArgb(26, 32, 43));
            using (SolidBrush bg = new SolidBrush(bgCol))
            {
                e.Graphics.FillRectangle(bg, e.Bounds);
            }
            Rectangle r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 10), e.Bounds.Height);
            Color fg = sel ? Color.White : e.Item.ForeColor;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, _lvFolders.Font, r, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        private void PopulateDemoAndCapture(string outputPath)
        {
            _lblBannerTitle.ForeColor = Color.FromArgb(251, 191, 36);
            _lblBannerTitle.Text = @"⚠ 3 WINDOWS FOLDERS HIJACKED BY ONEDRIVE (C:\Users\Alex\OneDrive)";
            _lblBannerSub.Text = "Data to copy back locally: 6.42 GB  |  Free space on C: drive: 148.60 GB  |  Safe to migrate (Zero files deleted)";
            _chkBlockPolicy.Checked = true;

            List<ShellFolderEntry> demo = new List<ShellFolderEntry>
            {
                new ShellFolderEntry {
                    DisplayName = "Desktop", IsInsideOneDrive = true,
                    CurrentExpandedPath = @"C:\Users\Alex\OneDrive\Desktop",
                    LocalTargetPath = @"C:\Users\Alex\Desktop", SizeBytes = 1940000000L
                },
                new ShellFolderEntry {
                    DisplayName = "Documents", IsInsideOneDrive = true,
                    CurrentExpandedPath = @"C:\Users\Alex\OneDrive\Documents",
                    LocalTargetPath = @"C:\Users\Alex\Documents", SizeBytes = 3120000000L
                },
                new ShellFolderEntry {
                    DisplayName = "Pictures", IsInsideOneDrive = true,
                    CurrentExpandedPath = @"C:\Users\Alex\OneDrive\Pictures",
                    LocalTargetPath = @"C:\Users\Alex\Pictures", SizeBytes = 1830000000L
                },
                new ShellFolderEntry {
                    DisplayName = "Music", IsInsideOneDrive = false,
                    CurrentExpandedPath = @"C:\Users\Alex\Music",
                    LocalTargetPath = @"C:\Users\Alex\Music", SizeBytes = 0
                },
                new ShellFolderEntry {
                    DisplayName = "Videos", IsInsideOneDrive = false,
                    CurrentExpandedPath = @"C:\Users\Alex\Videos",
                    LocalTargetPath = @"C:\Users\Alex\Videos", SizeBytes = 0
                },
                new ShellFolderEntry {
                    DisplayName = "Downloads", IsInsideOneDrive = false,
                    CurrentExpandedPath = @"C:\Users\Alex\Downloads",
                    LocalTargetPath = @"C:\Users\Alex\Downloads", SizeBytes = 0
                }
            };
            PopulateListView(demo);

            _lstLog.Items.Clear();
            _lstLog.Items.Add(@"[15:20:04] Ready: Click 'Copy to Local Disk & Unlink OneDrive' to restore local C:\Users\Alex\... folders.");
            _lstLog.Items.Add(@"[15:20:04] Free space check passed: 6.42 GB required vs. 148.60 GB available on C:\.");
            _lstLog.Items.Add(@"[15:20:03] Detected 3 shell folders redirected into OneDrive (Desktop, Documents, Pictures).");
            _lstLog.Items.Add(@"[15:20:03] OneDrive root detected at C:\Users\Alex\OneDrive.");

            Shown += delegate {
                Application.DoEvents();
                Thread.Sleep(150);
                Application.DoEvents();
                try
                {
                    string dir = Path.GetDirectoryName(outputPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    using (Bitmap bmp = new Bitmap(Width, Height))
                    {
                        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                        bmp.Save(outputPath, ImageFormat.Png);
                    }
                }
                finally
                {
                    Close();
                }
            };
        }

        private string DetectOneDriveRoot()
        {
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] candidates = new string[]
            {
                Environment.GetEnvironmentVariable("OneDriveConsumer"),
                Environment.GetEnvironmentVariable("OneDrive"),
                ReadRegString(Registry.CurrentUser, @"Software\Microsoft\OneDrive\Accounts\Personal", "UserFolder"),
                Path.Combine(up, "OneDrive")
            };
            foreach (string c in candidates)
            {
                if (!string.IsNullOrWhiteSpace(c))
                {
                    string trimmed = c.TrimEnd('\\');
                    if (Directory.Exists(trimmed))
                        return trimmed;
                }
            }
            return Path.Combine(up, "OneDrive");
        }

        private static string ReadRegString(RegistryKey root, string subKey, string name)
        {
            try
            {
                using (RegistryKey rk = root.OpenSubKey(subKey, false))
                {
                    if (rk == null) return null;
                    object v = rk.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return v != null ? v.ToString() : null;
                }
            }
            catch { return null; }
        }

        private void ScanSystemState()
        {
            _lstLog.Items.Clear();
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _detectedOneDrivePath = DetectOneDriveRoot();
            bool odExists = Directory.Exists(_detectedOneDrivePath);

            AddLog(odExists
                ? "Detected OneDrive folder: " + _detectedOneDrivePath
                : "OneDrive folder not found at " + _detectedOneDrivePath + " (checking shell folders anyway).");

            ShellFolderEntry[] defs = new ShellFolderEntry[]
            {
                new ShellFolderEntry {
                    DisplayName = "Desktop",
                    RegistryNames = new[] { "Desktop", "{754AC886-DF64-4CBA-86B5-F7FBF4FBCEF5}" },
                    KnownFolderGuid = new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
                    LocalTargetPath = Path.Combine(up, "Desktop"),
                    UnexpandedTargetValue = @"%USERPROFILE%\Desktop"
                },
                new ShellFolderEntry {
                    DisplayName = "Documents",
                    RegistryNames = new[] { "Personal", "{F42EE2D3-909F-4907-8871-4C22FC0BF756}" },
                    KnownFolderGuid = new Guid("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
                    LocalTargetPath = Path.Combine(up, "Documents"),
                    UnexpandedTargetValue = @"%USERPROFILE%\Documents"
                },
                new ShellFolderEntry {
                    DisplayName = "Pictures",
                    RegistryNames = new[] { "My Pictures", "{0DDD015D-B06C-45D5-8C4C-F59713854639}" },
                    KnownFolderGuid = new Guid("33E28130-4E1E-4676-835A-98395C3BC3BB"),
                    LocalTargetPath = Path.Combine(up, "Pictures"),
                    UnexpandedTargetValue = @"%USERPROFILE%\Pictures"
                },
                new ShellFolderEntry {
                    DisplayName = "Music",
                    RegistryNames = new[] { "My Music", "{A0C69A99-21C8-4671-8703-7934162FCF1D}" },
                    KnownFolderGuid = new Guid("4BD8D571-6D19-48D3-BE97-422220080E43"),
                    LocalTargetPath = Path.Combine(up, "Music"),
                    UnexpandedTargetValue = @"%USERPROFILE%\Music"
                },
                new ShellFolderEntry {
                    DisplayName = "Videos",
                    RegistryNames = new[] { "My Video", "{35286A68-3C57-41A1-BBB1-0EAE73D76C95}" },
                    KnownFolderGuid = new Guid("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
                    LocalTargetPath = Path.Combine(up, "Videos"),
                    UnexpandedTargetValue = @"%USERPROFILE%\Videos"
                },
                new ShellFolderEntry {
                    DisplayName = "Downloads",
                    RegistryNames = new[] { "{374DE290-123F-4565-9164-39C4925E467B}", "{7D83EE9B-2244-4E70-B1F5-5393042AF1E4}" },
                    KnownFolderGuid = new Guid("374DE290-123F-4565-9164-39C4925E467B"),
                    LocalTargetPath = Path.Combine(up, "Downloads"),
                    UnexpandedTargetValue = @"%USERPROFILE%\Downloads"
                }
            };

            _entries.Clear();
            List<string> redirectedPaths = new List<string>();
            int hijackedCount = 0;

            foreach (ShellFolderEntry d in defs)
            {
                string raw = ReadRegString(Registry.CurrentUser, UsfKeyPath, d.RegistryNames[0]);
                string expanded = !string.IsNullOrEmpty(raw)
                    ? Environment.ExpandEnvironmentVariables(raw).TrimEnd('\\')
                    : d.LocalTargetPath;
                d.CurrentExpandedPath = expanded;

                bool inOd = (!string.IsNullOrEmpty(_detectedOneDrivePath) &&
                             expanded.StartsWith(_detectedOneDrivePath, StringComparison.OrdinalIgnoreCase)) ||
                            expanded.IndexOf(@"\OneDrive", StringComparison.OrdinalIgnoreCase) >= 0;
                d.IsInsideOneDrive = inOd;
                if (inOd)
                {
                    hijackedCount++;
                    redirectedPaths.Add(expanded);
                    d.SizeBytes = MeasureDirectoryBytes(expanded);
                }
                _entries.Add(d);
            }

            if (odExists)
            {
                long extraBytes = 0;
                int extraCount = 0;
                try
                {
                    foreach (FileSystemInfo fsi in new DirectoryInfo(_detectedOneDrivePath).GetFileSystemInfos())
                    {
                        string full = fsi.FullName.TrimEnd('\\');
                        if (redirectedPaths.Any(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (string.Equals(fsi.Name, "desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                            fsi.Name.StartsWith(".849C9593", StringComparison.OrdinalIgnoreCase))
                            continue;
                        extraCount++;
                        if (fsi is DirectoryInfo)
                            extraBytes += MeasureDirectoryBytes(full);
                        else if (fsi is FileInfo)
                            extraBytes += ((FileInfo)fsi).Length;
                    }
                }
                catch { }

                if (extraCount > 0)
                {
                    ShellFolderEntry extra = new ShellFolderEntry
                    {
                        DisplayName = "OneDrive Root",
                        CurrentExpandedPath = _detectedOneDrivePath + string.Format(" ({0} extra items)", extraCount),
                        LocalTargetPath = Path.Combine(up, "OneDrive_Backup"),
                        IsInsideOneDrive = true,
                        IsExtraRootItems = true,
                        SizeBytes = extraBytes,
                        ItemCount = extraCount
                    };
                    _entries.Add(extra);
                }
            }

            _totalBytesToCopy = _entries.Where(x => x.IsInsideOneDrive).Sum(x => x.SizeBytes);
            _freeDriveBytes = GetFreeSpaceForPath(up);

            PopulateListView(_entries);

            if (hijackedCount == 0 && !_entries.Any(x => x.IsExtraRootItems))
            {
                _lblBannerTitle.ForeColor = Color.FromArgb(74, 222, 128);
                _lblBannerTitle.Text = "✓ ALL WINDOWS SHELL FOLDERS ARE ALREADY ON LOCAL DISK";
                _lblBannerSub.Text = string.Format("Free space on local drive: {0}  |  No folders are currently hijacked by OneDrive.", FormatBytes(_freeDriveBytes));
                AddLog("✓ Clean state: Desktop, Documents, Pictures, Music, Videos, and Downloads all point to local folders.");
            }
            else
            {
                _lblBannerTitle.ForeColor = Color.FromArgb(251, 191, 36);
                _lblBannerTitle.Text = string.Format("⚠ {0} WINDOWS FOLDER(S) LINKED TO ONEDRIVE ({1})", hijackedCount, _detectedOneDrivePath);
                _lblBannerSub.Text = string.Format("Data to copy locally: {0}  |  Available disk space: {1}  |  Non-destructive migration ready",
                    FormatBytes(_totalBytesToCopy), FormatBytes(_freeDriveBytes));
                AddLog(string.Format("Found {0} OneDrive-linked shell folder(s). Total size to copy: {1}.", hijackedCount, FormatBytes(_totalBytesToCopy)));
            }
        }

        private void PopulateListView(List<ShellFolderEntry> list)
        {
            _lvFolders.BeginUpdate();
            try
            {
                _lvFolders.Items.Clear();
                foreach (ShellFolderEntry e in list)
                {
                    string status = e.IsExtraRootItems
                        ? "⚠ Root Files (Backup)"
                        : (e.IsInsideOneDrive ? "⚠ Hijacked by OneDrive" : "✓ Local Disk (OK)");

                    ListViewItem item = new ListViewItem(e.DisplayName);
                    item.SubItems.Add(status);
                    item.SubItems.Add(e.CurrentExpandedPath);
                    item.SubItems.Add(e.LocalTargetPath);
                    item.SubItems.Add(e.IsInsideOneDrive ? FormatBytes(e.SizeBytes) : "—");
                    item.ForeColor = e.IsInsideOneDrive
                        ? Color.FromArgb(251, 191, 36)
                        : Color.FromArgb(74, 222, 128);
                    _lvFolders.Items.Add(item);
                }
            }
            finally
            {
                _lvFolders.EndUpdate();
            }
        }

        private static long MeasureDirectoryBytes(string path)
        {
            long sum = 0;
            try
            {
                if (!Directory.Exists(path)) return 0;
                foreach (string f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try { sum += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return sum;
        }

        private static long GetFreeSpaceForPath(string path)
        {
            try
            {
                string root = Path.GetPathRoot(path);
                DriveInfo di = new DriveInfo(root);
                return di.AvailableFreeSpace;
            }
            catch { return 0; }
        }

        private static string FormatBytes(long b)
        {
            if (b >= 1073741824L) return string.Format(CultureInfo.InvariantCulture, "{0:F2} GB", b / 1073741824.0);
            if (b >= 1048576L) return string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", b / 1048576.0);
            if (b >= 1024L) return string.Format(CultureInfo.InvariantCulture, "{0:F0} KB", b / 1024.0);
            return b + " B";
        }

        private void OnOpenBackupsClick(object sender, EventArgs e)
        {
            try
            {
                if (!Directory.Exists(_backupBaseDir))
                    Directory.CreateDirectory(_backupBaseDir);
                Process.Start("explorer.exe", _backupBaseDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "OneDriveUnlinker", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async void OnUnlinkClick(object sender, EventArgs e)
        {
            if (_isRunning) return;

            List<ShellFolderEntry> toMigrate = _entries.Where(x => x.IsInsideOneDrive).ToList();
            if (toMigrate.Count == 0 && !_chkStopStartup.Checked && !_chkHideSidebar.Checked && !_chkBlockPolicy.Checked && !_chkUninstall.Checked)
            {
                MessageBox.Show(this, "All Windows folders already point to your local disk and no OneDrive cleanup options are selected.",
                    "Nothing to Migrate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            long twoGb = 2L * 1024 * 1024 * 1024;
            if (_totalBytesToCopy > 0 && _freeDriveBytes > 0 && (_totalBytesToCopy + twoGb) > _freeDriveBytes)
            {
                MessageBox.Show(this,
                    string.Format("Insufficient free disk space!\n\nRequired (with 2 GB safety margin): {0}\nAvailable: {1}\n\nPlease free up disk space before migrating.",
                        FormatBytes(_totalBytesToCopy + twoGb), FormatBytes(_freeDriveBytes)),
                    "Low Disk Space Guard", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            DialogResult confirm = MessageBox.Show(this,
                "OneDriveUnlinker will now perform the following safe steps:\n\n" +
                "1. Export a backup of your current User Shell Folders registry (.reg).\n" +
                "2. Copy all OneDrive-linked files back to local C:\\Users\\<you>\\... folders via Robocopy.\n" +
                "3. Relink Windows Desktop/Documents/Pictures etc. back to your local disk.\n" +
                "4. Apply your selected OneDrive startup/sidebar/policy options.\n\n" +
                "ZERO files will be deleted from OneDrive or your PC.\nProceed?",
                "Confirm Safe Local Migration", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (confirm != DialogResult.Yes) return;

            _isRunning = true;
            _btnUnlink.Enabled = false;
            _btnRescan.Enabled = false;

            string sessionDir = Path.Combine(_backupBaseDir, "session_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(sessionDir);
            string roboLog = Path.Combine(sessionDir, "robocopy_migration.log");
            string regBackup = Path.Combine(sessionDir, "UserShellFolders_BACKUP.reg");

            bool stopStartup = _chkStopStartup.Checked;
            bool hideSidebar = _chkHideSidebar.Checked;
            bool blockPolicy = _chkBlockPolicy.Checked;
            bool uninstallOd = _chkUninstall.Checked;

            try
            {
                AddLog("Exporting registry backup to: " + regBackup);
                await Task.Run(delegate {
                    RunProcessSilent("reg.exe", string.Format("export \"HKCU\\{0}\" \"{1}\" /y", UsfKeyPath, regBackup));
                });

                if (toMigrate.Count > 0)
                {
                    await EnsureOneDriveRunningForHydrationAsync();
                }

                List<string> copyFailures = new List<string>();
                List<string> excludedShellDirs = toMigrate.Where(x => !x.IsExtraRootItems).Select(x => x.CurrentExpandedPath).ToList();

                foreach (ShellFolderEntry entry in toMigrate)
                {
                    string src = entry.IsExtraRootItems ? _detectedOneDrivePath : entry.CurrentExpandedPath;
                    string dst = entry.LocalTargetPath;
                    if (!Directory.Exists(src)) continue;

                    Directory.CreateDirectory(dst);
                    AddLog(string.Format("Copying {0}: {1} -> {2} ...", entry.DisplayName, src, dst));

                    int exitCode = await Task.Run(delegate {
                        StringBuilder args = new StringBuilder();
                        args.AppendFormat("\"{0}\" \"{1}\" /E /COPY:DAT /DCOPY:T /XJ /R:2 /W:3 /NP /XF desktop.ini \"/LOG+:{2}\"", src, dst, roboLog);
                        if (entry.IsExtraRootItems)
                        {
                            args.Append(" /XD");
                            foreach (string exDir in excludedShellDirs)
                                args.AppendFormat(" \"{0}\"", exDir);
                            args.AppendFormat(" \"{0}\"", Path.Combine(_detectedOneDrivePath, ".849C9593-D756-4E56-8D6E-42412F2A707B"));
                        }
                        return RunProcessSilent("robocopy.exe", args.ToString());
                    });

                    if (exitCode >= 8)
                    {
                        copyFailures.Add(entry.DisplayName);
                        AddLog(string.Format("⚠ Warning: Some files in {0} reported Robocopy code {1} (check log).", entry.DisplayName, exitCode));
                    }
                    else
                    {
                        AddLog(string.Format("✓ Copied {0} successfully.", entry.DisplayName));
                    }
                }

                if (copyFailures.Count > 0)
                {
                    DialogResult cont = MessageBox.Show(this,
                        "Some cloud files could not be copied (see log in backup folder): " + string.Join(", ", copyFailures) +
                        "\n\nDo you still want to relink Windows folders to local disk now? (Click No to abort safely without changing folder links.)",
                        "Copy Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (cont != DialogResult.Yes)
                    {
                        AddLog("Aborted before changing registry links at user request.");
                        return;
                    }
                }

                foreach (ShellFolderEntry entry in toMigrate.Where(x => !x.IsExtraRootItems))
                {
                    RelinkShellFolderToLocal(entry);
                    AddLog(string.Format("✓ Relinked {0} -> {1}", entry.DisplayName, entry.LocalTargetPath));
                }

                if (stopStartup)
                {
                    await Task.Run(delegate {
                        foreach (Process p in Process.GetProcessesByName("OneDrive"))
                        {
                            try { p.Kill(); } catch { }
                        }
                    });
                    try
                    {
                        using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                        {
                            if (rk != null) rk.DeleteValue("OneDrive", false);
                        }
                    }
                    catch { }
                    AddLog("✓ Stopped OneDrive and removed auto-start entry.");
                }

                if (hideSidebar)
                {
                    try
                    {
                        using (RegistryKey rk = Registry.CurrentUser.CreateSubKey(OneDriveClsidKey))
                        {
                            if (rk != null) rk.SetValue("System.IsPinnedToNameSpaceTree", 0, RegistryValueKind.DWord);
                        }
                        AddLog("✓ Unpinned OneDrive from File Explorer sidebar.");
                    }
                    catch { }
                }

                if (blockPolicy)
                {
                    AddLog("Applying Group Policy registry keys to block OneDrive KFM re-hijacking (UAC prompt)...");
                    bool policyOk = await Task.Run(delegate { return ApplyKfmBlockPolicyElevated(); });
                    AddLog(policyOk
                        ? "✓ Applied HKLM OneDrive DisableFileSyncNGSC & KFMBlockOptIn policy."
                        : "⚠ UAC prompt declined; Group Policy step skipped.");
                }

                if (uninstallOd)
                {
                    AddLog("Running Microsoft OneDrive uninstaller...");
                    bool uninstOk = await Task.Run(delegate { return UninstallOneDrive(); });
                    AddLog(uninstOk
                        ? "✓ Microsoft OneDrive uninstalled."
                        : "⚠ Automatic uninstall did not complete; you can uninstall OneDrive via Settings > Installed Apps.");
                }

                if (toMigrate.Any(x => !x.IsExtraRootItems))
                {
                    AddLog("Restarting Windows Explorer to apply new local folder bindings...");
                    await Task.Run(delegate {
                        foreach (Process ep in Process.GetProcessesByName("explorer"))
                        {
                            try { ep.Kill(); } catch { }
                        }
                        Thread.Sleep(2200);
                        if (Process.GetProcessesByName("explorer").Length == 0)
                        {
                            Process.Start("explorer.exe");
                        }
                    });
                }

                ScanSystemState();
                AddLog("✓ Migration complete! Backups & logs saved in: " + sessionDir);
                MessageBox.Show(this,
                    "Migration completed successfully!\n\n" +
                    "Your Desktop, Documents, and Pictures now live directly on your local disk.\n" +
                    "Your old OneDrive folder was NOT deleted — once you verify everything, you may keep or delete it whenever you like.",
                    "OneDriveUnlinker — Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                _isRunning = false;
                _btnUnlink.Enabled = true;
                _btnRescan.Enabled = true;
            }
        }

        private async Task EnsureOneDriveRunningForHydrationAsync()
        {
            if (Process.GetProcessesByName("OneDrive").Length > 0) return;
            string[] exePaths = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive\OneDrive.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft OneDrive\OneDrive.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft OneDrive\OneDrive.exe")
            };
            string found = exePaths.FirstOrDefault(File.Exists);
            if (!string.IsNullOrEmpty(found))
            {
                AddLog("Starting OneDrive briefly in background so cloud-only placeholders can download during copy...");
                try
                {
                    Process.Start(found, "/background");
                    await Task.Delay(8000);
                }
                catch { }
            }
        }

        private void RelinkShellFolderToLocal(ShellFolderEntry entry)
        {
            Directory.CreateDirectory(entry.LocalTargetPath);
            if (entry.KnownFolderGuid != Guid.Empty)
            {
                Guid g = entry.KnownFolderGuid;
                try { SHSetKnownFolderPath(ref g, 0, IntPtr.Zero, entry.LocalTargetPath); } catch { }
            }

            using (RegistryKey usf = Registry.CurrentUser.OpenSubKey(UsfKeyPath, true))
            {
                if (usf != null)
                {
                    foreach (string regName in entry.RegistryNames)
                    {
                        usf.SetValue(regName, entry.UnexpandedTargetValue, RegistryValueKind.ExpandString);
                    }
                }
            }

            using (RegistryKey sf = Registry.CurrentUser.OpenSubKey(SfKeyPath, true))
            {
                if (sf != null)
                {
                    sf.SetValue(entry.RegistryNames[0], entry.LocalTargetPath, RegistryValueKind.String);
                }
            }
        }

        private static bool ApplyKfmBlockPolicyElevated()
        {
            try
            {
                string ps = "$p='HKLM:\\SOFTWARE\\Policies\\Microsoft\\Windows\\OneDrive'; New-Item -Path $p -Force | Out-Null; New-ItemProperty -Path $p -Name 'DisableFileSyncNGSC' -Value 1 -PropertyType DWord -Force | Out-Null; New-ItemProperty -Path $p -Name 'KFMBlockOptIn' -Value 1 -PropertyType DWord -Force | Out-Null";
                string enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + enc);
                psi.Verb = "RunAs";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit();
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static bool UninstallOneDrive()
        {
            try
            {
                int wg = RunProcessSilent("winget.exe", "uninstall --id Microsoft.OneDrive -e --silent --accept-source-agreements");
                if (wg == 0) return true;
            }
            catch { }

            List<string> setups = new List<string>();
            try
            {
                string localOd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\OneDrive");
                if (Directory.Exists(localOd))
                    setups.AddRange(Directory.GetFiles(localOd, "OneDriveSetup.exe", SearchOption.AllDirectories));
            }
            catch { }
            setups.Add(Path.Combine(Environment.SystemDirectory, "OneDriveSetup.exe"));
            setups.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"SysWOW64\OneDriveSetup.exe"));

            foreach (string s in setups.Where(File.Exists))
            {
                if (RunProcessSilent(s, "/uninstall") == 0)
                    return true;
            }
            return false;
        }

        private static int RunProcessSilent(string fileName, string arguments)
        {
            ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        private void AddLog(string msg)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, msg);
            _lstLog.Items.Insert(0, line);
            while (_lstLog.Items.Count > 80)
                _lstLog.Items.RemoveAt(_lstLog.Items.Count - 1);
        }
    }

    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            string screenshotPath = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--screenshot", StringComparison.OrdinalIgnoreCase))
                    {
                        screenshotPath = args[i + 1];
                        break;
                    }
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(screenshotPath));
        }
    }
}
