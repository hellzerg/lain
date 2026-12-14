using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace Lain {
    public sealed partial class NewForm : Form {
        NewType _type;
        readonly LainAccount _existing;

        // The account that was saved, so the list can select it.
        internal LainAccount SavedAccount { get; private set; }
        internal bool ChangesPersisted { get; private set; }

        bool _showPassword = false;
        bool _isDuplicate;
        DateTime? _duplicatePasswordChanged;
        TextBox _invalidEditor;
        string _originalLink = string.Empty;

        Panel _headerPanel;
        Panel _accountPane;
        Panel _credentialsPane;
        SplitContainer _editorSplitContainer;

        readonly int DEFAULT_RANDOM_CHARACTERS = 32;

        internal NewForm(NewType type, LainAccount existing = null, bool duplicate = false)
        {
            InitializeComponent();
            ConfigureTwoPaneLayout();
            Options.ApplyTheme(this);

            nameBox.SetEditor(txtName);
            mailBox.SetEditor(txtMail);
            mailBox.AddTrailing(btnCopyUsername);
            passwordBox.SetEditor(txtPassword);
            passwordBox.AddTrailing(pictureBox1);
            passwordBox.AddTrailing(btnCopyPassword);
            lengthBox.SetEditor(txtMaxRandomChars);
            linkBox.SetEditor(txtLink);
            linkBox.AddTrailing(btnCopyLink);
            noteBox.SetEditor(txtNote);
            tagsBox.SetEditor(txtTags);

            Fluent.SetPlaceholder(txtName, "e.g. GitHub");
            Fluent.SetPlaceholder(txtMail, "name@example.com");
            Fluent.SetPlaceholder(txtPassword, "Type or generate a password");
            Fluent.SetPlaceholder(txtLink, "https://");
            Fluent.SetPlaceholder(txtTags, "Comma-separated, e.g. work, email");
            Fluent.SetEye(pictureBox1, false);

            chkUppers.Style = CheckStyle.Checkbox;
            chkLowers.Style = CheckStyle.Checkbox;
            chkNums.Style = CheckStyle.Checkbox;
            chkSpecials.Style = CheckStyle.Checkbox;
            chkFavorite.Style = CheckStyle.Checkbox;

            txtPassword.TextChanged += (s, e) => UpdateStrength();
            txtName.TextChanged += (s, e) =>
            {
                UpdateStrength();
                ClearFieldValidation(nameBox, txtName);
            };
            txtMail.TextChanged += (s, e) =>
            {
                UpdateStrength();
                ClearFieldValidation(mailBox, txtMail);
            };
            txtPassword.TextChanged += (s, e) => ClearFieldValidation(passwordBox, txtPassword);
            txtLink.TextChanged += (s, e) => ClearFieldValidation(linkBox, txtLink);
            txtTags.KeyDown += txtName_KeyDown;

            label5.ForeColor = Fluent.TextSecondary;
            lblValidation.ForeColor = Fluent.Danger;
            toolTip.SetToolTip(pictureBox1, "Show or hide password");
            toolTip.SetToolTip(btnCopyUsername, "Copy username or email");
            toolTip.SetToolTip(btnCopyPassword, "Copy password");
            toolTip.SetToolTip(btnCopyLink, "Copy website address");
            toolTip.SetToolTip(btnGenerateRandom, "Fill in a random password using the options below");
            txtName.AccessibleName = "Account title";
            txtMail.AccessibleName = "Username or email";
            txtPassword.AccessibleName = "Password";
            txtLink.AccessibleName = "Website address";
            txtTags.AccessibleName = "Tags";
            txtNote.AccessibleName = "Notes";
            txtMail.AccessibleDescription = "Username or email address. Long values can be viewed by moving the caret horizontally.";
            txtLink.AccessibleDescription = "Optional HTTP or HTTPS website address. Long values can be viewed by moving the caret horizontally.";
            toolTip.SetToolTip(txtMail, "The full username is retained. Use the left and right arrow keys to view long values.");
            toolTip.SetToolTip(txtLink, "Optional HTTP or HTTPS address. The full value is retained; use the left and right arrow keys to view long URLs.");
            lblValidation.AccessibleName = "Account validation";
            lblValidation.AccessibleRole = AccessibleRole.Alert;
            pictureBox1.AccessibleName = "Show password";
            pictureBox1.AccessibleDescription = "Toggle visibility of the account password";
            pictureBox1.TabIndex = 1;
            btnCopyUsername.AccessibleName = "Copy username or email";
            btnCopyPassword.AccessibleName = "Copy password";
            btnCopyLink.AccessibleName = "Copy website address";
            btnGenerateRandom.AccessibleName = "Generate password";
            chkFavorite.AccessibleName = "Pin account";
            btnOk.AccessibleName = "Save account";
            btnCancel.AccessibleName = "Cancel account editing";
            Fluent.StyleToolTip(toolTip);

            _type = type;
            _existing = existing;
            _isDuplicate = type == NewType.New && duplicate && existing != null;

            chkLowers.Checked = true;
            chkUppers.Checked = true;
            chkSpecials.Checked = true;
            chkNums.Checked = true;

            lblDates.ForeColor = Fluent.TextSecondary;

            switch (_type)
            {
                case NewType.Modify:
                    btnOk.Text = "Save";
                    lblTitle.Text = "Edit account";

                    if (_existing != null)
                    {
                        using (VaultKey.Cipher c = MainForm.Key.Begin())
                        {
                            txtName.Text = c.Decrypt(_existing.Name());
                            txtMail.Text = c.Decrypt(_existing.Email());
                            txtPassword.Text = c.Decrypt(_existing.Password());
                            txtLink.Text = c.Decrypt(_existing.Link());
                            _originalLink = txtLink.Text;
                            txtNote.Text = c.Decrypt(_existing.Note());
                        }
                        this.Text = string.Format("Edit account - {0}", txtName.Text);

                        AccountMeta meta = AccountMeta.Read(MainForm.Key, _existing);
                        txtTags.Text = meta.TagText();
                        chkFavorite.Checked = meta.Favorite;

                        lblDates.Text = DatesLine(meta);
                        lblDates.Visible = lblDates.Text.Length > 0;
                    }
                    else
                    {
                        this.Text = "Edit account";
                    }

                    break;
            }

            if (_isDuplicate)
            {
                using (VaultKey.Cipher c = MainForm.Key.Begin())
                {
                    txtName.Text = "Copy of " + c.Decrypt(existing.Name());
                    txtMail.Text = c.Decrypt(existing.Email());
                    txtPassword.Text = c.Decrypt(existing.Password());
                    txtLink.Text = c.Decrypt(existing.Link());
                    txtNote.Text = c.Decrypt(existing.Note());
                }

                _originalLink = txtLink.Text;
                AccountMeta sourceMeta = AccountMeta.Read(MainForm.Key, existing);
                txtTags.Text = sourceMeta.TagText();
                chkFavorite.Checked = false;
                _duplicatePasswordChanged = sourceMeta.PasswordChanged;
                btnOk.Text = "Create account";
                lblTitle.Text = "Duplicate account";
                this.Text = "Duplicate account - " + txtName.Text;
                UpdateStrength();
            }

            FormClosed += (s, e) => ClearFields();
            Fluent.StyleDialog(this);
        }

        private int ScaleForDpi(int value)
        {
            return Fluent.Scale(this, value);
        }

        private void ConfigureTwoPaneLayout()
        {
            SuspendLayout();
            contentPanel.SuspendLayout();
            footer.SuspendLayout();

            try
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                MaximizeBox = false;
                MinimizeBox = false;
                ClientSize = new Size(ScaleForDpi(960), ScaleForDpi(700));
                MinimumSize = new Size(ScaleForDpi(860), ScaleForDpi(640));

                contentPanel.Controls.Clear();
                contentPanel.AutoScroll = false;
                contentPanel.AutoScrollMinSize = System.Drawing.Size.Empty;
                contentPanel.Dock = DockStyle.Fill;
                contentPanel.Padding = System.Windows.Forms.Padding.Empty;
                contentPanel.BackColor = Fluent.Background;

                _headerPanel = new Panel
                {
                    Dock = DockStyle.Top,
                    Height = ScaleForDpi(66),
                    BackColor = Fluent.Background,
                    TabStop = false
                };
                lblTitle.Location = new Point(ScaleForDpi(26), ScaleForDpi(18));
                lblTitle.Anchor = AnchorStyles.Left | AnchorStyles.Top;
                _headerPanel.Controls.Add(lblTitle);

                _editorSplitContainer = new SplitContainer
                {
                    Dock = DockStyle.Fill,
                    Orientation = Orientation.Vertical,
                    BorderStyle = BorderStyle.None,
                    FixedPanel = FixedPanel.None,
                    IsSplitterFixed = false,
                    SplitterWidth = ScaleForDpi(1),
                    Size = new Size(ScaleForDpi(960), ScaleForDpi(568)),
                    Panel1MinSize = ScaleForDpi(400),
                    Panel2MinSize = ScaleForDpi(400),
                    BackColor = Fluent.Border,
                    TabStop = false
                };
                _editorSplitContainer.SplitterDistance = ScaleForDpi(480);
                _editorSplitContainer.Panel1.TabIndex = 0;
                _editorSplitContainer.Panel2.TabIndex = 1;

                _accountPane = new Panel
                {
                    Dock = DockStyle.Fill,
                    AutoScroll = true,
                    AutoScrollMargin = new Size(0, ScaleForDpi(12)),
                    AutoScrollMinSize = new Size(0, ScaleForDpi(460)),
                    BackColor = Fluent.Background,
                    TabStop = false
                };
                _accountPane.SizeChanged += (s, e) => UpdatePaneWidths();
                _credentialsPane = new Panel
                {
                    Dock = DockStyle.Fill,
                    AutoScroll = true,
                    AutoScrollMargin = new Size(0, ScaleForDpi(12)),
                    AutoScrollMinSize = new Size(0, ScaleForDpi(534)),
                    BackColor = Fluent.Background,
                    TabStop = false
                };
                _credentialsPane.SizeChanged += (s, e) => UpdatePaneWidths();
                _editorSplitContainer.SizeChanged += (s, e) => UpdatePaneWidths();

                // Account information and optional metadata stay together in the left pane.
                lblAccountSection.Location = new Point(ScaleForDpi(24), ScaleForDpi(20));
                accountSectionLine.Location = new Point(ScaleForDpi(24), ScaleForDpi(44));
                accountSectionLine.Size = new Size(ScaleForDpi(430), ScaleForDpi(1));
                accountSectionLine.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                label1.Location = new Point(ScaleForDpi(24), ScaleForDpi(62));
                nameBox.Location = new Point(ScaleForDpi(24), ScaleForDpi(84));
                nameBox.Size = new Size(ScaleForDpi(430), ScaleForDpi(36));
                nameBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                label2.Location = new Point(ScaleForDpi(24), ScaleForDpi(132));
                mailBox.Location = new Point(ScaleForDpi(24), ScaleForDpi(154));
                mailBox.Size = new Size(ScaleForDpi(430), ScaleForDpi(36));
                mailBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                label6.Location = new Point(ScaleForDpi(24), ScaleForDpi(202));
                linkBox.Location = new Point(ScaleForDpi(24), ScaleForDpi(224));
                linkBox.Size = new Size(ScaleForDpi(430), ScaleForDpi(36));
                linkBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                lblAdditionalSection.Location = new Point(ScaleForDpi(24), ScaleForDpi(292));
                additionalSectionLine.Location = new Point(ScaleForDpi(24), ScaleForDpi(316));
                additionalSectionLine.Size = new Size(ScaleForDpi(430), ScaleForDpi(1));
                additionalSectionLine.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                label7.Location = new Point(ScaleForDpi(24), ScaleForDpi(334));
                tagsBox.Location = new Point(ScaleForDpi(24), ScaleForDpi(356));
                tagsBox.Size = new Size(ScaleForDpi(430), ScaleForDpi(36));
                tagsBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                chkFavorite.Location = new Point(ScaleForDpi(24), ScaleForDpi(406));
                chkFavorite.Size = new Size(ScaleForDpi(170), ScaleForDpi(28));
                chkFavorite.Anchor = AnchorStyles.Top | AnchorStyles.Left;

                _accountPane.Controls.AddRange(new Control[]
                {
                    lblAccountSection, accountSectionLine,
                    label1, nameBox, label2, mailBox, label6, linkBox,
                    lblAdditionalSection, additionalSectionLine,
                    label7, tagsBox, chkFavorite
                });

                // Credentials remain together so the strength indicator and generator are adjacent.
                lblCredentialsSection.Location = new Point(ScaleForDpi(24), ScaleForDpi(20));
                credentialsSectionLine.Location = new Point(ScaleForDpi(24), ScaleForDpi(44));
                credentialsSectionLine.Size = new Size(ScaleForDpi(430), ScaleForDpi(1));
                credentialsSectionLine.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                label3.Location = new Point(ScaleForDpi(24), ScaleForDpi(62));
                passwordBox.Location = new Point(ScaleForDpi(24), ScaleForDpi(84));
                passwordBox.Size = new Size(ScaleForDpi(430), ScaleForDpi(36));
                passwordBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                strengthMeter.Location = new Point(ScaleForDpi(24), ScaleForDpi(128));
                strengthMeter.Size = new Size(ScaleForDpi(430), ScaleForDpi(22));
                strengthMeter.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                generator.Location = new Point(ScaleForDpi(24), ScaleForDpi(165));
                generator.Size = new Size(ScaleForDpi(430), ScaleForDpi(128));
                generator.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                btnGenerateRandom.Location = new Point(ScaleForDpi(12), ScaleForDpi(10));
                btnGenerateRandom.Size = new Size(ScaleForDpi(150), ScaleForDpi(34));
                label5.Location = new Point(ScaleForDpi(170), ScaleForDpi(10));
                label5.Size = new Size(ScaleForDpi(52), ScaleForDpi(34));
                label5.TextAlign = System.Drawing.ContentAlignment.MiddleRight;
                lengthBox.Location = new Point(ScaleForDpi(230), ScaleForDpi(10));
                lengthBox.Size = new Size(ScaleForDpi(84), ScaleForDpi(34));

                chkUppers.Location = new Point(ScaleForDpi(10), ScaleForDpi(54));
                chkLowers.Location = new Point(ScaleForDpi(180), ScaleForDpi(54));
                chkNums.Location = new Point(ScaleForDpi(10), ScaleForDpi(84));
                chkSpecials.Location = new Point(ScaleForDpi(180), ScaleForDpi(84));

                label4.Location = new Point(ScaleForDpi(24), ScaleForDpi(316));
                noteBox.Location = new Point(ScaleForDpi(24), ScaleForDpi(338));
                noteBox.Size = new Size(ScaleForDpi(430), ScaleForDpi(176));
                noteBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

                _credentialsPane.Controls.AddRange(new Control[]
                {
                    lblCredentialsSection, credentialsSectionLine,
                    label3, passwordBox, strengthMeter, generator, label4, noteBox
                });

                _editorSplitContainer.Panel1.Controls.Add(_accountPane);
                _editorSplitContainer.Panel2.Controls.Add(_credentialsPane);
                contentPanel.Controls.Add(_editorSplitContainer);

                // Dates and validation share the footer status area; they are mutually exclusive.
                lblDates.Location = new Point(ScaleForDpi(24), ScaleForDpi(22));
                lblDates.Size = new Size(ScaleForDpi(640), ScaleForDpi(22));
                lblDates.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
                lblDates.AutoEllipsis = true;
                lblValidation.Location = new Point(ScaleForDpi(24), ScaleForDpi(22));
                lblValidation.Size = new Size(ScaleForDpi(640), ScaleForDpi(22));
                lblValidation.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
                lblValidation.AutoEllipsis = true;
                footer.Controls.Add(lblDates);
                footer.Controls.Add(lblValidation);
                footer.Dock = DockStyle.Bottom;
                footer.Height = ScaleForDpi(66);
                footer.Size = new Size(ScaleForDpi(960), ScaleForDpi(66));

                btnCancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnCancel.Location = new Point(ScaleForDpi(698), ScaleForDpi(15));
                btnCancel.Size = new Size(ScaleForDpi(110), ScaleForDpi(36));
                btnOk.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnOk.Location = new Point(ScaleForDpi(820), ScaleForDpi(15));
                btnOk.Size = new Size(ScaleForDpi(124), ScaleForDpi(36));

                Controls.Remove(contentPanel);
                Controls.Remove(footer);
                Controls.Add(contentPanel);
                Controls.Add(footer);
                Controls.Add(_headerPanel);
                _headerPanel.BringToFront();
                footer.BringToFront();

                _editorSplitContainer.BringToFront();
                UpdatePaneWidths();
            }
            finally
            {
                footer.ResumeLayout(true);
                contentPanel.ResumeLayout(true);
                ResumeLayout(true);
            }
        }

        private void UpdatePaneWidths()
        {
            if (_accountPane != null && !_accountPane.IsDisposed)
            {
                int width = Math.Max(ScaleForDpi(280), _accountPane.ClientSize.Width - ScaleForDpi(48));
                accountSectionLine.Width = width;
                nameBox.Width = width;
                mailBox.Width = width;
                linkBox.Width = width;
                additionalSectionLine.Width = width;
                tagsBox.Width = width;
                noteBox.Width = width;
            }

            if (_credentialsPane != null && !_credentialsPane.IsDisposed)
            {
                int width = Math.Max(ScaleForDpi(280), _credentialsPane.ClientSize.Width - ScaleForDpi(48));
                credentialsSectionLine.Width = width;
                passwordBox.Width = width;
                strengthMeter.Width = width;
                generator.Width = width;
                noteBox.Width = width;

                int left = ScaleForDpi(10);
                int gap = ScaleForDpi(8);
                int optionWidth = Math.Max(ScaleForDpi(120),
                    (generator.ClientSize.Width - (left * 2) - gap) / 2);
                int secondColumn = left + optionWidth + gap;

                chkUppers.Location = new Point(left, ScaleForDpi(54));
                chkUppers.Size = new Size(optionWidth, ScaleForDpi(28));
                chkLowers.Location = new Point(secondColumn, ScaleForDpi(54));
                chkLowers.Size = new Size(optionWidth, ScaleForDpi(28));
                chkNums.Location = new Point(left, ScaleForDpi(84));
                chkNums.Size = new Size(optionWidth, ScaleForDpi(28));
                chkSpecials.Location = new Point(secondColumn, ScaleForDpi(84));
                chkSpecials.Size = new Size(optionWidth, ScaleForDpi(28));
            }
        }

        private void ClearFields()
        {
            txtName.Text = string.Empty;
            txtMail.Text = string.Empty;
            txtPassword.Text = string.Empty;
            txtLink.Text = string.Empty;
            txtNote.Text = string.Empty;
            txtTags.Text = string.Empty;
            _originalLink = string.Empty;
            this.Text = string.Empty;
        }

        static string DatesLine(AccountMeta meta)
        {
            List<string> parts = new List<string>(3);
            if (meta.Created.HasValue) parts.Add("Created " + MainForm.FormatDate(meta.Created));
            if (meta.Modified.HasValue) parts.Add("Modified " + MainForm.FormatDate(meta.Modified));
            if (meta.LastUsed.HasValue) parts.Add("Last used " + MainForm.FormatDate(meta.LastUsed));
            return string.Join("  \u00B7  ", parts);
        }

        void UpdateStrength()
        {
            strengthMeter.Evaluate(txtPassword.Text, txtName.Text, txtMail.Text);
        }

        private string DefaultDescription(TextBox editor)
        {
            if (editor == txtMail)
                return "Username or email address. Long values can be viewed by moving the caret horizontally.";
            if (editor == txtLink)
                return "Optional HTTP or HTTPS website address. Long values can be viewed by moving the caret horizontally.";
            return string.Empty;
        }

        private void ClearFieldValidation(InputBox box, TextBox editor)
        {
            box.SetValidationError(false);
            if (!ReferenceEquals(_invalidEditor, editor)) return;

            _invalidEditor = null;
            lblValidation.Visible = false;
            lblDates.Visible = lblDates.Text.Length > 0;
            toolTip.Hide(editor);
            toolTip.SetToolTip(editor, string.Empty);
            editor.AccessibleDescription = DefaultDescription(editor);
        }

        private void ClearValidationErrors()
        {
            nameBox.SetValidationError(false);
            mailBox.SetValidationError(false);
            passwordBox.SetValidationError(false);
            linkBox.SetValidationError(false);
            if (_invalidEditor != null)
            {
                toolTip.Hide(_invalidEditor);
                toolTip.SetToolTip(_invalidEditor, string.Empty);
                _invalidEditor.AccessibleDescription = DefaultDescription(_invalidEditor);
            }
            _invalidEditor = null;
            lblValidation.Visible = false;
            lblDates.Visible = lblDates.Text.Length > 0;
        }

        private void ShowFieldValidation(InputBox box, TextBox editor, string message)
        {
            box.SetValidationError(true);
            _invalidEditor = editor;
            editor.AccessibleDescription = message;
            lblDates.Visible = false;
            lblValidation.Text = message;
            lblValidation.Visible = true;
            toolTip.SetToolTip(editor, message);
            Panel pane = ReferenceEquals(editor, txtPassword) ? _credentialsPane : _accountPane;
            if (pane != null) pane.ScrollControlIntoView(editor);
            editor.Focus();
            toolTip.Show(message, editor, 0, editor.Height + Fluent.Scale(this, 4), 4500);
            editor.SelectionStart = editor.TextLength;
        }

        private void Save()
        {
            ClearValidationErrors();
            if (string.IsNullOrWhiteSpace(txtName.Text))
            {
                ShowFieldValidation(nameBox, txtName, "Account name is required.");
                return;
            }
            if (string.IsNullOrWhiteSpace(txtMail.Text))
            {
                ShowFieldValidation(mailBox, txtMail, "Username or email is required.");
                return;
            }
            // Passwords are opaque secrets: whitespace is valid input and must not be trimmed/rejected.
            if (string.IsNullOrEmpty(txtPassword.Text))
            {
                ShowFieldValidation(passwordBox, txtPassword, "Password is required.");
                return;
            }
            if (!string.IsNullOrWhiteSpace(txtLink.Text))
            {
                Uri ignored;
                bool validWebsite = ExternalLinkPolicy.TryNormalize(txtLink.Text, out ignored);
                bool unchangedExistingValue = false;
                if (!validWebsite && ((_type == NewType.Modify && _existing != null) || _isDuplicate))
                {
                    // Preserve legacy values when editing another field or duplicating an unchanged legacy URL.
                    unchangedExistingValue = string.Equals(txtLink.Text, _originalLink, StringComparison.Ordinal);
                }
                if (!validWebsite && !unchangedExistingValue)
                {
                    ShowFieldValidation(linkBox, txtLink, "Enter a valid HTTP or HTTPS website address, or leave this field empty.");
                    return;
                }
            }

            LainAccount account = null;
            bool committed = false;
            try
            {
                bool editing = _type == NewType.Modify;
                if (editing && _existing == null)
                    throw new InvalidOperationException("The account being edited is no longer present in the vault.");

                AccountMeta meta;
                if (editing)
                {
                    meta = AccountMeta.Read(MainForm.Key, _existing).Clone();
                    meta.Modified = DateTime.UtcNow;
                    if (!string.Equals(MainForm.Key.Decrypt(_existing.Password()), txtPassword.Text, StringComparison.Ordinal))
                        meta.PasswordChanged = DateTime.UtcNow;
                }
                else
                {
                    meta = AccountMeta.NewNow();
                    if (_isDuplicate)
                    {
                        // A duplicate is a new record, but its password itself has not changed.
                        meta.PasswordChanged = _duplicatePasswordChanged;
                        meta.LastUsed = null;
                        meta.Favorite = false;
                    }
                }

                meta.Favorite = _isDuplicate ? false : chkFavorite.Checked;
                meta.Tags = AccountMeta.ParseTags(txtTags.Text);

                using (VaultKey.Cipher c = MainForm.Key.Begin())
                {
                    account = new LainAccount(
                        c.Encrypt(txtName.Text),
                        c.Encrypt(txtMail.Text),
                        c.Encrypt(txtPassword.Text),
                        c.Encrypt(string.IsNullOrWhiteSpace(txtLink.Text) ? string.Empty : txtLink.Text),
                        c.Encrypt(txtNote.Text)
                    );
                }

                // Complete all encryption and metadata work before touching the live account list.
                AccountMeta.Write(MainForm.Key, account, meta);

                List<LainAccount> candidateAccounts = AccountCollectionTransaction.BuildCandidate(
                    MainForm.Accounts, editing ? _existing : null, account);

                // Persist the candidate collection first. A failed write leaves the original account/list intact.
                if (!Program.SaveAccounts(candidateAccounts))
                {
                    account.Forget();
                    return;
                }

                // The vault commit succeeded; atomically publish the already-built candidate collection.
                MainForm.Accounts = candidateAccounts;
                MainForm.InvalidateTagCache();
                if (editing) _existing.Forget();
                MainForm.NotifyVaultSaved();

                committed = true;
                SavedAccount = account;
                ChangesPersisted = true;

                txtName.Text = string.Empty;
                txtMail.Text = string.Empty;
                txtPassword.Text = string.Empty;
                txtLink.Text = string.Empty;
                txtNote.Text = string.Empty;

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                if (!committed && account != null) account.Forget();
                Debug.WriteLine("[Lain.Accounts] Account transaction failed: " + ex);
                FluentMessageBox.Show(this,
                    "The account could not be saved. The existing vault entry was not changed.\n\n" + ex.Message,
                    "Account save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            this.Close();
        }

        private void NewForm_Load(object sender, EventArgs e)
        {

            txtMaxRandomChars.ShortcutsEnabled = false;
            txtMaxRandomChars.Text = Math.Max(DEFAULT_RANDOM_CHARACTERS,
                Options.CurrentOptions.EnforceMinLength ? Options.CurrentOptions.GeneratorMinLength : 0).ToString();
        }

        private void btnOk_Click(object sender, EventArgs e)
        {
            Save();
        }

        private void pictureBox1_Click(object sender, EventArgs e)
        {
            _showPassword = !_showPassword;
            txtPassword.UseSystemPasswordChar = !_showPassword;
            Fluent.SetEye(pictureBox1, _showPassword);
            pictureBox1.AccessibleName = _showPassword ? "Hide password" : "Show password";
            txtPassword.Focus();
            txtPassword.SelectionStart = txtPassword.TextLength;
        }

        private void btnGenerateRandom_Click(object sender, EventArgs e)
        {
            int length;
            if (!int.TryParse(txtMaxRandomChars.Text, out length) || length <= 0) length = DEFAULT_RANDOM_CHARACTERS;

            SettingsJson o = Options.CurrentOptions;
            if (o.EnforceMinLength && length < o.GeneratorMinLength)
            {
                length = o.GeneratorMinLength;
                toolTip.Show("Raised to the minimum of " + length + " characters (see Options)", lengthBox, 0, -Fluent.Scale(this, 30), 2000);
            }
            txtMaxRandomChars.Text = length.ToString();

            RandomPassword.Symbols = o.GeneratorSymbols;
            RandomPassword.ExcludeAmbiguousCharacters = o.ExcludeAmbiguousCharacters;
            RandomPassword.WithLowerChars = chkLowers.Checked;
            RandomPassword.WithUpperChars = chkUppers.Checked;
            RandomPassword.WithSpecialChars = chkSpecials.Checked;
            RandomPassword.WithNumbers = chkNums.Checked;

            string generated = RandomPassword.GenerateWithMinimums(length, o.EnforceMinPerType ? o.GeneratorMinPerType : 0);
            if (string.IsNullOrEmpty(generated))
            {
                toolTip.Show("Select at least one character type with available characters.", generator,
                    0, -Fluent.Scale(this, 30), 2200);
                return;
            }

            txtPassword.Text = generated;
        }

        private void txtName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                Save();
            }
        }

        private void txtMaxRandomChars_KeyPress(object sender, KeyPressEventArgs e)
        {
            e.Handled = !char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar);
        }

        private void btnCopyUsername_Click(object sender, EventArgs e)
        {
            CopyField(txtMail.Text, btnCopyUsername, "Username");
        }

        private void btnCopyPassword_Click(object sender, EventArgs e)
        {
            CopyField(txtPassword.Text, btnCopyPassword, "Password");
        }

        private void btnCopyLink_Click(object sender, EventArgs e)
        {
            CopyField(txtLink.Text, btnCopyLink, "Website address");
        }

        private void CopyField(string value, Control owner, string fieldName)
        {
            if (string.IsNullOrEmpty(value)) return;

            try
            {
                if (!SecureClipboard.CopySecret(value))
                {
                    toolTip.Show("Could not verify the clipboard contents.", owner, 0, -Fluent.Scale(this, 30), 1800);
                    return;
                }
                if (_existing != null) MainForm.MarkUsed(_existing);
                int remainingSeconds;
                string expiry = SecureClipboard.TryGetAutoClearRemainingSeconds(out remainingSeconds)
                    ? " \u00B7 clears in " + remainingSeconds + "s"
                    : string.Empty;
                toolTip.Show("\u2713  " + fieldName + " copied" + expiry,
                    owner, 0, -Fluent.Scale(this, 30), 1800);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[Lain.Clipboard] Could not copy " + fieldName.ToLowerInvariant() + ": " + ex);
                toolTip.Show("\u26A0  Could not copy " + fieldName.ToLowerInvariant(), owner, 0, -Fluent.Scale(this, 30), 1800);
            }
        }
    }
}
