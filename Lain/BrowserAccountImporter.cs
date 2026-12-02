using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Lain {
    internal sealed class BrowserAccountRecord {
        internal string Name;
        internal string Url;
        internal string Username;
        internal string Password;
        internal string Note;
    }

    internal sealed class BrowserAccountImportResult {
        internal int Imported;
        internal int Duplicates;
        internal int Skipped;
        internal LainAccount LastImported;
    }

    internal sealed class BrowserAccountColumnMap {
        internal int Name = -1;
        internal int Url = -1;
        internal int Username = -1;
        internal int Password = -1;
        internal int Note = -1;
        internal int Realm = -1;

        internal BrowserAccountColumnMap Copy()
        {
            return new BrowserAccountColumnMap
            {
                Name = Name,
                Url = Url,
                Username = Username,
                Password = Password,
                Note = Note,
                Realm = Realm
            };
        }
    }

    internal sealed class BrowserAccountCsvDocument : IDisposable {
        internal readonly List<string> Headers = new List<string>();
        internal readonly List<string[]> Rows = new List<string[]>();

        public void Dispose()
        {
            foreach (string[] row in Rows)
            {
                if (row != null) Array.Clear(row, 0, row.Length);
            }
            Rows.Clear();
            Headers.Clear();
        }
    }

    internal enum BrowserAccountPreviewState { Ready, Duplicate, Invalid }

    internal sealed class BrowserAccountPreviewRow
    {
        internal int RowNumber;
        internal string Name;
        internal string Url;
        internal string Username;
        internal BrowserAccountPreviewState State;
    }

    internal sealed class BrowserAccountPreviewResult : IDisposable
    {
        internal const int MaximumPreviewRows = 50;
        internal readonly List<BrowserAccountPreviewRow> Rows = new List<BrowserAccountPreviewRow>();
        internal readonly List<BrowserAccountPreviewRow> DuplicateRows = new List<BrowserAccountPreviewRow>();
        internal readonly List<BrowserAccountPreviewRow> InvalidRows = new List<BrowserAccountPreviewRow>();
        internal int TotalRows;
        internal int ReadyCount;
        internal int DuplicateCount;
        internal int SkippedCount;
        internal string MappingError;

        public void Dispose()
        {
            ClearRows(Rows);
            ClearRows(DuplicateRows);
            ClearRows(InvalidRows);
            Rows.Clear();
            DuplicateRows.Clear();
            InvalidRows.Clear();
            MappingError = null;
        }

        private static void ClearRows(List<BrowserAccountPreviewRow> rows)
        {
            foreach (BrowserAccountPreviewRow row in rows)
            {
                row.Name = string.Empty;
                row.Url = string.Empty;
                row.Username = string.Empty;
            }
        }
    }

    // Imports the CSV format used by Firefox, Chrome and Edge. Browser profile databases are
    // intentionally not read directly: their credentials are protected by browser/OS-specific keys.
    internal static class BrowserAccountImporter {
        const long MaxFileBytes = 20 * 1024 * 1024;
        const int MaxRows = 100000;
        const int MaxColumns = 256;
        const int MaxFieldLength = 1024 * 1024;
        const int MaxCredentialLength = 65536;
        const int MaxUrlLength = 4096;
        const int MaxNameLength = 2048;

        internal static BrowserAccountImportResult Import(string filePath, VaultKey key, IList<LainAccount> accounts)
        {
            if (key == null) throw new ArgumentNullException("key");
            if (accounts == null) throw new ArgumentNullException("accounts");

            int skippedRows;
            List<BrowserAccountRecord> records = ReadCsv(filePath, out skippedRows);
            return ImportRecords(records, skippedRows, key, accounts);
        }

        internal static BrowserAccountImportResult ImportRecords(List<BrowserAccountRecord> records, int skippedRows, VaultKey key, IList<LainAccount> accounts)
        {
            if (records == null) throw new ArgumentNullException("records");
            if (key == null) throw new ArgumentNullException("key");
            if (accounts == null) throw new ArgumentNullException("accounts");

            List<LainAccount> imported = new List<LainAccount>();
            HashSet<string> identities = new HashSet<string>(StringComparer.Ordinal);
            BrowserAccountImportResult result = new BrowserAccountImportResult { Skipped = skippedRows };
            byte[] identityKey = new byte[32];

            try
            {
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(identityKey);

                using (HMACSHA256 identityHmac = new HMACSHA256(identityKey))
                using (VaultKey.Cipher cipher = key.Begin())
                {
                    // Hash existing credentials once so repeated imports do not create duplicate rows.
                    foreach (LainAccount account in accounts)
                    {
                        string url = cipher.Decrypt(account.Link());
                        if (url.Length == 0) continue;

                        identities.Add(Identity(identityHmac, url,
                            cipher.Decrypt(account.Email()),
                            cipher.Decrypt(account.Password())));
                    }

                    foreach (BrowserAccountRecord record in records)
                    {
                        string url = record.Url;
                        string username = record.Username ?? string.Empty;
                        string password = record.Password ?? string.Empty;

                        if (string.IsNullOrWhiteSpace(url) ||
                            (username.Length == 0 && password.Length == 0))
                        {
                            result.Skipped++;
                            continue;
                        }

                        if (!identities.Add(Identity(identityHmac, url, username, password)))
                        {
                            result.Duplicates++;
                            continue;
                        }

                        string name = string.IsNullOrWhiteSpace(record.Name)
                            ? SiteName(url)
                            : record.Name.Trim();

                        LainAccount account = new LainAccount(
                            cipher.Encrypt(name),
                            cipher.Encrypt(username),
                            cipher.Encrypt(password),
                            cipher.Encrypt(url),
                            cipher.Encrypt(record.Note ?? string.Empty));

                        AccountMeta.Write(cipher, account, AccountMeta.NewNow());
                        imported.Add(account);
                    }
                }

                foreach (LainAccount account in imported) accounts.Add(account);
                result.Imported = imported.Count;
                result.LastImported = imported.Count == 0 ? null : imported[imported.Count - 1];
                return result;
            }
            finally
            {
                Array.Clear(identityKey, 0, identityKey.Length);
                ClearRecords(records);
            }
        }

        internal static BrowserAccountCsvDocument ReadCsvDocument(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("A CSV file path is required.", "filePath");

            FileInfo file = new FileInfo(filePath);
            if (!file.Exists) throw new FileNotFoundException("The selected browser export file could not be found.", filePath);
            if (file.Length == 0) throw new InvalidDataException("The selected CSV file is empty.");
            if (file.Length > MaxFileBytes) throw new InvalidDataException("The CSV file exceeds the 20 MB import limit.");

            BrowserAccountCsvDocument document = new BrowserAccountCsvDocument();
            try
            {
                using (StreamReader reader = new StreamReader(file.FullName, new UTF8Encoding(false, true), true, 4096))
                {
                    int lineNumber = 1;
                    List<string> headers = ReadRecord(reader, ref lineNumber);
                    if (headers == null || headers.Count == 0)
                        throw new InvalidDataException("The CSV file does not contain a header row.");

                    document.Headers.AddRange(headers);
                    int rowCount = 0;
                    while (true)
                    {
                        List<string> fields = ReadRecord(reader, ref lineNumber);
                        if (fields == null) break;
                        if (fields.Count == 1 && fields[0].Length == 0) continue;

                        rowCount++;
                        if (rowCount > MaxRows)
                            throw new InvalidDataException("The CSV file contains more than 100,000 rows.");

                        document.Rows.Add(fields.ToArray());
                    }
                }

                return document;
            }
            catch
            {
                document.Dispose();
                throw;
            }
        }

        internal static BrowserAccountColumnMap SuggestColumnMap(IList<string> headers)
        {
            if (headers == null) throw new ArgumentNullException("headers");

            BrowserAccountColumnMap map = new BrowserAccountColumnMap
            {
                Url = FindColumn(headers,
                    "url", "website", "websiteurl", "loginurl", "loginuri", "origin", "originurl", "hostname", "site", "formactionorigin"),
                Username = FindColumn(headers, "username", "user", "email", "emailaddress", "login", "loginusername"),
                Password = FindColumn(headers, "password", "pass"),
                Name = FindColumn(headers, "name", "title", "sitename", "appname"),
                Realm = FindColumn(headers, "httprealm"),
                Note = FindColumn(headers, "note", "notes")
            };

            if (map.Name < 0) map.Name = map.Realm;
            return map;
        }

        internal static string GetColumnMapError(BrowserAccountCsvDocument document, BrowserAccountColumnMap map)
        {
            if (document == null) return "The CSV preview is unavailable.";
            if (map == null) return "Select columns for the import.";
            if (document.Rows.Count == 0) return "The CSV contains no data rows.";

            int columnCount = document.Headers.Count;
            if (!IsMappedColumn(map.Url, columnCount) ||
                (!IsMappedColumn(map.Username, columnCount) && !IsMappedColumn(map.Password, columnCount)) ||
                (map.Username >= 0 && map.Username == map.Url) ||
                (map.Password >= 0 && map.Password == map.Url) ||
                (map.Username >= 0 && map.Password >= 0 && map.Username == map.Password) ||
                !IsOptionalMappedColumn(map.Name, columnCount) ||
                !IsOptionalMappedColumn(map.Note, columnCount) ||
                !IsOptionalMappedColumn(map.Realm, columnCount))
            {
                return "Choose a Website URL column and at least one separate Username or Password column.";
            }

            return null;
        }

        internal static BrowserAccountPreviewResult Preview(
            BrowserAccountCsvDocument document,
            BrowserAccountColumnMap map,
            VaultKey key,
            IList<LainAccount> accounts)
        {
            if (document == null) throw new ArgumentNullException("document");
            if (key == null) throw new ArgumentNullException("key");
            if (accounts == null) throw new ArgumentNullException("accounts");

            BrowserAccountPreviewResult result = new BrowserAccountPreviewResult { TotalRows = document.Rows.Count };
            result.MappingError = GetColumnMapError(document, map);
            if (result.MappingError != null) return result;

            byte[] identityKey = new byte[32];
            HashSet<string> identities = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(identityKey);
                using (HMACSHA256 identityHmac = new HMACSHA256(identityKey))
                using (VaultKey.Cipher cipher = key.Begin())
                {
                    foreach (LainAccount account in accounts)
                    {
                        string url = cipher.Decrypt(account.Link());
                        if (url.Length == 0) continue;
                        identities.Add(Identity(identityHmac, url,
                            cipher.Decrypt(account.Email()), cipher.Decrypt(account.Password())));
                    }

                    for (int i = 0; i < document.Rows.Count; i++)
                    {
                        string[] fields = document.Rows[i];
                        BrowserAccountRecord record = TryCreateRecord(fields, map);
                        BrowserAccountPreviewRow row = new BrowserAccountPreviewRow
                        {
                            RowNumber = i + 2,
                            Name = DisplayPreviewField(Field(fields, map.Name).Trim()),
                            Url = DisplayPreviewField(Field(fields, map.Url).Trim()),
                            Username = DisplayPreviewField(Field(fields, map.Username).Trim()),
                            State = BrowserAccountPreviewState.Invalid
                        };

                        if (record == null)
                        {
                            result.SkippedCount++;
                        }
                        else
                        {
                            row.Name = DisplayPreviewField(string.IsNullOrWhiteSpace(record.Name) ? SiteName(record.Url) : record.Name.Trim());
                            row.Url = DisplayPreviewField(record.Url);
                            row.Username = DisplayPreviewField(record.Username ?? string.Empty);
                            if (identities.Add(Identity(identityHmac, record.Url, record.Username, record.Password)))
                            {
                                row.State = BrowserAccountPreviewState.Ready;
                                result.ReadyCount++;
                            }
                            else
                            {
                                row.State = BrowserAccountPreviewState.Duplicate;
                                result.DuplicateCount++;
                            }

                            ClearRecord(record);
                        }

                        bool keepRow = false;
                        if (result.Rows.Count < BrowserAccountPreviewResult.MaximumPreviewRows)
                        {
                            result.Rows.Add(row);
                            keepRow = true;
                        }

                        if (row.State == BrowserAccountPreviewState.Duplicate &&
                            result.DuplicateRows.Count < BrowserAccountPreviewResult.MaximumPreviewRows)
                        {
                            result.DuplicateRows.Add(row);
                            keepRow = true;
                        }
                        else if (row.State == BrowserAccountPreviewState.Invalid &&
                            result.InvalidRows.Count < BrowserAccountPreviewResult.MaximumPreviewRows)
                        {
                            result.InvalidRows.Add(row);
                            keepRow = true;
                        }

                        if (!keepRow)
                            row.Name = row.Url = row.Username = string.Empty;
                    }
                }

                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
            finally
            {
                identities.Clear();
                Array.Clear(identityKey, 0, identityKey.Length);
            }
        }

        internal static List<BrowserAccountRecord> CreateRecords(BrowserAccountCsvDocument document, BrowserAccountColumnMap map, out int skippedRows)
        {
            if (document == null) throw new ArgumentNullException("document");
            if (map == null) throw new ArgumentNullException("map");

            skippedRows = 0;
            string mappingError = GetColumnMapError(document, map);
            if (mappingError != null) throw new InvalidDataException(mappingError);

            List<BrowserAccountRecord> records = new List<BrowserAccountRecord>();
            try
            {
                foreach (string[] fields in document.Rows)
                {
                    BrowserAccountRecord record = TryCreateRecord(fields, map);
                    if (record == null) skippedRows++;
                    else records.Add(record);
                }
            }
            catch
            {
                ClearRecords(records);
                throw;
            }

            return records;
        }

        static BrowserAccountRecord TryCreateRecord(string[] fields, BrowserAccountColumnMap map)
        {
            int requiredColumn = Math.Max(map.Url, Math.Max(map.Username, map.Password));
            if (fields == null || fields.Length <= requiredColumn) return null;

            string url = Field(fields, map.Url).Trim();
            string username = Field(fields, map.Username);
            string password = Field(fields, map.Password);
            string name = Field(fields, map.Name).Trim();
            string note = Field(fields, map.Note);
            if (name.Length == 0 && map.Realm >= 0)
                name = Field(fields, map.Realm).Trim();

            if (url.Length == 0 || url.Length > MaxUrlLength ||
                name.Length > MaxNameLength ||
                username.Length > MaxCredentialLength || password.Length > MaxCredentialLength ||
                note.Length > MaxCredentialLength ||
                (username.Length == 0 && password.Length == 0))
            {
                return null;
            }

            return new BrowserAccountRecord { Name = name, Url = url, Username = username, Password = password, Note = note };
        }

        private static bool IsMappedColumn(int index, int count) { return index >= 0 && index < count; }
        private static bool IsOptionalMappedColumn(int index, int count) { return index == -1 || IsMappedColumn(index, count); }

        internal static List<BrowserAccountRecord> ReadCsv(string filePath, out int skippedRows)
        {
            using (BrowserAccountCsvDocument document = ReadCsvDocument(filePath))
                return CreateRecords(document, SuggestColumnMap(document.Headers), out skippedRows);
        }

        static List<string> ReadRecord(TextReader reader, ref int lineNumber)
        {
            int recordLine = lineNumber;
            List<string> fields = new List<string>();
            StringBuilder field = new StringBuilder();
            bool quoted = false;
            bool afterQuote = false;
            bool sawCharacter = false;

            while (true)
            {
                int value = reader.Read();
                if (value < 0)
                {
                    if (quoted) throw new InvalidDataException("The CSV contains an unterminated quoted field near line " + recordLine + ".");
                    if (!sawCharacter && fields.Count == 0 && field.Length == 0) return null;
                    fields.Add(field.ToString());
                    return fields;
                }

                char ch = (char)value;
                sawCharacter = true;

                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (reader.Peek() == '"')
                        {
                            reader.Read();
                            field.Append('"');
                        }
                        else
                        {
                            quoted = false;
                            afterQuote = true;
                        }
                    }
                    else
                    {
                        field.Append(ch);
                        if (ch == '\r')
                        {
                            if (reader.Peek() == '\n') field.Append((char)reader.Read());
                            lineNumber++;
                        }
                        else if (ch == '\n') lineNumber++;
                    }
                }
                else if (ch == ',')
                {
                    AddField(fields, field);
                    afterQuote = false;
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && reader.Peek() == '\n') reader.Read();
                    lineNumber++;
                    AddField(fields, field);
                    return fields;
                }
                else if (afterQuote)
                {
                    if (ch != ' ' && ch != '\t')
                        throw new InvalidDataException("The CSV contains unexpected text after a quoted field near line " + recordLine + ".");
                }
                else if (ch == '"')
                {
                    if (field.Length != 0)
                        throw new InvalidDataException("The CSV contains an unexpected quote near line " + recordLine + ".");
                    quoted = true;
                }
                else
                {
                    field.Append(ch);
                }

                if (field.Length > MaxFieldLength)
                    throw new InvalidDataException("A CSV field exceeds the 1 MB import limit near line " + recordLine + ".");
                if (fields.Count >= MaxColumns)
                    throw new InvalidDataException("The CSV contains more than 256 columns near line " + recordLine + ".");
            }
        }

        static void ClearRecords(List<BrowserAccountRecord> records)
        {
            // Browser CSV exports contain plaintext secrets; drop all references immediately after use.
            foreach (BrowserAccountRecord record in records) ClearRecord(record);
            records.Clear();
        }

        static void ClearRecord(BrowserAccountRecord record)
        {
            if (record == null) return;
            record.Name = string.Empty;
            record.Url = string.Empty;
            record.Username = string.Empty;
            record.Password = string.Empty;
            record.Note = string.Empty;
        }

        static void AddField(List<string> fields, StringBuilder field)
        {
            if (fields.Count >= MaxColumns)
                throw new InvalidDataException("The CSV contains more than 256 columns.");
            fields.Add(field.ToString());
            field.Length = 0;
        }

        static int FindColumn(IList<string> headers, params string[] aliases)
        {
            HashSet<string> accepted = new HashSet<string>(aliases, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Count; i++)
            {
                string normalized = NormalizeHeader(headers[i]);
                if (accepted.Contains(normalized)) return i;
            }
            return -1;
        }

        static string NormalizeHeader(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            StringBuilder normalized = new StringBuilder(value.Length);
            foreach (char ch in value.Trim())
            {
                if (char.IsLetterOrDigit(ch)) normalized.Append(char.ToLowerInvariant(ch));
            }
            return normalized.ToString();
        }

        static string Field(IList<string> fields, int index)
        {
            return index < 0 || index >= fields.Count ? string.Empty : fields[index] ?? string.Empty;
        }

        static string Field(string[] fields, int index)
        {
            return fields == null || index < 0 || index >= fields.Length ? string.Empty : fields[index] ?? string.Empty;
        }

        static string DisplayPreviewField(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            const int maximumLength = 180;
            return value.Length <= maximumLength ? value : value.Substring(0, maximumLength - 1) + "\u2026";
        }

        static string SiteName(string url)
        {
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.Host;
            return url;
        }

        static string Identity(HMACSHA256 hmac, string url, string username, string password)
        {
            string normalizedUrl = url ?? string.Empty;
            Uri uri;
            if (Uri.TryCreate(normalizedUrl, UriKind.Absolute, out uri))
            {
                UriBuilder builder = new UriBuilder(uri) { Fragment = string.Empty };
                normalizedUrl = builder.Uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.UriEscaped);
            }

            byte[] urlBytes = Encoding.UTF8.GetBytes(normalizedUrl);
            byte[] usernameBytes = Encoding.UTF8.GetBytes(username ?? string.Empty);
            byte[] passwordBytes = Encoding.UTF8.GetBytes(password ?? string.Empty);
            byte[] payload = null;
            byte[] hash = null;

            try
            {
                using (MemoryStream stream = new MemoryStream())
                using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(urlBytes.Length);
                    writer.Write(urlBytes);
                    writer.Write(usernameBytes.Length);
                    writer.Write(usernameBytes);
                    writer.Write(passwordBytes.Length);
                    writer.Write(passwordBytes);
                    writer.Flush();
                    payload = stream.ToArray();
                }

                hash = hmac.ComputeHash(payload);
                return Convert.ToBase64String(hash);
            }
            finally
            {
                Array.Clear(urlBytes, 0, urlBytes.Length);
                Array.Clear(usernameBytes, 0, usernameBytes.Length);
                Array.Clear(passwordBytes, 0, passwordBytes.Length);
                if (payload != null) Array.Clear(payload, 0, payload.Length);
                if (hash != null) Array.Clear(hash, 0, hash.Length);
            }
        }
    }
}
