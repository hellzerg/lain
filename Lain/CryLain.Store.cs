using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Lain {
    /*
     * Lain.vault - one file for the whole vault
     *
     *  "LAINBOX1" | int dataLength | data section | int keysLength | keys section
     *
     *  The data section is the current Lain.data format ("LAINVLT4", HMAC'd with the vault key) and the keys section
     *  is the current Lain.keys format ("LAINKEY2", HMAC'd with the vault key), or empty when security keys are off.
     *  The container adds no cryptography of its own: both sections keep their own integrity checks.
     *
     *  Vaults stored as separate files (Lain.serial + Lain.data [+ Lain.keys]) are packed into Lain.vault the first
     *  time they unlock; the old files are kept as backups for a few unlocks and then wiped.
     */
    internal static partial class CryLain {
        static readonly byte[] BoxMagic = Encoding.ASCII.GetBytes("LAINBOX1");
        const int MaxVaultSize = 512 * 1024 * 1024;
        const int VaultBackupRetention = 1;
        const string VaultBackupPrefix = "Lain.vault.backup-";
        const string VaultBackupFileName = "Lain.vault.bak";
        const string SplitTag = ".split-";
        static string _vaultBackupWarning;

        sealed class VaultFiles {
            internal byte[] Data;   // null only for a split vault whose data file is missing (an empty vault)
            internal byte[] Keys;   // null when security keys are off
            internal bool Merged;   // true when read from Lain.vault
        }

        // True when there is a vault (of any version) to unlock.
        internal static bool VaultExists()
        {
            return File.Exists(Required.LainVault) || File.Exists(Required.LainSerial) || GetVaultBackupFiles().Length > 0;
        }

        static bool HasKeyFile()
        {
            return LoadFiles().Keys != null;
        }

        static VaultFiles LoadVaultFile(string path)
        {
            FileInfo info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxVaultSize)
                throw new InvalidDataException("The vault file has an invalid size and cannot be read safely.");

            byte[] box = File.ReadAllBytes(path);
            try
            {
                if (box.Length == 0 || box.Length > MaxVaultSize)
                    throw new InvalidDataException("The encrypted vault backup has an invalid size.");

                VaultFiles files = ParseBox(box);
                HeaderOf(files);
                if (files.Keys != null) ReadKeyFile(files.Keys);
                return files;
            }
            finally
            {
                Array.Clear(box, 0, box.Length);
            }
        }

        static VaultFiles LoadFiles()
        {
            InvalidDataException primaryError = null;
            if (File.Exists(Required.LainVault))
            {
                try { return LoadVaultFile(Required.LainVault); }
                catch (InvalidDataException ex) { primaryError = ex; }
            }

            string[] backups = GetVaultBackupFiles();
            foreach (string backup in backups)
            {
                try { return LoadVaultFile(backup); }
                catch (InvalidDataException) { }
            }

            if (primaryError != null) throw primaryError;
            if (backups.Length > 0)
                throw new InvalidDataException("No valid encrypted vault backup could be read.");

            return new VaultFiles
            {
                Data = File.Exists(Required.LainData) ? File.ReadAllBytes(Required.LainData) : null,
                Keys = File.Exists(Required.LainKeys) ? File.ReadAllBytes(Required.LainKeys) : null
            };
        }

        internal static string[] GetVaultBackupFiles()
        {
            return GetVaultBackupFiles(Required.LainFolder);
        }

        internal static string[] GetVaultBackupFiles(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return new string[0];

            List<string> files = new List<string>(4);
            string rollingBackup = Path.Combine(directory, VaultBackupFileName);
            if (File.Exists(rollingBackup)) files.Add(rollingBackup);

            // Read snapshots produced by earlier versions so an existing vault remains recoverable after
            // upgrading. New saves create only the single rolling backup above.
            string[] legacyFiles = Directory.GetFiles(directory, VaultBackupPrefix + "*.bak");
            Array.Sort(legacyFiles, StringComparer.Ordinal);
            Array.Reverse(legacyFiles);
            files.AddRange(legacyFiles);
            return files.ToArray();
        }

        internal static string CreateVaultBackupSnapshot(string directory, byte[] box)
        {
            if (box == null) throw new ArgumentNullException("box");
            if (box.Length == 0 || box.Length > MaxVaultSize) throw new InvalidDataException("The encrypted vault snapshot has an invalid size.");
            Directory.CreateDirectory(directory);

            string path = Path.Combine(directory, VaultBackupFileName);
            WriteAtomic(path, box);
            if (!FileMatches(path, box)) throw new IOException("the encrypted backup does not match the vault snapshot");
            return path;
        }

        internal static void PruneVaultBackups(string directory, int retention)
        {
            if (retention < 1) throw new ArgumentOutOfRangeException("retention");
            string[] backups = GetVaultBackupFiles(directory);
            for (int i = retention; i < backups.Length; i++)
            {
                try
                {
                    // These files contain only authenticated ciphertext, so deleting an expired generation
                    // is sufficient and avoids overwriting an entire large vault during every save.
                    File.SetAttributes(backups[i], FileAttributes.Normal);
                    File.Delete(backups[i]);
                    if (File.Exists(backups[i])) throw new IOException("the encrypted backup still exists after deletion");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    throw new IOException("An older encrypted vault backup could not be retired: " + Path.GetFileName(backups[i]), ex);
                }
            }
        }

        static List<string> GetVaultCandidates()
        {
            List<string> candidates = new List<string>();
            if (File.Exists(Required.LainVault)) candidates.Add(Required.LainVault);
            candidates.AddRange(GetVaultBackupFiles());
            return candidates;
        }

        static bool IsVaultBackup(string path)
        {
            return !string.Equals(path, Required.LainVault, StringComparison.OrdinalIgnoreCase);
        }

        static void EnsureInitialVaultBackup(VaultKey key)
        {
            if (!File.Exists(Required.LainVault)) return;

            string backupPath = Path.Combine(Required.LainFolder, VaultBackupFileName);
            if (File.Exists(backupPath) && IsUsableVaultBackup(backupPath, key))
            {
                PruneVaultBackups(Required.LainFolder, VaultBackupRetention);
                return;
            }

            FileInfo info = new FileInfo(Required.LainVault);
            if (info.Length <= 0 || info.Length > MaxVaultSize)
                throw new InvalidDataException("The current vault has an invalid size and cannot be backed up safely.");

            byte[] current = File.ReadAllBytes(Required.LainVault);
            List<LainAccount> verifiedAccounts = null;
            VaultFiles files = null;
            try
            {
                if (current.Length == 0 || current.Length > MaxVaultSize)
                    throw new InvalidDataException("The current vault has an invalid size and cannot be backed up safely.");

                files = ParseBox(current);
                verifiedAccounts = ReadData(key, files.Data);
                VerifyVaultKeyMaterial(key, files);

                CreateVaultBackupSnapshot(Required.LainFolder, current);
                PruneVaultBackups(Required.LainFolder, VaultBackupRetention);
                _vaultBackupWarning = null;
            }
            finally
            {
                if (verifiedAccounts != null)
                {
                    foreach (LainAccount account in verifiedAccounts) account.Forget();
                    verifiedAccounts.Clear();
                }
                if (files != null)
                {
                    if (files.Data != null) Array.Clear(files.Data, 0, files.Data.Length);
                    if (files.Keys != null) Array.Clear(files.Keys, 0, files.Keys.Length);
                }
                Array.Clear(current, 0, current.Length);
            }
        }

        static bool IsUsableVaultBackup(string path, VaultKey key)
        {
            return VerifyVaultFile(path, key);
        }

        // Verifies the complete encrypted container with the current unlocked key. This is read-only.
        internal static bool VerifyVaultFile(string path, VaultKey key)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A vault file path is required.", "path");
            if (key == null) throw new ArgumentNullException("key");

            VaultFiles files = null;
            List<LainAccount> accounts = null;
            try
            {
                files = LoadVaultFile(path);
                accounts = ReadData(key, files.Data);
                VerifyVaultKeyMaterial(key, files);
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is CryptographicException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                return false;
            }
            finally
            {
                if (accounts != null)
                {
                    foreach (LainAccount account in accounts) account.Forget();
                    accounts.Clear();
                }
                if (files != null)
                {
                    if (files.Data != null) Array.Clear(files.Data, 0, files.Data.Length);
                    if (files.Keys != null) Array.Clear(files.Keys, 0, files.Keys.Length);
                }
            }
        }

        // Verifies the active vault and each retained encrypted backup without restoring or modifying any file.
        internal static string VerifyVaultIntegrity(VaultKey key, out bool allVerified)
        {
            if (key == null) throw new ArgumentNullException("key");

            StringBuilder report = new StringBuilder();
            allVerified = true;

            if (File.Exists(Required.LainVault))
            {
                bool primaryVerified = VerifyVaultFile(Required.LainVault, key);
                report.Append("Active vault: ")
                    .AppendLine(primaryVerified ? "Verified" : "Could not be read or authenticated with the current unlock key");
                allVerified &= primaryVerified;
            }
            else
            {
                report.AppendLine("Active vault: Not found");
                allVerified = false;
            }

            string[] backups = GetVaultBackupFiles();
            if (backups.Length == 0)
            {
                report.AppendLine("Encrypted backups: None found");
                report.AppendLine("No retained encrypted backup is available as a recovery copy.");
                allVerified = false;
            }
            else
            {
                report.AppendLine("Encrypted backups:");
                foreach (string backup in backups)
                {
                    bool backupVerified = VerifyVaultFile(backup, key);
                    report.Append("  ")
                        .Append(Path.GetFileName(backup))
                        .Append(": ")
                        .AppendLine(backupVerified ? "Verified" : "Could not be read or authenticated with the current unlock key");
                    allVerified &= backupVerified;
                }
            }

            report.AppendLine();
            report.AppendLine("Verified means the container integrity, encrypted account data and key material were authenticated with the current unlock key.");
            report.AppendLine("Not verified means the file could not be read or authenticated with the current unlock key. A backup may use key material from before a master-password or security-key change; this result alone does not prove corruption.");
            report.Append("This check is read-only. Files were not restored or modified.");
            return report.ToString();
        }

        static List<LainAccount> RestoreVaultBackup(string path, VaultKey key)
        {
            FileInfo info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaxVaultSize)
                throw new InvalidDataException("The encrypted vault backup has an invalid size.");

            byte[] box = File.ReadAllBytes(path);
            try
            {
                if (box.Length == 0 || box.Length > MaxVaultSize)
                    throw new InvalidDataException("The encrypted vault backup has an invalid size.");

                // Authenticate and return accounts from the exact bytes that will be restored. Do not rely on
                // an earlier read of the backup path, which could have changed between the two operations.
                VaultFiles files = ParseBox(box);
                List<LainAccount> accounts = ReadData(key, files.Data);
                VerifyVaultKeyMaterial(key, files);

                WriteAtomic(Required.LainVault, box);
                if (!FileMatches(Required.LainVault, box))
                    throw new IOException("the restored vault does not match its authenticated backup");

                return accounts;
            }
            finally
            {
                Array.Clear(box, 0, box.Length);
            }
        }

        static bool SameUnlockMaterial(VaultFiles left, VaultFiles right)
        {
            if ((left.Keys == null) != (right.Keys == null)) return false;

            if (left.Keys != null)
            {
                // Keyed vaults derive access from the authenticated key-slot section; data-header metadata can
                // legitimately change during a format upgrade without changing the vault key.
                return FixedTimeEquals(left.Keys, right.Keys);
            }

            // Password-only vaults derive their key from the KDF parameters. Compare the verifier as well so a
            // damaged primary header does not hide a valid backup using the same salt and iteration count.
            VaultHeader a = HeaderOf(left);
            VaultHeader b = HeaderOf(right);
            return a.Iterations == b.Iterations && a.KdfId == b.KdfId &&
                FixedTimeEquals(a.Salt, b.Salt) && FixedTimeEquals(a.Verifier, b.Verifier);
        }

        static bool HasDifferentUnlockMaterial(VaultFiles files, List<string> candidates, int nextIndex)
        {
            for (int i = nextIndex; i < candidates.Count; i++)
            {
                try
                {
                    VaultFiles next = LoadVaultFile(candidates[i]);
                    if (!SameUnlockMaterial(files, next)) return true;
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return true; }
            }
            return false;
        }

        static void VerifyVaultKeyMaterial(VaultKey key, VaultFiles files)
        {
            VaultHeader header = HeaderOf(files);
            byte[] verifierLabel = VerifierLabelFor(header);
            byte[] expectedVerifier = key.Mac(verifierLabel);
            try
            {
                if (!FixedTimeEquals(expectedVerifier, header.Verifier))
                    throw new InvalidDataException("The vault on disk no longer matches the unlocked vault key.");
            }
            finally
            {
                // VerifierLabelFor returns shared, immutable label constants. Do not clear them here:
                // doing so would corrupt the label used by every later save in this process.
                Array.Clear(expectedVerifier, 0, expectedVerifier.Length);
            }

            if (files.Keys == null) return;

            KeyFile keyFile = ReadKeyFile(files.Keys);
            byte[] expectedMac = key.Mac(keyFile.Body);
            try
            {
                if (!FixedTimeEquals(expectedMac, keyFile.Mac))
                    throw new InvalidDataException("The security-key section on disk no longer matches the unlocked vault.");
            }
            finally
            {
                Array.Clear(expectedMac, 0, expectedMac.Length);
            }
        }

        static VaultFiles LoadVaultForSave(VaultKey key)
        {
            if (key == null) throw new ArgumentNullException("key");
            if (!File.Exists(Required.LainVault))
                throw new FileNotFoundException("The active vault is missing. Lock and unlock Lain to run recovery before saving.", Required.LainVault);

            // Saving never performs recovery. Recovery is an unlock-time operation; a normal save must
            // authenticate only the active vault and must not silently replace it with an older snapshot.
            VaultFiles files = LoadVaultFile(Required.LainVault);
            VerifyVaultKeyMaterial(key, files);
            return files;
        }

        static VaultHeader HeaderOf(VaultFiles files)
        {
            return files.Data != null ? ReadDataHeader(files.Data) : ParseSerial(File.ReadAllText(Required.LainSerial));
        }

        static byte[] BuildBox(byte[] data, byte[] keys)
        {
            if (data == null) throw new ArgumentNullException("data");
            int keysLength = keys == null ? 0 : keys.Length;

            byte[] box = new byte[BoxMagic.Length + 4 + data.Length + 4 + keysLength];
            int at = 0;
            Buffer.BlockCopy(BoxMagic, 0, box, at, BoxMagic.Length); at += BoxMagic.Length;
            WriteInt(box, at, data.Length); at += 4;
            Buffer.BlockCopy(data, 0, box, at, data.Length); at += data.Length;
            WriteInt(box, at, keysLength); at += 4;
            if (keysLength > 0) Buffer.BlockCopy(keys, 0, box, at, keysLength);
            return box;
        }

        static VaultFiles ParseBox(byte[] box)
        {
            const string damaged = "The vault file (Lain.vault) is damaged.";

            int header = BoxMagic.Length + 4;
            if (box.Length < header + 4) throw new InvalidDataException(damaged);
            byte[] magic = new byte[BoxMagic.Length];
            Buffer.BlockCopy(box, 0, magic, 0, magic.Length);
            if (!FixedTimeEquals(magic, BoxMagic)) throw new InvalidDataException("The vault file (Lain.vault) is not in a recognized format.");

            int dataLength = ReadInt(box, BoxMagic.Length);
            if (dataLength <= 0 || dataLength > box.Length - header - 4) throw new InvalidDataException(damaged);
            int keysAt = header + dataLength;
            int keysLength = ReadInt(box, keysAt);
            if (keysLength < 0 || keysLength != box.Length - keysAt - 4) throw new InvalidDataException(damaged);

            VaultFiles files = new VaultFiles { Data = new byte[dataLength], Merged = true };
            Buffer.BlockCopy(box, header, files.Data, 0, dataLength);
            if (keysLength > 0)
            {
                files.Keys = new byte[keysLength];
                Buffer.BlockCopy(box, keysAt + 4, files.Keys, 0, keysLength);
            }
            return files;
        }

        static void WriteInt(byte[] b, int at, int v)
        {
            b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); b[at + 2] = (byte)(v >> 16); b[at + 3] = (byte)(v >> 24);
        }

        static int ReadInt(byte[] b, int at)
        {
            return b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24);
        }

        // Writes the encrypted container atomically and verifies it before attempting a new recovery generation.
        // A backup failure does not invalidate the verified primary commit; the previous generations remain usable.
        // Key-factor changes pass keepBackupHistory=false and replace the old history after the new factors verify.
        static void WriteVault(byte[] data, byte[] keys, bool keepBackupHistory = true)
        {
            byte[] box = BuildBox(data, keys);
            try
            {
                if (box.Length == 0 || box.Length > MaxVaultSize) throw new InvalidDataException("The vault has an invalid size and cannot be stored safely.");
                WriteAtomic(Required.LainVault, box);
                if (!FileMatches(Required.LainVault, box)) throw new IOException("the written vault file does not match");

                _vaultBackupWarning = null;
                if (keepBackupHistory)
                {
                    try
                    {
                        CreateVaultBackupSnapshot(Required.LainFolder, box);
                        PruneVaultBackups(Required.LainFolder, VaultBackupRetention);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Security.SecurityException)
                    {
                        _vaultBackupWarning = "The vault was saved and verified, but Lain could not finish rotating encrypted backups. Existing recovery files were left in place where possible. Run Verify vault integrity to check the active vault and retained backups.\n\n" + ex.Message;
                    }
                }
            }
            finally
            {
                Array.Clear(box, 0, box.Length);
            }
        }

        internal static string TakeVaultBackupWarning()
        {
            string warning = _vaultBackupWarning;
            _vaultBackupWarning = null;
            return warning;
        }

        // Creates a new recovery point under the current key factors and only then retires older generations.
        // The serialized data and key sections are authenticated before any previous recovery point is retired.
        // A cleanup failure can leave fewer old generations, but the caller rolls back the primary vault.
        static void ResetVaultBackups(VaultKey key)
        {
            FileInfo info = new FileInfo(Required.LainVault);
            if (info.Length <= 0 || info.Length > MaxVaultSize)
                throw new InvalidDataException("The current vault has an invalid size and cannot be backed up safely.");

            byte[] box = File.ReadAllBytes(Required.LainVault);
            string current = null;
            try
            {
                VaultFiles files = ParseBox(box);
                ReadData(key, files.Data);
                VerifyVaultKeyMaterial(key, files);

                current = CreateVaultBackupSnapshot(Required.LainFolder, box);
                string[] backups = GetVaultBackupFiles();
                for (int i = 0; i < backups.Length; i++)
                {
                    if (!string.Equals(backups[i], current, StringComparison.OrdinalIgnoreCase) && !WipeFile(backups[i]))
                        throw new IOException("an older encrypted backup could not be retired");
                }
            }
            catch
            {
                if (current != null) WipeFile(current);
                throw;
            }
            finally
            {
                Array.Clear(box, 0, box.Length);
            }
        }

        static bool FileMatches(string path, byte[] expected)
        {
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length != expected.LongLength) return false;

                byte[] buffer = new byte[64 * 1024];
                int offset = 0;
                int difference = 0;
                try
                {
                    while (offset < expected.Length)
                    {
                        int wanted = Math.Min(buffer.Length, expected.Length - offset);
                        int read = stream.Read(buffer, 0, wanted);
                        if (read <= 0) return false;

                        for (int i = 0; i < read; i++) difference |= buffer[i] ^ expected[offset + i];
                        offset += read;
                    }

                    return difference == 0;
                }
                finally
                {
                    Array.Clear(buffer, 0, buffer.Length);
                }
            }
        }

        // Called after a successful unlock. It upgrades password-derived protection to at least the current
        // PBKDF2 baseline and migrates older data formats to v4. All replacement data is verified before it
        // becomes authoritative. A failed best-effort upgrade leaves the original vault usable.
        static VaultKey CompleteUnlock(VaultKey key, VaultHeader header, VaultFiles files, ref List<LainAccount> accounts, UnlockFactor factor)
        {
            bool hasKeyFile = files.Keys != null;
            bool needsFieldUpgrade = header.FormatVersion != CurrentDataVersion;
            bool passwordAvailable = factor != null && !string.IsNullOrEmpty(factor.Password);

            // In a password-only vault, the data key itself is PBKDF2-derived. Raising the work factor
            // therefore requires a new salt and a new data key, followed by a full account re-encryption.
            // Rekey performs an on-disk backup, validates the new vault by reopening it, and restores the
            // original file if any part of the replacement fails.
            if (!hasKeyFile && ShouldUpgradePasswordKdf(header.Iterations, passwordAvailable))
            {
                VaultKey replacementKey = null;
                try
                {
                    VaultHeader upgradedHeader;
                    replacementKey = NewKey(factor.Password, TargetKdfIterations(header.Iterations), out upgradedHeader);
                    List<LainAccount> rekeyedAccounts;
                    VaultKey upgradedKey = Rekey(key, accounts, replacementKey, upgradedHeader, null,
                        () => OpenKey(factor.Password, HeaderOf(LoadFiles())),
                        reason => new InvalidDataException("The password-based vault KDF could not be upgraded (" + reason + "). The original vault remains available."),
                        out rekeyedAccounts);
                    replacementKey = null; // Rekey transferred ownership to the returned key.
                    VaultKey previousKey = key;
                    key = upgradedKey;
                    accounts = rekeyedAccounts;
                    previousKey.Dispose();
                    NoteSuccessfulUnlock();
                    return key;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException || ex is InvalidDataException || ex is System.Security.SecurityException)
                {
                    if (replacementKey != null) replacementKey.Dispose();
                    NoteSuccessfulUnlock();
                    return key;
                }
            }

            // For keyed vaults the data key is random; the password KDF lives in LAINKEY2. The data-header
            // iteration field is metadata in this mode, so it can be brought up to the same baseline without
            // changing the data key. The actual password slot is upgraded below only when the password was
            // supplied. In Either mode a security-key-only login defers that part until a password login.
            bool needsHeaderUpgrade = hasKeyFile && header.Iterations < Iterations;
            bool needsDataRewrite = needsFieldUpgrade || needsHeaderUpgrade;
            bool hadVault = File.Exists(Required.LainVault);
            VaultHeader writeHeader = needsDataRewrite ? CreateCurrentHeader(key, header, hasKeyFile) : header;
            List<LainAccount> upgradedAccounts = null;
            byte[] upgradedKeys = files.Keys;
            string backup = null;

            try
            {
                if (hasKeyFile)
                    upgradedKeys = UpgradeLegacyKeyEnvelopes(files.Keys, key, factor, writeHeader);

                bool needsKeyUpgrade = hasKeyFile && !object.ReferenceEquals(upgradedKeys, files.Keys);
                bool needsWrite = !files.Merged || needsDataRewrite || needsKeyUpgrade;
                if (needsWrite)
                {
                    byte[] data;
                    if (needsDataRewrite)
                    {
                        // Only older data versions need their account fields re-encrypted. A v4 header-only
                        // work-factor metadata update leaves the already-authenticated GCM fields intact.
                        upgradedAccounts = needsFieldUpgrade ? ReencryptAccounts(key, accounts) : accounts;
                        data = BuildData(key, writeHeader, upgradedAccounts);
                        ReadData(key, data);
                    }
                    else
                    {
                        data = files.Data ?? BuildData(key, header, accounts);
                    }

                    backup = BackupVaultFile(reason => new InvalidDataException("The vault upgrade could not be backed up (" + reason + ")."));
                    WriteVault(data, upgradedKeys);
                    if (!object.ReferenceEquals(upgradedAccounts, accounts) && upgradedAccounts != null)
                        ReplaceAccounts(accounts, upgradedAccounts);
                    if (backup != null)
                    {
                        WipeFile(backup);
                        backup = null;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CryptographicException || ex is InvalidDataException || ex is System.Security.SecurityException)
            {
                RestoreVaultFile(backup, hadVault);
                if (!hadVault)
                {
                    try { File.Delete(Required.LainVault); } catch { }
                }
                NoteSuccessfulUnlock();
                return key;
            }

            RetireSplitFiles();
            NoteSuccessfulUnlock();
            return key;
        }

        // Moves the pre-Lain.vault files aside as backups (removed by the usual retention) once Lain.vault exists.
        static void RetireSplitFiles()
        {
            if (!File.Exists(Required.LainVault)) return;

            string stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            bool moved = false;
            foreach (string file in new[] { Required.LainData, Required.LainSerial, Required.LainKeys })
            {
                if (!File.Exists(file)) continue;
                try
                {
                    File.Move(file, file + SplitTag + stamp + ".bak");
                    moved = true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            DeleteSaltFile();

            if (moved)
            {
                Options.CurrentOptions.LegacyBackupUnlocks = 0;
                TrySaveSettings();
            }
        }

        // Lain.salt only ever applied to v1 vaults.
        static void DeleteSaltFile()
        {
            if (!File.Exists(Required.LainSalt)) return;
            try { File.Delete(Required.LainSalt); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        // After the vault was re-encrypted the old split files (and their backups) open with the old factors; wipe them.
        static void WipeSplitLeftovers()
        {
            foreach (string file in new[] { Required.LainData, Required.LainSerial, Required.LainKeys })
            {
                if (File.Exists(file)) WipeFile(file);
            }
            foreach (string b in FindBackups(SplitTag)) WipeFile(b);
        }
    }
}
