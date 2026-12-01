using System;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace Lain {
    // Strict, signed metadata for a single Windows release executable.
    // The release URL is derived locally; the manifest cannot supply an arbitrary URL or path.
    internal sealed class UpdateManifest {
        const string Header = "LAIN-UPDATE-MANIFEST-V1";
        const int MaximumManifestLength = 4096;
        const long MaximumAssetSize = 256L * 1024L * 1024L;

        // Public half of the Lain release-signing key. The matching private key must never be committed.
        const string PublicKeyXml = "<RSAKeyValue><Modulus>pQl+kdW/lp6khHHCHcF+59C7h6cEpHe1cbGp9RBEFgvACugxQ8SlF+xHZx7KXGgSQEYGM0lZ2+UdVPjLUsJh4+uX+JMSTNLFHiGZOp+uZD/eS2bSKWAaJFa3XN61H04RqbZsg7Nk/BdMU+86cPmuav8xLPEb20fWfrmotaPiwfpQMVwn4XJkrdi+02rwTeifQrOO25BEV3OVdNWqIXhH1ubFIgXYu4wE4ZW8Nlxkn6UADioMjZdenW7I9xSexV+9IdlCZlj6/kfDK8cDvilHnIEclp+hJNVdbsSnDoPcuMTOF6GxO9BNhAPH1jZPftg4AZ2bb4YsbbwQtbQh/QPptldemMFc3f8w1K2M+UVFOlK0HIHCi7HimAJiKlm00qug0qPVQ+XOW2h4aIZ74cnyDN1zAKOD+0ZyOODpxY+MevRC8hkLJDNJ4vWQYUe1ifmgRDSsqBiuZC/WUk87i21D+zD2Sj/B/fuAUNNRI7euOzluCJT4QiIiKlN+KXhVvJ3H</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        internal Version Version { get; private set; }
        internal string VersionText { get; private set; }
        internal string AssetName { get; private set; }
        internal Uri DownloadUri { get; private set; }
        readonly byte[] _sha256;

        UpdateManifest(Version version, string versionText, string assetName, byte[] sha256)
        {
            Version = version;
            VersionText = versionText;
            AssetName = assetName;
            _sha256 = sha256;
            DownloadUri = new Uri("https://github.com/hellzerg/lain/releases/download/" +
                Uri.EscapeDataString(versionText) + "/" + Uri.EscapeDataString(assetName), UriKind.Absolute);
        }

        internal static UpdateManifest ParseAndVerify(string text)
        {
            return ParseAndVerify(text, PublicKeyXml);
        }

        // publicKeyXml is injectable only so the dependency-free regression harness can use an ephemeral key.
        internal static UpdateManifest ParseAndVerify(string text, string publicKeyXml)
        {
            if (string.IsNullOrEmpty(text)) throw new InvalidDataException("The update manifest is empty.");
            if (text.Length > MaximumManifestLength) throw new InvalidDataException("The update manifest is too large.");
            if (string.IsNullOrEmpty(publicKeyXml)) throw new ArgumentNullException("publicKeyXml");

            if (text[0] == '\uFEFF') text = text.Substring(1);
            string normalized = text.Replace("\r\n", "\n");
            if (normalized.IndexOf('\r') >= 0) throw new InvalidDataException("The update manifest has invalid line endings.");

            string[] lines = normalized.Split('\n');
            if (lines.Length == 6 && lines[5].Length == 0) Array.Resize(ref lines, 5);
            if (lines.Length != 5 || !string.Equals(lines[0], Header, StringComparison.Ordinal))
                throw new InvalidDataException("The update manifest format is not supported.");

            string versionText = ReadValue(lines[1], "version=");
            string assetName = ReadValue(lines[2], "asset=");
            string hashText = ReadValue(lines[3], "sha256=").ToLowerInvariant();
            string signatureText = ReadValue(lines[4], "signature=");

            if (!IsVersionText(versionText)) throw new InvalidDataException("The update manifest contains an invalid version.");
            Version version;
            if (!Version.TryParse(versionText, out version) || version.Build != -1 || version.Revision != -1 ||
                !string.Equals(version.ToString(2), versionText, StringComparison.Ordinal))
                throw new InvalidDataException("The update manifest contains an invalid version.");

            string expectedAssetName = "Lain-" + versionText + ".exe";
            if (!string.Equals(assetName, expectedAssetName, StringComparison.Ordinal))
                throw new InvalidDataException("The update manifest contains an unexpected release asset name.");

            byte[] expectedHash = ParseSha256(hashText);
            byte[] signature;
            try
            {
                if (signatureText.Length == 0 || ContainsWhitespace(signatureText))
                    throw new FormatException("The signature is empty or contains whitespace.");
                signature = Convert.FromBase64String(signatureText);
            }
            catch (FormatException ex)
            {
                Array.Clear(expectedHash, 0, expectedHash.Length);
                throw new InvalidDataException("The update manifest signature is malformed.", ex);
            }

            byte[] payload = Encoding.ASCII.GetBytes(CreateSignedPayload(versionText, assetName, hashText));
            bool valid;
            try
            {
                using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(3072))
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(publicKeyXml);
                    if (rsa.KeySize != 3072 || signature.Length != 384)
                        throw new InvalidDataException("The update manifest signature uses an unsupported key size.");

                    string oid = CryptoConfig.MapNameToOID("SHA256");
                    if (string.IsNullOrEmpty(oid)) throw new CryptographicException("SHA-256 is unavailable.");
                    valid = rsa.VerifyData(payload, oid, signature);
                }
            }
            catch (CryptographicException ex)
            {
                Array.Clear(expectedHash, 0, expectedHash.Length);
                throw new SecurityException("The update manifest signature could not be verified.", ex);
            }
            finally
            {
                Array.Clear(payload, 0, payload.Length);
                Array.Clear(signature, 0, signature.Length);
            }

            if (!valid)
            {
                Array.Clear(expectedHash, 0, expectedHash.Length);
                throw new SecurityException("The update manifest signature is invalid. The update was rejected.");
            }

            return new UpdateManifest(version, versionText, assetName, expectedHash);
        }

        internal bool VerifyDownloadedFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;

            FileInfo info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumAssetSize) return false;

            byte[] actual;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
            {
                actual = sha.ComputeHash(stream);
            }

            try { return FixedTimeEquals(_sha256, actual); }
            finally { Array.Clear(actual, 0, actual.Length); }
        }

        internal static string CreateSignedPayload(string versionText, string assetName, string sha256Hex)
        {
            return Header + "\nversion=" + versionText + "\nasset=" + assetName + "\nsha256=" + sha256Hex.ToLowerInvariant() + "\n";
        }

        static string ReadValue(string line, string prefix)
        {
            if (line == null || !line.StartsWith(prefix, StringComparison.Ordinal) || line.Length == prefix.Length)
                throw new InvalidDataException("The update manifest is missing a required field: " + prefix.TrimEnd('=') + ".");
            return line.Substring(prefix.Length);
        }

        static bool IsVersionText(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            int dots = 0;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '.') dots++;
                else if (c < '0' || c > '9') return false;
            }
            return dots == 1 && value[0] != '.' && value[value.Length - 1] != '.';
        }

        static byte[] ParseSha256(string value)
        {
            if (value == null || value.Length != 64) throw new InvalidDataException("The update manifest SHA-256 value is invalid.");
            byte[] result = new byte[32];
            for (int i = 0; i < result.Length; i++)
            {
                int high = HexValue(value[i * 2]);
                int low = HexValue(value[i * 2 + 1]);
                if (high < 0 || low < 0) throw new InvalidDataException("The update manifest SHA-256 value is invalid.");
                result[i] = (byte)((high << 4) | low);
            }
            return result;
        }

        static int HexValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        static bool ContainsWhitespace(string value)
        {
            for (int i = 0; i < value.Length; i++) if (char.IsWhiteSpace(value[i])) return true;
            return false;
        }

        static bool FixedTimeEquals(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length) return false;
            int difference = 0;
            for (int i = 0; i < left.Length; i++) difference |= left[i] ^ right[i];
            return difference == 0;
        }
    }
}
