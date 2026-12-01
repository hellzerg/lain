using System;
using System.IO;
using System.Windows.Forms;

namespace Lain {
    internal sealed class Required {
        internal readonly static string LegacyDataFolder = Path.Combine(Application.StartupPath, "Data");
        internal readonly static string LainFolder = Path.Combine(Application.StartupPath, "Lain");
        internal readonly static string LainVault = Path.Combine(LainFolder, "Lain.vault");
        // pre-4.0 split vault files, read only to migrate them into Lain.vault
        internal readonly static string LainSerial = Path.Combine(LainFolder, "Lain.serial");
        internal readonly static string LainData = Path.Combine(LainFolder, "Lain.data");
        internal readonly static string LainKeys = Path.Combine(LainFolder, "Lain.keys");
        internal readonly static string LainSalt = Path.Combine(LainFolder, "Lain.salt");

        internal static void Deploy()
        {
            try
            {
                MigrateLegacyDataFolder(LegacyDataFolder, LainFolder);
                Directory.CreateDirectory(LainFolder);
            }
            catch (Exception err)
            {
                FluentMessageBox.Show(err.Message, "Lain", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Environment.Exit(0);
            }
        }

        internal static void MigrateLegacyDataFolder(string legacyFolder, string destinationFolder)
        {
            if (!Directory.Exists(legacyFolder)) return;

            if (!Directory.Exists(destinationFolder))
            {
                Directory.Move(legacyFolder, destinationFolder);
                return;
            }

            string[] legacyEntries = Directory.GetFileSystemEntries(legacyFolder);
            if (legacyEntries.Length == 0)
            {
                Directory.Delete(legacyFolder);
                return;
            }

            string[] destinationEntries = Directory.GetFileSystemEntries(destinationFolder);
            if (destinationEntries.Length == 0)
            {
                Directory.Delete(destinationFolder);
                Directory.Move(legacyFolder, destinationFolder);
                return;
            }

            throw new IOException("Both the legacy Data folder and the new Lain folder contain files. "
                + "Lain has not moved, overwritten, or deleted any of them. Compare the folders at \""
                + legacyFolder + "\" and \"" + destinationFolder + "\", consolidate the required files into the Lain folder, "
                + "and restart Lain.");
        }
    }
}
