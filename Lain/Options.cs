using Newtonsoft.Json;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Lain {
    public sealed class SettingsJson {
        public Theme Color { get; set; }
        public ThemeMode ThemeMode { get; set; }
        public bool Authorize { get; set; }
        public bool AutoStart { get; set; }
        public bool AutoLock { get; set; }
        public bool LockWhenMinimized { get; set; }
        public bool AutoSizeColumns { get; set; }
        public bool HidePasswords { get; set; }
        public int Minutes { get; set; }
        public int FontSize { get; set; }
        public Size WindowSize { get; set; }
        public Point? WindowLocation { get; set; }
        public FormWindowState WindowState { get; set; }

        // Initializers double as defaults for settings files written before these options existed.
        public bool ClearClipboard { get; set; } = true;
        public int ClipboardSeconds { get; set; } = 30;
        public bool ShowCreatedColumn { get; set; } = true;
        public bool ShowModifiedColumn { get; set; } = true;
        public bool CompactRows { get; set; }

        // Password generator minimums (applied in the New/Edit account generator).
        public bool EnforceMinLength { get; set; } = true;
        public int GeneratorMinLength { get; set; } = RandomPassword.DefaultMinLength;
        public bool EnforceMinPerType { get; set; } = true;
        public int GeneratorMinPerType { get; set; } = 1;
        public string GeneratorSymbols { get; set; } = RandomPassword.DefaultSymbols;
        public bool ExcludeAmbiguousCharacters { get; set; }

        // Settings files before 4.0 had one switch for both date columns; read it once, never write it back.
        [JsonProperty("ShowDateColumns")]
        bool LegacyShowDateColumns { set { if (!value) ShowCreatedColumn = ShowModifiedColumn = false; } }

        // Successful unlocks used to retire split-vault backups and any v1 backups an earlier build could not remove.
        public int LegacyBackupUnlocks { get; set; }
    }

    internal static class Options {
        internal static readonly Size DefaultWindowSize = new Size(1200, 681);
        internal static Color ForegroundColor = Color.FromArgb(153, 102, 204);
        internal static Color ForegroundAccentColor = Color.FromArgb(134, 89, 179);
        internal static Color BackgroundColor = Color.FromArgb(20, 20, 20);

        internal readonly static string ThemeFlag = "themeable";
        readonly static string _settingsFile = Path.Combine(Required.LainFolder, "Lain.json");

        internal static SettingsJson CurrentOptions = new SettingsJson();

        internal static void ApplyTheme(Form f)
        {
            switch (CurrentOptions.Color)
            {
                case Theme.Amber:
                    SetTheme(f, Color.FromArgb(195, 146, 0), Color.FromArgb(171, 128, 0));
                    break;
                case Theme.Jade:
                    SetTheme(f, Color.FromArgb(70, 175, 105), Color.FromArgb(61, 153, 92));
                    break;
                case Theme.Ruby:
                    SetTheme(f, Color.FromArgb(205, 22, 39), Color.FromArgb(155, 17, 30));
                    break;
                case Theme.Silver:
                    SetTheme(f, Color.Gray, Color.DimGray);
                    break;
                case Theme.Azurite:
                    SetTheme(f, Color.FromArgb(0, 127, 255), Color.FromArgb(0, 111, 223));
                    break;
                case Theme.Amethyst:
                    SetTheme(f, Color.FromArgb(153, 102, 204), Color.FromArgb(134, 89, 179));
                    break;
            }

            Fluent.Apply(f);
        }

        private static void SetTheme(Form f, Color c1, Color c2)
        {
            dynamic c;
            // Accent is used as foreground text and as the primary-button fill. Keep it legible
            // against the active palette in both light and dark modes; the extra margin also
            // preserves readable button text while the primary button is hovered.
            c1 = Fluent.EnsureContrast(c1, Fluent.Surface, 6.2);
            c2 = Fluent.EnsureContrast(c2, Fluent.Surface, 6.2);
            ForegroundColor = c1;
            ForegroundAccentColor = c2;

            Utilities.GetSelfAndChildrenRecursive(f).ToList().ForEach(x =>
            {
                c = x;

                if (x is Button && !(x is ModernButton))
                {
                    c.BackColor = c1;
                    c.ForeColor = Fluent.OnColor(c1);
                    c.FlatAppearance.BorderColor = c1;
                    c.FlatAppearance.MouseDownBackColor = c2;
                    c.FlatAppearance.MouseOverBackColor = c2;
                    c.FlatAppearance.BorderSize = 0;
                }
                if (x is Label || x is CheckBox || x is RadioButton)
                {
                    if ((string)c.Tag == ThemeFlag)
                    {
                        c.ForeColor = c1;
                    }
                }
                if (x is LinkLabel)
                {
                    if ((string)c.Tag == ThemeFlag)
                    {
                        c.LinkColor = c1;
                        c.VisitedLinkColor = c1;
                        c.ActiveLinkColor = c2;
                    }
                }
                if (x is IconLabel) ((IconLabel)x).UpdateColor();
                c.Invalidate();
            });
        }

        internal static void SaveSettings()
        {
            if (File.Exists(_settingsFile))
            {
                File.WriteAllText(_settingsFile, string.Empty);

                using (FileStream fs = File.Open(_settingsFile, FileMode.OpenOrCreate))
                using (StreamWriter sw = new StreamWriter(fs))
                using (JsonWriter jw = new JsonTextWriter(sw))
                {
                    jw.Formatting = Formatting.Indented;

                    JsonSerializer serializer = new JsonSerializer();
                    serializer.Serialize(jw, CurrentOptions);
                }
            }
        }

        internal static void LoadSettings()
        {
            if (!File.Exists(_settingsFile))
            {
                CurrentOptions.Color = Theme.Amethyst;
                CurrentOptions.ThemeMode = ThemeMode.Dark;
                CurrentOptions.Authorize = false;
                CurrentOptions.AutoLock = false;
                CurrentOptions.HidePasswords = true;
                CurrentOptions.Minutes = 2;
                CurrentOptions.AutoStart = false;
                CurrentOptions.AutoSizeColumns = true;
                CurrentOptions.WindowLocation = null;
                CurrentOptions.WindowSize = DefaultWindowSize;
                CurrentOptions.FontSize = 1;
                CurrentOptions.WindowState = FormWindowState.Normal;
                CurrentOptions.GeneratorSymbols = RandomPassword.DefaultSymbols;

                using (FileStream fs = File.Open(_settingsFile, FileMode.CreateNew))
                using (StreamWriter sw = new StreamWriter(fs))
                using (JsonWriter jw = new JsonTextWriter(sw))
                {
                    jw.Formatting = Formatting.Indented;

                    JsonSerializer serializer = new JsonSerializer();
                    serializer.Serialize(jw, CurrentOptions);
                }
            }
            else
            {
                CurrentOptions = JsonConvert.DeserializeObject<SettingsJson>(File.ReadAllText(_settingsFile)) ?? new SettingsJson();
                if (!System.Enum.IsDefined(typeof(ThemeMode), CurrentOptions.ThemeMode))
                    CurrentOptions.ThemeMode = ThemeMode.Dark;
                CurrentOptions.ClipboardSeconds = SecureClipboard.ClampSeconds(CurrentOptions.ClipboardSeconds);
                CurrentOptions.GeneratorMinLength = RandomPassword.ClampMinLength(CurrentOptions.GeneratorMinLength);
                CurrentOptions.GeneratorMinPerType = RandomPassword.ClampMinPerType(CurrentOptions.GeneratorMinPerType);
                CurrentOptions.GeneratorSymbols = CurrentOptions.GeneratorSymbols == null
                    ? RandomPassword.DefaultSymbols
                    : RandomPassword.SanitizeSymbols(CurrentOptions.GeneratorSymbols);

                if (CurrentOptions.WindowSize.IsEmpty ||
                    (!CurrentOptions.WindowLocation.HasValue && CurrentOptions.WindowSize == new Size(907, 681)))
                {
                    CurrentOptions.WindowSize = DefaultWindowSize;
                    SaveSettings();
                }
            }
            RandomPassword.Symbols = CurrentOptions.GeneratorSymbols;
            RandomPassword.ExcludeAmbiguousCharacters = CurrentOptions.ExcludeAmbiguousCharacters;
        }
    }
}
