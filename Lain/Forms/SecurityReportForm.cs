using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Lain {
    // Combined vault health check: weak, reused, duplicate logins and old passwords, plus an optional online breach check.
    // Passwords are never displayed or copied; only account titles and descriptions of the problem.
    public sealed partial class SecurityReportForm : Form {
        internal enum IssueKind { Breached, Reused, DuplicateLogin, Weak, Old, MissingPassword, MissingUsername }

        internal sealed class Issue {
            internal IssueKind Kind;
            internal string Account;
            internal LainAccount Ref;
            internal string Details;
        }

        const int OldAfterDays = 365;
        const string BreachPrivacyNotice = "Breach check is optional. Only the first 5 characters of each password's SHA-1 hash are sent to " +
                                            "haveibeenpwned.com; your passwords never leave this computer.";

        internal sealed class AnalysisResult {
            internal List<Issue> Issues;
            internal int AccountCount;
            internal int CheckedCount;
        }

        sealed class BreachCandidates {
            internal Dictionary<string, List<LainAccount>> AccountsByHash;
            internal List<string> Hashes;
        }

        readonly List<Issue> _issues = new List<Issue>();
        readonly Dictionary<IssueKind, FluentLabel> _metricValues = new Dictionary<IssueKind, FluentLabel>();
        readonly List<Font> _metricFonts = new List<Font>();
        readonly FlowLayoutPanel _summaryPanel = new FlowLayoutPanel();
        readonly ModernButton _filterButton = new ModernButton();
        readonly ContextMenuStrip _filterMenu = new ContextMenuStrip();
        ToolStripMenuItem _breachFilterItem;
        IssueKind? _filterKind;
        CancellationTokenSource _analysisCancel;
        CancellationTokenSource _breachCancel;
        Font _issueFont;
        int _accountCount;
        int _checkedCount;
        bool _breachChecked;
        bool _analysisCompleted;
        bool _closeRequested;
        bool _allowClose;
        LainAccount _pendingEditAccount;

        // The account the user chose to edit, or null.
        internal LainAccount EditAccount { get; private set; }

        internal bool IsBusy { get { return _analysisCancel != null || _breachCancel != null; } }

        internal void PrepareForLock()
        {
            if (IsDisposed || Disposing) return;

            _closeRequested = true;
            _filterMenu.Close();
            if (_analysisCancel != null) _analysisCancel.Cancel();
            if (_breachCancel != null) _breachCancel.Cancel();
            FinishCloseIfRequested();
        }

        public SecurityReportForm()
        {
            InitializeComponent();
            Options.ApplyTheme(this);
            ConfigureReportLayout();
            BuildSummaryMetrics();
            BuildFilterMenu();

            grid.ApplyColors(null, null);
            _issueFont = Fluent.UiSemibold(grid.DefaultCellStyle.Font.SizeInPoints);
            Disposed += (s, e) =>
            {
                if (_issueFont != null) _issueFont.Dispose();
                foreach (Font font in _metricFonts) font.Dispose();
                _metricFonts.Clear();
                _filterMenu.Dispose();
            };
            gridCard.BackColor = Fluent.Surface;
            grid.Controls.Add(lblEmpty);
            lblEmpty.ForeColor = Fluent.TextSecondary;
            lblEmpty.BackColor = Fluent.Surface;
            lblSubtitle.ForeColor = Fluent.TextSecondary;
            lblStatus.ForeColor = Fluent.TextSecondary;
            shieldIcon.GlyphColor = Fluent.Accent;

            grid.SelectionChanged += (s, e) => btnEdit.Enabled = grid.SelectedRows.Count > 0;
            grid.CellMouseDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.Button == MouseButtons.Left) EditSelected(); };
            grid.KeyDown += grid_KeyDown;
            grid.Resize += (s, e) => CenterEmptyLabel();
            btnEdit.Click += (s, e) => EditSelected();
            btnCopy.Click += btnCopy_Click;
            btnBreach.Click += btnBreach_Click;
            _filterButton.Click += (s, e) => _filterMenu.Show(_filterButton, new Point(0, _filterButton.Height + 4));
            FormClosing += SecurityReportForm_FormClosing;
            FormClosed += (s, e) => ClearSensitiveReportData();
            Shown += SecurityReportForm_Shown;

            Fluent.StyleDialog(this);
            grid.Enabled = false;
            btnEdit.Enabled = false;
            btnCopy.Enabled = false;
            btnBreach.Enabled = false;
            _filterButton.Enabled = false;
            lblEmpty.Text = "Analyzing passwords\u2026";
            lblEmpty.ForeColor = Fluent.TextSecondary;
            lblEmpty.Visible = true;
            lblStatus.Text = "Checking password strength, reuse and age\u2026";
        }

        private void ConfigureReportLayout()
        {
            ClientSize = new Size(980, 700);
            MinimumSize = new Size(760, 560);
            lblSubtitle.Size = new Size(920, 22);
            _summaryPanel.Location = new Point(30, 94);
            _summaryPanel.Size = new Size(920, 68);
            _summaryPanel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _summaryPanel.FlowDirection = FlowDirection.LeftToRight;
            _summaryPanel.WrapContents = false;
            _summaryPanel.AutoScroll = true;
            _summaryPanel.Margin = Padding.Empty;
            _summaryPanel.Padding = Padding.Empty;
            _summaryPanel.BackColor = Fluent.Background;

            _filterButton.Location = new Point(30, 172);
            _filterButton.Size = new Size(190, 34);
            _filterButton.Text = "All findings";
            _filterButton.Glyph = Fluent.Glyphs.Filter;
            _filterButton.Variant = ButtonVariant.Secondary;
            _filterButton.AccessibleName = "Filter security findings";
            Controls.Add(_summaryPanel);
            Controls.Add(_filterButton);
            _summaryPanel.BringToFront();
            _filterButton.BringToFront();

            gridCard.Location = new Point(30, 216);
            gridCard.Size = new Size(920, 358);
            gridCard.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lblStatus.Location = new Point(30, 582);
            lblStatus.Size = new Size(920, 42);
            lblStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lblStatus.AutoEllipsis = true;
        }

        private void BuildSummaryMetrics()
        {
            AddMetric(IssueKind.MissingPassword, "Missing password");
            AddMetric(IssueKind.MissingUsername, "Missing username");
            AddMetric(IssueKind.Weak, "Weak");
            AddMetric(IssueKind.Reused, "Reused");
            AddMetric(IssueKind.DuplicateLogin, "Duplicate login");
            AddMetric(IssueKind.Old, "Old");
            AddMetric(IssueKind.Breached, "Breached");
            _summaryPanel.BringToFront();
        }

        private void AddMetric(IssueKind kind, string caption)
        {
            Card card = new Card
            {
                Size = new Size(120, 64),
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(10, 5, 8, 4),
                BackColor = Fluent.Surface,
                BorderColor = Fluent.Border
            };
            FluentLabel value = new FluentLabel
            {
                AutoSize = true,
                Font = Fluent.Display(16F),
                ForeColor = KindColor(kind),
                Location = new Point(10, 5),
                Text = "0",
                AccessibleName = caption + " findings"
            };
            FluentLabel title = new FluentLabel
            {
                AutoSize = true,
                Font = Fluent.Ui(8.5F),
                ForeColor = Fluent.TextSecondary,
                Location = new Point(10, 35),
                Text = caption,
                AccessibleName = caption
            };
            _metricFonts.Add(value.Font);
            _metricFonts.Add(title.Font);
            card.Controls.Add(value);
            card.Controls.Add(title);
            _summaryPanel.Controls.Add(card);
            _metricValues.Add(kind, value);
        }

        private void UpdateSummaryMetrics()
        {
            foreach (KeyValuePair<IssueKind, FluentLabel> metric in _metricValues)
            {
                metric.Value.Text = metric.Key == IssueKind.Breached && !_breachChecked
                    ? "—"
                    : Count(metric.Key).ToString();
            }
        }

        private void BuildFilterMenu()
        {
            AddFilterItem("All findings", null);
            _filterMenu.Items.Add(new ToolStripSeparator());
            AddFilterItem("Missing password", IssueKind.MissingPassword);
            AddFilterItem("Missing username", IssueKind.MissingUsername);
            AddFilterItem("Weak", IssueKind.Weak);
            AddFilterItem("Reused", IssueKind.Reused);
            AddFilterItem("Duplicate login", IssueKind.DuplicateLogin);
            AddFilterItem("Old", IssueKind.Old);
            _breachFilterItem = AddFilterItem("Breached", IssueKind.Breached);
            _breachFilterItem.Enabled = false;
            Fluent.StyleMenu(_filterMenu);
        }

        private ToolStripMenuItem AddFilterItem(string text, IssueKind? kind)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Click += (s, e) =>
            {
                _filterKind = kind;
                _filterButton.Text = kind.HasValue ? text : "All findings";
                Render(null);
            };
            _filterMenu.Items.Add(item);
            return item;
        }

        private async void SecurityReportForm_Shown(object sender, EventArgs e)
        {
            CancellationTokenSource cancellation = new CancellationTokenSource();
            _analysisCancel = cancellation;

            try
            {
                VaultKey key = MainForm.Key;
                LainAccount[] accounts = MainForm.Accounts.ToArray();
                IProgress<int> progress = new Progress<int>(processed =>
                {
                    if (!IsDisposed && !_closeRequested && !_analysisCompleted)
                        lblStatus.Text = string.Format("Analyzing passwords…  {0:N0} of {1:N0} accounts", processed, accounts.Length);
                });
                AnalysisResult result = await Task.Run(() => Analyze(key, accounts, cancellation.Token, progress), cancellation.Token);
                _analysisCompleted = true;
                if (IsDisposed || _closeRequested) return;

                _issues.AddRange(result.Issues);
                _accountCount = result.AccountCount;
                _checkedCount = result.CheckedCount;
                UpdateSummaryMetrics();
                lblStatus.ForeColor = Fluent.TextSecondary;
                lblStatus.Text = BreachPrivacyNotice;
                Render(null);
                grid.Enabled = true;
                btnCopy.Enabled = true;
                btnBreach.Enabled = true;
                _filterButton.Enabled = true;
            }
            catch (OperationCanceledException)
            {
                _analysisCompleted = true;
                if (!IsDisposed && !_closeRequested)
                {
                    lblStatus.Text = "Security analysis cancelled.";
                    lblStatus.ForeColor = Fluent.TextSecondary;
                }
            }
            catch (Exception ex)
            {
                _analysisCompleted = true;
                if (!IsDisposed && !_closeRequested)
                {
                    lblStatus.Text = "The security analysis failed: " + ex.Message;
                    lblStatus.ForeColor = Fluent.Danger;
                    lblEmpty.Text = "The security report could not be generated.";
                    lblEmpty.ForeColor = Fluent.Danger;
                    lblEmpty.Visible = true;
                    btnEdit.Enabled = false;
                    btnCopy.Enabled = false;
                    btnBreach.Enabled = false;
                    _filterButton.Enabled = false;
                }
            }
            finally
            {
                if (ReferenceEquals(_analysisCancel, cancellation)) _analysisCancel = null;
                cancellation.Dispose();
                FinishCloseIfRequested();
            }
        }

        internal static AnalysisResult Analyze(VaultKey key, LainAccount[] accounts, CancellationToken cancellationToken)
        {
            return Analyze(key, accounts, cancellationToken, null);
        }

        internal static AnalysisResult Analyze(VaultKey key, LainAccount[] accounts, CancellationToken cancellationToken, IProgress<int> progress)
        {
            DateTime now = DateTime.UtcNow;
            Dictionary<string, List<LainAccount>> byPasswordFingerprint = new Dictionary<string, List<LainAccount>>(StringComparer.Ordinal);
            Dictionary<string, List<LainAccount>> byLoginFingerprint = new Dictionary<string, List<LainAccount>>(StringComparer.Ordinal);
            Dictionary<LainAccount, string> accountNames = new Dictionary<LainAccount, string>();
            AnalysisResult result = new AnalysisResult { Issues = new List<Issue>(), AccountCount = accounts.Length, CheckedCount = 0 };
            byte[] comparisonKey = new byte[32];
            int processedAccounts = 0;

            try
            {
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(comparisonKey);

                using (HMACSHA256 fingerprint = new HMACSHA256(comparisonKey))
                using (VaultKey.Cipher c = key.Begin())
                {
                    foreach (LainAccount account in accounts)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string title = c.Decrypt(account.Name());
                        accountNames[account] = title;
                        string email = c.Decrypt(account.Email());
                        string password = c.Decrypt(account.Password());
                        string url = c.Decrypt(account.Link());
                        bool hasPassword = !string.IsNullOrEmpty(password);

                        if (!string.IsNullOrWhiteSpace(email))
                        {
                            string loginFingerprint = LoginFingerprint(fingerprint, url, email);
                            if (loginFingerprint != null)
                            {
                                List<LainAccount> sameLogin;
                                if (!byLoginFingerprint.TryGetValue(loginFingerprint, out sameLogin))
                                    byLoginFingerprint[loginFingerprint] = sameLogin = new List<LainAccount>();
                                sameLogin.Add(account);
                            }
                        }

                        if (!hasPassword)
                        {
                            result.Issues.Add(new Issue
                            {
                                Kind = IssueKind.MissingPassword,
                                Account = title,
                                Ref = account,
                                Details = "No password is saved for this account"
                            });
                        }

                        if (string.IsNullOrWhiteSpace(email))
                        {
                            result.Issues.Add(new Issue
                            {
                                Kind = IssueKind.MissingUsername,
                                Account = title,
                                Ref = account,
                                Details = "No username or email is saved for this account"
                            });
                        }

                        if (!hasPassword)
                        {
                            ReportAnalysisProgress(progress, ++processedAccounts, accounts.Length);
                            continue;
                        }
                        result.CheckedCount++;

                        StrengthResult strength = PasswordStrength.Evaluate(password, title, email);
                        if (strength.Score < PasswordStrength.WeakBelow)
                        {
                            result.Issues.Add(new Issue
                            {
                                Kind = IssueKind.Weak,
                                Account = title,
                                Ref = account,
                                Details = string.IsNullOrEmpty(strength.Hint) ? strength.Label : strength.Label + " \u2014 " + strength.Hint
                            });
                        }

                        // Keep only a process-local keyed fingerprint in the reuse index, never the plaintext password.
                        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
                        byte[] digest = null;
                        string passwordFingerprint;
                        try
                        {
                            digest = fingerprint.ComputeHash(passwordBytes);
                            passwordFingerprint = Convert.ToBase64String(digest);
                        }
                        finally
                        {
                            Array.Clear(passwordBytes, 0, passwordBytes.Length);
                            if (digest != null) Array.Clear(digest, 0, digest.Length);
                        }

                        List<LainAccount> same;
                        if (!byPasswordFingerprint.TryGetValue(passwordFingerprint, out same))
                            byPasswordFingerprint[passwordFingerprint] = same = new List<LainAccount>();
                        same.Add(account);

                        AccountMeta meta = AccountMeta.Read(c, account);
                        // Account creation is not evidence that the password was changed then.
                        // Unknown password-change dates are deliberately not classified as old.
                        DateTime? changed = meta.PasswordChanged;
                        if (changed.HasValue && (now - changed.Value).TotalDays >= OldAfterDays)
                        {
                            result.Issues.Add(new Issue { Kind = IssueKind.Old, Account = title, Ref = account, Details = "Not changed for " + Age(now - changed.Value) });
                        }

                        ReportAnalysisProgress(progress, ++processedAccounts, accounts.Length);
                    }
                }

                foreach (List<LainAccount> same in byPasswordFingerprint.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (same.Count < 2) continue;
                    foreach (LainAccount account in same)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string others = DescribeOtherAccounts(same, account, accountNames);
                        result.Issues.Add(new Issue { Kind = IssueKind.Reused, Account = accountNames[account], Ref = account, Details = "Same password as " + others });
                    }
                }

                foreach (List<LainAccount> same in byLoginFingerprint.Values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (same.Count < 2) continue;
                    foreach (LainAccount account in same)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string others = DescribeOtherAccounts(same, account, accountNames);
                        result.Issues.Add(new Issue
                        {
                            Kind = IssueKind.DuplicateLogin,
                            Account = accountNames[account],
                            Ref = account,
                            Details = "Same website and username as " + others
                        });
                    }
                }

                if (accounts.Length == 0 && progress != null) progress.Report(0);
                result.Issues.Sort(CompareIssues);
                return result;
            }
            finally
            {
                byPasswordFingerprint.Clear();
                byLoginFingerprint.Clear();
                accountNames.Clear();
                Array.Clear(comparisonKey, 0, comparisonKey.Length);
            }
        }

        private static void ReportAnalysisProgress(IProgress<int> progress, int processed, int total)
        {
            if (progress != null && (processed % 50 == 0 || processed == total))
                progress.Report(processed);
        }

        private static int CompareIssues(Issue left, Issue right)
        {
            int kindComparison = left.Kind.CompareTo(right.Kind);
            return kindComparison != 0
                ? kindComparison
                : StringComparer.CurrentCultureIgnoreCase.Compare(left.Account, right.Account);
        }

        private void ClearSensitiveReportData()
        {
            foreach (Issue issue in _issues)
            {
                issue.Account = null;
                issue.Details = null;
                issue.Ref = null;
            }
            _issues.Clear();

            // The grid contains account names and finding descriptions, never passwords.
            // Clearing the row collection releases those references without per-cell UI work.
            grid.Rows.Clear();
            lblEmpty.Text = string.Empty;
            lblStatus.Text = string.Empty;
            lblSubtitle.Text = string.Empty;
            foreach (FluentLabel value in _metricValues.Values) value.Text = string.Empty;
        }

        private void SecurityReportForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_allowClose) return;
            if (_analysisCancel == null && _breachCancel == null) return;

            e.Cancel = true;
            _closeRequested = true;
            if (_analysisCancel != null) _analysisCancel.Cancel();
            if (_breachCancel != null) _breachCancel.Cancel();
        }

        private void FinishCloseIfRequested()
        {
            if (!_closeRequested || _analysisCancel != null || _breachCancel != null || IsDisposed) return;

            _allowClose = true;
            if (_pendingEditAccount != null)
            {
                EditAccount = _pendingEditAccount;
                DialogResult = DialogResult.OK;
            }
            Close();
        }


        private static string DescribeOtherAccounts(List<LainAccount> group, LainAccount account, IDictionary<LainAccount, string> accountNames)
        {
            List<string> names = group.Where(a => !ReferenceEquals(a, account)).Take(3).Select(a => accountNames[a]).ToList();
            string summary = string.Join(", ", names);
            int remaining = group.Count - names.Count - 1;
            if (remaining > 0)
                summary += string.Format(CultureInfo.CurrentCulture, ", and {0} more", remaining);
            return summary;
        }

        internal static string NormalizeLoginSite(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;

            Uri uri;
            string candidate = url.Trim();
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out uri) ||
                (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                if (candidate.IndexOf("://", StringComparison.Ordinal) >= 0 ||
                    !Uri.TryCreate("https://" + candidate, UriKind.Absolute, out uri))
                    return null;
            }

            if ((!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) ||
                string.IsNullOrEmpty(uri.Host))
                return null;

            string host;
            try { host = uri.IdnHost.ToLowerInvariant(); }
            catch (UriFormatException) { return null; }

            if (!uri.IsDefaultPort) host += ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
            return host;
        }

        private static string LoginFingerprint(HMACSHA256 hmac, string url, string username)
        {
            string site = NormalizeLoginSite(url);
            if (site == null || string.IsNullOrWhiteSpace(username)) return null;

            byte[] siteBytes = Encoding.UTF8.GetBytes(site);
            byte[] usernameBytes = Encoding.UTF8.GetBytes(username.Trim().ToUpperInvariant());
            byte[] payload = null;
            byte[] digest = null;
            try
            {
                using (MemoryStream stream = new MemoryStream())
                using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(0x4C41494E); // Domain separation: "LAIN" login identity.
                    writer.Write(siteBytes.Length);
                    writer.Write(siteBytes);
                    writer.Write(usernameBytes.Length);
                    writer.Write(usernameBytes);
                    writer.Flush();
                    payload = stream.ToArray();
                }

                digest = hmac.ComputeHash(payload);
                return Convert.ToBase64String(digest);
            }
            finally
            {
                Array.Clear(siteBytes, 0, siteBytes.Length);
                Array.Clear(usernameBytes, 0, usernameBytes.Length);
                if (payload != null) Array.Clear(payload, 0, payload.Length);
                if (digest != null) Array.Clear(digest, 0, digest.Length);
            }
        }

        private static string Age(TimeSpan span)
        {
            int months = (int)(span.TotalDays / 30.44);
            if (months < 24) return months + " months";
            return (months / 12) + " years";
        }

        private static string KindText(IssueKind kind)
        {
            switch (kind)
            {
                case IssueKind.Breached: return "Breached";
                case IssueKind.Reused: return "Reused";
                case IssueKind.DuplicateLogin: return "Duplicate login";
                case IssueKind.Weak: return "Weak";
                case IssueKind.Old: return "Old";
                case IssueKind.MissingPassword: return "Missing password";
                case IssueKind.MissingUsername: return "Missing username";
                default: return "Duplicate login";
            }
        }

        private static Color KindColor(IssueKind kind)
        {
            switch (kind)
            {
                case IssueKind.Breached: return Fluent.Danger;
                case IssueKind.Reused: return Fluent.Caution;
                case IssueKind.DuplicateLogin: return Fluent.Caution;
                case IssueKind.Weak: return Fluent.Warning;
                case IssueKind.MissingPassword: return Fluent.Danger;
                case IssueKind.MissingUsername: return Fluent.Warning;
                default: return Fluent.TextSecondary;
            }
        }

        private int Count(IssueKind kind)
        {
            return _issues.Count(i => i.Kind == kind);
        }

        private void Render(LainAccount selectAccount)
        {
            if (selectAccount == null && grid.SelectedRows.Count > 0) selectAccount = grid.SelectedRows[0].Tag as LainAccount;

            Dictionary<IssueKind, DataGridViewCellStyle> issueStyles = new Dictionary<IssueKind, DataGridViewCellStyle>();
            foreach (IssueKind kind in Enum.GetValues(typeof(IssueKind)))
            {
                Color color = KindColor(kind);
                issueStyles[kind] = new DataGridViewCellStyle
                {
                    ForeColor = color,
                    SelectionForeColor = color,
                    Font = _issueFont
                };
            }
            DataGridViewCellStyle detailsStyle = new DataGridViewCellStyle
            {
                ForeColor = Fluent.TextSecondary,
                SelectionForeColor = Fluent.Text
            };

            List<Issue> visibleIssues = _filterKind.HasValue
                ? _issues.Where(issue => issue.Kind == _filterKind.Value).ToList()
                : _issues;
            DataGridViewRow[] rows = new DataGridViewRow[visibleIssues.Count];
            for (int i = 0; i < visibleIssues.Count; i++)
            {
                Issue issue = visibleIssues[i];
                DataGridViewRow row = new DataGridViewRow();
                row.CreateCells(grid, KindText(issue.Kind), issue.Account, issue.Details);
                row.Tag = issue.Ref;
                row.Cells[0].Style = issueStyles[issue.Kind];
                row.Cells[2].ToolTipText = issue.Details;
                row.Cells[2].Style = detailsStyle;
                rows[i] = row;
            }

            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                if (rows.Length > 0) grid.Rows.AddRange(rows);
            }
            finally
            {
                grid.ResumeLayout();
            }

            grid.ClearSelection();
            DataGridViewRow select = null;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (selectAccount != null && row.Tag == selectAccount) { select = row; break; }
            }
            if (select != null)
            {
                select.Selected = true;
                grid.CurrentCell = select.Cells[0];
            }
            btnEdit.Enabled = grid.SelectedRows.Count > 0;

            UpdateSummaryMetrics();
            lblSubtitle.Text = string.Format("{0} account{1} reviewed  \u00B7  {2} password{3} checked  \u00B7  {4} finding{5}",
                _accountCount, _accountCount == 1 ? "" : "s", _checkedCount, _checkedCount == 1 ? "" : "s",
                _issues.Count, _issues.Count == 1 ? "" : "s");

            lblEmpty.Visible = grid.Rows.Count == 0;
            if (_filterKind.HasValue)
            {
                lblEmpty.Text = "No " + KindText(_filterKind.Value).ToLowerInvariant() + " findings.";
                lblEmpty.ForeColor = Fluent.TextSecondary;
            }
            else if (_issues.Count == 0)
            {
                lblEmpty.Text = _checkedCount == 0
                    ? (_accountCount == 0 ? "Add an account to begin your local password review." : "There are no saved passwords to analyze yet.")
                    : "\u2713  No problems found. Your passwords look healthy.";
                lblEmpty.ForeColor = _checkedCount == 0 ? Fluent.TextSecondary : Fluent.Success;
            }
            else
            {
                lblEmpty.Text = "No findings match the current view.";
                lblEmpty.ForeColor = Fluent.TextSecondary;
            }
            shieldIcon.GlyphColor = Count(IssueKind.Breached) > 0 ? Fluent.Danger
                : (grid.Rows.Count == 0 && _issues.Count == 0 ? Fluent.Success : Fluent.Accent);
            shieldIcon.Invalidate();
            CenterEmptyLabel();
        }

        private void CenterEmptyLabel()
        {
            int top = grid.ColumnHeadersHeight;
            lblEmpty.Width = Math.Max(0, grid.ClientSize.Width - 20);
            lblEmpty.Location = new Point(10, top + Math.Max(0, (grid.ClientSize.Height - top - lblEmpty.Height) / 2));
        }

        private void EditSelected()
        {
            if (_closeRequested || grid.SelectedRows.Count == 0) return;
            LainAccount selected = grid.SelectedRows[0].Tag as LainAccount;
            if (selected == null) return;

            if (_analysisCancel != null || _breachCancel != null)
            {
                _pendingEditAccount = selected;
                _closeRequested = true;
                if (_analysisCancel != null) _analysisCancel.Cancel();
                if (_breachCancel != null) _breachCancel.Cancel();
                return;
            }

            EditAccount = selected;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void grid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && grid.SelectedRows.Count > 0)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                EditSelected();
            }
        }

        private void btnCopy_Click(object sender, EventArgs e)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Lain security report \u2014 " + DateTime.Now.ToString("g"));
            sb.AppendLine(lblSubtitle.Text);
            foreach (IGrouping<IssueKind, Issue> group in _issues.GroupBy(i => i.Kind))
            {
                sb.AppendLine();
                sb.AppendLine(KindText(group.Key) + " (" + group.Count() + ")");
                foreach (Issue issue in group)
                {
                    sb.AppendLine("  " + issue.Account + ": " + issue.Details);
                }
            }

            try
            {
                if (SecureClipboard.CopySecret(sb.ToString()))
                {
                    btnCopy.Text = "Copied";
                    btnCopy.Glyph = Fluent.Glyphs.Checkmark;
                }
                else
                {
                    btnCopy.Text = "Copy failed";
                    btnCopy.Glyph = Fluent.Glyphs.Warning;
                }
            }
            catch { }
        }

        private static BreachCandidates BuildBreachCandidates(VaultKey key, LainAccount[] accounts, CancellationToken cancellationToken)
        {
            Dictionary<string, List<LainAccount>> accountsByHash = new Dictionary<string, List<LainAccount>>(StringComparer.Ordinal);
            try
            {
                using (VaultKey.Cipher c = key.Begin())
                {
                    foreach (LainAccount account in accounts)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string password = c.Decrypt(account.Password());
                        if (password.Length == 0) continue;

                        string hash = BreachCheck.Sha1Hex(password);
                        List<LainAccount> matchingAccounts;
                        if (!accountsByHash.TryGetValue(hash, out matchingAccounts))
                            accountsByHash[hash] = matchingAccounts = new List<LainAccount>();
                        matchingAccounts.Add(account);
                    }
                }

                return new BreachCandidates
                {
                    AccountsByHash = accountsByHash,
                    Hashes = accountsByHash.Keys.ToList()
                };
            }
            catch
            {
                accountsByHash.Clear();
                throw;
            }
        }

        private static List<Issue> BuildBreachIssues(VaultKey key, BreachCandidates candidates, Dictionary<string, int> counts, CancellationToken cancellationToken)
        {
            List<Issue> issues = new List<Issue>();
            using (VaultKey.Cipher cipher = key.Begin())
            {
                foreach (KeyValuePair<string, int> pair in counts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (pair.Value <= 0) continue;

                    List<LainAccount> matchingAccounts;
                    if (!candidates.AccountsByHash.TryGetValue(pair.Key, out matchingAccounts)) continue;

                    foreach (LainAccount account in matchingAccounts)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        issues.Add(new Issue
                        {
                            Kind = IssueKind.Breached,
                            Account = cipher.Decrypt(account.Name()),
                            Ref = account,
                            Details = string.Format("Seen {0:N0} time{1} in data breaches \u2014 change it now", pair.Value, pair.Value == 1 ? "" : "s")
                        });
                    }
                }
            }

            issues.Sort(CompareIssues);
            return issues;
        }

        private void MergeSortedIssues(List<Issue> additions)
        {
            if (additions == null || additions.Count == 0) return;

            List<Issue> merged = new List<Issue>(_issues.Count + additions.Count);
            int currentIndex = 0;
            int additionIndex = 0;
            while (currentIndex < _issues.Count && additionIndex < additions.Count)
            {
                if (CompareIssues(_issues[currentIndex], additions[additionIndex]) <= 0)
                    merged.Add(_issues[currentIndex++]);
                else
                    merged.Add(additions[additionIndex++]);
            }
            while (currentIndex < _issues.Count) merged.Add(_issues[currentIndex++]);
            while (additionIndex < additions.Count) merged.Add(additions[additionIndex++]);

            _issues.Clear();
            _issues.AddRange(merged);
        }

        private async void btnBreach_Click(object sender, EventArgs e)
        {
            if (_breachCancel != null)
            {
                _breachCancel.Cancel();
                return;
            }
            if (_analysisCancel != null) return;

            CancellationTokenSource cancel = new CancellationTokenSource();
            _breachCancel = cancel;
            VaultKey key = null;
            LainAccount[] accounts = null;
            BreachCandidates candidates = null;

            btnBreach.Text = "Cancel check";
            btnBreach.Glyph = Fluent.Glyphs.Cancel;
            lblStatus.ForeColor = Fluent.TextSecondary;
            lblStatus.Text = "Preparing password hashes locally\u2026";

            IProgress<int[]> progress = new Progress<int[]>(p =>
            {
                if (!IsDisposed && !_closeRequested)
                    lblStatus.Text = string.Format("Checking with haveibeenpwned.com\u2026  {0} of {1}", p[0], p[1]);
            });

            try
            {
                key = MainForm.Key;
                accounts = MainForm.Accounts.ToArray();
                candidates = await Task.Run(() => BuildBreachCandidates(key, accounts, cancel.Token), cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                if (IsDisposed || _closeRequested) return;
                if (candidates.Hashes.Count == 0)
                {
                    _breachChecked = true;
                    _breachFilterItem.Enabled = true;
                    UpdateSummaryMetrics();
                    Render(null);
                    lblStatus.Text = "No saved passwords were available for the optional breach check.";
                    lblStatus.ForeColor = Fluent.TextSecondary;
                    return;
                }

                lblStatus.Text = "Checking with haveibeenpwned.com\u2026";
                Dictionary<string, int> counts = await Task.Run(() =>
                    BreachCheck.Check(candidates.Hashes, cancel.Token, (done, total) => progress.Report(new[] { done, total })), cancel.Token);
                if (IsDisposed || _closeRequested) return;

                List<Issue> breachIssues = await Task.Run(
                    () => BuildBreachIssues(key, candidates, counts, cancel.Token), cancel.Token);
                if (IsDisposed || _closeRequested) return;

                _issues.RemoveAll(i => i.Kind == IssueKind.Breached);
                MergeSortedIssues(breachIssues);
                int breached = breachIssues.Count;
                _breachChecked = true;
                _breachFilterItem.Enabled = true;
                Render(null);

                lblStatus.ForeColor = breached > 0 ? Fluent.Danger : Fluent.Success;
                lblStatus.Text = breached > 0
                    ? string.Format("{0} password{1} appeared in known data breaches. Change {2} as soon as possible.",
                        breached, breached == 1 ? "" : "s", breached == 1 ? "it" : "them")
                    : "\u2713  None of your passwords were found in known data breaches.";
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed && !_closeRequested)
                {
                    lblStatus.Text = "Breach check cancelled.";
                    lblStatus.ForeColor = Fluent.TextSecondary;
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !_closeRequested)
                {
                    lblStatus.ForeColor = Fluent.Danger;
                    lblStatus.Text = "The breach check failed: " + ex.Message;
                }
            }
            finally
            {
                if (candidates != null)
                {
                    foreach (List<LainAccount> matchingAccounts in candidates.AccountsByHash.Values) matchingAccounts.Clear();
                    candidates.AccountsByHash.Clear();
                    candidates.Hashes.Clear();
                }
                if (ReferenceEquals(_breachCancel, cancel)) _breachCancel = null;
                cancel.Dispose();
                if (!IsDisposed && !_closeRequested)
                {
                    btnBreach.Text = _breachChecked ? "Check again" : "Check for breaches";
                    btnBreach.Glyph = "\uE774";
                }
                FinishCloseIfRequested();
            }
        }
    }
}
