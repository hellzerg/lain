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

            int invalidRows;
            List<BrowserAccountRecord> records = ReadCsv(filePath, out invalidRows);
            List<LainAccount> imported = new List<LainAccount>();
            HashSet<string> identities = new HashSet<string>(StringComparer.Ordinal);
            BrowserAccountImportResult result = new BrowserAccountImportResult { Skipped = invalidRows };
            byte[] identityKey = new byte[32];

            try
            {
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(identityKey);

                using (VaultKey.Cipher cipher = key.Begin())
                {
                    // Hash the existing credentials once so repeated imports do not create duplicate rows.
                    foreach (LainAccount account in accounts)
                    {
                        string url = cipher.Decrypt(account.Link());
                        if (url.Length == 0) continue;

                        identities.Add(Identity(identityKey, url,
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

                        if (!identities.Add(Identity(identityKey, url, username, password)))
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

        internal static List<BrowserAccountRecord> ReadCsv(string filePath, out int skippedRows)
        {
            skippedRows = 0;
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("A CSV file path is required.", "filePath");

            FileInfo file = new FileInfo(filePath);
            if (!file.Exists) throw new FileNotFoundException("The selected browser export file could not be found.", filePath);
            if (file.Length == 0) throw new InvalidDataException("The selected CSV file is empty.");
            if (file.Length > MaxFileBytes) throw new InvalidDataException("The CSV file exceeds the 20 MB import limit.");

            List<BrowserAccountRecord> records = new List<BrowserAccountRecord>();
            try
            {
                using (StreamReader reader = new StreamReader(file.FullName, new UTF8Encoding(false, true), true, 4096))
                {
                    int lineNumber = 1;
                    List<string> headers = ReadRecord(reader, ref lineNumber);
                    if (headers == null) throw new InvalidDataException("The CSV file does not contain a header row.");

                    int urlColumn = FindColumn(headers,
                        "url", "website", "websiteurl", "loginurl", "loginuri", "origin", "originurl", "hostname", "site", "formactionorigin");
                    int usernameColumn = FindColumn(headers, "username", "user", "email", "emailaddress", "login", "loginusername");
                    int passwordColumn = FindColumn(headers, "password", "pass");
                    int nameColumn = FindColumn(headers, "name", "title", "sitename", "appname");
                    int realmColumn = FindColumn(headers, "httprealm");
                    int noteColumn = FindColumn(headers, "note", "notes");

                    if (urlColumn < 0 || (usernameColumn < 0 && passwordColumn < 0))
                    {
                        throw new InvalidDataException(
                            "The CSV columns are not recognized. The file must contain a URL column and a username or password column.");
                    }

                    int requiredColumn = Math.Max(urlColumn, Math.Max(usernameColumn, passwordColumn));
                    int rowCount = 0;
                    while (true)
                    {
                        List<string> fields = ReadRecord(reader, ref lineNumber);
                        if (fields == null) break;
                        if (fields.Count == 1 && fields[0].Length == 0) continue;

                        rowCount++;
                        if (rowCount > MaxRows)
                            throw new InvalidDataException("The CSV file contains more than 100,000 rows.");

                        if (fields.Count <= requiredColumn)
                        {
                            skippedRows++;
                            continue;
                        }

                        string url = Field(fields, urlColumn).Trim();
                        string username = Field(fields, usernameColumn);
                        string password = Field(fields, passwordColumn);
                        string name = Field(fields, nameColumn).Trim();
                        string note = Field(fields, noteColumn);

                        // Firefox exports include httpRealm and formActionOrigin in addition to url.
                        if (name.Length == 0 && realmColumn >= 0)
                            name = Field(fields, realmColumn).Trim();

                        if (url.Length == 0 || url.Length > MaxUrlLength ||
                            name.Length > MaxNameLength ||
                            username.Length > MaxCredentialLength || password.Length > MaxCredentialLength ||
                            note.Length > MaxCredentialLength ||
                            (username.Length == 0 && password.Length == 0))
                        {
                            skippedRows++;
                            continue;
                        }

                        records.Add(new BrowserAccountRecord
                        {
                            Name = name,
                            Url = url,
                            Username = username,
                            Password = password,
                            Note = note
                        });
                    }
                }
            }
            catch
            {
                ClearRecords(records);
                throw;
            }

            return records;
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
            foreach (BrowserAccountRecord record in records)
            {
                record.Name = string.Empty;
                record.Url = string.Empty;
                record.Username = string.Empty;
                record.Password = string.Empty;
                record.Note = string.Empty;
            }
            records.Clear();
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

        static string SiteName(string url)
        {
            Uri uri;
            if (Uri.TryCreate(url, UriKind.Absolute, out uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.Host;
            return url;
        }

        static string Identity(byte[] key, string url, string username, string password)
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

                using (HMACSHA256 hmac = new HMACSHA256(key)) hash = hmac.ComputeHash(payload);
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
