using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Lain {
    public sealed partial class MainForm : Form {
        readonly string _latestVersionLink = "https://raw.githubusercontent.com/hellzerg/lain/master/version.txt";

        readonly string _noNewVersionMessage = "You already have the latest version!";
        readonly string _betaVersionMessage = "You are using an experimental version!";
        const string MainWindowTitle = "Lain - Military-grade password manager";

        const int ONE_MINUTE_IN_MILLISECONDS = 60000;

        bool IsDialogOpen = false;

        internal static List<LainAccount> Accounts = new List<LainAccount>();
        internal static VaultKey Key;

        internal static bool IsLockPending
        {
            get
            {
                MainForm main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
                return main != null && main._lockPending;
            }
        }

        // Installs the key (and accounts) produced by a re-key; the list rows hold account references, so it is rebuilt.
        // False when the vault was locked meanwhile (the files on disk are already updated).
        internal static bool ReplaceVault(VaultKey oldKey, VaultKey newKey, List<LainAccount> accounts)
        {
            if (Key != oldKey)
            {
                newKey.Dispose();
                return false;
            }

            List<LainAccount> previous = Accounts;
            Key = newKey;
            Accounts = accounts;
            if (!ReferenceEquals(oldKey, newKey)) oldKey.Dispose();
            if (!ReferenceEquals(previous, accounts))
            {
                HashSet<LainAccount> kept = new HashSet<LainAccount>(accounts);
                foreach (LainAccount a in previous) if (!kept.Contains(a)) a.Forget();
            }

            MainForm main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (main != null) main.LoadAccounts();
            return true;
        }

        bool _suppressSearch = false;

        enum ListSort { Name, RecentlyUsed, RecentlyModified }

        // Account filters reuse the existing encrypted Favorite and LastUsed metadata.
        bool _filterFavorites;
        bool _filterRecentlyAccessed;
        string _filterTag;
        ListSort _sort = ListSort.Name;
        DataGridViewColumn _nameSortColumn;
        ListSortDirection _nameSortDirection = ListSortDirection.Ascending;
        readonly ContextMenuStrip _viewMenu = new ContextMenuStrip();
        readonly ToolStripMenuItem _tagsMenuItem = new ToolStripMenuItem("Tags");
        readonly ToolStripMenuItem _copyLinkMenuItem = new ToolStripMenuItem("Copy website address");
        readonly ToolStripMenuItem _keyboardShortcutsMenuItem = new ToolStripMenuItem("Keyboard shortcuts");
        readonly ToolStripMenuItem _duplicateAccountMenuItem = new ToolStripMenuItem("Duplicate account");
        readonly ToolStripMenuItem _importAccountsMenuItem = new ToolStripMenuItem("Import from browser...");
        readonly ToolStripMenuItem _verifyVaultMenuItem = new ToolStripMenuItem("Verify vault integrity");
        readonly FlowLayoutPanel _navigationStrip = new FlowLayoutPanel();
        readonly Panel _navigationDivider = new Panel();
        const string AccountDragFormat = "Lain.AccountSelection";
        Point _accountDragStart;
        bool _accountDragPending;

        readonly DataGridViewTextBoxColumn _colCreated = new DataGridViewTextBoxColumn { HeaderText = "Created", Name = "ColCreated", ReadOnly = true, MinimumWidth = 60 };
        readonly DataGridViewTextBoxColumn _colModified = new DataGridViewTextBoxColumn { HeaderText = "Modified", Name = "ColModified", ReadOnly = true, MinimumWidth = 60 };

        enum VaultUiState { Saved, Pending, Saving, Failed }
        VaultUiState _vaultUiState = VaultUiState.Saved;
        readonly FlowLayoutPanel _statusIndicators = new FlowLayoutPanel();
        readonly FluentLabel _lblVaultSaveState = new FluentLabel();
        readonly FluentLabel _lblAutoLockStatus = new FluentLabel();
        readonly FluentLabel _lblClipboardStatus = new FluentLabel();

        // typing is coalesced into one list rebuild; "last used" stamps are saved in one write
        const int SaveDebounceInterval = 2000;
        const int LockSaveRetryInterval = 5000;
        readonly Timer _searchTimer = new Timer { Interval = 120 };
        readonly Timer _saveTimer = new Timer { Interval = SaveDebounceInterval };
        readonly Timer _idleTimer = new Timer { Interval = 5000 };
        bool _savePending;
        bool _lockPending;
        Panel _lockPendingOverlay;
        Card _lockPendingCard;
        FluentLabel _lockPendingTitle;
        FluentLabel _lockPendingMessage;
        FluentLabel _lockPendingStatus;
        ModernButton _retryLockPendingButton;
        Font _accountFont;
        Font _accountTitleFont;
        Font _accountHeaderFont;
        Font _passwordFont;

        const int WM_SETREDRAW = 0x000B;
        const int WM_SETTINGCHANGE = 0x001A;
        const int WM_THEMECHANGED = 0x031A;

        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO {
            internal uint cbSize;
            internal uint dwTime;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        bool _systemEventsSubscribed;
        bool _isLocking;
        bool _isClosing;
        bool _isCheckingForUpdate;
        WebClient _updateClient;
        static bool _startupUpdateCheckStarted;

        internal MainForm(VaultKey key, List<LainAccount> accounts)
        {
            InitializeComponent();
            Disposed += (s, e) =>
            {
                SecureClipboard.StateChanged -= SecureClipboard_StateChanged;
                DisposeAccountFonts();
            };

            DoubleBuffered = true;
            KeyPreview = true;

            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

            SetupChrome();
            Options.ApplyTheme(this);
            FixColors();
            InitializeLockPendingOverlay();
            InitializeQuickNavigation();
            InitializeStatusIndicators();
            SecureClipboard.StateChanged += SecureClipboard_StateChanged;

            TriggerTimer();
            UpdateAutoLockStatus();
            SetVaultUiState(VaultUiState.Saved);
            UpdateClipboardStatus();

            Key = key;
            Accounts = accounts ?? new List<LainAccount>();
            this.Text = MainWindowTitle;

            RestoreWindowState();
            SetFontSize();
            Resize += MainForm_Resize;
            DpiChanged += MainForm_DpiChanged;
            SubscribeSystemEvents();
            _idleTimer.Start();

            clearPic.Visible = false;
            Stopwatch loadTimer = Stopwatch.StartNew();
            LoadAccounts();
            loadTimer.Stop();
            Debug.WriteLine("[Lain.Perf] Initial account-list construction: " + loadTimer.ElapsedMilliseconds + " ms (" + Accounts.Count + " accounts)");
            Shown += MainForm_Shown;
        }

        private void InitializeLockPendingOverlay()
        {
            _lockPendingOverlay = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Fluent.Background,
                Visible = false,
                TabStop = true,
                AccessibleName = "Vault lock pending",
                AccessibleDescription = "The vault is concealed while Lain retries saving pending changes before locking."
            };

            _lockPendingCard = new Card { BackColor = Fluent.Surface, BorderColor = Fluent.Border };
            _lockPendingTitle = new FluentLabel
            {
                AutoSize = false,
                Font = Fluent.Display(18F),
                ForeColor = Fluent.Text,
                Text = "Lock pending",
                UseMnemonic = false,
                TabStop = false,
                AccessibleRole = AccessibleRole.StaticText
            };
            _lockPendingMessage = new FluentLabel
            {
                AutoSize = false,
                Font = Fluent.Ui(10.5F),
                ForeColor = Fluent.TextSecondary,
                Text = "Lain conceals its windows while active security operations finish and pending vault changes are saved. Your changes remain in memory until saving succeeds. Resolve any storage problem or retry below.",
                UseMnemonic = false,
                TabStop = false,
                AccessibleName = "Save required before locking",
                AccessibleRole = AccessibleRole.StaticText
            };
            _lockPendingStatus = new FluentLabel
            {
                AutoSize = false,
                Font = Fluent.Ui(9.5F),
                ForeColor = Fluent.Warning,
                Text = "Saving changes before locking…",
                UseMnemonic = false,
                TabStop = false,
                AccessibleName = "Lock save status",
                AccessibleRole = AccessibleRole.StatusBar
            };
            _retryLockPendingButton = new ModernButton
            {
                Text = "Retry save and lock",
                Variant = ButtonVariant.Primary,
                Size = new Size(190, 36),
                TabIndex = 0,
                AccessibleName = "Retry saving changes and lock the vault",
                AccessibleDescription = "Retry saving the pending vault changes. Lain will lock the vault when saving succeeds."
            };
            _retryLockPendingButton.Click += RetryLockPendingSave_Click;

            _lockPendingCard.Controls.Add(_lockPendingTitle);
            _lockPendingCard.Controls.Add(_lockPendingMessage);
            _lockPendingCard.Controls.Add(_lockPendingStatus);
            _lockPendingCard.Controls.Add(_retryLockPendingButton);
            _lockPendingOverlay.Controls.Add(_lockPendingCard);
            _lockPendingOverlay.Resize += (s, e) => LayoutLockPendingOverlay();
            Controls.Add(_lockPendingOverlay);
            _lockPendingOverlay.BringToFront();
            LayoutLockPendingOverlay();
        }

        private void LayoutLockPendingOverlay()
        {
            if (_lockPendingOverlay == null || _lockPendingCard == null) return;

            int margin = Fluent.Scale(this, 24);
            int width = Math.Min(Fluent.Scale(this, 560), Math.Max(Fluent.Scale(this, 300), _lockPendingOverlay.ClientSize.Width - margin * 2));
            int height = Fluent.Scale(this, 244);
            int padding = Fluent.Scale(this, 28);
            _lockPendingCard.Size = new Size(width, height);
            _lockPendingCard.Location = new Point(
                Math.Max(margin, (_lockPendingOverlay.ClientSize.Width - width) / 2),
                Math.Max(margin, (_lockPendingOverlay.ClientSize.Height - height) / 2));

            _lockPendingTitle.Location = new Point(padding, Fluent.Scale(this, 24));
            _lockPendingTitle.Size = new Size(width - padding * 2, Fluent.Scale(this, 34));
            _lockPendingMessage.Location = new Point(padding, Fluent.Scale(this, 72));
            _lockPendingMessage.Size = new Size(width - padding * 2, Fluent.Scale(this, 76));
            _lockPendingStatus.Location = new Point(padding, Fluent.Scale(this, 158));
            _lockPendingStatus.Size = new Size(width - padding * 2, Fluent.Scale(this, 24));
            _retryLockPendingButton.Size = new Size(Fluent.Scale(this, 190), Fluent.Scale(this, 36));
            _retryLockPendingButton.Location = new Point(width - padding - _retryLockPendingButton.Width, height - Fluent.Scale(this, 54));
        }

        private void SetupChrome()
        {
            BackColor = Fluent.Background;
            ForeColor = Fluent.Text;

            btnLock.Image = null;
            btnLock.Glyph = Fluent.Glyphs.VaultLock;

            searchBox.SetLeading(searchIcon);
            searchBox.SetEditor(txtSearch);
            searchBox.AddTrailing(clearPic);
            Fluent.SetPlaceholder(txtSearch, "Search accounts, usernames, websites or tags  (Ctrl+F)");
            txtSearch.AccessibleName = "Search accounts";
            txtSearch.AccessibleDescription = "Search account titles, usernames, website addresses and tags. Press Escape to clear.";
            AccountView.AccessibleName = "Saved accounts";
            AccountView.AccessibleDescription = "Saved account list. Select a row to copy, edit, open or delete an account.";
            btnView.AccessibleName = "Filter and sort accounts";
            btnLock.AccessibleName = "Lock vault";
            btnOptions.AccessibleName = "Settings";
            btnMore.AccessibleName = "More actions";
            btnAdd.AccessibleName = "Create a new account";
            btnCopyUser.AccessibleName = "Copy selected username";
            btnCopyPassword.AccessibleName = "Copy selected password";
            btnOpenLink.AccessibleName = "Open selected website";
            btnFavorite.AccessibleName = "Pin or unpin selected accounts";
            clearPic.AccessibleName = "Clear account search";
            clearPic.AccessibleDescription = "Clear the account search field";

            AccountView.ApplyColors(null, null);

            AccountView.Controls.Add(lblEmpty);
            lblEmpty.BackColor = Fluent.Surface;
            lblEmpty.ForeColor = Fluent.TextSecondary;
            AccountView.Resize += (s, e) => PositionEmptyState();
            AccountView.SortCompare += AccountView_SortCompare;
            AccountView.Sorted += AccountView_Sorted;
            AccountView.ColumnHeaderMouseClick += (s, e) => { if (_sort != ListSort.Name) { _sort = ListSort.Name; UpdateViewButton(); BuildQuickNavigation(); } };
            AccountView.MouseDown += AccountView_MouseDownForTagDrag;
            AccountView.MouseMove += AccountView_MouseMoveForTagDrag;
            AccountView.MouseUp += (s, e) => _accountDragPending = false;

            AccountView.Columns.AddRange(new DataGridViewColumn[] { _colCreated, _colModified });
            _searchTimer.Tick += (s, e) => { _searchTimer.Stop(); Search(); };
            _saveTimer.Tick += SaveTimer_Tick;
            _idleTimer.Tick += IdleTimer_Tick;
            components.Add(_searchTimer);
            components.Add(_saveTimer);
            components.Add(_idleTimer);

            lblStatus.ForeColor = Fluent.TextSecondary;
            lblHint.ForeColor = Fluent.Blend(Fluent.TextSecondary, Fluent.Background, 0.35f);
            lblHint.Visible = false;

            // The context menu reuses the same handlers as the action bar.
            _copyLinkMenuItem.Click += (s, e) => CopyLink();
            _duplicateAccountMenuItem.Click += (s, e) => DuplicateSelectedAccount();
            helperMenu.Items.Insert(helperMenu.Items.IndexOf(openLinkBtn), _copyLinkMenuItem);
            helperMenu.Items.Insert(helperMenu.Items.IndexOf(ediToolStripMenuItem) + 1, _duplicateAccountMenuItem);
            helperMenu.Items.Insert(helperMenu.Items.IndexOf(favoriteMenuItem), new ToolStripSeparator());

            // The placeholder gives the item its submenu arrow; real entries are built each time the menu opens.
            _tagsMenuItem.DropDownItems.Add(new ToolStripMenuItem("New tag\u2026"));
            helperMenu.Items.Insert(helperMenu.Items.IndexOf(favoriteMenuItem) + 1, _tagsMenuItem);
            helperMenu.Opening += (s, e) =>
            {
                BuildTagsMenu();
                _duplicateAccountMenuItem.Enabled = SelectedAccounts().Count == 1;
            };

            _importAccountsMenuItem.Click += ImportAccounts_Click;
            _keyboardShortcutsMenuItem.ShortcutKeyDisplayString = "F1";
            _keyboardShortcutsMenuItem.Click += (s, e) => ShowKeyboardShortcuts();
            moreMenu.Items.Insert(0, _importAccountsMenuItem);
            moreMenu.Items.Insert(1, new ToolStripSeparator());
            _verifyVaultMenuItem.Click += VerifyVaultIntegrity_Click;
            moreMenu.Items.Insert(moreMenu.Items.IndexOf(modifyRemoveAll), _verifyVaultMenuItem);
            moreMenu.Items.Insert(moreMenu.Items.IndexOf(btnAbout), _keyboardShortcutsMenuItem);

            Fluent.StyleMenu(helperMenu);
            Fluent.StyleMenu(moreMenu);
            Fluent.StyleMenu(_viewMenu);
            components.Add(_viewMenu);
            Fluent.SetMenuGlyph(copyToolStripMenuItem, Fluent.Glyphs.Contact, DeviceDpi);
            Fluent.SetMenuGlyph(toolStripMenuItem1, Fluent.Glyphs.Key, DeviceDpi);
            Fluent.SetMenuGlyph(_copyLinkMenuItem, Fluent.Glyphs.Copy, DeviceDpi);
            Fluent.SetMenuGlyph(openLinkBtn, Fluent.Glyphs.Link, DeviceDpi);
            Fluent.SetMenuGlyph(favoriteMenuItem, Fluent.Glyphs.Star, DeviceDpi);
            Fluent.SetMenuGlyph(_keyboardShortcutsMenuItem, Fluent.Glyphs.Info, DeviceDpi);
            Fluent.SetMenuGlyph(_duplicateAccountMenuItem, Fluent.Glyphs.Copy, DeviceDpi);
            Fluent.SetMenuGlyph(_tagsMenuItem, Fluent.Glyphs.Tag, DeviceDpi);
            Fluent.SetMenuGlyph(newToolStripMenuItem, Fluent.Glyphs.Add, DeviceDpi);
            Fluent.SetMenuGlyph(ediToolStripMenuItem, Fluent.Glyphs.Edit, DeviceDpi);
            Fluent.SetMenuGlyph(removeToolStripMenuItem, Fluent.Glyphs.Delete, DeviceDpi);
            Fluent.SetMenuGlyph(btnAnalyze, Fluent.Glyphs.Shield, DeviceDpi);
            Fluent.SetMenuGlyph(_importAccountsMenuItem, Fluent.Glyphs.Download, DeviceDpi);
            Fluent.SetMenuGlyph(modifyRemoveAll, Fluent.Glyphs.Clear, DeviceDpi);
            Fluent.SetMenuGlyph(btnUpdate, Fluent.Glyphs.Refresh, DeviceDpi);
            Fluent.SetMenuGlyph(btnAbout, Fluent.Glyphs.Info, DeviceDpi);
            removeToolStripMenuItem.ForeColor = Fluent.Danger;
            modifyRemoveAll.ForeColor = Fluent.Danger;

            Fluent.StyleToolTip(toolTip);
            toolTip.SetToolTip(btnAdd, "New account (Ctrl+N)");
            toolTip.SetToolTip(btnLock, "Lock vault (Ctrl+L)");
            toolTip.SetToolTip(btnOptions, "Settings (Ctrl+O)");
            toolTip.SetToolTip(btnMore, "More actions and keyboard shortcuts");
            toolTip.SetToolTip(btnView, "Filter and sort");
            toolTip.SetToolTip(btnFavorite, "Pin or unpin selected accounts (Ctrl+D)");
            toolTip.SetToolTip(btnCopyUser, "Copy username (Ctrl+Q)");
            toolTip.SetToolTip(btnCopyPassword, "Copy password (Ctrl+W)");
            toolTip.SetToolTip(btnOpenLink, "Open website in browser (Ctrl+E)");
            toolTip.SetToolTip(clearPic, "Clear search (Esc)");

            Fluent.Apply(this);
        }

        private void InitializeQuickNavigation()
        {
            actionBar.SuspendLayout();
            try
            {
                // Keep account actions and view filters in one horizontal toolbar.
                // The toolbar scrolls horizontally when the available width is insufficient.
                actionBar.AutoScroll = true;
                actionBar.WrapContents = false;
                actionBar.Height = Fluent.Scale(this, 60);
                actionBar.Padding = new Padding(
                    Fluent.Scale(this, 12), Fluent.Scale(this, 2),
                    Fluent.Scale(this, 16), Fluent.Scale(this, 2));

                _navigationStrip.Dock = DockStyle.None;
                _navigationStrip.AutoScroll = false;
                _navigationStrip.AutoSize = true;
                _navigationStrip.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                _navigationStrip.WrapContents = false;
                _navigationStrip.FlowDirection = FlowDirection.LeftToRight;
                _navigationStrip.Padding = Padding.Empty;
                _navigationStrip.Margin = new Padding(Fluent.Scale(this, 4), 0, Fluent.Scale(this, 4), 0);
                _navigationStrip.BackColor = Fluent.Background;
                _navigationStrip.TabStop = true;
                _navigationStrip.AccessibleName = "Account views and tag filters";

                _navigationDivider.BackColor = Fluent.Border;
                _navigationDivider.Margin = new Padding(
                    Fluent.Scale(this, 6), Fluent.Scale(this, 8),
                    Fluent.Scale(this, 6), Fluent.Scale(this, 8));
                _navigationDivider.Size = new Size(Fluent.Scale(this, 1), Fluent.Scale(this, 22));
                _navigationDivider.TabStop = false;
                _navigationDivider.AccessibleRole = AccessibleRole.Separator;

                actionBar.Controls.Add(_navigationDivider);
                actionBar.Controls.Add(_navigationStrip);
                // The first two controls are the credential-copy actions. Filters follow them.
                actionBar.Controls.SetChildIndex(_navigationDivider, 2);
                actionBar.Controls.SetChildIndex(_navigationStrip, 3);
            }
            finally
            {
                actionBar.ResumeLayout(true);
            }

            BuildQuickNavigation();
        }

        private ModernButton CreateNavigationButton(string text, string glyph, bool active, Action click)
        {
            int width = Math.Max(86, Math.Min(250, TextRenderer.MeasureText(text, Font).Width + (string.IsNullOrEmpty(glyph) ? 28 : 48)));
            ModernButton button = new ModernButton
            {
                AccessibleName = text,
                AutoSize = false,
                Glyph = glyph ?? string.Empty,
                Margin = new Padding(3, 2, 3, 2),
                Padding = new Padding(9, 0, 9, 0),
                Size = new Size(Fluent.Scale(this, width), Fluent.Scale(this, 34)),
                Text = text,
                Variant = active ? ButtonVariant.Secondary : ButtonVariant.Subtle
            };
            if (click != null) button.Click += (s, e) => click();
            return button;
        }

        private void ClearQuickNavigation()
        {
            foreach (Control old in _navigationStrip.Controls.Cast<Control>().ToList())
            {
                _navigationStrip.Controls.Remove(old);
                old.Dispose();
            }
        }

        private void BuildQuickNavigation()
        {
            if (Key == null || _navigationStrip.IsDisposed) return;

            _navigationStrip.SuspendLayout();
            try
            {
                ClearQuickNavigation();

                ModernButton allAccounts = CreateNavigationButton("All", Fluent.Glyphs.Filter,
                    !IsFiltered && _sort == ListSort.Name, ShowAllAccounts);
                allAccounts.AccessibleName = "All accounts";
                toolTip.SetToolTip(allAccounts, "Show all accounts");
                _navigationStrip.Controls.Add(allAccounts);

                ModernButton pinned = CreateNavigationButton("Pinned", Fluent.Glyphs.StarFill,
                    _filterFavorites, ShowPinnedAccounts);
                pinned.AccessibleName = "Pinned accounts";
                toolTip.SetToolTip(pinned, "Show pinned accounts");
                _navigationStrip.Controls.Add(pinned);

                ModernButton recent = CreateNavigationButton("Recent", null,
                    _filterRecentlyAccessed, ShowRecentlyAccessed);
                recent.AccessibleName = "Recently accessed accounts";
                toolTip.SetToolTip(recent, "Show recently accessed accounts");
                _navigationStrip.Controls.Add(recent);

                ModernButton edited = CreateNavigationButton("Edited", Fluent.Glyphs.Edit,
                    !_filterFavorites && !_filterRecentlyAccessed && _filterTag == null && _sort == ListSort.RecentlyModified,
                    ShowRecentlyEdited);
                edited.AccessibleName = "Recently edited accounts";
                toolTip.SetToolTip(edited, "Show recently edited accounts");
                _navigationStrip.Controls.Add(edited);

                Panel divider = new Panel
                {
                    BackColor = Fluent.Border,
                    Margin = new Padding(7, Fluent.Scale(this, 8), 7, Fluent.Scale(this, 8)),
                    Size = new Size(Fluent.Scale(this, 1), Fluent.Scale(this, 22))
                };
                _navigationStrip.Controls.Add(divider);

                List<string> tags = AllTags();
                if (tags.Count > 0)
                {
                    FluentLabel tagsTitle = new FluentLabel
                    {
                        AutoSize = true,
                        Font = Font,
                        ForeColor = Fluent.TextSecondary,
                        Margin = new Padding(5, Fluent.Scale(this, 10), 3, 0),
                        Text = "Tags"
                    };
                    _navigationStrip.Controls.Add(tagsTitle);
                }

                foreach (string tag in tags)
                {
                    string capturedTag = tag;
                    int count = Accounts.Count(a => HasTag(AccountMeta.Read(Key, a), capturedTag));
                    ModernButton button = CreateNavigationButton(tag + "  " + count, Fluent.Glyphs.Tag,
                        string.Equals(_filterTag, tag, StringComparison.OrdinalIgnoreCase),
                        () => FilterByTag(capturedTag));
                    button.AccessibleName = "Filter by tag " + tag + ", " + count + " accounts";
                    button.AllowDrop = true;
                    button.DragEnter += (s, e) =>
                    {
                        if (e.Data != null && e.Data.GetDataPresent(AccountDragFormat))
                        {
                            e.Effect = DragDropEffects.Copy;
                            button.Variant = ButtonVariant.Secondary;
                        }
                    };
                    button.DragLeave += (s, e) =>
                    {
                        button.Variant = string.Equals(_filterTag, capturedTag, StringComparison.OrdinalIgnoreCase)
                            ? ButtonVariant.Secondary : ButtonVariant.Subtle;
                    };
                    button.DragDrop += (s, e) =>
                    {
                        List<LainAccount> dropped = e.Data == null ? null : e.Data.GetData(AccountDragFormat) as List<LainAccount>;
                        button.Variant = string.Equals(_filterTag, capturedTag, StringComparison.OrdinalIgnoreCase)
                            ? ButtonVariant.Secondary : ButtonVariant.Subtle;
                        ApplyTagToAccounts(dropped, capturedTag);
                    };
                    toolTip.SetToolTip(button, "Click to filter. Drag selected accounts here to apply this tag.");
                    _navigationStrip.Controls.Add(button);
                }
            }
            finally
            {
                _navigationStrip.ResumeLayout(true);
            }
        }

        private void ShowAllAccounts()
        {
            _filterFavorites = false;
            _filterRecentlyAccessed = false;
            _filterTag = null;
            _sort = ListSort.Name;
            _nameSortColumn = AccountView.Columns[0];
            _nameSortDirection = ListSortDirection.Ascending;
            UpdateViewButton();
            LoadAccounts();
        }

        private void ShowPinnedAccounts()
        {
            _filterFavorites = true;
            _filterRecentlyAccessed = false;
            _filterTag = null;
            UpdateViewButton();
            LoadAccounts();
        }

        private void ShowRecentlyAccessed()
        {
            _filterFavorites = false;
            _filterRecentlyAccessed = true;
            _filterTag = null;
            _sort = ListSort.RecentlyUsed;
            UpdateViewButton();
            LoadAccounts();
        }

        private void ShowRecentlyEdited()
        {
            _filterFavorites = false;
            _filterRecentlyAccessed = false;
            _filterTag = null;
            _sort = ListSort.RecentlyModified;
            UpdateViewButton();
            LoadAccounts();
        }

        private void FilterByTag(string tag)
        {
            _filterFavorites = false;
            _filterRecentlyAccessed = false;
            _filterTag = tag;
            UpdateViewButton();
            LoadAccounts();
        }

        private void AccountView_MouseDownForTagDrag(object sender, MouseEventArgs e)
        {
            _accountDragPending = false;
            if (e.Button != MouseButtons.Left) return;

            DataGridView.HitTestInfo hit = AccountView.HitTest(e.X, e.Y);
            if (hit.RowIndex < 0) return;

            DataGridViewRow row = AccountView.Rows[hit.RowIndex];
            if (!row.Selected)
            {
                AccountView.ClearSelection();
                int columnIndex = hit.ColumnIndex >= 0 ? hit.ColumnIndex : 0;
                AccountView.CurrentCell = row.Cells[columnIndex];
                row.Selected = true;
            }

            _accountDragStart = e.Location;
            _accountDragPending = true;
        }

        private void AccountView_MouseMoveForTagDrag(object sender, MouseEventArgs e)
        {
            if (!_accountDragPending || e.Button != MouseButtons.Left) return;
            Size threshold = SystemInformation.DragSize;
            if (Math.Abs(e.X - _accountDragStart.X) < threshold.Width / 2 &&
                Math.Abs(e.Y - _accountDragStart.Y) < threshold.Height / 2) return;

            _accountDragPending = false;
            List<LainAccount> selected = SelectedAccounts();
            if (selected.Count == 0) return;

            DataObject data = new DataObject();
            data.SetData(AccountDragFormat, selected);
            AccountView.DoDragDrop(data, DragDropEffects.Copy);
        }

        private void ApplyTagToAccounts(List<LainAccount> droppedAccounts, string tag)
        {
            if (Key == null || droppedAccounts == null || string.IsNullOrWhiteSpace(tag)) return;
            List<LainAccount> targets = droppedAccounts
                .Where(a => a != null && Accounts.Contains(a))
                .Distinct()
                .ToList();
            if (targets.Count == 0) return;

            List<LainAccount> additions = targets.Where(a => !HasTag(AccountMeta.Read(Key, a), tag)).ToList();
            if (additions.Count == 0)
            {
                ShowToast("All selected accounts already have the " + tag + " tag", ToastKind.Information);
                return;
            }
            if (additions.Any(a => AccountMeta.Read(Key, a).Tags.Count >= AccountMeta.MaxTags))
            {
                ShowToast("One or more accounts reached the tag limit. No changes were made.", ToastKind.Warning);
                return;
            }

            foreach (LainAccount account in additions)
            {
                AccountMeta meta = AccountMeta.Read(Key, account).Clone();
                meta.Tags.Add(tag);
                AccountMeta.Write(Key, account, meta);
            }

            bool saved = Program.SaveSettings();
            LoadAccounts();
            ShowToast(saved
                ? string.Format("Applied {0} to {1} account{2}", tag, additions.Count, additions.Count == 1 ? string.Empty : "s")
                : "Tag changes are pending save", saved ? ToastKind.Success : ToastKind.Warning);
        }

        private void InitializeStatusIndicators()
        {
            _statusIndicators.AutoSize = true;
            _statusIndicators.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _statusIndicators.BackColor = statusBar.BackColor;
            _statusIndicators.Dock = DockStyle.Right;
            _statusIndicators.FlowDirection = FlowDirection.LeftToRight;
            _statusIndicators.Margin = Padding.Empty;
            _statusIndicators.Padding = Padding.Empty;
            _statusIndicators.WrapContents = false;
            _statusIndicators.TabStop = false;

            ConfigureStatusLabel(_lblVaultSaveState, "Vault session and save status");
            ConfigureStatusLabel(_lblAutoLockStatus, "Automatic lock status");
            ConfigureStatusLabel(_lblClipboardStatus, "Clipboard clear countdown");
            _lblClipboardStatus.Visible = false;

            _statusIndicators.Controls.Add(_lblVaultSaveState);
            _statusIndicators.Controls.Add(_lblAutoLockStatus);
            _statusIndicators.Controls.Add(_lblClipboardStatus);
            statusBar.Controls.Add(_statusIndicators);
            _statusIndicators.BringToFront();

            toolTip.SetToolTip(_lblVaultSaveState, "The vault is unlocked while this window is open. This indicator also shows whether its latest changes are saved. Press Ctrl+S to retry a failed or pending save.");
            toolTip.SetToolTip(_lblAutoLockStatus, "Automatic locking follows the timeout configured in Options.");
            toolTip.SetToolTip(_lblClipboardStatus, "Lain clears its clipboard content when the countdown expires, provided the clipboard has not been replaced.");
        }

        private void ConfigureStatusLabel(FluentLabel label, string accessibleName)
        {
            label.AutoSize = true;
            label.Font = lblStatus.Font;
            label.ForeColor = Fluent.TextSecondary;
            label.Margin = new Padding(9, 3, 9, 2);
            label.Name = accessibleName.Replace(" ", string.Empty);
            label.AccessibleName = accessibleName;
            label.AccessibleRole = AccessibleRole.StatusBar;
            label.TabStop = false;
            label.TextAlign = ContentAlignment.MiddleCenter;
        }

        private void SetVaultUiState(VaultUiState state)
        {
            _vaultUiState = state;
            if (_lblVaultSaveState.IsDisposed) return;

            switch (state)
            {
                case VaultUiState.Pending:
                    _lblVaultSaveState.Text = "Vault unlocked · Unsaved changes";
                    _lblVaultSaveState.ForeColor = Fluent.Warning;
                    _lblVaultSaveState.AccessibleDescription = "The vault is unlocked. Changes are waiting to be saved to the encrypted vault.";
                    break;
                case VaultUiState.Saving:
                    _lblVaultSaveState.Text = "Vault unlocked · Saving…";
                    _lblVaultSaveState.ForeColor = Fluent.Accent;
                    _lblVaultSaveState.AccessibleDescription = "The vault is unlocked and the encrypted vault is being written to disk.";
                    break;
                case VaultUiState.Failed:
                    _lblVaultSaveState.Text = "Vault unlocked · Save failed";
                    _lblVaultSaveState.ForeColor = Fluent.Danger;
                    _lblVaultSaveState.AccessibleDescription = "The vault remains unlocked, but the latest save failed. Resolve the storage problem and retry with Control plus S.";
                    break;
                default:
                    _lblVaultSaveState.Text = "Vault unlocked · Saved";
                    _lblVaultSaveState.ForeColor = Fluent.Success;
                    _lblVaultSaveState.AccessibleDescription = "The vault is unlocked and all committed vault changes have been saved.";
                    break;
            }

            _lblVaultSaveState.Refresh();
            _statusIndicators.Refresh();
        }

        private void UpdateAutoLockStatus()
        {
            if (_lblAutoLockStatus.IsDisposed) return;

            bool autoLock = Options.CurrentOptions.AutoLock;
            bool lockOnMinimize = Options.CurrentOptions.LockWhenMinimized;
            if (autoLock)
            {
                int minutes = Math.Max(1, Math.Min(1440, Options.CurrentOptions.Minutes));
                _lblAutoLockStatus.Text = "Auto-lock · " + minutes + " min";
                _lblAutoLockStatus.AccessibleDescription = "The vault locks after " + minutes + " minutes of inactivity." +
                    (lockOnMinimize ? " The vault also locks when the window is minimized." : string.Empty);
            }
            else if (lockOnMinimize)
            {
                _lblAutoLockStatus.Text = "Lock on minimize";
                _lblAutoLockStatus.AccessibleDescription = "The vault locks when the application window is minimized. Inactivity auto-lock is disabled.";
            }
            else
            {
                _lblAutoLockStatus.Text = "Auto-lock off";
                _lblAutoLockStatus.AccessibleDescription = "Inactivity auto-lock and lock on minimize are disabled.";
            }

            _lblAutoLockStatus.ForeColor = Fluent.TextSecondary;
            _statusIndicators.PerformLayout();
        }

        private void UpdateClipboardStatus()
        {
            if (IsDisposed || Disposing || _lblClipboardStatus.IsDisposed) return;

            int remainingSeconds;
            bool active = SecureClipboard.TryGetAutoClearRemainingSeconds(out remainingSeconds);
            _lblClipboardStatus.Visible = active;
            if (active)
            {
                _lblClipboardStatus.Text = remainingSeconds > 0
                    ? "Clipboard · " + remainingSeconds + "s"
                    : "Clipboard · clearing";
                _lblClipboardStatus.ForeColor = Fluent.TextSecondary;
                _lblClipboardStatus.AccessibleDescription = remainingSeconds > 0
                    ? "Lain-owned clipboard content will be cleared in " + remainingSeconds + " seconds."
                    : "Lain is clearing its clipboard content.";
            }
            else
            {
                _lblClipboardStatus.Text = string.Empty;
                _lblClipboardStatus.AccessibleDescription = "No Lain-owned clipboard countdown is active.";
            }
            _statusIndicators.PerformLayout();
        }

        private void SecureClipboard_StateChanged(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new MethodInvoker(UpdateClipboardStatus)); }
                catch (InvalidOperationException) { }
                return;
            }
            UpdateClipboardStatus();
        }

        internal static void NotifyVaultSaveStarted()
        {
            foreach (Form openForm in Application.OpenForms)
            {
                MainForm form = openForm as MainForm;
                if (form == null) continue;
                try { form.SetVaultUiState(VaultUiState.Saving); }
                catch (Exception ex) { Debug.WriteLine("[Lain.Status] Could not update save status: " + ex); }
                return;
            }
        }

        internal static void NotifyVaultSaveFailed()
        {
            foreach (Form openForm in Application.OpenForms)
            {
                MainForm form = openForm as MainForm;
                if (form == null) continue;
                try { form.SetVaultUiState(VaultUiState.Failed); }
                catch (Exception ex) { Debug.WriteLine("[Lain.Status] Could not update save status: " + ex); }
                return;
            }
        }

        internal static void NotifyVaultChangesPending()
        {
            foreach (Form openForm in Application.OpenForms)
            {
                MainForm form = openForm as MainForm;
                if (form == null) continue;
                if (form._vaultUiState != VaultUiState.Failed)
                {
                    try { form.SetVaultUiState(VaultUiState.Pending); }
                    catch (Exception ex) { Debug.WriteLine("[Lain.Status] Could not update pending status: " + ex); }
                }
                return;
            }
        }

        private void PositionEmptyState()
        {
            int top = AccountView.ColumnHeadersHeight;
            lblEmpty.SetBounds(0, top, AccountView.Width, Math.Max(0, AccountView.Height - top));
        }

        // Refreshes action availability, empty state and the status bar after the list or selection changes.
        private void UpdateView()
        {
            // single-account actions (copy, open, edit) need exactly one row; delete, favorite and tags work on many
            int selectedCount = AccountView.SelectedRows.Count;
            bool hasSelection = selectedCount == 1;
            bool anySelected = selectedCount > 0;
            string link = hasSelection ? Convert.ToString(AccountView.SelectedRows[0].Cells[3].Value) : string.Empty;
            bool hasLink = hasSelection && !string.IsNullOrWhiteSpace(link);

            btnCopyUser.Enabled = hasSelection;
            btnCopyPassword.Enabled = hasSelection;
            btnOpenLink.Enabled = hasLink;
            btnFavorite.Enabled = anySelected;
            favoriteMenuItem.Enabled = anySelected;
            _tagsMenuItem.Enabled = anySelected;

            // With a mixed selection, pinning applies to every selected account.
            bool arePinned = anySelected && SelectedAccounts().All(a => AccountMeta.Read(Key, a).Favorite);
            btnFavorite.Glyph = arePinned ? Fluent.Glyphs.StarFill : Fluent.Glyphs.Star;
            btnFavorite.Text = arePinned ? "Unpin" : "Pin";
            favoriteMenuItem.Text = arePinned ? "Unpin account" : "Pin account";

            copyToolStripMenuItem.Enabled = hasSelection;
            toolStripMenuItem1.Enabled = hasSelection;
            ediToolStripMenuItem.Enabled = hasSelection;
            removeToolStripMenuItem.Enabled = anySelected;
            _copyLinkMenuItem.Enabled = hasLink;
            openLinkBtn.Enabled = hasLink;

            btnAnalyze.Enabled = Accounts.Count > 0;
            modifyRemoveAll.Enabled = Accounts.Count > 0;

            if (AccountView.Rows.Count == 0)
            {
                if (Accounts.Count == 0)
                {
                    lblEmpty.Text = "Your vault is empty\n\nSelect \u201CNew account\u201D or press Ctrl+N to add your first account.";
                }
                else if (txtSearch.Text.Trim().Length > 0)
                {
                    lblEmpty.Text = string.Format("No accounts match \u201C{0}\u201D{1}\n\nPress Esc to clear the search.",
                        txtSearch.Text.Trim(), IsFiltered ? "\n\nin " + FilterLabel() : string.Empty);
                }
                else
                {
                    if (_filterFavorites)
                        lblEmpty.Text = "No pinned accounts yet\n\nSelect an account and press Ctrl+D to pin it here.";
                    else if (_filterRecentlyAccessed)
                        lblEmpty.Text = "No recently accessed accounts yet\n\nCopy a credential or open an account website to record its use.";
                    else if (_filterTag != null)
                        lblEmpty.Text = string.Format("No accounts tagged \u201C{0}\u201D", _filterTag);
                    else
                        lblEmpty.Text = "No accounts to show.";
                }
                PositionEmptyState();
                lblEmpty.Visible = true;
                lblEmpty.BringToFront();
            }
            else
            {
                lblEmpty.Visible = false;
            }

            if (!toastTimer.Enabled) ShowCount();
        }

        private void ShowCount()
        {
            lblStatus.ForeColor = Fluent.TextSecondary;
            int selectedCount = AccountView.SelectedRows.Count;
            if (selectedCount > 1)
            {
                lblStatus.Text = string.Format("{0} of {1} selected", selectedCount, AccountView.Rows.Count);
            }
            else if (string.IsNullOrEmpty(txtSearch.Text) && !IsFiltered)
            {
                lblStatus.Text = string.Format("{0} {1}", Accounts.Count, Accounts.Count == 1 ? "account" : "accounts");
            }
            else
            {
                lblStatus.Text = string.Format("{0} of {1} accounts", AccountView.Rows.Count, Accounts.Count);
            }
        }

        enum ToastKind { Success, Information, Warning, Error }

        internal void ShowToast(string message)
        {
            ShowToast(message, ToastKind.Success);
        }

        private void ShowToast(string message, ToastKind kind)
        {
            if (string.IsNullOrWhiteSpace(message)) return;

            string glyph;
            switch (kind)
            {
                case ToastKind.Information:
                    lblStatus.ForeColor = Fluent.TextSecondary;
                    glyph = "\u2139";
                    break;
                case ToastKind.Warning:
                    lblStatus.ForeColor = Fluent.Warning;
                    glyph = "!";
                    break;
                case ToastKind.Error:
                    lblStatus.ForeColor = Fluent.Danger;
                    glyph = "\u2715";
                    break;
                default:
                    lblStatus.ForeColor = Fluent.Success;
                    glyph = "\u2713";
                    break;
            }

            toastTimer.Stop();
            lblStatus.Text = glyph + "  " + message;
            toastTimer.Start();
        }

        private void toastTimer_Tick(object sender, EventArgs e)
        {
            toastTimer.Stop();
            ShowCount();
        }

        private void RestoreWindowState()
        {
            FormWindowState savedState = Enum.IsDefined(typeof(FormWindowState), Options.CurrentOptions.WindowState)
                ? Options.CurrentOptions.WindowState
                : FormWindowState.Normal;
            Size savedSize = Options.CurrentOptions.WindowSize;
            if (savedSize.Width <= 0 || savedSize.Height <= 0) savedSize = Options.DefaultWindowSize;

            WindowState = FormWindowState.Normal;
            Size = savedSize;

            if (Options.CurrentOptions.WindowLocation.HasValue)
            {
                Location = Options.CurrentOptions.WindowLocation.Value;
            }
            else
            {
                CenterToScreen();
            }

            Rectangle bounds = new Rectangle(Location, Size);
            if (!Options.CurrentOptions.WindowLocation.HasValue || !HasUsableVisibleBounds(bounds))
            {
                Screen target = Screen.PrimaryScreen ?? Screen.FromPoint(Cursor.Position);
                Rectangle workArea = target.WorkingArea;

                if (MinimumSize.Width > workArea.Width || MinimumSize.Height > workArea.Height)
                {
                    MinimumSize = new Size(Math.Min(MinimumSize.Width, workArea.Width),
                                           Math.Min(MinimumSize.Height, workArea.Height));
                }

                int width = Math.Min(Math.Max(MinimumSize.Width, Width), workArea.Width);
                int height = Math.Min(Math.Max(MinimumSize.Height, Height), workArea.Height);
                Size = new Size(width, height);
                Location = new Point(
                    Math.Max(workArea.Left, Math.Min(Location.X, workArea.Right - Width)),
                    Math.Max(workArea.Top, Math.Min(Location.Y, workArea.Bottom - Height)));
            }

            if (savedState != FormWindowState.Normal) WindowState = savedState;
        }

        private static bool HasUsableVisibleBounds(Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;

            Rectangle titleBar = new Rectangle(
                bounds.Left,
                bounds.Top,
                Math.Min(160, bounds.Width),
                Math.Min(40, bounds.Height));
            int requiredWidth = Math.Min(100, titleBar.Width);
            int requiredHeight = Math.Min(24, titleBar.Height);

            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle intersection = Rectangle.Intersect(titleBar, screen.WorkingArea);
                if (intersection.Width >= requiredWidth && intersection.Height >= requiredHeight) return true;
            }

            return false;
        }

        private void SaveWindowState()
        {
            // Lock-on-minimize should not make the unlocked vault reopen minimized after sign-in.
            Options.CurrentOptions.WindowState = this.WindowState == FormWindowState.Minimized && Options.CurrentOptions.LockWhenMinimized
                ? FormWindowState.Normal
                : this.WindowState;

            if (this.WindowState == FormWindowState.Normal)
            {
                Options.CurrentOptions.WindowLocation = this.Location;
                Options.CurrentOptions.WindowSize = this.Size;
            }
            else
            {
                Options.CurrentOptions.WindowLocation = this.RestoreBounds.Location;
                Options.CurrentOptions.WindowSize = this.RestoreBounds.Size;
            }
        }

        private string NewVersionMessage(string latest)
        {
            return string.Format("There is a new version available!\n\nLatest version: {0}\nCurrent version: {1}\n\nDo you want to download it now?", latest, Program.GetCurrentVersionToString());
        }

        private void TriggerTimer()
        {
            int minutes = Math.Max(1, Math.Min(1440, Options.CurrentOptions.Minutes));
            Options.CurrentOptions.Minutes = minutes;
            timerAutoLock.Interval = minutes * ONE_MINUTE_IN_MILLISECONDS;
            UpdateAutoLockStatus();
        }

        private async void MainForm_Shown(object sender, EventArgs e)
        {
            // Check once per process, after the vault is unlocked and the main window is visible.
            // The request is asynchronous, so launch and account interaction are not blocked.
            if (_startupUpdateCheckStarted) return;
            _startupUpdateCheckStarted = true;

            await Task.Yield();
            await CheckForUpdateAsync(false);
        }

        private bool CanShowUpdateDialog
        {
            get { return !_lockPending && !_isClosing && !IsDisposed && !Disposing && IsHandleCreated && Visible; }
        }

        private async Task CheckForUpdateAsync(bool showStatus)
        {
            if (_isCheckingForUpdate || _isClosing || IsDisposed || Disposing) return;

            _isCheckingForUpdate = true;
            using (WebClient client = new WebClient { Encoding = Encoding.UTF8 })
            {
                _updateClient = client;

                try
                {
                    Task<string> request = client.DownloadStringTaskAsync(_latestVersionLink);
                    Task completed = await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(10)));
                    if (completed != request)
                    {
                        client.CancelAsync();
                        try { await request; } catch { }
                        throw new TimeoutException("The update version request timed out.");
                    }

                    string latestVersionText = (await request).Trim();
                    Version latestVersion;
                    if (!Version.TryParse(latestVersionText, out latestVersion))
                        throw new InvalidOperationException("The latest version information is invalid.");

                    Version currentVersion;
                    if (!Version.TryParse(Program.GetCurrentVersionToString(), out currentVersion))
                        throw new InvalidOperationException("The installed Lain version is invalid.");

                    int comparison = latestVersion.CompareTo(currentVersion);
                    if (comparison > 0)
                    {
                        if (!CanShowUpdateDialog) return;
                        if (FluentMessageBox.Show(this, NewVersionMessage(latestVersionText), "Update available",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Question, "Update", "Not now") != DialogResult.Yes)
                            return;
                        if (!CanShowUpdateDialog) return;

                        string tempFile = null;
                        try
                        {
                            string appFile = Application.ExecutablePath;
                            string appFolder = Path.GetDirectoryName(appFile);
                            string appName = Path.GetFileNameWithoutExtension(appFile);
                            string appExtension = Path.GetExtension(appFile);
                            string archiveFile = Path.Combine(appFolder, appName + "_old" + appExtension);
                            tempFile = Path.Combine(appFolder, appName + "_update_" + Guid.NewGuid().ToString("N") + appExtension);
                            string downloadUri = "https://github.com/hellzerg/lain/releases/download/"
                                + Uri.EscapeDataString(latestVersionText) + "/Lain-"
                                + Uri.EscapeDataString(latestVersionText) + ".exe";

                            Task download = client.DownloadFileTaskAsync(downloadUri, tempFile);
                            Task downloadCompleted = await Task.WhenAny(download, Task.Delay(TimeSpan.FromMinutes(2)));
                            if (downloadCompleted != download)
                            {
                                client.CancelAsync();
                                try { await download; } catch { }
                                throw new TimeoutException("The update download timed out.");
                            }
                            await download;

                            if (!CanShowUpdateDialog)
                            {
                                TryDeleteUpdateFile(tempFile);
                                return;
                            }

                            // The executable is downloaded directly from the GitHub Release.
                            // Until release signing is configured, its authenticity is not independently verified.
                            if (File.Exists(archiveFile)) File.Delete(archiveFile);
                            File.Move(appFile, archiveFile);
                            try
                            {
                                File.Move(tempFile, appFile);
                            }
                            catch
                            {
                                if (!File.Exists(appFile) && File.Exists(archiveFile)) File.Move(archiveFile, appFile);
                                throw;
                            }

                            Program.RestartLain();
                            Application.Restart();
                        }
                        catch (Exception ex)
                        {
                            if (!string.IsNullOrEmpty(tempFile)) TryDeleteUpdateFile(tempFile);
                            Debug.WriteLine("[Lain.Update] Direct release update installation failed: " + ex);
                            if (CanShowUpdateDialog)
                                FluentMessageBox.Show(this, ex.Message, "Update failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                    else if (showStatus && CanShowUpdateDialog && comparison == 0)
                    {
                        FluentMessageBox.Show(this, _noNewVersionMessage, "No update available", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else if (showStatus && CanShowUpdateDialog)
                    {
                        FluentMessageBox.Show(this, _betaVersionMessage, "No update available", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[Lain.Update] Update check failed: " + ex);
                    if (showStatus && CanShowUpdateDialog)
                        FluentMessageBox.Show(this, ex.Message, "Couldn't check for updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    if (ReferenceEquals(_updateClient, client)) _updateClient = null;
                    _isCheckingForUpdate = false;
                }
            }
        }

        private static void TryDeleteUpdateFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[Lain.Update] Could not remove temporary update file: " + ex.Message);
            }
        }

        private void Search()
        {
            if (_suppressSearch) return;
            LoadAccounts();
        }

        internal void FixColors()
        {
            lblHint.ForeColor = Fluent.Blend(Fluent.TextSecondary, Fluent.Background, 0.35f);
            AccountView.ApplyColors(null, null);
            if (_statusIndicators.Controls.Count > 0)
            {
                _statusIndicators.BackColor = statusBar.BackColor;
                SetVaultUiState(_vaultUiState);
                UpdateAutoLockStatus();
                UpdateClipboardStatus();
            }
        }

        internal void ApplyCurrentTheme()
        {
            Options.ApplyTheme(this);
            Fluent.StyleMenu(helperMenu);
            Fluent.StyleMenu(moreMenu);
            Fluent.StyleMenu(_viewMenu);
            FixColors();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);

            if ((m.Msg != WM_SETTINGCHANGE && m.Msg != WM_THEMECHANGED) || Options.CurrentOptions.ThemeMode != ThemeMode.System) return;

            Fluent.RefreshPalette();
            try
            {
                foreach (Form form in Application.OpenForms)
                {
                    Options.ApplyTheme(form);
                }
                Fluent.StyleMenu(helperMenu);
                Fluent.StyleMenu(moreMenu);
                Fluent.StyleMenu(_viewMenu);
                FixColors();
            }
            finally
            {
                Fluent.CompletePaletteChange();
            }
        }
        private void CopyAccount()
        {
            var rows = AccountView.SelectedRows;
            if (rows.Count <= 0) return;

            if (rows.Count == 1)
            {
                try
                {
                    LainAccount account = AccountOf(rows[0]);
                    if (account == null) return;
                    string username = Key.Decrypt(account.Email());
                    if (string.IsNullOrEmpty(username)) return;
                    if (!SecureClipboard.CopySecret(username))
                    {
                        ShowToast("Clipboard contents could not be verified.", ToastKind.Warning);
                        return;
                    }
                    ShowToast("Username copied");
                    MarkUsed(rows[0]);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[Lain.Clipboard] Could not copy username: " + ex);
                    ShowToast("Username could not be copied.", ToastKind.Error);
                }
            }
        }
        private void CopyPassword()
        {
            var rows = AccountView.SelectedRows;
            if (rows.Count <= 0) return;

            if (rows.Count == 1)
            {
                try
                {
                    LainAccount account = AccountOf(rows[0]);
                    if (account == null) return;
                    string password = Key.Decrypt(account.Password());
                    if (string.IsNullOrEmpty(password)) return;
                    if (!SecureClipboard.CopySecret(password))
                    {
                        ShowToast("Clipboard contents could not be verified.", ToastKind.Warning);
                        return;
                    }
                    ShowToast("Password copied");
                    MarkUsed(rows[0]);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[Lain.Clipboard] Could not copy password: " + ex);
                    ShowToast("Password could not be copied.", ToastKind.Error);
                }
            }
        }

        private void CopyLink()
        {
            if (AccountView.SelectedRows.Count != 1) return;

            DataGridViewRow row = AccountView.SelectedRows[0];
            string value = Convert.ToString(row.Cells[3].Value);
            Uri uri;
            if (!ExternalLinkPolicy.TryNormalize(value, out uri))
            {
                ShowToast("Only valid HTTP and HTTPS addresses can be copied.", ToastKind.Warning);
                return;
            }

            try
            {
                if (!SecureClipboard.CopySecret(uri.AbsoluteUri))
                {
                    ShowToast("Clipboard contents could not be verified.", ToastKind.Warning);
                    return;
                }
                ShowToast("Website address copied");
                MarkUsed(row);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[Lain.Clipboard] Could not copy website address: " + ex);
                ShowToast("Website address could not be copied.", ToastKind.Error);
            }
        }

        private void OpenLink()
        {
            var rows = AccountView.SelectedRows;
            if (rows.Count != 1) return;

            string value = Convert.ToString(rows[0].Cells[3].Value);
            Uri uri;
            if (!ExternalLinkPolicy.TryNormalize(value, out uri))
            {
                ShowToast("Only valid HTTP and HTTPS links can be opened.", ToastKind.Warning);
                return;
            }

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
                {
                    UseShellExecute = true
                });
                MarkUsed(rows[0]);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[Lain.Links] Could not open validated URL " + uri.GetLeftPart(UriPartial.Authority) + ": " + ex);
                ShowToast("The link could not be opened.", ToastKind.Error);
            }
        }
        private void Modify()
        {
            var rows = AccountView.SelectedRows;
            if (rows.Count <= 0) return;

            LainAccount account = rows.Count == 1 ? AccountOf(rows[0]) : null;
            if (account == null || !Authorize(LoginType.Authorize, true)) return;

            LainAccount saved = null;
            bool changesPersisted = false;
            DialogResult result;
            IsDialogOpen = true;
            try
            {
                using (NewForm form = new NewForm(NewType.Modify, account))
                {
                    result = form.ShowDialog(this);
                    saved = form.SavedAccount;
                    changesPersisted = form.ChangesPersisted;
                }
            }
            finally
            {
                IsDialogOpen = false;
            }

            if (IsDisposed || Disposing || _lockPending || Key == null) return;
            if (result == DialogResult.OK)
            {
                LoadAccounts(saved);
                if (!changesPersisted) Program.SaveSettings();
            }
        }

        private void DuplicateSelectedAccount()
        {
            List<LainAccount> selected = SelectedAccounts();
            if (selected.Count != 1 || !Authorize(LoginType.Authorize, true)) return;

            LainAccount duplicateSource = selected[0];
            LainAccount saved = null;
            bool changesPersisted = false;
            DialogResult result;
            IsDialogOpen = true;
            try
            {
                using (NewForm form = new NewForm(NewType.New, duplicateSource, true))
                {
                    result = form.ShowDialog(this);
                    saved = form.SavedAccount;
                    changesPersisted = form.ChangesPersisted;
                }
            }
            finally
            {
                IsDialogOpen = false;
            }

            if (IsDisposed || Disposing || _lockPending || Key == null) return;
            if (result == DialogResult.OK && saved != null)
            {
                LoadAccounts(saved);
                if (!changesPersisted) Program.SaveSettings();
                ShowToast("Account duplicated");
            }
        }


        private bool Authorize(LoginType type, bool simple = false, int count = 1)
        {
            bool result = false;

            if (Options.CurrentOptions.Authorize)
            {
                LoginForm f = new LoginForm(type);

                IsDialogOpen = true;
                DialogResult dr = f.ShowDialog(this);
                IsDialogOpen = false;
                if (IsDisposed || Disposing || _lockPending || Key == null) return false;

                if (dr == DialogResult.Yes)
                {
                    result = true;
                }
                else
                {
                    result = false;
                }
            }
            else
            {
                if (simple)
                {
                    return true;
                }

                string title = string.Empty;
                switch (type)
                {
                    case LoginType.Remove:
                        title = count > 1 ? string.Format("Delete {0} accounts?", count) : "Delete account?";
                        break;
                    case LoginType.RemoveAll:
                        title = "Delete all accounts?";
                        break;
                }

                IsDialogOpen = true;
                string message = type == LoginType.RemoveAll
                    ? "Every account in your vault will be permanently deleted. This can't be undone."
                    : count > 1
                        ? string.Format("The {0} selected accounts will be permanently deleted. This can't be undone.", count)
                        : "This account will be permanently deleted. This can't be undone.";
                DialogResult dr = FluentMessageBox.Show(this, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, "Delete", "Cancel", true);
                IsDialogOpen = false;
                if (IsDisposed || Disposing || _lockPending || Key == null) return false;

                if (dr == DialogResult.Yes)
                {
                    result = true;
                }
                else
                {
                    result = false;
                }
            }

            return result;
        }

        private void Remove()
        {
            var rows = AccountView.SelectedRows;
            if (rows.Count <= 0) return;

            int count = rows.Count;
            if (Authorize(LoginType.Remove, false, count))
            {
                foreach (DataGridViewRow row in rows)
                {
                    LainAccount account = AccountOf(row);
                    if (account != null) Accounts.Remove(account);
                }

                LoadAccounts();
                Program.SaveSettings();
                if (count > 1) ShowToast(string.Format("{0} accounts deleted", count));
            }
        }

        private void CreateNewAccount()
        {
            LainAccount saved = null;
            bool changesPersisted = false;
            DialogResult result;
            IsDialogOpen = true;
            try
            {
                using (NewForm form = new NewForm(NewType.New))
                {
                    result = form.ShowDialog(this);
                    saved = form.SavedAccount;
                    changesPersisted = form.ChangesPersisted;
                }
            }
            finally
            {
                IsDialogOpen = false;
            }

            if (IsDisposed || Disposing || _lockPending || Key == null) return;
            if (result == DialogResult.OK)
            {
                LoadAccounts(saved);
                if (!changesPersisted) Program.SaveSettings();
            }
        }

        private void RemoveAll()
        {
            if (AccountView.Rows.Count > 0)
            {
                if (Authorize(LoginType.RemoveAll))
                {
                    Accounts.Clear();
                    LoadAccounts();
                    Program.SaveSettings();
                }
            }
        }

        private void EnterLockPendingState()
        {
            if (_lockPending) return;

            _lockPending = true;
            SecureClipboard.ClearIfOurs();
            _searchTimer.Stop();
            _saveTimer.Stop();
            timerAutoLock.Stop();
            _idleTimer.Stop();
            _viewMenu.Close();
            moreMenu.Close();
            helperMenu.Close();
            if (_updateClient != null && _updateClient.IsBusy)
            {
                try { _updateClient.CancelAsync(); }
                catch (ObjectDisposedException) { }
            }

            foreach (Control control in Controls)
            {
                if (ReferenceEquals(control, _lockPendingOverlay)) continue;
                control.Enabled = false;
                control.Visible = false;
            }
            // Cancel read-only analysis immediately; its worker observes cancellation before the vault key is disposed.
            foreach (SecurityReportForm report in Application.OpenForms.OfType<SecurityReportForm>().ToArray())
                report.PrepareForLock();

            CoverOpenFormsForPendingLock();

            _lockPendingStatus.Text = "Finishing active operations and saving before locking…";
            _retryLockPendingButton.Enabled = true;
            _lockPendingOverlay.Visible = true;
            _lockPendingOverlay.BringToFront();
            ActiveControl = _retryLockPendingButton;
        }

        private void CoverOpenFormsForPendingLock()
        {
            foreach (Form form in Application.OpenForms.Cast<Form>().ToArray())
            {
                if (ReferenceEquals(form, this) || form.IsDisposed || form.Disposing) continue;

                FluentPrompt prompt = form as FluentPrompt;
                if (prompt != null && prompt.IsRecoveryCodePrompt) continue;

                foreach (Control control in form.Controls)
                {
                    control.Enabled = false;
                    control.Visible = false;
                }

                Panel overlay = new Panel
                {
                    Dock = DockStyle.Fill,
                    BackColor = Fluent.Background,
                    TabStop = true,
                    AccessibleName = "Vault lock pending",
                    AccessibleDescription = "This Lain window is concealed until pending vault changes can be saved and the vault locked."
                };
                FluentLabel message = new FluentLabel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = false,
                    Font = Fluent.Ui(10.5F),
                    ForeColor = Fluent.TextSecondary,
                    BackColor = Fluent.Background,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Text = "Lain is finishing an active operation or saving before locking.\nThis window remains concealed until it is safe to lock.",
                    UseMnemonic = false,
                    TabStop = false,
                    AccessibleName = "Vault lock pending",
                    AccessibleRole = AccessibleRole.StaticText
                };
                ModernButton retry = new ModernButton
                {
                    Dock = DockStyle.Bottom,
                    Height = Fluent.Scale(form, 48),
                    Text = "Retry save and lock",
                    Variant = ButtonVariant.Primary,
                    AccessibleName = "Retry saving changes and lock the vault",
                    AccessibleDescription = "Retry saving the pending vault changes. Lain will lock the vault when saving succeeds."
                };
                retry.Click += RetryLockPendingSave_Click;
                overlay.Controls.Add(message);
                overlay.Controls.Add(retry);
                form.Controls.Add(overlay);
                overlay.BringToFront();
            }
        }

        private bool HasActiveSecurityOperation()
        {
            foreach (Form form in Application.OpenForms)
            {
                LoginForm login = form as LoginForm;
                if (login != null && login.IsBusy) return true;

                ChangePasswordForm password = form as ChangePasswordForm;
                if (password != null && password.IsBusy) return true;

                SecurityKeysForm keys = form as SecurityKeysForm;
                if (keys != null && keys.IsBusy) return true;

                SecurityReportForm report = form as SecurityReportForm;
                if (report != null && report.IsBusy) return true;
            }
            return false;
        }

        private void ScheduleLockSaveRetry(bool waitingForOperation = false)
        {
            if (!_lockPending || IsDisposed || Disposing) return;

            _lockPendingStatus.Text = waitingForOperation
                ? "Waiting for an active security operation to finish…"
                : "Save failed. Your changes remain in memory; Lain will retry in a few seconds.";
            _retryLockPendingButton.Enabled = true;
            _saveTimer.Stop();
            _saveTimer.Interval = LockSaveRetryInterval;
            _saveTimer.Start();
        }

        private void RetryLockPendingSave_Click(object sender, EventArgs e)
        {
            if (!_lockPending || Key == null) return;

            _retryLockPendingButton.Enabled = false;
            if (HasActiveSecurityOperation())
            {
                ScheduleLockSaveRetry(true);
                return;
            }

            _lockPendingStatus.Text = "Retrying save…";
            if (FlushPendingSave(false)) CompleteLock();
            else ScheduleLockSaveRetry();
        }

        private void SaveTimer_Tick(object sender, EventArgs e)
        {
            if (_lockPending)
            {
                if (HasActiveSecurityOperation())
                {
                    ScheduleLockSaveRetry(true);
                    return;
                }

                if (FlushPendingSave(false)) CompleteLock();
                else ScheduleLockSaveRetry();
                return;
            }

            FlushPendingSave();
        }

        private void Lock()
        {
            if (_isLocking || Key == null) return;

            // Conceal the account view before attempting persistence. If the write fails, do not
            // leave an unlocked vault visible after a Windows session or power transition.
            EnterLockPendingState();
            if (HasActiveSecurityOperation())
            {
                ScheduleLockSaveRetry(true);
                return;
            }

            if (FlushPendingSave(false)) CompleteLock();
            else ScheduleLockSaveRetry();
        }

        private void CompleteLock()
        {
            if (_isLocking || Key == null) return;
            if (HasActiveSecurityOperation())
            {
                ScheduleLockSaveRetry(true);
                return;
            }

            _isLocking = true;
            _saveTimer.Stop();
            _saveTimer.Interval = SaveDebounceInterval;
            SecureClipboard.ClearIfOurs();
            timerAutoLock.Stop();
            _idleTimer.Stop();
            FormWindowState loginWindowState = this.WindowState == FormWindowState.Minimized
                ? FormWindowState.Normal
                : this.WindowState;
            LoginForm loginForm = new LoginForm(LoginType.Login, loginWindowState);
            Program.SetMainForm(loginForm);
            IsDialogOpen = true;
            this.Close();
            if (!IsDisposed)
            {
                // A cancelled close leaves this MainForm responsible for the application lifetime.
                Program.SetMainForm(this);
                loginForm.Dispose();
                IsDialogOpen = false;
                _isLocking = false;
                // Keep every account window concealed; a failed close-time save is retried below.
                ScheduleLockSaveRetry();
                return;
            }
            Program.ShowMainForm();
        }

        // Rebuilds the list while keeping the search filter, sort, selection and scroll position.
        // select: an account to select afterwards (e.g. one that was just saved).
        internal void LoadAccounts(LainAccount select = null)
        {
            if (Key == null) return;
            _searchTimer.Stop();

            // Keep decrypted account metadata cached only for this unlocked session; credential fields are not cached.
            bool showPasswords = !Options.CurrentOptions.HidePasswords;
            using (VaultKey.Cipher c = Key.Begin())
            {
                foreach (LainAccount x in Accounts) AccountMeta.Read(c, x);
            }

            string term = txtSearch.Text.Trim();

            if (select != null && term.Length > 0 && !Matches(select, term))
            {
                // a just-saved account that doesn't match the filter would be invisible
                _suppressSearch = true;
                txtSearch.Clear();
                _suppressSearch = false;
                term = string.Empty;
            }

            if (select != null && IsFiltered && !PassesFilter(AccountMeta.Read(Key, select))) ClearFilter();

            clearPic.Visible = term.Length > 0;

            HashSet<LainAccount> selected = new HashSet<LainAccount>();
            if (select != null)
            {
                selected.Add(select);
            }
            else
            {
                foreach (DataGridViewRow row in AccountView.SelectedRows)
                {
                    LainAccount a = AccountOf(row);
                    if (a != null) selected.Add(a);
                }
            }

            int previousIndex = AccountView.CurrentRow != null ? AccountView.CurrentRow.Index : -1;
            int previousTop = AccountView.Rows.Count > 0 ? AccountView.FirstDisplayedScrollingRowIndex : -1;
            bool hadFocus = AccountView.Focused;

            bool redrawSuspended = AccountView.IsHandleCreated;
            if (redrawSuspended) SendMessage(AccountView.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);

            try
            {
                AccountView.Rows.Clear();
                AccountView.Columns[2].Visible = showPasswords;
                _colCreated.Visible = Options.CurrentOptions.ShowCreatedColumn;
                _colModified.Visible = Options.CurrentOptions.ShowModifiedColumn;

                bool anyFavorite = false, anyTags = false;
                DateTime recentCutoffUtc = DateTime.UtcNow.AddDays(-7);
                List<DataGridViewRow> rows = new List<DataGridViewRow>(Accounts.Count);
                using (VaultKey.Cipher c = Key.Begin())
                {
                    foreach (LainAccount x in Accounts)
                    {
                        AccountMeta meta = x.CachedMeta;
                        anyFavorite |= meta.Favorite;
                        anyTags |= meta.Tags.Count > 0;

                        if (!PassesFilter(meta)) continue;

                        string name = c.Decrypt(x.Name());
                        string email = c.Decrypt(x.Email());
                        string link = c.Decrypt(x.Link());
                        if (term.Length > 0 && name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0
                            && email.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0
                            && link.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0
                            && !meta.Tags.Any(t => t.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)) continue;

                        DataGridViewRow row = new DataGridViewRow { Height = AccountView.RowTemplate.Height };
                        row.CreateCells(AccountView,
                            name,
                            email,
                            showPasswords ? c.Decrypt(x.Password()) : string.Empty,
                            link,
                            TagPills.Join(meta.Tags),
                            FormatDate(meta.Created),
                            FormatDate(meta.Modified ?? meta.Created));
                        if (!string.IsNullOrEmpty(email))
                            row.Cells[1].ToolTipText = email;
                        Uri website;
                        if (ExternalLinkPolicy.TryNormalize(link, out website))
                            row.Cells[3].ToolTipText = website.IdnHost;
                        row.Cells[0].ToolTipText = AccountRowToolTip(link, meta);
                        row.Tag = x;
                        rows.Add(row);
                    }
                }
                AccountView.Rows.AddRange(rows.ToArray());

                Column5.Visible = anyTags;
                AccountView.SetAccountIndicatorSlots(0, anyFavorite, recentCutoffUtc, AccountView.DefaultCellStyle.Font);
                SetAutoSizeColumns();
                SortRows();

                RestoreSelection(selected, previousIndex);

                if (select == null && previousTop > -1 && AccountView.Rows.Count > 0)
                {
                    try
                    {
                        AccountView.FirstDisplayedScrollingRowIndex = Math.Min(previousTop, AccountView.Rows.Count - 1);
                    }
                    catch (InvalidOperationException) { }
                }
            }
            finally
            {
                if (redrawSuspended)
                {
                    SendMessage(AccountView.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                    AccountView.Invalidate(true);
                }
            }

            if (hadFocus || select != null) AccountView.Focus();

            this.Text = MainWindowTitle;
            UpdateView();
            BuildQuickNavigation();
        }

        internal static string FormatDate(DateTime? utc)
        {
            return utc.HasValue ? utc.Value.ToLocalTime().ToString("d") : "\u2014";
        }

        static LainAccount AccountOf(DataGridViewRow row)
        {
            return row == null ? null : row.Tag as LainAccount;
        }

        static AccountMeta MetaOf(DataGridViewRow row)
        {
            LainAccount a = AccountOf(row);
            return a == null || Key == null ? a?.CachedMeta : AccountMeta.Read(Key, a);
        }

        private static bool Matches(LainAccount account, string term)
        {
            const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            if (account.PlainName(Key).IndexOf(term, comparison) >= 0) return true;
            if (account.PlainEmail(Key).IndexOf(term, comparison) >= 0) return true;
            if (account.PlainLink(Key).IndexOf(term, comparison) >= 0) return true;
            return AccountMeta.Read(Key, account).Tags.Any(t => t.IndexOf(term, comparison) >= 0);
        }

        // distinct tags across the vault, for autocomplete and the filter menu
        internal static List<string> AllTags()
        {
            if (Key == null) return new List<string>();
            return Accounts
                .SelectMany(a => AccountMeta.Read(Key, a).Tags)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        bool IsFiltered { get { return _filterFavorites || _filterRecentlyAccessed || _filterTag != null; } }

        bool PassesFilter(AccountMeta meta)
        {
            if (_filterFavorites && !meta.Favorite) return false;
            if (_filterRecentlyAccessed && !meta.LastUsed.HasValue) return false;
            if (_filterTag != null && !meta.Tags.Any(t => string.Equals(t, _filterTag, StringComparison.OrdinalIgnoreCase))) return false;
            return true;
        }

        string FilterLabel()
        {
            if (_filterFavorites) return "Pinned";
            if (_filterRecentlyAccessed) return "Recently accessed";
            if (_filterTag != null) return _filterTag;
            return "All accounts";
        }

        void ClearFilter()
        {
            _filterFavorites = false;
            _filterRecentlyAccessed = false;
            _filterTag = null;
            UpdateViewButton();
        }

        // Pinned accounts stay above the rest in every sort; the remaining rows follow the chosen order.
        private void SortRows()
        {
            if (AccountView.Rows.Count < 2) return;

            if (_sort == ListSort.Name)
            {
                DataGridViewColumn column = _nameSortColumn != null && _nameSortColumn.Visible ? _nameSortColumn : AccountView.Columns[0];
                AccountView.Sort(column, _nameSortDirection);
            }
            else
            {
                AccountView.Sort(new RecentComparer(_sort == ListSort.RecentlyUsed));
            }
        }

        private void AccountView_Sorted(object sender, EventArgs e)
        {
            if (AccountView.SortedColumn == null) return;
            _nameSortColumn = AccountView.SortedColumn;
            _nameSortDirection = AccountView.SortOrder == SortOrder.Descending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        }

        private void AccountView_SortCompare(object sender, DataGridViewSortCompareEventArgs e)
        {
            int pin = FavoriteFirst(AccountView.Rows[e.RowIndex1], AccountView.Rows[e.RowIndex2]);
            if (pin != 0)
            {
                // the grid negates the result for descending sorts; pinned accounts must stay on top regardless
                e.SortResult = AccountView.SortOrder == SortOrder.Descending ? -pin : pin;
            }
            else if (e.Column == _colCreated || e.Column == _colModified)
            {
                AccountMeta m1 = MetaOf(AccountView.Rows[e.RowIndex1]), m2 = MetaOf(AccountView.Rows[e.RowIndex2]);
                DateTime d1 = DateOf(m1, e.Column == _colModified), d2 = DateOf(m2, e.Column == _colModified);
                e.SortResult = d1.CompareTo(d2);
                if (e.SortResult == 0)
                {
                    e.SortResult = string.Compare(Convert.ToString(AccountView.Rows[e.RowIndex1].Cells[0].Value),
                        Convert.ToString(AccountView.Rows[e.RowIndex2].Cells[0].Value), StringComparison.CurrentCultureIgnoreCase);
                }
            }
            else
            {
                e.SortResult = string.Compare(Convert.ToString(e.CellValue1), Convert.ToString(e.CellValue2), StringComparison.CurrentCultureIgnoreCase);
                if (e.SortResult == 0)
                {
                    e.SortResult = string.Compare(Convert.ToString(AccountView.Rows[e.RowIndex1].Cells[0].Value),
                        Convert.ToString(AccountView.Rows[e.RowIndex2].Cells[0].Value), StringComparison.CurrentCultureIgnoreCase);
                }
            }
            e.Handled = true;
        }

        static DateTime DateOf(AccountMeta m, bool modified)
        {
            if (m == null) return DateTime.MinValue;
            DateTime? d = modified ? (m.Modified ?? m.Created) : m.Created;
            return d ?? DateTime.MinValue;
        }

        static int FavoriteFirst(DataGridViewRow a, DataGridViewRow b)
        {
            bool fa = MetaOf(a)?.Favorite == true;
            bool fb = MetaOf(b)?.Favorite == true;
            return fa == fb ? 0 : (fa ? -1 : 1);
        }

        sealed class RecentComparer : System.Collections.IComparer {
            readonly bool _used;

            internal RecentComparer(bool used) { _used = used; }

            public int Compare(object x, object y)
            {
                DataGridViewRow a = (DataGridViewRow)x, b = (DataGridViewRow)y;
                int pin = FavoriteFirst(a, b);
                if (pin != 0) return pin;

                DateTime da = When(MetaOf(a)), db = When(MetaOf(b));
                int byDate = db.CompareTo(da);
                if (byDate != 0) return byDate;

                return string.Compare(Convert.ToString(a.Cells[0].Value), Convert.ToString(b.Cells[0].Value), StringComparison.CurrentCultureIgnoreCase);
            }

            DateTime When(AccountMeta m)
            {
                if (m == null) return DateTime.MinValue;
                DateTime? d = _used ? m.LastUsed : (m.Modified ?? m.Created);
                return d ?? DateTime.MinValue;
            }
        }

        private void UpdateViewButton()
        {
            bool custom = IsFiltered || _sort != ListSort.Name;
            string text = string.Empty;
            if (IsFiltered) text = FilterLabel();
            else if (_sort == ListSort.RecentlyUsed) text = "Last accessed";
            else if (_sort == ListSort.RecentlyModified) text = "Recently modified";

            btnView.Glyph = !IsFiltered && custom ? Fluent.Glyphs.Sort : Fluent.Glyphs.Filter;
            btnView.Variant = custom ? ButtonVariant.Secondary : ButtonVariant.Subtle;
            btnView.Text = text;
            if (text.Length == 0)
            {
                btnView.AutoSize = false;
                btnView.Size = new Size(btnLock.Width, btnLock.Height);
            }
            else
            {
                btnView.AutoSize = true;
                btnView.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                btnView.MinimumSize = new Size(0, btnLock.Height);
            }
        }

        private void btnView_Click(object sender, EventArgs e)
        {
            _viewMenu.Items.Clear();

            _viewMenu.Items.Add(ViewItem("All accounts", Fluent.Glyphs.Filter, !IsFiltered, () => ClearFilter()));
            _viewMenu.Items.Add(ViewItem("Pinned", Fluent.Glyphs.StarFill, _filterFavorites, () =>
            {
                _filterFavorites = true;
                _filterRecentlyAccessed = false;
                _filterTag = null;
            }));
            _viewMenu.Items.Add(ViewItem("Recently accessed", null, _filterRecentlyAccessed, () =>
            {
                _filterFavorites = false;
                _filterRecentlyAccessed = true;
                _filterTag = null;
                _sort = ListSort.RecentlyUsed;
            }));

            List<string> tags = AllTags();
            if (tags.Count > 0)
            {
                ToolStripMenuItem tagRoot = ViewItem("Tags", Fluent.Glyphs.Tag, _filterTag != null, null);
                foreach (string tag in tags)
                {
                    string t = tag;
                    tagRoot.DropDownItems.Add(ViewItem(t, null, string.Equals(_filterTag, t, StringComparison.OrdinalIgnoreCase), () =>
                    {
                        _filterTag = t;
                        _filterFavorites = false;
                        _filterRecentlyAccessed = false;
                    }));
                }
                Fluent.StyleMenu(tagRoot.DropDown);
                _viewMenu.Items.Add(tagRoot);
            }

            _viewMenu.Items.Add(new ToolStripSeparator());
            _viewMenu.Items.Add(ViewItem("Sort by name", Fluent.Glyphs.Sort, _sort == ListSort.Name, () => { _sort = ListSort.Name; _nameSortColumn = AccountView.Columns[0]; _nameSortDirection = ListSortDirection.Ascending; }));
            _viewMenu.Items.Add(ViewItem("Last accessed (all accounts)", null, _sort == ListSort.RecentlyUsed, () => _sort = ListSort.RecentlyUsed));
            _viewMenu.Items.Add(ViewItem("Recently modified", null, _sort == ListSort.RecentlyModified, () => _sort = ListSort.RecentlyModified));

            Fluent.StyleMenu(_viewMenu);
            _viewMenu.Show(btnView, new Point(0, btnView.Height + 4));
        }

        ToolStripMenuItem ViewItem(string text, string glyph, bool active, Action apply)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            Fluent.SetMenuGlyph(item, active ? Fluent.Glyphs.Checkmark : (glyph ?? string.Empty), DeviceDpi);
            if (active) item.ForeColor = Fluent.Accent;
            if (apply != null)
            {
                item.Click += (s, e) =>
                {
                    apply();
                    UpdateViewButton();
                    LoadAccounts();
                };
            }
            return item;
        }

        // Selected accounts in on-screen order.
        private List<LainAccount> SelectedAccounts()
        {
            List<LainAccount> result = new List<LainAccount>();
            foreach (DataGridViewRow row in AccountView.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index))
            {
                LainAccount account = AccountOf(row);
                if (account != null) result.Add(account);
            }
            return result;
        }

        // Applies one metadata change to every selected account with a single vault write and a list refresh
        // that keeps the selection, focus and scroll position.
        private void UpdateSelectedMeta(Action<AccountMeta> change)
        {
            List<LainAccount> accounts = SelectedAccounts();
            if (accounts.Count == 0) return;

            foreach (LainAccount account in accounts)
            {
                AccountMeta meta = AccountMeta.Read(Key, account).Clone();
                change(meta);
                AccountMeta.Write(Key, account, meta);
            }

            Program.SaveSettings();
            LoadAccounts();
        }

        private void ToggleFavorite()
        {
            List<LainAccount> accounts = SelectedAccounts();
            if (accounts.Count == 0) return;

            // a mixed selection becomes all pinned; only an all-pinned selection is cleared
            bool favorite = !accounts.All(a => AccountMeta.Read(Key, a).Favorite);
            UpdateSelectedMeta(meta => meta.Favorite = favorite);

            string noun = accounts.Count == 1 ? string.Empty : string.Format("{0} accounts ", accounts.Count);
            string text = favorite ? noun + "pinned" : noun + "unpinned";
            ShowToast(char.ToUpperInvariant(text[0]) + text.Substring(1));
        }

        private static bool HasTag(AccountMeta meta, string tag)
        {
            return meta.Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        }

        // Rebuilds the context menu's Tags submenu for the current selection:
        // a check means every selected account has the tag, a dash means only some do.
        private void BuildTagsMenu()
        {
            ToolStripDropDown drop = _tagsMenuItem.DropDown;
            drop.SuspendLayout();
            try
            {
                foreach (ToolStripItem old in drop.Items.Cast<ToolStripItem>().ToList()) old.Dispose();
                drop.Items.Clear();

                List<AccountMeta> metas = SelectedAccounts().Select(a => AccountMeta.Read(Key, a)).ToList();
                List<ToolStripItem> items = new List<ToolStripItem>();
                List<KeyValuePair<ToolStripMenuItem, bool>> marks = new List<KeyValuePair<ToolStripMenuItem, bool>>();

                foreach (string tag in AllTags())
                {
                    string t = tag;
                    int having = metas.Count(m => HasTag(m, t));
                    bool all = metas.Count > 0 && having == metas.Count;

                    ToolStripMenuItem item = new ToolStripMenuItem(t);
                    item.Click += (s, e) => ToggleTag(t);
                    if (having > 0) marks.Add(new KeyValuePair<ToolStripMenuItem, bool>(item, all));
                    else Fluent.SetMenuGlyph(item, string.Empty, DeviceDpi);
                    items.Add(item);
                }

                if (items.Count > 0) items.Add(new ToolStripSeparator());

                ToolStripMenuItem newTag = new ToolStripMenuItem("New tag\u2026");
                Fluent.SetMenuGlyph(newTag, Fluent.Glyphs.Add, DeviceDpi);
                newTag.Click += (s, e) => AddNewTag();
                items.Add(newTag);

                ToolStripMenuItem clear = new ToolStripMenuItem("Clear tags");
                Fluent.SetMenuGlyph(clear, Fluent.Glyphs.Clear, DeviceDpi);
                clear.Enabled = metas.Any(m => m.Tags.Count > 0);
                clear.Click += (s, e) =>
                {
                    UpdateSelectedMeta(meta => meta.Tags.Clear());
                    ShowToast("Tags cleared");
                };
                items.Add(clear);

                drop.Items.AddRange(items.ToArray());
                Fluent.StyleMenuItems(drop);

                foreach (var mark in marks)
                {
                    Fluent.SetMenuGlyph(mark.Key, mark.Value ? Fluent.Glyphs.Checkmark : Fluent.Glyphs.Partial, DeviceDpi);
                    if (mark.Value) mark.Key.ForeColor = Fluent.Accent;
                }
            }
            finally
            {
                drop.ResumeLayout();
            }
        }

        // Adds the tag to every selected account, or removes it when they all already have it.
        private void ToggleTag(string tag)
        {
            List<LainAccount> accounts = SelectedAccounts();
            if (accounts.Count == 0) return;

            bool remove = accounts.All(a => HasTag(AccountMeta.Read(Key, a), tag));
            if (!remove && accounts.Any(a => !HasTag(AccountMeta.Read(Key, a), tag) && AccountMeta.Read(Key, a).Tags.Count >= AccountMeta.MaxTags))
            {
                ShowToast(string.Format("An account can have at most {0} tags", AccountMeta.MaxTags), ToastKind.Warning);
                return;
            }

            UpdateSelectedMeta(meta =>
            {
                if (remove) meta.Tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                else if (!HasTag(meta, tag)) meta.Tags.Add(tag);
            });
            ShowToast(string.Format(remove ? "Removed tag \u201C{0}\u201D" : "Tagged \u201C{0}\u201D", tag));
        }

        private void AddNewTag()
        {
            int count = AccountView.SelectedRows.Count;
            if (count == 0) return;

            IsDialogOpen = true;
            string text = FluentPrompt.AskText(this, "New tag",
                count == 1 ? "Add a tag to the selected account." : string.Format("Add a tag to the {0} selected accounts.", count),
                string.Empty, "e.g. work", AccountMeta.MaxTagLength, "Add");
            IsDialogOpen = false;

            List<string> parsed = AccountMeta.ParseTags(text);
            if (parsed.Count == 0) return;

            // reuse an existing tag's casing so "Work" and "work" don't end up as two filters
            string tag = AllTags().FirstOrDefault(t => string.Equals(t, parsed[0], StringComparison.OrdinalIgnoreCase)) ?? parsed[0];
            if (SelectedAccounts().All(a => HasTag(AccountMeta.Read(Key, a), tag)))
            {
                ShowToast(string.Format("Already tagged \u201C{0}\u201D", tag), ToastKind.Information);
                return;
            }
            ToggleTag(tag);
        }

        private static string AccountRowToolTip(string link, AccountMeta meta)
        {
            List<string> hints = new List<string>(2);
            Uri website;
            if (ExternalLinkPolicy.TryNormalize(link, out website))
                hints.Add(website.IdnHost);
            if (meta != null && meta.LastUsed.HasValue)
                hints.Add("Last used " + FormatDate(meta.LastUsed));
            return string.Join("  ·  ", hints);
        }

        // Records when an account was last used; the list is not re-sorted so rows never jump under the cursor.
        private void MarkUsed(DataGridViewRow row)
        {
            MarkUsed(AccountOf(row), row);
        }

        internal static void MarkUsed(LainAccount account)
        {
            if (account == null) return;
            foreach (Form openForm in Application.OpenForms)
            {
                MainForm form = openForm as MainForm;
                if (form == null) continue;
                form.MarkUsed(account, null);
                return;
            }
        }

        private void MarkUsed(LainAccount account, DataGridViewRow row)
        {
            try
            {
                if (account == null || Key == null) return;

                AccountMeta meta = AccountMeta.Read(Key, account).Clone();
                meta.LastUsed = DateTime.UtcNow;
                AccountMeta.Write(Key, account, meta);

                // Schedule persistence immediately after the metadata write. UI refreshes below are best-effort
                // and must never prevent LastUsed from being saved.
                _savePending = true;
                _saveTimer.Stop();
                _saveTimer.Start();
                NotifyVaultChangesPending();

                try
                {
                    if (row == null)
                    {
                        foreach (DataGridViewRow visibleRow in AccountView.Rows)
                        {
                            if (ReferenceEquals(AccountOf(visibleRow), account))
                            {
                                row = visibleRow;
                                break;
                            }
                        }
                    }

                    if (row != null && row.Index >= 0 && row.Index < AccountView.Rows.Count)
                    {
                        row.Cells[0].ToolTipText = AccountRowToolTip(Convert.ToString(row.Cells[3].Value), meta);
                        AccountView.InvalidateCell(0, row.Index);
                    }
                    else
                    {
                        AccountView.InvalidateColumn(0);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[Lain.Accounts] Could not refresh recent-activity indicator: " + ex);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[Lain.Accounts] Could not update last-used metadata: " + ex);
            }
        }

        private bool FlushPendingSave(bool showMessages = true)
        {
            _saveTimer.Stop();
            bool saved = _savePending
                ? Program.SaveSettings(showMessages)
                : Program.SaveVaultIfDirty(showMessages);
            if (!saved) return false;

            _savePending = false;
            _saveTimer.Interval = SaveDebounceInterval;
            return true;
        }

        internal static void NotifyVaultSaved()
        {
            for (int i = 0; i < Application.OpenForms.Count; i++)
            {
                MainForm form = Application.OpenForms[i] as MainForm;
                if (form == null) continue;
                try
                {
                    form._savePending = false;
                    form._saveTimer.Stop();
                    form.SetVaultUiState(VaultUiState.Saved);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[Lain.Status] Vault save succeeded, but the status display could not be refreshed: " + ex);
                }
                return;
            }
        }

        private void favorite_Click(object sender, EventArgs e)
        {
            ToggleFavorite();
        }

        private void RestoreSelection(HashSet<LainAccount> accounts, int fallbackIndex)
        {
            AccountView.ClearSelection();
            if (AccountView.Rows.Count == 0) return;

            DataGridViewRow current = null;
            List<DataGridViewRow> matches = new List<DataGridViewRow>();

            foreach (DataGridViewRow row in AccountView.Rows)
            {
                LainAccount a = AccountOf(row);
                if (a != null && accounts.Contains(a)) matches.Add(row);
            }

            if (matches.Count > 0)
            {
                current = matches[0];
            }
            else
            {
                current = AccountView.Rows[Math.Max(0, Math.Min(fallbackIndex, AccountView.Rows.Count - 1))];
                matches.Add(current);
            }

            AccountView.CurrentCell = current.Cells[0];
            AccountView.ClearSelection();
            foreach (DataGridViewRow row in matches) row.Selected = true;
        }

        internal void ApplyDateColumns()
        {
            _colCreated.Visible = Options.CurrentOptions.ShowCreatedColumn;
            _colModified.Visible = Options.CurrentOptions.ShowModifiedColumn;
        }

        internal void SetAutoSizeColumns()
        {
            if (Options.CurrentOptions.AutoSizeColumns)
            {
                AccountView.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
                Column5.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
                _colCreated.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
                _colModified.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
            }
            else
            {
                AccountView.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells;
                AccountView.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
            }
        }

        // weak, reused, old and (on request) breached passwords
        private void AnalyzeAccounts()
        {
            if (Accounts.Count == 0) return;

            bool refreshSearchAfterDialog = _searchTimer.Enabled;
            _searchTimer.Stop();
            LainAccount edit = null;

            try
            {
                using (SecurityReportForm f = new SecurityReportForm())
                {
                    IsDialogOpen = true;
                    f.ShowDialog(this);
                    edit = f.EditAccount;
                }
            }
            finally
            {
                IsDialogOpen = false;
                if (refreshSearchAfterDialog && !IsDisposed && !Disposing && !_lockPending && Key != null) Search();
            }

            if (IsDisposed || Disposing || _lockPending || Key == null) return;
            if (edit != null)
            {
                LoadAccounts(edit);
                Modify();
            }
        }

        internal void SetFontSize()
        {
            float size = 11f;
            if (Options.CurrentOptions.FontSize == 0) size = 10f;
            if (Options.CurrentOptions.FontSize == 2) size = 12.5f;

            Font nextAccountFont = Fluent.Ui(size);
            Font nextAccountTitleFont = Fluent.UiSemibold(size);
            Font nextHeaderFont = Fluent.UiSemibold(size - 1.5f);
            Font nextPasswordFont = Fluent.Mono(size - 0.5f);
            Font previousAccountFont = _accountFont;
            Font previousAccountTitleFont = _accountTitleFont;
            Font previousHeaderFont = _accountHeaderFont;
            Font previousPasswordFont = _passwordFont;

            _accountFont = nextAccountFont;
            _accountTitleFont = nextAccountTitleFont;
            _accountHeaderFont = nextHeaderFont;
            _passwordFont = nextPasswordFont;

            leftPanel.Font = nextAccountFont;
            lblEmpty.Font = nextAccountFont;
            AccountView.ApplyColors(nextAccountFont, nextHeaderFont);
            Column1.DefaultCellStyle = new DataGridViewCellStyle(Column1.DefaultCellStyle) { Font = nextAccountTitleFont };
            Column3.DefaultCellStyle = new DataGridViewCellStyle(Column3.DefaultCellStyle) { Font = nextPasswordFont };

            int rowHeight = (int)(nextAccountFont.Height * (Options.CurrentOptions.CompactRows ? 1.5f : 2f));
            AccountView.ColumnHeadersHeight = (int)(nextAccountFont.Height * 2.1f);
            AccountView.RowTemplate.Height = rowHeight;

            int firstRow = AccountView.FirstDisplayedScrollingRowIndex;
            AccountView.SuspendLayout();
            try
            {
                foreach (DataGridViewRow row in AccountView.Rows)
                {
                    if (row.Height != rowHeight) row.Height = rowHeight;
                }
            }
            finally
            {
                AccountView.ResumeLayout();
            }

            if (firstRow >= 0 && firstRow < AccountView.RowCount) AccountView.FirstDisplayedScrollingRowIndex = firstRow;
            DataGridViewRow current = AccountView.CurrentRow;
            if (current != null && current.Visible && !current.Displayed) AccountView.FirstDisplayedScrollingRowIndex = current.Index;
            PositionEmptyState();

            DisposeFontIfReplaced(previousAccountFont, nextAccountFont, nextAccountTitleFont, nextHeaderFont, nextPasswordFont);
            DisposeFontIfReplaced(previousAccountTitleFont, nextAccountFont, nextAccountTitleFont, nextHeaderFont, nextPasswordFont);
            DisposeFontIfReplaced(previousHeaderFont, nextAccountFont, nextAccountTitleFont, nextHeaderFont, nextPasswordFont);
            DisposeFontIfReplaced(previousPasswordFont, nextAccountFont, nextAccountTitleFont, nextHeaderFont, nextPasswordFont);
        }

        private static void DisposeFontIfReplaced(Font previous, params Font[] current)
        {
            if (previous == null) return;
            foreach (Font font in current)
            {
                if (ReferenceEquals(previous, font)) return;
            }
            previous.Dispose();
        }

        private void DisposeAccountFonts()
        {
            DisposeFontIfReplaced(_accountFont);
            DisposeFontIfReplaced(_accountTitleFont, _accountFont);
            DisposeFontIfReplaced(_accountHeaderFont, _accountFont, _accountTitleFont);
            DisposeFontIfReplaced(_passwordFont, _accountFont, _accountTitleFont, _accountHeaderFont);
            _accountFont = _accountTitleFont = _accountHeaderFont = _passwordFont = null;
        }

        private void AccountView_SelectionChanged(object sender, EventArgs e)
        {
            UpdateView();
        }

        private void btnMore_Click(object sender, EventArgs e)
        {
            moreMenu.Show(btnMore, new Point(btnMore.Width, btnMore.Height + 4), ToolStripDropDownDirection.BelowLeft);
        }

        private void ImportAccounts_Click(object sender, EventArgs e)
        {
            if (Key == null) return;

            IsDialogOpen = true;
            try
            {
                const string instructions =
                    "Export your saved passwords to a CSV file, then select that file here.\n\n" +
                    "Firefox: Passwords (about:logins) > menu > Export Logins\n" +
                    "Chrome: Google Password Manager > Settings > Export passwords\n" +
                    "Edge: Settings > Profiles > Passwords > Export passwords\n\n" +
                    "Browser CSV exports contain passwords in plain text. Keep the file private and delete it after importing.";

                DialogResult instructionResult = FluentMessageBox.Show(this, instructions, "Import browser accounts",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, "Choose CSV", "Cancel");
                if (IsDisposed || Disposing || _lockPending || Key == null || instructionResult != DialogResult.Yes) return;

                using (OpenFileDialog dialog = new OpenFileDialog())
                {
                    dialog.Title = "Select a browser password export";
                    dialog.Filter = "Browser password exports (*.csv)|*.csv|All files (*.*)|*.*";
                    dialog.CheckFileExists = true;
                    dialog.Multiselect = false;
                    dialog.RestoreDirectory = true;

                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    if (IsDisposed || Disposing || _lockPending || Key == null) return;

                    if (!FlushPendingSave()) return;
                    BrowserAccountImportResult result = BrowserAccountImporter.Import(dialog.FileName, Key, Accounts);
                    if (result.Imported > 0)
                    {
                        LoadAccounts(result.LastImported);
                        if (!Program.SaveSettings()) return;
                    }

                    StringBuilder summary = new StringBuilder();
                    summary.Append(result.Imported == 0
                        ? "No new accounts were imported."
                        : string.Format("Imported {0} account{1} into your encrypted vault.",
                            result.Imported, result.Imported == 1 ? string.Empty : "s"));

                    if (result.Duplicates > 0)
                        summary.AppendFormat("\nSkipped {0} exact duplicate{1}.", result.Duplicates, result.Duplicates == 1 ? string.Empty : "s");
                    if (result.Skipped > 0)
                        summary.AppendFormat("\nSkipped {0} invalid or incomplete row{1}.", result.Skipped, result.Skipped == 1 ? string.Empty : "s");

                    summary.Append("\n\nDelete the plaintext CSV export when you no longer need it.");
                    FluentMessageBox.Show(this, summary.ToString(), "Browser import complete",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                FluentMessageBox.Show(this, ex.Message, "Browser import failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                IsDialogOpen = false;
            }
        }

        private void MainForm_Load(object sender, EventArgs e)
        {

        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            CreateNewAccount();
        }

        private void copyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            CopyAccount();
        }

        private void btnRemoveAll_Click(object sender, EventArgs e)
        {
            RemoveAll();
        }

        private void btnLock_Click(object sender, EventArgs e)
        {
            Lock();
        }

        private void btnOptions_Click(object sender, EventArgs e)
        {
            OptionsForm f = new OptionsForm(this);
            IsDialogOpen = true;
            f.ShowDialog(this);
            IsDialogOpen = false;
            if (IsDisposed || Disposing || _lockPending || Key == null) return;
            TriggerTimer();
            UpdateAutoLockStatus();
            AccountView.Focus();
        }

        private void btnAbout_Click(object sender, EventArgs e)
        {
            AboutForm f = new AboutForm();
            IsDialogOpen = true;
            f.ShowDialog(this);
            IsDialogOpen = false;
        }

        private void clearPic_Click(object sender, EventArgs e)
        {
            txtSearch.Clear();
        }

        private void newToolStripMenuItem_Click(object sender, EventArgs e)
        {
            CreateNewAccount();
        }

        private void ediToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Modify();
        }

        private void removeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Remove();
        }

        private void timerAutoLock_Tick(object sender, EventArgs e)
        {
            if (Options.CurrentOptions.AutoLock) Lock();
            else timerAutoLock.Stop();
        }

        private void IdleTimer_Tick(object sender, EventArgs e)
        {
            if (!Options.CurrentOptions.AutoLock || Key == null || _isLocking || _lockPending) return;

            LASTINPUTINFO lastInput = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref lastInput)) return;

            uint idleMilliseconds = unchecked((uint)Environment.TickCount - lastInput.dwTime);
            uint limit = (uint)Math.Max(1, Math.Min(1440, Options.CurrentOptions.Minutes)) * ONE_MINUTE_IN_MILLISECONDS;
            if (idleMilliseconds >= limit) Lock();
        }

        private void MainForm_Activated(object sender, EventArgs e)
        {
            timerAutoLock.Stop();
            UpdateAutoLockStatus();
            UpdateClipboardStatus();
            if (!_isLocking && !_lockPending && !_idleTimer.Enabled) _idleTimer.Start();
        }

        private void MainForm_Deactivate(object sender, EventArgs e)
        {
            if (Options.CurrentOptions.AutoLock && !IsDialogOpen && !_isLocking && !_lockPending)
            {
                TriggerTimer();
                timerAutoLock.Start();
            }
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {
            UpdateAutoLockStatus();
            LayoutLockPendingOverlay();
            if (WindowState == FormWindowState.Minimized && Options.CurrentOptions.LockWhenMinimized && !_lockPending)
                Lock();
        }

        private void MainForm_DpiChanged(object sender, DpiChangedEventArgs e)
        {
            SetFontSize();
            LayoutLockPendingOverlay();
            actionBar.Height = Fluent.Scale(this, 60);
            actionBar.Padding = new Padding(Fluent.Scale(this, 12), Fluent.Scale(this, 2), Fluent.Scale(this, 16), Fluent.Scale(this, 2));
            _navigationDivider.Size = new Size(Fluent.Scale(this, 1), Fluent.Scale(this, 22));
            _navigationDivider.Margin = new Padding(Fluent.Scale(this, 6), Fluent.Scale(this, 8), Fluent.Scale(this, 6), Fluent.Scale(this, 8));
            _navigationStrip.Margin = new Padding(Fluent.Scale(this, 4), 0, Fluent.Scale(this, 4), 0);
            BuildQuickNavigation();
            PositionEmptyState();
        }

        private void SubscribeSystemEvents()
        {
            if (_systemEventsSubscribed) return;
            SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
            SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
            _systemEventsSubscribed = true;
        }

        private void UnsubscribeSystemEvents()
        {
            if (!_systemEventsSubscribed) return;
            SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
            SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
            _systemEventsSubscribed = false;
        }

        private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock ||
                e.Reason == SessionSwitchReason.ConsoleDisconnect ||
                e.Reason == SessionSwitchReason.RemoteDisconnect ||
                e.Reason == SessionSwitchReason.SessionUnlock)
                LockForSystemEvent();
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            // Resume is a defensive retry if Windows suspended before the queued suspend callback ran.
            if (e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume) LockForSystemEvent();
        }

        private void LockForSystemEvent()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try
            {
                if (InvokeRequired) BeginInvoke(new Action(LockIfUnlocked));
                else LockIfUnlocked();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void LockIfUnlocked()
        {
            if (!IsDisposed && !Disposing && Key != null && !_isLocking) Lock();
        }

        private void txtPassword_TextChanged(object sender, EventArgs e)
        {
            if (_suppressSearch) return;

            // typing is debounced; clearing the box responds at once
            _searchTimer.Stop();
            if (txtSearch.TextLength == 0) Search();
            else _searchTimer.Start();
        }

        private async void btnUpdate_Click(object sender, EventArgs e)
        {
            await CheckForUpdateAsync(true);
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (HasActiveSecurityOperation())
            {
                e.Cancel = true;
                if (_lockPending) ScheduleLockSaveRetry(true);
                return;
            }

            // Never silently discard a failed save. In lock-pending mode keep the account view concealed
            // and avoid opening a save-error dialog over it; the confirmation below is the explicit discard path.
            if (!FlushPendingSave(!_lockPending))
            {
                // A lock transition must never fall back to a visible unlocked window if the final
                // close-time flush fails after the initial save succeeded.
                if (_isLocking)
                {
                    e.Cancel = true;
                    ScheduleLockSaveRetry();
                    return;
                }

                DialogResult result = FluentMessageBox.Show(this,
                    "Lain could not save the latest changes. Exit without saving and discard those in-memory changes?",
                    "Unsaved changes", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    "Exit without saving", "Keep Lain open", true);
                if (result != DialogResult.Yes)
                {
                    e.Cancel = true;
                    if (_lockPending) ScheduleLockSaveRetry();
                    return;
                }

                Program.DiscardPendingVaultChanges();
            }

            _isClosing = true;
            if (_updateClient != null && _updateClient.IsBusy)
            {
                try { _updateClient.CancelAsync(); }
                catch (ObjectDisposedException) { }
            }

            Stopwatch closeTimer = Stopwatch.StartNew();
            UnsubscribeSystemEvents();
            _idleTimer.Stop();
            SaveWindowState();
            Program.SaveOptionsSettings();
            ClearSensitiveUi();
            closeTimer.Stop();
            Debug.WriteLine("[Lain.Perf] Main-form close cleanup: " + closeTimer.ElapsedMilliseconds + " ms");

            // only removes clipboard data Lain still owns; anything copied by another app is left alone
            SecureClipboard.ClearIfOurs();
        }

        private void ClearSensitiveUi()
        {
            _searchTimer.Stop();
            AccountView.CancelEdit();

            // Rows.Clear() drops the grid's references without triggering per-cell value-change work.
            AccountView.ClearSelection();
            AccountView.Rows.Clear();

            // Filters and dynamically generated menu labels can also contain decrypted tags.
            _filterTag = null;
            _filterFavorites = false;
            _filterRecentlyAccessed = false;
            ClearQuickNavigation();
            _viewMenu.Close();
            _viewMenu.Items.Clear();
            _tagsMenuItem.DropDownItems.Clear();
            UpdateViewButton();

            _suppressSearch = true;
            try { txtSearch.Clear(); }
            finally { _suppressSearch = false; }

            clearPic.Visible = false;
            lblEmpty.Text = string.Empty;
        }

        private void toolStripMenuItem1_Click(object sender, EventArgs e)
        {
            CopyPassword();
        }

        private void AccountView_CellMouseDoubleClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.RowIndex < 0 || e.Button != MouseButtons.Left) return;
            Modify();
        }

        private void openLinkBtn_Click(object sender, EventArgs e)
        {
            OpenLink();
        }

        private void btnAnalyze_Click(object sender, EventArgs e)
        {
            AnalyzeAccounts();
        }

        private void VerifyVaultIntegrity_Click(object sender, EventArgs e)
        {
            if (Key == null) return;

            try
            {
                bool allVerified;
                string report = CryLain.VerifyVaultIntegrity(Key, out allVerified);
                FluentMessageBox.Show(this, report, "Vault integrity verification",
                    MessageBoxButtons.OK, allVerified ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                FluentMessageBox.Show(this, "Vault integrity verification could not be completed.\n\n" + ex.Message,
                    "Vault verification unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void AccountView_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && e.RowIndex != -1)
            {
                DataGridViewRow row = AccountView.Rows[e.RowIndex];

                // right-clicking inside a multi-selection acts on all of it; elsewhere it selects just that row
                if (!row.Selected) AccountView.CurrentCell = row.Cells[e.ColumnIndex == -1 ? 1 : e.ColumnIndex];
                row.Selected = true;

                AccountView.Focus();
            }
        }

        private void txtSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                if (string.IsNullOrEmpty(txtSearch.Text)) AccountView.Focus();
                else txtSearch.Clear();
                e.SuppressKeyPress = true;
            }

            if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter) && AccountView.Rows.Count > 0)
            {
                AccountView.Focus();
                e.SuppressKeyPress = true;
            }
        }

        private void ShowKeyboardShortcuts()
        {
            const string shortcuts =
                "Vault and accounts\n" +
                "Ctrl+N      New account\n" +
                "Ctrl+F      Search accounts\n" +
                "Ctrl+D      Pin or unpin selected accounts\n" +
                "Ctrl+L      Lock vault\n" +
                "Ctrl+O      Open options\n" +
                "Ctrl+S      Save vault / retry failed save\n\n" +
                "Selected account\n" +
                "Ctrl+Q      Copy username\n" +
                "Ctrl+W      Copy password\n" +
                "Ctrl+E      Open website\n" +
                "Enter          Edit account\n" +
                "Delete         Delete selected accounts\n\n" +
                "Other\n" +
                "Ctrl+R      Open security report\n" +
                "Esc             In search: clear text or focus the account list\n" +
                "F1               Show keyboard shortcuts";

            FluentMessageBox.Show(this, shortcuts, "Keyboard shortcuts",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (_lockPending)
            {
                if (e.Alt && e.KeyCode == Keys.F4) return;
                if (e.Control && e.KeyCode == Keys.S) RetryLockPendingSave_Click(this, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            if (e.KeyCode == Keys.F1 && e.Modifiers == Keys.None)
            {
                ShowKeyboardShortcuts();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.S)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                bool hadPendingChanges = _savePending || _vaultUiState != VaultUiState.Saved;
                if (FlushPendingSave())
                    ShowToast(hadPendingChanges ? "Vault saved" : "Vault is up to date", ToastKind.Information);
                return;
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.Q)
            {
                copyToolStripMenuItem.PerformClick();
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.W)
            {
                toolStripMenuItem1.PerformClick();
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.E)
            {
                openLinkBtn.PerformClick();
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.F)
            {
                txtSearch.Focus();
                if (!string.IsNullOrEmpty(txtSearch.Text)) txtSearch.SelectAll();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }

            if (e.KeyCode == Keys.Delete && !txtSearch.Focused)
            {
                removeToolStripMenuItem.PerformClick();
            }

            if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None && !txtSearch.Focused)
            {
                ediToolStripMenuItem.PerformClick();
                e.SuppressKeyPress = true;
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.N)
            {
                CreateNewAccount();
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.L)
            {
                Lock();
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.O)
            {
                btnOptions.PerformClick();
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.D)
            {
                ToggleFavorite();
                e.SuppressKeyPress = true;
            }

            if (e.Modifiers == Keys.Control && e.KeyCode == Keys.R)
            {
                if (btnAnalyze.Enabled) AnalyzeAccounts();
                e.SuppressKeyPress = true;
            }
        }

    }
}
