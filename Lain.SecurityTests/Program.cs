using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Lain.SecurityTests {
    // Dependency-free regression harness. Run on Windows with .NET Framework 4.8:
    // Lain.SecurityTests.exe
    internal static class Program {
        static int _passed;
        static int _failed;

        sealed class RecordingProgress<T> : IProgress<T>
        {
            internal readonly List<T> Values = new List<T>();
            public void Report(T value) { Values.Add(value); }
        }

        static int Main()
        {
            Run("accept current LAINKEY2 magic", AcceptsCurrentKeyFileMagic);
            Run("reject legacy LAINKEY1 magic", RejectsLegacyKeyFileMagic);
            Run("reject unknown key-file magic", RejectsUnknownKeyFileMagic);
            Run("require cross-platform authenticators", RequiresCrossPlatformAttachment);
            Run("accept valid ES256 credential metadata", AcceptsValidCredentialMetadata);
            Run("reject credential without public key", RejectsMissingPublicKey);
            Run("reject non-ES256 metadata", RejectsUnexpectedCredentialAlgorithm);
            Run("parse valid ES256 COSE public key", ParsesValidEs256Credential);
            Run("reject non-ES256 COSE key", RejectsNonEs256CoseKey);
            Run("reject mismatched credential ID", RejectsCredentialIdMismatch);
            Run("reject incorrect RP ID hash", RejectsIncorrectRpIdHash);
            Run("reject missing user presence", RejectsMissingUserPresence);
            Run("reject missing user verification", RejectsMissingUserVerification);
            Run("reject reserved authenticator flag bits", RejectsReservedAuthenticatorFlags);
            Run("reject invalid backup-state flag combination", RejectsInvalidBackupStateFlags);
            Run("reject malformed authenticator data", RejectsMalformedAuthenticatorData);
            Run("reject invalid P-256 public key", RejectsInvalidP256PublicKey);
            Run("find only registered credential IDs", RejectsUnregisteredCredentialId);
            Run("verify valid ES256 assertion signature", VerifiesValidAssertionSignature);
            Run("reject modified ES256 assertion signature", RejectsModifiedAssertionSignature);
            Run("reject oversized ES256 assertion signatures", RejectsOversizedAssertionSignature);
            Run("match the AES-256-GCM known-answer vector", MatchesAes256GcmKnownAnswerVector);
            Run("reject modified AES-GCM ciphertext and tag", RejectsAesGcmCiphertextAndTagTampering);
            Run("authenticate AES-GCM associated data", RejectsAesGcmAssociatedDataMismatch);
            Run("round-trip empty AES-GCM plaintext", RoundTripsEmptyAesGcmPlaintext);
            Run("reject invalid AES-GCM key, nonce and tag sizes", RejectsInvalidAesGcmInputs);
            Run("raise older PBKDF2 work factors to the baseline", RaisesOlderKdfToBaseline);
            Run("preserve higher PBKDF2 work factors", PreservesHigherKdfWorkFactor);
            Run("leave the current PBKDF2 baseline unchanged", LeavesCurrentKdfBaselineUnchanged);
            Run("defer PBKDF2 upgrade without a password", DefersKdfUpgradeWithoutPassword);
            Run("upgrade PBKDF2 when a password is present", UpgradesKdfWhenPasswordIsPresent);
            Run("require 15 characters for single-factor passwords", RequiresFifteenCharacterSingleFactorPassword);
            Run("accept long passphrases without composition rules", AcceptsLongPassphraseWithoutCompositionRules);
            Run("allow the 12-character MFA minimum in Both mode", AllowsMfaPasswordMinimum);
            Run("select minimum length from key mode", SelectsMinimumLengthFromKeyMode);
            Run("accept a well-formed Either-mode LAINKEY2 file", AcceptsWellFormedKeyFile);
            Run("accept a well-formed Both-mode LAINKEY2 file", AcceptsWellFormedBothModeKeyFile);
            Run("accept legacy encrypted slots inside LAINKEY2", AcceptsLegacyWrappedSlots);
            Run("reject oversized key-file slot strings", RejectsOversizedKeyFileSlotString);
            Run("reject oversized key files", RejectsOversizedKeyFile);
            Run("reject excessive credential counts", RejectsExcessiveCredentialCount);
            Run("reject malformed UTF-8 in key-file strings", RejectsMalformedKeyFileUtf8);
            Run("reject non-canonical 7-bit string lengths", RejectsNonCanonicalKeyFileStringLength);
            Run("reject mode-inconsistent key slots", RejectsModeInconsistentKeySlots);
            Run("reject recovery slot in Either mode", RejectsRecoverySlotInEitherMode);
            Run("reject duplicate credential IDs", RejectsDuplicateCredentialIds);
            Run("reject oversized credential IDs", RejectsOversizedCredentialIds);
            Run("reject oversized key names", RejectsOversizedKeyNames);
            Run("reject invalid stored P-256 points", RejectsInvalidStoredP256Point);
            Run("reject control characters in key names", RejectsControlCharactersInKeyNames);
            Run("reject trailing key-file bytes", RejectsTrailingKeyFileBytes);
            Run("delete v1 migration backups without deleting split backups", DeletesV1MigrationBackupsOnly);
            Run("import Chrome-style password CSV", ImportsChromePasswordCsv);
            Run("import Edge-style password CSV headers", ImportsEdgePasswordCsv);
            Run("import Firefox login CSV metadata", ImportsFirefoxLoginCsv);
            Run("parse quoted fields and multiline notes", ParsesQuotedCsvFields);
            Run("skip incomplete browser CSV rows", SkipsIncompleteBrowserRows);
            Run("reject malformed browser CSV quoting", RejectsMalformedBrowserCsv);
            Run("encrypt imported browser credentials and skip repeat imports", ImportsAndEncryptsBrowserAccounts);
            Run("preview browser CSV rows and count exact duplicates", PreviewsBrowserCsvAndCountsExactDuplicates);
            Run("retain filtered duplicate and invalid rows beyond the general preview sample", RetainsFilteredIssueRowsBeyondPreviewSample);
            Run("reject invalid browser CSV column mapping before import", RejectsInvalidBrowserCsvColumnMapping);
            Run("find duplicate logins by normalized website and username", FindsDuplicateLogins);
            Run("report security analysis progress in bounded batches", ReportsSecurityAnalysisProgress);
            Run("normalize website identifiers for duplicate-login detection", NormalizesDuplicateLoginSites);
            Run("maintain accessible accent contrast in both themes", MaintainsThemeAccentContrast);
            Run("clamp clipboard timeout to safe bounds", ClampsClipboardTimeout);
            Run("retain only the three newest vault backup snapshots", RetainsThreeVaultBackupGenerations);
            Run("report a failed backup retirement instead of silently exceeding retention", ReportsLockedVaultBackup);
            Run("move a legacy Data folder to the Lain folder intact", MigratesLegacyDataFolder);
            Run("move legacy data into an existing empty Lain folder", MigratesLegacyDataFolderIntoEmptyTarget);
            Run("preserve both folders when migration would create a conflict", RefusesConflictingLainFolderMigration);
            Run("retain unlocked vault state after a failed save and retry it", RetainsVaultAfterFailedSaveAndRetries);
            Run("verify vault files without modifying them", VerifiesVaultFilesWithoutModification);
            Run("verify signed update manifest", VerifiesSignedUpdateManifest);
            Run("reject a tampered signed update manifest", RejectsTamperedUpdateManifest);
            Run("reject oversized update manifests", RejectsOversizedUpdateManifest);
            Run("reject unsafe update asset names", RejectsUnsafeUpdateAssetName);
            Run("verify downloaded update digest before installation", VerifiesDownloadedUpdateDigest);
            Run("normalize plain external links to HTTPS", NormalizesExternalLinks);
            Run("reject non-HTTP external protocols and user-info", RejectsUnsafeExternalLinks);
            Run("format release versions independently of the current culture", FormatsVersionInvariantly);
            Run("build transactional account candidates without mutating the live list", BuildsTransactionalAccountCandidates);
            Run("reject account edits whose original record disappeared", RejectsMissingAccountEditTarget);

            Console.WriteLine();
            Console.WriteLine("Passed: {0}; Failed: {1}", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("PASS  " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("FAIL  " + name + " - " + ex.Message);
            }
        }

        static void RetainsThreeVaultBackupGenerations()
        {
            string directory = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.VaultBackups." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string unrelated = Path.Combine(directory, "Lain.vault.other.bak");

            try
            {
                File.WriteAllText(unrelated, "not a Lain backup");
                for (int generation = 1; generation <= 5; generation++)
                {
                    byte[] snapshot = Encoding.UTF8.GetBytes("vault-snapshot-generation-" + generation);
                    try
                    {
                        CryLain.CreateVaultBackupSnapshot(directory, snapshot);
                        CryLain.PruneVaultBackups(directory, 3);
                    }
                    finally
                    {
                        Array.Clear(snapshot, 0, snapshot.Length);
                    }
                }

                string[] backups = CryLain.GetVaultBackupFiles(directory);
                Equal(3, backups.Length, "retained backup count");
                Equal("vault-snapshot-generation-5", File.ReadAllText(backups[0]), "newest backup content");
                Equal("vault-snapshot-generation-4", File.ReadAllText(backups[1]), "second backup content");
                Equal("vault-snapshot-generation-3", File.ReadAllText(backups[2]), "third backup content");
                True(File.Exists(unrelated), "pruning removed an unrelated file");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        static void ReportsLockedVaultBackup()
        {
            string directory = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.LockedVaultBackup." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                for (int generation = 1; generation <= 4; generation++)
                {
                    byte[] snapshot = Encoding.UTF8.GetBytes("vault-snapshot-generation-" + generation);
                    try { CryLain.CreateVaultBackupSnapshot(directory, snapshot); }
                    finally { Array.Clear(snapshot, 0, snapshot.Length); }
                }

                string[] backups = CryLain.GetVaultBackupFiles(directory);
                using (FileStream locked = new FileStream(backups[3], FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    True(locked.CanRead, "the oldest backup was not locked for reading");
                    Throws<IOException>(() => CryLain.PruneVaultBackups(directory, 3));
                }

                True(File.Exists(backups[3]), "a backup that could not be retired was removed");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        static void MigratesLegacyDataFolder()
        {
            string root = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.DataFolderMigration." + Guid.NewGuid().ToString("N"));
            string legacy = Path.Combine(root, "Data");
            string destination = Path.Combine(root, "Lain");
            Directory.CreateDirectory(Path.Combine(legacy, "nested"));

            try
            {
                File.WriteAllText(Path.Combine(legacy, "Lain.vault"), "encrypted-vault");
                File.WriteAllText(Path.Combine(legacy, "Lain.json"), "settings");
                File.WriteAllText(Path.Combine(legacy, "nested", "Lain.vault.bak"), "encrypted-backup");

                Required.MigrateLegacyDataFolder(legacy, destination);

                True(!Directory.Exists(legacy), "the old Data folder still exists");
                Equal("encrypted-vault", File.ReadAllText(Path.Combine(destination, "Lain.vault")), "vault contents");
                Equal("settings", File.ReadAllText(Path.Combine(destination, "Lain.json")), "settings contents");
                Equal("encrypted-backup", File.ReadAllText(Path.Combine(destination, "nested", "Lain.vault.bak")), "nested backup contents");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        static void MigratesLegacyDataFolderIntoEmptyTarget()
        {
            string root = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.EmptyTargetMigration." + Guid.NewGuid().ToString("N"));
            string legacy = Path.Combine(root, "Data");
            string destination = Path.Combine(root, "Lain");
            Directory.CreateDirectory(legacy);
            Directory.CreateDirectory(destination);

            try
            {
                File.WriteAllText(Path.Combine(legacy, "Lain.vault"), "encrypted-vault");

                Required.MigrateLegacyDataFolder(legacy, destination);

                True(!Directory.Exists(legacy), "the old Data folder still exists");
                Equal("encrypted-vault", File.ReadAllText(Path.Combine(destination, "Lain.vault")), "vault contents");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        static void RefusesConflictingLainFolderMigration()
        {
            string root = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.ConflictingFolderMigration." + Guid.NewGuid().ToString("N"));
            string legacy = Path.Combine(root, "Data");
            string destination = Path.Combine(root, "Lain");
            Directory.CreateDirectory(legacy);
            Directory.CreateDirectory(destination);

            try
            {
                File.WriteAllText(Path.Combine(legacy, "Lain.vault"), "legacy-vault");
                File.WriteAllText(Path.Combine(destination, "Lain.vault"), "destination-vault");

                Throws<IOException>(() => Required.MigrateLegacyDataFolder(legacy, destination));

                Equal("legacy-vault", File.ReadAllText(Path.Combine(legacy, "Lain.vault")), "legacy vault contents");
                Equal("destination-vault", File.ReadAllText(Path.Combine(destination, "Lain.vault")), "destination vault contents");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        static void RetainsVaultAfterFailedSaveAndRetries()
        {
            string lainFolder = Required.LainFolder;
            bool lainFolderExisted = Directory.Exists(lainFolder);
            if (lainFolderExisted && Directory.GetFileSystemEntries(lainFolder).Length != 0)
                throw new InvalidOperationException("The security-test Lain folder must be empty before creating a test vault.");

            VaultKey key = null;
            try
            {
                key = CryLain.CreateVault("Lain-Security-Tests-Lock-Retry-2026!");
                List<LainAccount> accounts = new List<LainAccount>();
                LainAccount account = new LainAccount(
                    key.Encrypt("Retry test account"),
                    key.Encrypt("retry-test@example.invalid"),
                    key.Encrypt("Not-a-real-password"),
                    key.Encrypt("https://example.invalid/"),
                    key.Encrypt("Pending changes must survive a failed save."));
                accounts.Add(account);
                MainForm.Key = key;
                MainForm.Accounts = accounts;

                using (new FileStream(Required.LainVault, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    True(!global::Lain.Program.SaveSettings(false), "a save unexpectedly succeeded while the vault file was exclusively locked");
                    True(ReferenceEquals(key, MainForm.Key), "a failed save discarded the unlocked vault key");
                    True(ReferenceEquals(accounts, MainForm.Accounts), "a failed save replaced the in-memory account collection");
                    True(accounts.Count == 1 && ReferenceEquals(account, accounts[0]), "a failed save discarded the pending account data");
                    True(!global::Lain.Program.SaveVaultIfDirty(false), "the failed save was not retained as dirty for retry");
                }

                True(CryLain.VerifyVaultFile(Required.LainVault, key), "the failed save modified or damaged the original vault");
                True(global::Lain.Program.SaveVaultIfDirty(false), "the pending vault save did not succeed after the file lock was released");
                True(CryLain.VerifyVaultFile(Required.LainVault, key), "the retried vault did not pass integrity verification");
            }
            finally
            {
                global::Lain.Program.DiscardPendingVaultChanges();
                MainForm.Key = null;
                MainForm.Accounts = new List<LainAccount>();
                if (key != null) key.Dispose();

                if (Directory.Exists(lainFolder))
                {
                    foreach (string file in Directory.GetFiles(lainFolder)) File.Delete(file);
                    if (!lainFolderExisted && Directory.GetFileSystemEntries(lainFolder).Length == 0)
                        Directory.Delete(lainFolder);
                }
            }
        }

        static void VerifiesVaultFilesWithoutModification()
        {
            string lainFolder = Required.LainFolder;
            bool lainFolderExisted = Directory.Exists(lainFolder);
            if (lainFolderExisted && Directory.GetFileSystemEntries(lainFolder).Length != 0)
                throw new InvalidOperationException("The security-test Lain folder must be empty before creating a test vault.");

            string temporaryDirectory = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.VerifyVault." + Guid.NewGuid().ToString("N"));
            string vaultCopy = Path.Combine(temporaryDirectory, "Lain.vault");
            VaultKey key = null;

            try
            {
                Directory.CreateDirectory(temporaryDirectory);
                key = CryLain.CreateVault("Lain-Security-Tests-Verify-Vault-2026!");

                LainAccount account;
                using (VaultKey.Cipher cipher = key.Begin())
                {
                    account = new LainAccount(
                        cipher.Encrypt("Verification account"),
                        cipher.Encrypt("test@example.invalid"),
                        cipher.Encrypt("verification-password"),
                        cipher.Encrypt("https://example.invalid"),
                        cipher.Encrypt("Integrity verification test"));
                }
                CryLain.SaveVault(key, new List<LainAccount> { account });

                bool allVerified;
                string report = CryLain.VerifyVaultIntegrity(key, out allVerified);
                True(allVerified, "the active vault and its current backup were not verified");
                True(report.Contains("Active vault: Verified"), "the active vault status was not reported");
                True(report.Contains("Lain.vault.bak: Verified"), "the backup status was not reported");

                File.Copy(Required.LainVault, vaultCopy);
                byte[] original = File.ReadAllBytes(vaultCopy);
                try
                {
                    True(CryLain.VerifyVaultFile(vaultCopy, key), "a valid encrypted vault was rejected");
                    byte[] afterVerification = File.ReadAllBytes(vaultCopy);
                    try { True(CryLain.FixedTimeEquals(original, afterVerification), "verification modified the vault file"); }
                    finally { Array.Clear(afterVerification, 0, afterVerification.Length); }
                }
                finally { Array.Clear(original, 0, original.Length); }

                byte[] tampered = File.ReadAllBytes(vaultCopy);
                try
                {
                    int dataLength = BitConverter.ToInt32(tampered, 8);
                    int dataMacOffset = 12 + dataLength - 1;
                    True(dataLength > 32 && dataMacOffset < tampered.Length - 4, "the test vault container had an unexpected layout");
                    tampered[dataMacOffset] ^= 0x01;
                    File.WriteAllBytes(vaultCopy, tampered);
                }
                finally { Array.Clear(tampered, 0, tampered.Length); }

                True(!CryLain.VerifyVaultFile(vaultCopy, key), "a vault with a modified integrity MAC was accepted");
            }
            finally
            {
                if (key != null) key.Dispose();
                if (Directory.Exists(temporaryDirectory)) Directory.Delete(temporaryDirectory, true);

                if (Directory.Exists(lainFolder))
                {
                    foreach (string file in Directory.GetFiles(lainFolder)) File.Delete(file);
                    if (!lainFolderExisted && Directory.GetFileSystemEntries(lainFolder).Length == 0)
                        Directory.Delete(lainFolder);
                }
            }
        }

        static void VerifiesSignedUpdateManifest()
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(3072))
            {
                string hash = new string('a', 64);
                string manifest = CreateSignedUpdateManifest(rsa, "4.1", "Lain-4.1.exe", hash);
                UpdateManifest parsed = UpdateManifest.ParseAndVerify(manifest, rsa.ToXmlString(false));
                Equal(new Version(4, 1), parsed.Version, "parsed update version");
                Equal("Lain-4.1.exe", parsed.AssetName, "parsed update asset");
                Equal("https://github.com/hellzerg/lain/releases/download/4.1/Lain-4.1.exe", parsed.DownloadUri.AbsoluteUri, "derived release URL");
            }
        }

        static void RejectsTamperedUpdateManifest()
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(3072))
            {
                string manifest = CreateSignedUpdateManifest(rsa, "4.1", "Lain-4.1.exe", new string('b', 64));
                string tampered = manifest.Replace(new string('b', 64), new string('c', 64));
                Throws<System.Security.SecurityException>(() => UpdateManifest.ParseAndVerify(tampered, rsa.ToXmlString(false)));
            }
        }


        static void RejectsOversizedUpdateManifest()
        {
            Throws<InvalidDataException>(() => UpdateManifest.ParseAndVerify(new string(' ', 4097), "public-key-placeholder"));
        }

        static void RejectsUnsafeUpdateAssetName()
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(3072))
            {
                string manifest = CreateSignedUpdateManifest(rsa, "4.1", "..\\Lain-4.1.exe", new string('d', 64));
                Throws<InvalidDataException>(() => UpdateManifest.ParseAndVerify(manifest, rsa.ToXmlString(false)));
            }
        }

        static void VerifiesDownloadedUpdateDigest()
        {
            string path = Path.Combine(Path.GetTempPath(), "Lain.SecurityTests.Update." + Guid.NewGuid().ToString("N") + ".exe");
            byte[] contents = Encoding.UTF8.GetBytes("signed update payload");
            try
            {
                File.WriteAllBytes(path, contents);
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(3072))
                using (SHA256 sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", string.Empty).ToLowerInvariant();
                    UpdateManifest manifest = UpdateManifest.ParseAndVerify(
                        CreateSignedUpdateManifest(rsa, "4.1", "Lain-4.1.exe", hash), rsa.ToXmlString(false));
                    True(manifest.VerifyDownloadedFile(path), "correct update payload hash was rejected");
                    File.AppendAllText(path, "tampered");
                    True(!manifest.VerifyDownloadedFile(path), "tampered update payload was accepted");
                }
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                Array.Clear(contents, 0, contents.Length);
            }
        }

        static void NormalizesExternalLinks()
        {
            Uri uri;
            True(ExternalLinkPolicy.TryNormalize("example.com/path", out uri), "plain host URL was rejected");
            Equal("https", uri.Scheme, "default scheme");
            Equal("example.com", uri.Host, "normalized host");
            True(ExternalLinkPolicy.TryNormalize("https://example.com/account", out uri), "HTTPS URL was rejected");
            Equal("https", uri.Scheme, "HTTPS scheme");
            True(ExternalLinkPolicy.TryNormalize("example.com:8080/health", out uri), "plain host URL with explicit port was rejected");
            Equal("https", uri.Scheme, "plain host port default scheme");
            Equal(8080, uri.Port, "plain host explicit port");
            True(ExternalLinkPolicy.TryNormalize("http://127.0.0.1:8080/health", out uri), "HTTP URL with explicit port was rejected");
            Equal(8080, uri.Port, "explicit port");
        }

        static void RejectsUnsafeExternalLinks()
        {
            Uri uri;
            True(!ExternalLinkPolicy.TryNormalize("javascript:alert(1)", out uri), "javascript URL was accepted");
            True(!ExternalLinkPolicy.TryNormalize("data:text/html,hi", out uri), "data URL was accepted");
            True(!ExternalLinkPolicy.TryNormalize("ms-settings:privacy", out uri), "Windows protocol handler URL was accepted");
            True(!ExternalLinkPolicy.TryNormalize("file:///C:/Windows/win.ini", out uri), "file URL was accepted");
            True(!ExternalLinkPolicy.TryNormalize("ftp://example.com/file", out uri), "FTP URL was accepted");
            True(!ExternalLinkPolicy.TryNormalize("https://user:password@example.com", out uri), "URL with embedded credentials was accepted");
            True(!ExternalLinkPolicy.TryNormalize("//example.com/path", out uri), "protocol-relative URL was accepted");
            True(!ExternalLinkPolicy.TryNormalize("https://example.com/\r\nmalicious", out uri), "URL containing control characters was accepted");
        }



        static void BuildsTransactionalAccountCandidates()
        {
            LainAccount first = new LainAccount("n1", "e1", "p1", "l1", "t1");
            LainAccount original = new LainAccount("n2", "e2", "p2", "l2", "t2");
            LainAccount replacement = new LainAccount("n3", "e3", "p3", "l3", "t3");
            List<LainAccount> current = new List<LainAccount> { first, original };

            List<LainAccount> candidate = AccountCollectionTransaction.BuildCandidate(current, original, replacement);

            Equal(2, current.Count, "live account count after candidate build");
            True(ReferenceEquals(current[0], first), "live first account was replaced");
            True(ReferenceEquals(current[1], original), "live edited account was replaced before persistence");
            Equal(2, candidate.Count, "candidate account count");
            True(ReferenceEquals(candidate[0], first), "candidate changed an unrelated account");
            True(ReferenceEquals(candidate[1], replacement), "candidate did not replace the intended account");

            List<LainAccount> added = AccountCollectionTransaction.BuildCandidate(current, null, replacement);
            Equal(3, added.Count, "new account candidate count");
            True(ReferenceEquals(current[1], original), "new-account candidate mutated the live list");
        }

        static void RejectsMissingAccountEditTarget()
        {
            LainAccount original = new LainAccount("n1", "e1", "p1", "l1", "t1");
            LainAccount replacement = new LainAccount("n2", "e2", "p2", "l2", "t2");
            List<LainAccount> current = new List<LainAccount> { original };
            LainAccount missing = new LainAccount("n3", "e3", "p3", "l3", "t3");

            Throws<InvalidOperationException>(() => AccountCollectionTransaction.BuildCandidate(current, missing, replacement));
            Equal(1, current.Count, "live count after missing edit target");
            True(ReferenceEquals(current[0], original), "missing edit target mutated the live list");
        }

        static void FormatsVersionInvariantly()
        {
            CultureInfo original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("el-GR");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }

        static string CreateSignedUpdateManifest(RSACryptoServiceProvider rsa, string version, string asset, string hash)
        {
            string payload = UpdateManifest.CreateSignedPayload(version, asset, hash);
            byte[] payloadBytes = Encoding.ASCII.GetBytes(payload);
            byte[] signature;
            using (SHA256 sha = SHA256.Create()) signature = rsa.SignData(payloadBytes, sha);
            Array.Clear(payloadBytes, 0, payloadBytes.Length);
            return payload + "signature=" + Convert.ToBase64String(signature) + "\n";
        }

        static void DeletesV1MigrationBackupsOnly()
        {
            bool createdLainFolder = !Directory.Exists(Required.LainFolder);
            Directory.CreateDirectory(Required.LainFolder);

            string suffix = Guid.NewGuid().ToString("N");
            string v1DataBackup = Required.LainData + ".v1-test-" + suffix + ".bak";
            string v1SerialBackup = Required.LainSerial + ".v1-test-" + suffix + ".bak";
            string splitBackup = Required.LainData + ".split-test-" + suffix + ".bak";

            try
            {
                File.WriteAllText(v1DataBackup, "legacy data backup");
                File.WriteAllText(v1SerialBackup, "legacy serial backup");
                File.WriteAllText(splitBackup, "split backup");

                True(CryLain.DeleteV1Backups(), "v1 backups were not fully deleted");
                True(!File.Exists(v1DataBackup), "v1 data backup still exists");
                True(!File.Exists(v1SerialBackup), "v1 serial backup still exists");
                True(File.Exists(splitBackup), "split backup was incorrectly deleted");
            }
            finally
            {
                if (File.Exists(v1DataBackup)) File.Delete(v1DataBackup);
                if (File.Exists(v1SerialBackup)) File.Delete(v1SerialBackup);
                if (File.Exists(splitBackup)) File.Delete(splitBackup);
                if (createdLainFolder && Directory.Exists(Required.LainFolder) && Directory.GetFileSystemEntries(Required.LainFolder).Length == 0)
                    Directory.Delete(Required.LainFolder);
            }
        }

        static void ImportsChromePasswordCsv()
        {
            WithCsv("name,url,username,password\r\nGitHub,https://github.com/,octocat,correct-horse\r\n",
                (path) =>
                {
                    int skipped;
                    List<BrowserAccountRecord> records = BrowserAccountImporter.ReadCsv(path, out skipped);
                    Equal(0, skipped, "skipped rows");
                    Equal(1, records.Count, "record count");
                    Equal("GitHub", records[0].Name, "account name");
                    Equal("https://github.com/", records[0].Url, "URL");
                    Equal("octocat", records[0].Username, "username");
                    Equal("correct-horse", records[0].Password, "password");
                });
        }

        static void ImportsEdgePasswordCsv()
        {
            WithCsv("Name,URL,Username,Password\nMicrosoft,https://login.microsoft.com/,user@example.com,edge-secret\n",
                (path) =>
                {
                    int skipped;
                    List<BrowserAccountRecord> records = BrowserAccountImporter.ReadCsv(path, out skipped);
                    Equal(0, skipped, "skipped rows");
                    Equal(1, records.Count, "record count");
                    Equal("Microsoft", records[0].Name, "account name");
                    Equal("edge-secret", records[0].Password, "password");
                });
        }

        static void ImportsFirefoxLoginCsv()
        {
            WithCsv("url,username,password,httpRealm,formActionOrigin,guid,timeCreated,timeLastUsed,timePasswordChanged\n" +
                    "https://example.com/login,alice,firefox-secret,Example Realm,https://example.com/login,abc,1,2,3\n",
                (path) =>
                {
                    int skipped;
                    List<BrowserAccountRecord> records = BrowserAccountImporter.ReadCsv(path, out skipped);
                    Equal(0, skipped, "skipped rows");
                    Equal(1, records.Count, "record count");
                    Equal("https://example.com/login", records[0].Url, "URL");
                    Equal("alice", records[0].Username, "username");
                    Equal("firefox-secret", records[0].Password, "password");
                    Equal("Example Realm", records[0].Name, "realm fallback");
                });
        }

        static void ParsesQuotedCsvFields()
        {
            WithCsv("name,url,username,password,note\r\n" +
                    "\"Example, Inc.\",https://example.com/,alice,\"pass\"\"word,\"\"quoted\"\"\",\"first line\r\nsecond line\"\r\n",
                (path) =>
                {
                    int skipped;
                    List<BrowserAccountRecord> records = BrowserAccountImporter.ReadCsv(path, out skipped);
                    Equal(0, skipped, "skipped rows");
                    Equal(1, records.Count, "record count");
                    Equal("Example, Inc.", records[0].Name, "quoted account name");
                    Equal("pass\"word,\"quoted\"", records[0].Password, "escaped password");
                    Equal("first line\r\nsecond line", records[0].Note, "multiline note");
                });
        }

        static void SkipsIncompleteBrowserRows()
        {
            WithCsv("url,username,password\n" +
                    "https://example.com/,alice,secret\n" +
                    ",bob,secret\n" +
                    "https://empty.example.com/,,\n",
                (path) =>
                {
                    int skipped;
                    List<BrowserAccountRecord> records = BrowserAccountImporter.ReadCsv(path, out skipped);
                    Equal(1, records.Count, "valid record count");
                    Equal(2, skipped, "skipped rows");
                });
        }

        static void RejectsMalformedBrowserCsv()
        {
            WithCsv("url,username,password\nhttps://example.com/,alice,\"unterminated\n",
                (path) => Throws<InvalidDataException>(() =>
                {
                    int skipped;
                    BrowserAccountImporter.ReadCsv(path, out skipped);
                }));
        }

        static void ImportsAndEncryptsBrowserAccounts()
        {
            WithCsv("name,url,username,password\nGitHub,https://github.com/,octocat,correct-horse\n",
                (path) =>
                {
                    byte[] material = new byte[VaultKey.MaterialSize];
                    using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(material);
                    using (VaultKey key = new VaultKey(material))
                    {
                        List<LainAccount> accounts = new List<LainAccount>();
                        BrowserAccountImportResult first = BrowserAccountImporter.Import(path, key, accounts);
                        Equal(1, first.Imported, "first import count");
                        Equal(0, first.Duplicates, "first duplicate count");
                        Equal(1, accounts.Count, "vault account count");

                        using (VaultKey.Cipher cipher = key.Begin())
                        {
                            Equal("GitHub", cipher.Decrypt(accounts[0].Name()), "encrypted account name");
                            Equal("octocat", cipher.Decrypt(accounts[0].Email()), "encrypted username");
                            Equal("correct-horse", cipher.Decrypt(accounts[0].Password()), "encrypted password");
                            Equal("https://github.com/", cipher.Decrypt(accounts[0].Link()), "encrypted URL");
                            True(AccountMeta.Read(cipher, accounts[0]).Created.HasValue, "import metadata was not created");
                        }

                        BrowserAccountImportResult second = BrowserAccountImporter.Import(path, key, accounts);
                        Equal(0, second.Imported, "repeat import count");
                        Equal(1, second.Duplicates, "repeat duplicate count");
                        Equal(1, accounts.Count, "repeat import duplicated the account");
                    }
                });
        }

        static void PreviewsBrowserCsvAndCountsExactDuplicates()
        {
            WithCsv("name,url,username,password,note\n" +
                    "GitHub,https://github.com/,octocat,correct-horse,source\n" +
                    "GitHub,https://github.com/,octocat,correct-horse,repeat\n" +
                    "Example,https://example.com/,alice,example-secret,test\n" +
                    "Incomplete,,bob,secret,missing URL\n",
                path =>
                {
                    using (BrowserAccountCsvDocument document = BrowserAccountImporter.ReadCsvDocument(path))
                    {
                        BrowserAccountColumnMap map = BrowserAccountImporter.SuggestColumnMap(document.Headers);
                        byte[] material = new byte[VaultKey.MaterialSize];
                        using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(material);
                        try
                        {
                            using (VaultKey key = new VaultKey(material))
                            using (BrowserAccountPreviewResult preview = BrowserAccountImporter.Preview(document, map, key, new List<LainAccount>()))
                            {
                                Equal(null, preview.MappingError, "mapping error");
                                Equal(4, preview.TotalRows, "total rows");
                                Equal(2, preview.ReadyCount, "ready rows");
                                Equal(1, preview.DuplicateCount, "duplicate rows");
                                Equal(1, preview.SkippedCount, "invalid rows");
                                Equal(4, preview.Rows.Count, "sample row count");
                                Equal(BrowserAccountPreviewState.Duplicate, preview.Rows[1].State, "duplicate row state");
                                Equal(BrowserAccountPreviewState.Invalid, preview.Rows[3].State, "invalid row state");
                            }
                        }
                        finally
                        {
                            Array.Clear(material, 0, material.Length);
                        }
                    }
                });
        }

        static void RetainsFilteredIssueRowsBeyondPreviewSample()
        {
            StringBuilder csv = new StringBuilder("name,url,username,password,note\n");
            for (int i = 0; i < BrowserAccountPreviewResult.MaximumPreviewRows; i++)
            {
                csv.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                    "Account {0},https://site{0}.example/,user{0},secret{0},note\n", i);
            }
            csv.Append("Duplicate,https://site0.example/,user0,secret0,duplicate\n");
            csv.Append("Invalid,,invalid-user,secret,missing URL\n");

            WithCsv(csv.ToString(), path =>
            {
                using (BrowserAccountCsvDocument document = BrowserAccountImporter.ReadCsvDocument(path))
                {
                    BrowserAccountColumnMap map = BrowserAccountImporter.SuggestColumnMap(document.Headers);
                    byte[] material = new byte[VaultKey.MaterialSize];
                    using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(material);
                    try
                    {
                        using (VaultKey key = new VaultKey(material))
                        using (BrowserAccountPreviewResult preview = BrowserAccountImporter.Preview(document, map, key, new List<LainAccount>()))
                        {
                            Equal(52, preview.TotalRows, "total rows");
                            Equal(50, preview.ReadyCount, "ready rows");
                            Equal(1, preview.DuplicateCount, "duplicate rows");
                            Equal(1, preview.SkippedCount, "invalid rows");
                            Equal(BrowserAccountPreviewResult.MaximumPreviewRows, preview.Rows.Count, "general preview sample size");
                            Equal(1, preview.DuplicateRows.Count, "filtered duplicate sample size");
                            Equal(1, preview.InvalidRows.Count, "filtered invalid sample size");
                            Equal(52, preview.DuplicateRows[0].RowNumber, "duplicate row number");
                            Equal(53, preview.InvalidRows[0].RowNumber, "invalid row number");
                        }
                    }
                    finally
                    {
                        Array.Clear(material, 0, material.Length);
                    }
                }
            });
        }

        static void RejectsInvalidBrowserCsvColumnMapping()
        {
            WithCsv("url,username,password\nhttps://example.com/,alice,secret\n",
                path =>
                {
                    using (BrowserAccountCsvDocument document = BrowserAccountImporter.ReadCsvDocument(path))
                    {
                        BrowserAccountColumnMap map = BrowserAccountImporter.SuggestColumnMap(document.Headers);
                        map.Username = map.Url;
                        Contains(BrowserAccountImporter.GetColumnMapError(document, map), "Website URL");
                        int skipped;
                        Throws<InvalidDataException>(() => BrowserAccountImporter.CreateRecords(document, map, out skipped));
                    }
                });
        }

        static void FindsDuplicateLogins()
        {
            byte[] material = new byte[VaultKey.MaterialSize];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(material);
            try
            {
                using (VaultKey key = new VaultKey(material))
                {
                    List<LainAccount> accounts = new List<LainAccount>();
                    using (VaultKey.Cipher cipher = key.Begin())
                    {
                        accounts.Add(CreateTestAccount(cipher, "Example login", "https://example.com/login", "alice", "first-password"));
                        accounts.Add(CreateTestAccount(cipher, "Example account", "http://example.com/account", "ALICE", "different-password"));
                        accounts.Add(CreateTestAccount(cipher, "Other user", "https://example.com/", "bob", "third-password"));
                    }

                    SecurityReportForm.AnalysisResult result = SecurityReportForm.Analyze(key, accounts.ToArray(), CancellationToken.None);
                    int duplicateCount = 0;
                    bool firstAccountReferencesSecond = false;
                    bool secondAccountReferencesFirst = false;
                    foreach (SecurityReportForm.Issue issue in result.Issues)
                    {
                        if (issue.Kind != SecurityReportForm.IssueKind.DuplicateLogin) continue;
                        duplicateCount++;
                        if (issue.Account == "Example login" && issue.Details.IndexOf("Example account", StringComparison.Ordinal) >= 0)
                            firstAccountReferencesSecond = true;
                        if (issue.Account == "Example account" && issue.Details.IndexOf("Example login", StringComparison.Ordinal) >= 0)
                            secondAccountReferencesFirst = true;
                    }

                    Equal(2, duplicateCount, "duplicate login findings");
                    True(firstAccountReferencesSecond && secondAccountReferencesFirst, "cached account names were not used in duplicate login details");
                }
            }
            finally
            {
                Array.Clear(material, 0, material.Length);
            }
        }

        static void ReportsSecurityAnalysisProgress()
        {
            byte[] material = new byte[VaultKey.MaterialSize];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(material);
            try
            {
                using (VaultKey key = new VaultKey(material))
                {
                    List<LainAccount> accounts = new List<LainAccount>();
                    using (VaultKey.Cipher cipher = key.Begin())
                    {
                        for (int i = 0; i < 51; i++)
                        {
                            accounts.Add(CreateTestAccount(cipher, "Progress account " + i,
                                "https://progress" + i + ".example.com/", "user" + i, "UniquePassword-" + i));
                        }
                    }

                    RecordingProgress<int> progress = new RecordingProgress<int>();
                    SecurityReportForm.Analyze(key, accounts.ToArray(), CancellationToken.None, progress);
                    Equal(2, progress.Values.Count, "progress update count");
                    Equal(50, progress.Values[0], "first progress batch");
                    Equal(51, progress.Values[1], "final progress batch");
                }
            }
            finally
            {
                Array.Clear(material, 0, material.Length);
            }
        }

        static LainAccount CreateTestAccount(VaultKey.Cipher cipher, string name, string url, string username, string password)
        {
            LainAccount account = new LainAccount(
                cipher.Encrypt(name),
                cipher.Encrypt(username),
                cipher.Encrypt(password),
                cipher.Encrypt(url),
                cipher.Encrypt(string.Empty));
            AccountMeta.Write(cipher, account, AccountMeta.NewNow());
            return account;
        }

        static void NormalizesDuplicateLoginSites()
        {
            Equal("example.com", SecurityReportForm.NormalizeLoginSite("https://EXAMPLE.com/login?next=1"), "HTTPS host normalization");
            Equal("example.com", SecurityReportForm.NormalizeLoginSite("http://example.com/account"), "HTTP host normalization");
            Equal("example.com:8443", SecurityReportForm.NormalizeLoginSite("https://example.com:8443/"), "non-default port normalization");
            Equal("mail.example.com", SecurityReportForm.NormalizeLoginSite("https://mail.example.com/"), "subdomain separation");
            Equal(null, SecurityReportForm.NormalizeLoginSite("file:///C:/Windows/win.ini"), "file URL rejection");
        }

        static void MaintainsThemeAccentContrast()
        {
            System.Drawing.Color[] accents =
            {
                System.Drawing.Color.FromArgb(153, 102, 204),
                System.Drawing.Color.FromArgb(0, 127, 255),
                System.Drawing.Color.FromArgb(195, 146, 0),
                System.Drawing.Color.FromArgb(205, 22, 39),
                System.Drawing.Color.FromArgb(70, 175, 105),
                System.Drawing.Color.Gray
            };
            System.Drawing.Color[] surfaces =
            {
                System.Drawing.Color.FromArgb(250, 250, 250),
                System.Drawing.Color.FromArgb(43, 43, 43)
            };

            foreach (System.Drawing.Color surface in surfaces)
            {
                foreach (System.Drawing.Color accent in accents)
                {
                    System.Drawing.Color adjusted = Fluent.EnsureContrast(accent, surface, 6.2);
                    True(Fluent.ContrastRatio(adjusted, surface) >= 6.19, "accent contrast is below target");
                    True(Fluent.ContrastRatio(Fluent.OnColor(adjusted), adjusted) >= 4.5,
                        "primary-button text contrast is below 4.5:1");
                }
            }
        }


        static void ClampsClipboardTimeout()
        {
            Equal(SecureClipboard.MinSeconds, SecureClipboard.ClampSeconds(0), "minimum timeout");
            Equal(SecureClipboard.MinSeconds, SecureClipboard.ClampSeconds(-20), "negative timeout");
            Equal(30, SecureClipboard.ClampSeconds(30), "normal timeout");
            Equal(SecureClipboard.MaxSeconds, SecureClipboard.ClampSeconds(9999), "maximum timeout");
        }

        static void WithCsv(string contents, Action<string> test)
        {
            string path = Path.Combine(Path.GetTempPath(), "lain-browser-import-" + Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                File.WriteAllText(path, contents, new UTF8Encoding(true));
                test(path);
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }

        static void AcceptsCurrentKeyFileMagic()
        {
            CryLain.ValidateSecurityKeyFileMagic(Encoding.ASCII.GetBytes("LAINKEY2"));
        }

        static void RejectsLegacyKeyFileMagic()
        {
            InvalidDataException ex = Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileMagic(Encoding.ASCII.GetBytes("LAINKEY1")));
            Contains(ex.Message, "does not migrate legacy security-key files");
        }

        static void RejectsUnknownKeyFileMagic()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileMagic(Encoding.ASCII.GetBytes("LAINKEY9")));
        }

        static void RequiresCrossPlatformAttachment()
        {
            Equal(2, WebAuthn.AuthenticatorAttachmentCrossPlatform, "Windows CROSS_PLATFORM enum value changed");
        }

        static void AcceptsValidCredentialMetadata()
        {
            WebAuthn.Credential credential = NewCredential();
            WebAuthn.ValidateCredentialForAssertion(credential);
        }

        static void RejectsMissingPublicKey()
        {
            WebAuthn.Credential credential = NewCredential();
            credential.PublicKeyX = null;
            credential.PublicKeyY = null;
            credential.Algorithm = 0;
            credential.KeyType = 0;
            credential.Curve = 0;
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateCredentialForAssertion(credential));
        }

        static void RejectsUnexpectedCredentialAlgorithm()
        {
            WebAuthn.Credential credential = NewCredential();
            credential.Algorithm = -257;
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateCredentialForAssertion(credential));
        }

        static void ParsesValidEs256Credential()
        {
            byte[] id = { 0x10, 0x20, 0x30, 0x40 };
            byte[] x, y;
            TestPublicPoint(out x, out y);
            WebAuthn.Credential parsed = WebAuthn.ParseEs256Credential(BuildAttestedData(id, x, y, -7), id, new byte[32]);
            Equal(WebAuthn.CoseAlgEs256, parsed.Algorithm, "COSE alg");
            Equal(WebAuthn.CoseKeyTypeEc2, parsed.KeyType, "COSE kty");
            Equal(WebAuthn.CoseCurveP256, parsed.Curve, "COSE curve");
            True(parsed.HasVerifiablePublicKey, "Parsed credential was not marked verifiable");
            WebAuthn.ValidateEs256PublicKey(parsed.PublicKeyX, parsed.PublicKeyY);
        }

        static void RejectsNonEs256CoseKey()
        {
            byte[] id = { 1, 2, 3 };
            byte[] x, y;
            TestPublicPoint(out x, out y);
            Throws<WebAuthn.WebAuthnException>(() =>
                WebAuthn.ParseEs256Credential(BuildAttestedData(id, x, y, -8), id, new byte[32]));
        }

        static void RejectsCredentialIdMismatch()
        {
            byte[] id = { 1, 2, 3 };
            byte[] wrongId = { 1, 2, 4 };
            byte[] x, y;
            TestPublicPoint(out x, out y);
            Throws<WebAuthn.WebAuthnException>(() =>
                WebAuthn.ParseEs256Credential(BuildAttestedData(id, x, y, -7), wrongId, new byte[32]));
        }

        static void RejectsIncorrectRpIdHash()
        {
            byte[] authData = BuildAssertionAuthenticatorData();
            authData[0] ^= 0x01;
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(authData));
        }

        static void RejectsMissingUserPresence()
        {
            byte[] authData = BuildAssertionAuthenticatorData();
            authData[32] = 0x04; // UV without UP
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(authData));
        }

        static void RejectsMissingUserVerification()
        {
            byte[] authData = BuildAssertionAuthenticatorData();
            authData[32] = 0x01; // UP without UV
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(authData));
        }

        static void RejectsReservedAuthenticatorFlags()
        {
            byte[] authData = BuildAssertionAuthenticatorData();
            authData[32] |= 0x02; // Reserved RFU1 bit must be zero.
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(authData));
        }

        static void RejectsInvalidBackupStateFlags()
        {
            byte[] authData = BuildAssertionAuthenticatorData();
            authData[32] |= 0x10; // BS set without BE is invalid.
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(authData));
        }

        static void RejectsMalformedAuthenticatorData()
        {
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(new byte[36]));
            byte[] withMalformedExtensions = BuildAssertionAuthenticatorData();
            withMalformedExtensions[32] |= 0x80; // ED flag set but extension CBOR is absent
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateAssertionAuthenticatorData(withMalformedExtensions));
        }

        static void RejectsInvalidP256PublicKey()
        {
            Throws<WebAuthn.WebAuthnException>(() => WebAuthn.ValidateEs256PublicKey(new byte[32], new byte[32]));
        }

        static void RejectsUnregisteredCredentialId()
        {
            WebAuthn.Credential registered = NewCredential();
            byte[] unregistered = { 0, 1, 2, 4 };
            True(WebAuthn.FindCredential(new[] { registered }, unregistered) == null, "An unknown credential ID was accepted");
            True(object.ReferenceEquals(registered, WebAuthn.FindCredential(new[] { registered }, registered.CredentialId)), "A registered credential was not found");
        }

        static void VerifiesValidAssertionSignature()
        {
            WebAuthn.Credential credential = NewCredential();
            WebAuthn.VerifyAssertionSignature(BuildAssertionAuthenticatorData(), TestClientData(), TestSignature(), credential);
        }

        static void RejectsModifiedAssertionSignature()
        {
            WebAuthn.Credential credential = NewCredential();
            byte[] signature = TestSignature();
            signature[signature.Length - 1] ^= 0x01;
            Throws<WebAuthn.WebAuthnException>(() =>
                WebAuthn.VerifyAssertionSignature(BuildAssertionAuthenticatorData(), TestClientData(), signature, credential));
        }

        static void RejectsOversizedAssertionSignature()
        {
            WebAuthn.Credential credential = NewCredential();
            Throws<WebAuthn.WebAuthnException>(() =>
                WebAuthn.VerifyAssertionSignature(BuildAssertionAuthenticatorData(), TestClientData(), new byte[73], credential));
        }


        static void MatchesAes256GcmKnownAnswerVector()
        {
            byte[] key = new byte[32];
            byte[] nonce = new byte[12];
            byte[] plaintext = new byte[16];
            byte[] expectedCiphertext = FromHex("cea7403d4d606b6e074ec5d3baf39d18");
            byte[] expectedTag = FromHex("d0d1c8a799996bf0265b98b5d48ab919");
            byte[] ciphertext = null;
            byte[] tag = null;
            byte[] decrypted = null;

            try
            {
                using (CngAesGcm aes = new CngAesGcm(key))
                {
                    ciphertext = aes.Encrypt(plaintext, nonce, new byte[0], out tag);
                    True(CryLain.FixedTimeEquals(expectedCiphertext, ciphertext), "AES-256-GCM ciphertext did not match the known-answer vector");
                    True(CryLain.FixedTimeEquals(expectedTag, tag), "AES-256-GCM tag did not match the known-answer vector");

                    decrypted = aes.Decrypt(ciphertext, nonce, new byte[0], tag);
                    True(CryLain.FixedTimeEquals(plaintext, decrypted), "AES-256-GCM known-answer plaintext did not round-trip");
                }
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
                Array.Clear(nonce, 0, nonce.Length);
                Array.Clear(plaintext, 0, plaintext.Length);
                Array.Clear(expectedCiphertext, 0, expectedCiphertext.Length);
                Array.Clear(expectedTag, 0, expectedTag.Length);
                if (ciphertext != null) Array.Clear(ciphertext, 0, ciphertext.Length);
                if (tag != null) Array.Clear(tag, 0, tag.Length);
                if (decrypted != null) Array.Clear(decrypted, 0, decrypted.Length);
            }
        }

        static void RejectsAesGcmCiphertextAndTagTampering()
        {
            byte[] key = new byte[32];
            byte[] nonce = new byte[12];
            byte[] associatedData = { 0x03, 0x01, 0x02, 0x03 };
            byte[] plaintext = Encoding.UTF8.GetBytes("vault-integrity-test");
            byte[] ciphertext = null;
            byte[] tag = null;

            try
            {
                using (CngAesGcm aes = new CngAesGcm(key))
                {
                    ciphertext = aes.Encrypt(plaintext, nonce, associatedData, out tag);

                    byte[] changedCiphertext = (byte[])ciphertext.Clone();
                    changedCiphertext[0] ^= 0x01;
                    try
                    {
                        Throws<CryptographicException>(() => aes.Decrypt(changedCiphertext, nonce, associatedData, tag));
                    }
                    finally { Array.Clear(changedCiphertext, 0, changedCiphertext.Length); }

                    byte[] changedTag = (byte[])tag.Clone();
                    changedTag[0] ^= 0x01;
                    try
                    {
                        Throws<CryptographicException>(() => aes.Decrypt(ciphertext, nonce, associatedData, changedTag));
                    }
                    finally { Array.Clear(changedTag, 0, changedTag.Length); }
                }
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
                Array.Clear(nonce, 0, nonce.Length);
                Array.Clear(associatedData, 0, associatedData.Length);
                Array.Clear(plaintext, 0, plaintext.Length);
                if (ciphertext != null) Array.Clear(ciphertext, 0, ciphertext.Length);
                if (tag != null) Array.Clear(tag, 0, tag.Length);
            }
        }

        static void RejectsAesGcmAssociatedDataMismatch()
        {
            byte[] key = new byte[32];
            byte[] nonce = new byte[12];
            byte[] associatedData = { 0x03, 0x10, 0x20 };
            byte[] changedAssociatedData = { 0x03, 0x10, 0x21 };
            byte[] plaintext = Encoding.UTF8.GetBytes("field-authentication");
            byte[] ciphertext = null;
            byte[] tag = null;

            try
            {
                using (CngAesGcm aes = new CngAesGcm(key))
                {
                    ciphertext = aes.Encrypt(plaintext, nonce, associatedData, out tag);
                    Throws<CryptographicException>(() => aes.Decrypt(ciphertext, nonce, changedAssociatedData, tag));
                }
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
                Array.Clear(nonce, 0, nonce.Length);
                Array.Clear(associatedData, 0, associatedData.Length);
                Array.Clear(changedAssociatedData, 0, changedAssociatedData.Length);
                Array.Clear(plaintext, 0, plaintext.Length);
                if (ciphertext != null) Array.Clear(ciphertext, 0, ciphertext.Length);
                if (tag != null) Array.Clear(tag, 0, tag.Length);
            }
        }

        static void RoundTripsEmptyAesGcmPlaintext()
        {
            byte[] key = new byte[32];
            byte[] nonce = new byte[12];
            byte[] plaintext = new byte[0];
            byte[] ciphertext = null;
            byte[] tag = null;
            byte[] decrypted = null;

            try
            {
                using (CngAesGcm aes = new CngAesGcm(key))
                {
                    ciphertext = aes.Encrypt(plaintext, nonce, new byte[0], out tag);
                    Equal(0, ciphertext.Length, "empty ciphertext length");
                    Equal(16, tag.Length, "empty plaintext authentication-tag length");
                    decrypted = aes.Decrypt(ciphertext, nonce, new byte[0], tag);
                    Equal(0, decrypted.Length, "empty plaintext length");
                }
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
                Array.Clear(nonce, 0, nonce.Length);
                Array.Clear(plaintext, 0, plaintext.Length);
                if (ciphertext != null) Array.Clear(ciphertext, 0, ciphertext.Length);
                if (tag != null) Array.Clear(tag, 0, tag.Length);
                if (decrypted != null) Array.Clear(decrypted, 0, decrypted.Length);
            }
        }

        static void RejectsInvalidAesGcmInputs()
        {
            Throws<ArgumentException>(() => new CngAesGcm(new byte[31]));

            byte[] key = new byte[32];
            byte[] plaintext = { 0x01 };
            byte[] nonce = new byte[12];
            byte[] ciphertext = null;
            byte[] tag = null;

            try
            {
                using (CngAesGcm aes = new CngAesGcm(key))
                {
                    Throws<ArgumentException>(() =>
                    {
                        byte[] unusedTag;
                        aes.Encrypt(plaintext, new byte[11], new byte[0], out unusedTag);
                    });

                    ciphertext = aes.Encrypt(plaintext, nonce, new byte[0], out tag);
                    Throws<CryptographicException>(() => aes.Decrypt(ciphertext, nonce, new byte[0], new byte[15]));
                }
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
                Array.Clear(plaintext, 0, plaintext.Length);
                Array.Clear(nonce, 0, nonce.Length);
                if (ciphertext != null) Array.Clear(ciphertext, 0, ciphertext.Length);
                if (tag != null) Array.Clear(tag, 0, tag.Length);
            }
        }

        static void RaisesOlderKdfToBaseline()
        {
            Equal(600000, CryLain.TargetKdfIterations(1000), "Older KDF work factor was not raised");
        }

        static void PreservesHigherKdfWorkFactor()
        {
            Equal(900000, CryLain.TargetKdfIterations(900000), "A stronger existing work factor was lowered");
        }

        static void LeavesCurrentKdfBaselineUnchanged()
        {
            True(!CryLain.ShouldUpgradePasswordKdf(600000, true), "The current PBKDF2 baseline should not be rewrapped unnecessarily");
        }

        static void DefersKdfUpgradeWithoutPassword()
        {
            True(!CryLain.ShouldUpgradePasswordKdf(100000, false), "A key-only Either login must not modify the password slot");
        }

        static void UpgradesKdfWhenPasswordIsPresent()
        {
            True(CryLain.ShouldUpgradePasswordKdf(100000, true), "A password-based unlock must upgrade the old work factor");
        }

        static void RequiresFifteenCharacterSingleFactorPassword()
        {
            True(!PasswordStrength.IsAcceptableMasterPassword("CorrectHorse12"), "A 14-character password was accepted for single-factor use");
            True(PasswordStrength.IsAcceptableMasterPassword("CorrectHorse123"), "A strong 15-character password was rejected");
        }

        static void AcceptsLongPassphraseWithoutCompositionRules()
        {
            True(PasswordStrength.IsAcceptableMasterPassword("correct horse battery staple"), "A long lowercase passphrase should not require mixed character classes");
        }

        static void AllowsMfaPasswordMinimum()
        {
            True(PasswordStrength.IsAcceptableMasterPassword("CorrectHorse12", PasswordStrength.MinimumMfaMasterPasswordLength),
                "A strong password meeting the MFA minimum was rejected");
        }

        static void SelectsMinimumLengthFromKeyMode()
        {
            Equal(15, CryLain.GetMasterPasswordMinimumLength(KeyMode.Off), "Password-only minimum");
            Equal(15, CryLain.GetMasterPasswordMinimumLength(KeyMode.Either), "Either-mode minimum");
            Equal(12, CryLain.GetMasterPasswordMinimumLength(KeyMode.Both), "Both-mode minimum");
        }

        static void AcceptsWellFormedKeyFile()
        {
            CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture());
        }

        static void AcceptsWellFormedBothModeKeyFile()
        {
            CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, keyMode: KeyMode.Both));
        }

        static void AcceptsLegacyWrappedSlots()
        {
            CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, legacyEnvelopes: true));
        }

        static void RejectsOversizedKeyFileSlotString()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(new string('A', 257))));
        }

        static void RejectsOversizedKeyFile()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(new byte[128 * 1024 + 1]));
        }

        static void RejectsExcessiveCredentialCount()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, keyCount: CryLain.MaxSecurityKeys + 1)));
        }

        static void RejectsMalformedKeyFileUtf8()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, malformedUtf8: true)));
        }

        static void RejectsNonCanonicalKeyFileStringLength()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, nonCanonicalLength: true)));
        }

        static void RejectsModeInconsistentKeySlots()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, missingKeyPathSlot: true)));
        }

        static void RejectsRecoverySlotInEitherMode()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, unexpectedRecoverySlot: true)));
        }

        static void RejectsDuplicateCredentialIds()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, keyCount: 2)));
        }

        static void RejectsOversizedCredentialIds()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, credentialIdLength: 1024)));
        }

        static void RejectsOversizedKeyNames()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(keyName: new string('a', 201))));
        }

        static void RejectsInvalidStoredP256Point()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, invalidPublicKey: true)));
        }

        static void RejectsControlCharactersInKeyNames()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(keyName: "Primary\0key")));
        }

        static void RejectsTrailingKeyFileBytes()
        {
            Throws<InvalidDataException>(() =>
                CryLain.ValidateSecurityKeyFileStructure(BuildKeyFileFixture(null, trailingData: true)));
        }

        static byte[] BuildKeyFileFixture(string passwordSlotOverride = null, bool malformedUtf8 = false,
            bool nonCanonicalLength = false, bool missingKeyPathSlot = false, bool invalidPublicKey = false,
            bool trailingData = false, bool legacyEnvelopes = false, int keyCount = 1,
            KeyMode keyMode = KeyMode.Either, string keyName = "Primary key",
            bool unexpectedRecoverySlot = false, int credentialIdLength = 4)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(ms, Encoding.UTF8, true))
                {
                    writer.Write(Encoding.ASCII.GetBytes("LAINKEY2"));
                    writer.Write((byte)keyMode);
                    writer.Write(600000);
                    writer.Write(new byte[16]);
                    if (malformedUtf8)
                    {
                        writer.Write((byte)1);
                        writer.Write((byte)0xFF);
                    }
                    else if (nonCanonicalLength)
                    {
                        writer.Write((byte)0x80);
                        writer.Write((byte)0x00);
                    }
                    else
                    {
                        writer.Write(passwordSlotOverride ?? WrappedEnvelope(VaultKey.MaterialSize, legacyEnvelopes));
                    }
                    writer.Write(missingKeyPathSlot || keyMode == KeyMode.Both
                        ? string.Empty : WrappedEnvelope(VaultKey.MaterialSize, legacyEnvelopes));
                    writer.Write(WrappedEnvelope(32, legacyEnvelopes));
                    writer.Write(keyMode == KeyMode.Both ? 200000 : 0);
                    writer.Write(new byte[16]);
                    writer.Write(keyMode == KeyMode.Both || unexpectedRecoverySlot
                        ? WrappedEnvelope(32, legacyEnvelopes) : string.Empty);
                    writer.Write(keyCount);
                    writer.Write(keyName);
                    writer.Write(credentialIdLength);
                    writer.Write(new byte[Math.Max(0, credentialIdLength)]);
                    writer.Write(new byte[32]);
                    writer.Write(DateTime.UtcNow.Ticks);
                    writer.Write(WrappedEnvelope(32, legacyEnvelopes));
                    writer.Write(WebAuthn.CoseAlgEs256);
                    writer.Write(WebAuthn.CoseKeyTypeEc2);
                    writer.Write(WebAuthn.CoseCurveP256);
                    byte[] x, y;
                    TestPublicPoint(out x, out y);
                    if (invalidPublicKey) { x = new byte[32]; y = new byte[32]; }
                    writer.Write(32);
                    writer.Write(x);
                    writer.Write(32);
                    writer.Write(y);
                    if (trailingData) writer.Write((byte)0x7F);
                    writer.Flush();
                }

                byte[] body = ms.ToArray();
                byte[] file = new byte[body.Length + 32];
                Buffer.BlockCopy(body, 0, file, 0, body.Length);
                return file;
            }
        }

        static string WrappedEnvelope(int secretSize, bool legacy = false)
        {
            int plainLength = ((secretSize + 2) / 3) * 4;
            byte[] blob;
            if (legacy)
            {
                int paddedLength = ((plainLength / 16) + 1) * 16;
                blob = new byte[1 + 16 + paddedLength + 32];
                blob[0] = CryLain.LegacyFieldVersion;
            }
            else
            {
                blob = new byte[1 + 12 + plainLength + 16];
                blob[0] = CryLain.GcmFieldVersion;
            }
            return Convert.ToBase64String(blob);
        }

        static WebAuthn.Credential NewCredential()
        {
            byte[] x, y;
            TestPublicPoint(out x, out y);
            return new WebAuthn.Credential
            {
                CredentialId = new byte[] { 0x10, 0x20, 0x30, 0x40 },
                Salt = new byte[32],
                Algorithm = WebAuthn.CoseAlgEs256,
                KeyType = WebAuthn.CoseKeyTypeEc2,
                Curve = WebAuthn.CoseCurveP256,
                PublicKeyX = x,
                PublicKeyY = y
            };
        }

        static void TestPublicPoint(out byte[] x, out byte[] y)
        {
            x = FromHex("6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296");
            y = FromHex("4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5");
        }

        static byte[] BuildAttestedData(byte[] credentialId, byte[] x, byte[] y, int algorithm)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] rpHash;
                using (SHA256 sha = SHA256.Create()) rpHash = sha.ComputeHash(Encoding.UTF8.GetBytes(WebAuthn.RpId));
                ms.Write(rpHash, 0, rpHash.Length);
                ms.WriteByte(0x45); // UP | UV | AT
                ms.Write(new byte[4], 0, 4); // signature counter
                ms.Write(new byte[16], 0, 16); // AAGUID
                ms.WriteByte((byte)(credentialId.Length >> 8));
                ms.WriteByte((byte)credentialId.Length);
                ms.Write(credentialId, 0, credentialId.Length);
                ms.WriteByte(0xA5); // five-entry COSE map
                ms.WriteByte(0x01); ms.WriteByte(0x02); // kty = EC2
                ms.WriteByte(0x03); ms.WriteByte(algorithm == -7 ? (byte)0x26 : (byte)0x27); // alg = -7 or -8
                ms.WriteByte(0x20); ms.WriteByte(0x01); // crv = P-256
                ms.WriteByte(0x21); ms.WriteByte(0x58); ms.WriteByte(0x20); ms.Write(x, 0, x.Length); // x
                ms.WriteByte(0x22); ms.WriteByte(0x58); ms.WriteByte(0x20); ms.Write(y, 0, y.Length); // y
                Array.Clear(rpHash, 0, rpHash.Length);
                return ms.ToArray();
            }
        }

        static byte[] BuildAssertionAuthenticatorData()
        {
            byte[] data = new byte[37];
            using (SHA256 sha = SHA256.Create())
            {
                byte[] rpHash = sha.ComputeHash(Encoding.UTF8.GetBytes(WebAuthn.RpId));
                Buffer.BlockCopy(rpHash, 0, data, 0, 32);
                Array.Clear(rpHash, 0, rpHash.Length);
            }
            data[32] = 0x05; // UP | UV; AT and ED are not set
            return data;
        }

        static byte[] TestClientData()
        {
            return Convert.FromBase64String("eyJ0eXBlIjoid2ViYXV0aG4uZ2V0IiwiY2hhbGxlbmdlIjoiZEdWemRDMWphR0ZzYkdWdVoyVSIsIm9yaWdpbiI6Imh0dHBzOi8vbGFpbi5sb2NhbCIsImNyb3NzT3JpZ2luIjpmYWxzZX0=");
        }

        // Fixed test-only ECDSA signature over BuildAssertionAuthenticatorData() || SHA256(TestClientData()).
        // Its public key is the standard P-256 generator point above; this key must never be used by the app.
        static byte[] TestSignature()
        {
            return Convert.FromBase64String("MEYCIQDapKBTHV1yuwqKd7pmm6QTfwKl5NISzub5LziuhbQDJQIhAPVCCwYrHeukXxZFwDQCDUYt9t62fgFo7kQ+oDfShA4m");
        }

        static byte[] FromHex(string value)
        {
            byte[] bytes = new byte[value.Length / 2];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
            return bytes;
        }


        static T Throws<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T ex) { return ex; }
            catch (Exception ex) { throw new Exception("Expected " + typeof(T).Name + ", got " + ex.GetType().Name, ex); }
            throw new Exception("Expected " + typeof(T).Name + " but no exception was thrown.");
        }

        static void Contains(string actual, string expected)
        {
            if (actual == null || actual.IndexOf(expected, StringComparison.Ordinal) < 0)
                throw new Exception("Expected message to contain: " + expected);
        }

        static void Equal<T>(T expected, T actual, string name)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(name + ": expected " + expected + ", got " + actual);
        }

        static void True(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }
    }
}
