using System;

namespace Lain {
    internal static class ExternalLinkPolicy {
        const int MaximumUrlLength = 2048;

        // Account links are untrusted vault data, including values imported from browser CSV files.
        // Missing schemes default to HTTPS; arbitrary protocol handlers are never launched.
        internal static bool TryNormalize(string value, out Uri uri)
        {
            uri = null;
            if (string.IsNullOrWhiteSpace(value)) return false;

            value = value.Trim();
            if (value.Length > MaximumUrlLength || value.StartsWith("//", StringComparison.Ordinal)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]) || value[i] == '\\') return false;
            }

            Uri candidate;
            if (!Uri.TryCreate(value, UriKind.Absolute, out candidate) || !IsHttp(candidate))
            {
                // A scheme delimiter that is not HTTP(S) is always rejected. Plain host/path values
                // (including host:port) are instead parsed after adding HTTPS.
                if (value.IndexOf("://", StringComparison.Ordinal) >= 0) return false;
                if (!Uri.TryCreate("https://" + value, UriKind.Absolute, out candidate)) return false;
            }

            if (!IsHttp(candidate) || string.IsNullOrEmpty(candidate.Host) || candidate.UserInfo.Length != 0)
                return false;
            if (Uri.CheckHostName(candidate.Host) == UriHostNameType.Unknown) return false;

            uri = candidate;
            return true;
        }

        static bool IsHttp(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri &&
                (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
        }
    }
}
