using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Lain {
    public sealed partial class LoginForm : Form {
        LoginType _type;
        KeyMode _mode;
        bool _showPassword = false;
        bool _busy;
        readonly IconLabel _keyModeOption = new IconLabel
        {
            Glyph = Fluent.Glyphs.Key,
            Fallback = "K",
            IconSize = 13F,
            Clickable = true,
            AccessibleName = "Use security key instead"
        };
        readonly ToolTip _loginToolTip = new ToolTip();

        internal LoginForm(LoginType type, FormWindowState state = FormWindowState.Normal)
        {
            InitializeComponent();

            if (state == FormWindowState.Maximized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            else
            {
                this.WindowState = state;
            }

            Options.ApplyTheme(this);
            _type = type;

            passwordBox.SetEditor(txtPassword);
            passwordBox.SetLeading(new IconLabel
            {
                Glyph = Fluent.Glyphs.Lock,
                Fallback = "P",
                IconSize = 13F
            });
            passwordBox.AddTrailing(pictureBox1);
            Fluent.SetPlaceholder(txtPassword, "Master password");
            txtPassword.AccessibleName = "Master password";
            Fluent.SetEye(pictureBox1, false);
            pictureBox1.AccessibleName = "Show master password";
            pictureBox1.AccessibleDescription = "Toggle visibility of the master password";
            pictureBox1.TabIndex = 1;
            _keyModeOption.TabIndex = 1;
            btnOk.AccessibleName = "Unlock vault";
            btnKey.AccessibleName = "Unlock with security key";
            btnRecovery.AccessibleName = "Use recovery code";
            btnExit.AccessibleName = "Exit Lain";
            status.AccessibleName = "Vault authentication state";
            status.AccessibleRole = AccessibleRole.StatusBar;
            label1.ForeColor = Fluent.TextSecondary;
            lblRecovery.ForeColor = Fluent.TextSecondary;
            lblError.ForeColor = Fluent.Danger;
            recoveryBox.SetEditor(txtRecovery);
            recoveryBox.AddTrailing(_keyModeOption);
            _keyModeOption.Visible = false;
            _keyModeOption.Click += keyModeOption_Click;
            _keyModeOption.AccessibleDescription = "Switch from entering a recovery code to using a registered security key.";
            _loginToolTip.SetToolTip(_keyModeOption, "Use security key instead");
            Fluent.SetPlaceholder(txtRecovery, "Recovery code");
            btnRecovery.Glyph = Fluent.Glyphs.Shield;
            FormClosed += (s, e) =>
            {
                ClearFields();
                _loginToolTip.Dispose();
            };
            Fluent.StyleDialog(this);
        }

        private void ClearFields()
        {
            txtPassword.Text = string.Empty;
            txtRecovery.Text = string.Empty;
        }

        private static void ClearBytes(byte[] value)
        {
            if (value != null) Array.Clear(value, 0, value.Length);
        }

        bool IsLogin { get { return _type == LoginType.Login; } }

        internal bool IsBusy { get { return _busy; } }

        private void SetBusy(bool busy)
        {
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            btnOk.Enabled = btnKey.Enabled = btnRecovery.Enabled = !busy;
            _keyModeOption.Enabled = !busy;
            txtPassword.ReadOnly = txtRecovery.ReadOnly = busy;
            _busy = busy;
        }

        private static WebAuthn.Assertion PromptKey(IntPtr hwnd)
        {
            List<SecurityKeyInfo> keys = CryLain.GetSecurityKeys();
            if (keys.Count == 0) throw new InvalidOperationException("No security keys are registered for this vault.");

            List<WebAuthn.Credential> credentials = new List<WebAuthn.Credential>(keys.Count);
            try
            {
                foreach (SecurityKeyInfo k in keys)
                {
                    credentials.Add(new WebAuthn.Credential
                    {
                        CredentialId = k.CredentialId,
                        Salt = k.Salt,
                        Algorithm = k.Algorithm,
                        KeyType = k.KeyType,
                        Curve = k.Curve,
                        PublicKeyX = k.PublicKeyX,
                        PublicKeyY = k.PublicKeyY
                    });
                }
                return WebAuthn.GetSecret(hwnd, credentials);
            }
            finally
            {
                // The credential list is a temporary copy of Lain.keys metadata.
                foreach (WebAuthn.Credential credential in credentials)
                {
                    ClearBytes(credential.CredentialId);
                    ClearBytes(credential.Salt);
                    ClearBytes(credential.PublicKeyX);
                    ClearBytes(credential.PublicKeyY);
                }
            }
        }

        // withKey: unlock with the security key alone ("password or key" mode).
        private async void Login(bool withKey = false)
        {
            if (_busy || !CryLain.VaultExists()) return;

            bool recovery = recoveryBox.Visible;
            string password = withKey ? null : txtPassword.Text;
            string code = recovery ? txtRecovery.Text : null;

            if (!withKey && string.IsNullOrEmpty(password))
            {
                txtPassword.Focus();
                return;
            }
            if (recovery && string.IsNullOrWhiteSpace(code))
            {
                txtRecovery.Focus();
                return;
            }

            // in "password and key" mode the login also needs the key (or the recovery code)
            bool needKey = withKey || (IsLogin && _mode == KeyMode.Both && !recovery);
            IntPtr hwnd = Handle;
            VaultKey session = IsLogin ? null : MainForm.Key;

            VaultKey key = null;
            List<LainAccount> accounts = null;
            bool ok;

            SetBusy(true);
            try
            {
                Tuple<VaultKey, List<LainAccount>, bool> r = await Task.Run(() =>
                {
                    UnlockFactor factor = new UnlockFactor { Password = password, RecoveryCode = code };
                    try
                    {
                        if (needKey) factor.Key = PromptKey(hwnd);

                        if (IsLogin)
                        {
                            List<LainAccount> list;
                            VaultKey k = CryLain.Unlock(factor, out list);
                            return Tuple.Create(k, list, k != null);
                        }
                        if (factor.Key != null) return Tuple.Create<VaultKey, List<LainAccount>, bool>(null, null, CryLain.Verify(factor, session));
                        return Tuple.Create<VaultKey, List<LainAccount>, bool>(null, null, CryLain.VerifyPassword(password, session));
                    }
                    finally
                    {
                        if (factor.Key != null)
                        {
                            ClearBytes(factor.Key.Secret);
                            ClearBytes(factor.Key.CredentialId);
                        }
                    }
                });
                key = r.Item1;
                accounts = r.Item2;
                ok = r.Item3;
            }
            catch (WebAuthn.WebAuthnException ex)
            {
                if (!ex.Cancelled) FluentMessageBox.Show(this, ex.Message, "Security key error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetBusy(false);
                FocusInput();
                return;
            }
            catch (Exception ex)
            {
                FluentMessageBox.Show(this, ex.Message, IsLogin ? "Vault unlock failed" : "Authentication failed",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetBusy(false);
                return;
            }
            SetBusy(false);

            if (ok)
            {
                txtPassword.Text = string.Empty;
                txtRecovery.Text = string.Empty;

                if (_type == LoginType.Login)
                {
                    string recoveryMessage = CryLain.TakeVaultRecoveryMessage();
                    if (!string.IsNullOrEmpty(recoveryMessage))
                        FluentMessageBox.Show(this, recoveryMessage, "Vault status", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                switch (_type)
                {
                    case LoginType.Login:
                        Program.SetMainForm(new MainForm(key, accounts));
                        this.Close();
                        Program.ShowMainForm();
                        break;

                    default:
                        this.DialogResult = DialogResult.Yes;
                        this.Close();
                        break;
                }
            }
            else
            {
                lblError.Text = withKey ? "This security key doesn't unlock this vault."
                    : recovery ? "The password or recovery code is incorrect."
                    : needKey ? "The password or security key is incorrect."
                    : "That password is incorrect. Please try again.";
                lblError.Visible = true;
                FocusInput();
            }
        }

        private void FocusInput()
        {
            TextBox tb = recoveryBox.Visible && txtPassword.TextLength > 0 ? (TextBox)txtRecovery : txtPassword;
            tb.Focus();
            tb.SelectAll();
        }

        private void btnKey_Click(object sender, EventArgs e)
        {
            Login(true);
        }

        private void btnRecovery_Click(object sender, EventArgs e)
        {
            if (_busy || !IsLogin || _mode != KeyMode.Both || !WebAuthn.IsAvailable) return;

            btnRecovery.Visible = false;
            recoveryBox.Visible = true;
            lblRecovery.Visible = true;
            _keyModeOption.Visible = true;
            lblError.Visible = false;
            label1.Text = "Enter your master password and the recovery code you saved.";
            (txtPassword.TextLength > 0 ? (Control)txtRecovery : txtPassword).Focus();
        }

        private void keyModeOption_Click(object sender, EventArgs e)
        {
            if (_busy || !IsLogin || _mode != KeyMode.Both || !recoveryBox.Visible) return;

            txtRecovery.Clear();
            recoveryBox.Visible = false;
            lblRecovery.Visible = false;
            _keyModeOption.Visible = false;
            btnRecovery.Visible = true;
            lblError.Visible = false;
            label1.Text = "Enter your password, then touch your security key.";
            txtPassword.Focus();
            txtPassword.SelectionStart = txtPassword.TextLength;
        }

        private void LayoutKeyOptions()
        {
            bool keysUsable = WebAuthn.IsAvailable;
            bool showKey = _mode == KeyMode.Either && keysUsable;
            bool showRecovery = IsLogin && _mode == KeyMode.Both;

            bool recoverySelected = recoveryBox.Visible;
            btnKey.Visible = showKey;
            btnRecovery.Visible = showRecovery && keysUsable && !recoverySelected;
            // without WebAuthn the recovery code is the only second factor left
            recoveryBox.Visible = showRecovery && (!keysUsable || recoverySelected);
            lblRecovery.Visible = recoveryBox.Visible;
            _keyModeOption.Visible = showRecovery && keysUsable && recoveryBox.Visible;

            if (IsLogin && _mode == KeyMode.Both)
            {
                label1.Text = keysUsable
                    ? "Enter your password, then touch your security key."
                    : "Enter your master password and your recovery code.";
            }

            this.ClientSize = new System.Drawing.Size(
                this.ClientSize.Width,
                Fluent.Scale(this, showKey || showRecovery ? 394 : 326));
        }
        private void txtPassword_TextChanged(object sender, EventArgs e)
        {
            lblError.Visible = false;
        }

        private void btnExit_Click(object sender, EventArgs e)
        {
            switch (_type)
            {
                case LoginType.Login:
                    Application.Exit();
                    break;

                case LoginType.Authorize:
                    this.DialogResult = DialogResult.No;
                    this.Close();
                    break;
            }
        }

        private void btnOk_Click(object sender, EventArgs e)
        {
            Login();
        }

        private void LoginForm_Load(object sender, EventArgs e)
        {
            switch (_type)
            {
                case LoginType.Login:
                    status.Text = "Vault locked";
                    status.AccessibleDescription = "The vault is locked. Authenticate to unlock it.";
                    break;

                case LoginType.Authorize:
                    btnExit.Text = "Cancel";
                    btnOk.Text = "Confirm";
                    status.Text = "Confirm it's you";
                    status.AccessibleDescription = "Authentication is required before continuing.";
                    label1.Text = "Enter your master password to continue.";
                    break;

                case LoginType.Remove:
                    btnExit.Text = "Cancel";
                    btnOk.Text = "Delete";
                    status.Text = "Delete this account?";
                    status.AccessibleDescription = "Authentication is required to delete this account.";
                    label1.Text = "Enter your master password to confirm.";
                    break;

                case LoginType.RemoveAll:
                    btnExit.Text = "Cancel";
                    btnOk.Text = "Delete all";
                    status.Text = "Delete all accounts?";
                    status.AccessibleDescription = "Authentication is required to delete all accounts.";
                    label1.Text = "This can't be undone. Enter your master password to confirm.";
                    break;
            }

            if (_type == LoginType.Remove || _type == LoginType.RemoveAll)
            {
                lockIcon.Glyph = Fluent.Glyphs.Warning;
                lockIcon.GlyphColor = Fluent.Danger;
                lockIcon.UpdateColor();
            }

            try
            {
                _mode = CryLain.GetKeyMode();
                LayoutKeyOptions();
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException)
            {
                _mode = KeyMode.Off;
                LayoutKeyOptions();
                lblError.Text = ex.Message;
                lblError.Visible = true;
                btnKey.Enabled = btnRecovery.Enabled = false;
            }
        }

        private void pictureBox1_Click(object sender, EventArgs e)
        {
            _showPassword = !_showPassword;
            txtPassword.UseSystemPasswordChar = !_showPassword;
            Fluent.SetEye(pictureBox1, _showPassword);
            pictureBox1.AccessibleName = _showPassword ? "Hide master password" : "Show master password";
            txtPassword.Focus();
            txtPassword.SelectionStart = txtPassword.TextLength;
        }
    }
}
