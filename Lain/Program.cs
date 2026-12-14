using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Lain {
    static class Program {
        /* VERSION PROPERTIES */
        /* DO NOT LEAVE THEM EMPTY */

        // Enter current version here
        internal readonly static float Major = 4;
        internal readonly static float Minor = 4;

        /* END OF VERSION PROPERTIES */

        static ApplicationContext _mainContext = new ApplicationContext();
        static MainForm _closeHandlerForm;
        static bool _vaultDirty;

        const string _jsonAssembly = @"Lain.Newtonsoft.Json.dll";

        internal static string GetCurrentVersionToString()
        {
            return Major.ToString(CultureInfo.InvariantCulture) + "." + Minor.ToString(CultureInfo.InvariantCulture);
        }

        internal static float GetCurrentVersion()
        {
            return float.Parse(GetCurrentVersionToString(), CultureInfo.InvariantCulture);
        }

        const string _mutexGuid = @"{DEADMOON-1EFD7B9A-D5FD-677G-B4B3-0118C612AE19-LAIN}";
        internal static Mutex MUTEX;
        static bool _notRunning;

        [STAThread]
        static void Main(string[] switches)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            EmbeddedAssembly.Load(_jsonAssembly, _jsonAssembly.Replace("Lain.", string.Empty));
            AppDomain.CurrentDomain.AssemblyResolve += CurrentDomain_AssemblyResolve;

            using (MUTEX = new Mutex(true, _mutexGuid, out _notRunning))
            {
                if (_notRunning)
                {
                    Required.Deploy();

                    Options.LoadSettings();

                    // custom SALT from command-line
                    if (switches.Length == 1)
                    {
                        string arg = switches[0].Trim();

                        if (arg.StartsWith("/salt="))
                        {
                            try
                            {
                                if (File.Exists(Required.LainSalt))
                                {
                                    FluentMessageBox.Show("You can't provide a salt, if the salt override file exists.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                    Environment.Exit(0);
                                }

                                string customSalt = arg.Replace("/salt=", string.Empty);
                                if (!SanitizeSalt(customSalt))
                                {
                                    FluentMessageBox.Show("Salt should be at least 32 characters.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                    Environment.Exit(0);
                                }

                                CryLain.SALT = customSalt;
                            }
                            catch (Exception err)
                            {
                                FluentMessageBox.Show(err.Message, "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                Environment.Exit(0);
                            }
                        }

                        if (arg.StartsWith("/changesalt="))
                        {
                            if (!CryLain.VaultExists())
                            {
                                FluentMessageBox.Show("Lain hasn't need setup with a profile yet.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                Environment.Exit(0);
                            }

                            if (CryLain.IsModernVault())
                            {
                                FluentMessageBox.Show("Your vault already uses a unique random salt, so changing it is no longer needed.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                Environment.Exit(0);
                            }

                            string[] salts = arg.Replace("/changesalt=", string.Empty).Split(',');

                            // change default salt to a custom one
                            if (salts.Length == 2 && SanitizeSalt(salts[1]))
                            {
                                AuthorizeToChangeSalt(salts[0]);
                                ChangeSalt(salts[1], salts[0]);
                            }

                            // change custom salt, to a new one
                            else if (salts.Length == 3 && SanitizeSalt(salts[1]) && SanitizeSalt(salts[2]))
                            {
                                CryLain.SALT = salts[1];
                                AuthorizeToChangeSalt(salts[0]);
                                ChangeSalt(salts[2], salts[0]);
                            }
                            else
                            {
                                FluentMessageBox.Show("The arguments you provided are invalid.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                Environment.Exit(0);
                            }
                        }
                    }

                    // custom SALT from file
                    try
                    {
                        if (File.Exists(Required.LainSalt))
                        {
                            string customSalt = File.ReadAllText(Required.LainSalt, Encoding.UTF8);
                            if (!SanitizeSalt(customSalt))
                            {
                                FluentMessageBox.Show("Salt should be at least 32 characters.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                                Environment.Exit(0);
                            }

                            CryLain.SALT = customSalt;
                        }
                    }
                    catch (Exception err)
                    {
                        FluentMessageBox.Show(err.Message, "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Environment.Exit(0);
                    }

                    if (!CryLain.VaultExists())
                    {
                        _mainContext.MainForm = new WizardForm();
                    }
                    else
                    {
                        _mainContext.MainForm = new LoginForm(LoginType.Login);
                    }

                    try
                    {
                        Application.Run(_mainContext);
                    }
                    finally
                    {
                        // Covers secrets copied from setup/login dialogs when no vault window is open.
                        SecureClipboard.ClearIfOurs();
                    }
                }
                else
                {
                    FluentMessageBox.Show("Lain is already running in the background!", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Environment.Exit(0);
                }
            }
        }

        private static void ChangeSalt(string salt, string k)
        {
            if (CryLain.ChangeSalt(salt, k))
            {
                CryLain.SALT = salt;
                if (File.Exists(Required.LainSalt)) File.WriteAllText(Required.LainSalt, CryLain.SALT, Encoding.UTF8);
                FluentMessageBox.Show("Salt has been successfully changed.\n\nPlease restart Lain.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Environment.Exit(0);
            }
        }

        private static void AuthorizeToChangeSalt(string k)
        {
            if (!CryLain.VerifyLegacyPassword(k))
            {
                FluentMessageBox.Show("The password you provided is incorrect.\n\nLain will now exit.", "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Environment.Exit(0);
            }
        }

        internal static void RestartLain()
        {
            // BYPASS SINGLE-INSTANCE MECHANISM
            if (Program.MUTEX != null)
            {
                Program.MUTEX.ReleaseMutex();
                Program.MUTEX.Dispose();
                Program.MUTEX = null;
            }

            // restart without command-line arguments
            ProcessStartInfo startInfo = Process.GetCurrentProcess().StartInfo;
            startInfo.FileName = Application.ExecutablePath;
            startInfo.Arguments = string.Empty;

            MethodInfo exit = typeof(Application).GetMethod("ExitInternal",
                                System.Reflection.BindingFlags.NonPublic |
                                System.Reflection.BindingFlags.Static);

            exit.Invoke(null, null);
            //Process.Start(startInfo);
        }

        private static bool SanitizeSalt(string salt)
        {
            return !string.IsNullOrEmpty(salt) && salt.Length >= 32;
        }

        internal static void SetMainForm(Form form)
        {
            _mainContext.MainForm = form;
            MainForm mainForm = form as MainForm;
            if (mainForm != null && !ReferenceEquals(_closeHandlerForm, mainForm))
            {
                mainForm.FormClosed += mainForm_FormClosed;
                _closeHandlerForm = mainForm;
            }
        }

        private static void mainForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            // MainForm_FormClosing has already committed all dirty vault state. Never write again here.
            CloseVault();
            if (ReferenceEquals(_closeHandlerForm, sender)) _closeHandlerForm = null;
        }

        internal static bool SaveSettings()
        {
            return SaveSettings(true);
        }

        // Lock transitions suppress modal save dialogs because the account view is already concealed
        // and the lock-pending UI provides the retry path.
        internal static bool SaveSettings(bool showMessages)
        {
            bool saved = TrySaveVault(MainForm.Accounts, true, showMessages);
            SaveOptionsSettings();
            return saved;
        }

        // Persists a candidate account collection before it is committed to MainForm.Accounts.
        internal static bool SaveAccounts(System.Collections.Generic.List<LainAccount> accounts)
        {
            if (accounts == null) throw new ArgumentNullException("accounts");
            if (MainForm.Key == null) throw new InvalidOperationException("The vault was locked before the account could be saved.");
            bool wasDirty = _vaultDirty;
            bool saved = TrySaveVault(accounts, false);
            // A candidate collection has not been published to MainForm.Accounts yet. If its save fails,
            // only preserve dirty state that already belonged to the live collection.
            if (!saved) _vaultDirty = wasDirty;
            SaveOptionsSettings();
            return saved;
        }

        internal static void SaveOptionsSettings()
        {
            try { Options.SaveSettings(); }
            catch (Exception ex) { Debug.WriteLine("[Lain] Settings could not be saved: " + ex); }
        }

        // Used by close/lock when an earlier immediate save failed. It does not rewrite a clean vault.
        internal static bool SaveVaultIfDirty()
        {
            return SaveVaultIfDirty(true);
        }

        internal static bool SaveVaultIfDirty(bool showMessages)
        {
            return !_vaultDirty || TrySaveVault(MainForm.Accounts, true, showMessages);
        }

        // Called only after the user explicitly confirms that unsaved in-memory changes may be discarded.
        internal static void DiscardPendingVaultChanges()
        {
            _vaultDirty = false;
        }

        private static bool TrySaveVault(System.Collections.Generic.List<LainAccount> accounts, bool notifyMainForm, bool showMessages = true)
        {
            if (MainForm.Key == null) return !_vaultDirty;

            _vaultDirty = true;
            if (notifyMainForm) MainForm.NotifyVaultSaveStarted();
            try
            {
                Stopwatch saveTimer = Stopwatch.StartNew();
                try { CryLain.SaveVault(MainForm.Key, accounts); }
                finally
                {
                    saveTimer.Stop();
                    Debug.WriteLine("[Lain.Perf] Encrypted vault save: " + saveTimer.ElapsedMilliseconds + " ms");
                }

                _vaultDirty = false;
                if (notifyMainForm) MainForm.NotifyVaultSaved();
                string backupWarning = CryLain.TakeVaultBackupWarning();
                if (!string.IsNullOrEmpty(backupWarning))
                {
                    if (showMessages)
                        FluentMessageBox.Show(backupWarning, "Lain backup warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else
                        Debug.WriteLine("[Lain.Backup] " + backupWarning);
                }
                return true;
            }
            catch (Exception ex)
            {
                if (notifyMainForm) MainForm.NotifyVaultSaveFailed();
                if (showMessages)
                    FluentMessageBox.Show("Your accounts could not be saved.\n\nThe vault remains unlocked and your changes are still in memory. Resolve the storage problem and try again.\n\n" + ex.Message,
                        "Lain", MessageBoxButtons.OK, MessageBoxIcon.Error);
                else
                    Debug.WriteLine("[Lain.Save] Vault save failed while a lock was pending: " + ex);
                return false;
            }
        }

        // Called only after MainForm_FormClosing has successfully flushed all pending changes.
        internal static void CloseVault()
        {
            if (_vaultDirty)
            {
                Debug.WriteLine("[Lain] Refusing to dispose the vault key while unsaved changes remain.");
                return;
            }

            if (MainForm.Key != null) MainForm.Key.Dispose();
            MainForm.Key = null;
            foreach (LainAccount a in MainForm.Accounts) a.Forget();
            MainForm.Accounts = new System.Collections.Generic.List<LainAccount>();
            MainForm.InvalidateTagCache();
        }

        internal static void ShowMainForm()
        {
            _mainContext.MainForm.Show();
        }

        private static Assembly CurrentDomain_AssemblyResolve(object sender, ResolveEventArgs args)
        {
            return EmbeddedAssembly.Get(args.Name);
        }
    }
}
