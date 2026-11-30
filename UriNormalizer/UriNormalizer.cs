// ------------------------------------------------------------------------------
// © SDK GmbH 
// ------------------------------------------------------------------------------

using System;
using System.Text;

public sealed class UriParser
{
    public bool HasScheme { get; }
    public bool HasAuthority { get; }
    public bool HasUserinfo { get; }
    public bool HasPort { get; }
    public bool HasQuery { get; }
    public bool HasFragment { get; }

    public string Scheme { get; }
    public string Authority { get; }
    public string Userinfo { get; }
    public string Host { get; }
    public string Port { get; }
    public string Path { get; }
    public string Query { get; }
    public string Fragment { get; }

    public UriParser(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);

        int unprocessedStart = 0;
        int unprocessedEnd = uri.Length;

        Fragment = ExtractSubstringUsingDeli(uri, ref unprocessedEnd, '#', out bool hasFragment);
        HasFragment = hasFragment;

        Query = ExtractSubstringUsingDeli(uri, ref unprocessedEnd, '?', out bool hasQuery);
        HasQuery = hasQuery;

        Scheme = ExtractScheme(uri, ref unprocessedStart, unprocessedEnd, out bool hasScheme);
        HasScheme = hasScheme;

        Authority = ExtractAuthority(uri, ref unprocessedStart, unprocessedEnd, out bool hasAuthority);
        HasAuthority = hasAuthority;

        int authStart = 0;

        Userinfo = ExtractUserInfo(Authority, HasAuthority, ref authStart, out bool hasUserinfo);
        HasUserinfo = hasUserinfo;

        Host = ExtractHost(Authority, HasAuthority, ref authStart);

        Port = ExtractPort(Authority, HasAuthority, authStart, out bool hasPort);
        HasPort = hasPort;

        Path = uri.Substring(unprocessedStart, unprocessedEnd - unprocessedStart);
    }

    private static string ExtractAuthority(string uri, ref int unprocessedStart, int unprocessedEnd, out bool hasAuthority)
    {
        hasAuthority = unprocessedStart + 1 < unprocessedEnd && uri[unprocessedStart] == '/' && uri[unprocessedStart + 1] == '/';

        if (!hasAuthority)
            return string.Empty;

        unprocessedStart += 2;
        int slashIdx = uri.IndexOf('/', unprocessedStart, unprocessedEnd - unprocessedStart);
        int authEnd = slashIdx >= 0 ? slashIdx : unprocessedEnd;
        string authority = uri.Substring(unprocessedStart, authEnd - unprocessedStart);
        unprocessedStart = authEnd;

        return authority;
    }

    private static string ExtractUserInfo(string authority, bool hasAuthority, ref int authStart, out bool hasUserInfo)
    {
        string userinfo = string.Empty;
        hasUserInfo = false;

        if (!hasAuthority)
            return userinfo;

        int atIdx = authority.LastIndexOf('@');
        if (atIdx >= 0)
        {
            hasUserInfo = true;
            authStart = atIdx + 1;
            userinfo = authority.Substring(0, atIdx);
        }

        return userinfo;
    }

    private static string ExtractHost(string authority, bool hasAuthority, ref int authStart)
    {
        string host = string.Empty;

        if (!hasAuthority)
            return host;

        int colonIdx = FindPortColon(authority, authStart);
        if (colonIdx >= 0)
        {
            // Percent-decode unreserved chars BEFORE lowercasing host (e.g. %45 -> E -> e)
            host = authority.Substring(authStart, colonIdx - authStart);
            authStart = colonIdx;
        }
        else
        {
            host = authority.Substring(authStart);
            authStart = authority.Length;
        }

        return host;
    }

    private static string ExtractPort(string authority, bool hasAuthority, int authStart, out bool hasPort)
    {
        if (!hasAuthority || authStart >= authority.Length)
        {
            hasPort = false;
            return string.Empty;
        }

        hasPort = true;
        return authority.Substring(authStart + 1); // Skip ':'
    }

    /// <summary> Finds the : that separates the host from the port </summary>
    private static int FindPortColon(string authority, int hostStart)
    {
        int len = authority.Length;
        if (hostStart < len && authority[hostStart] == '[') // IPv6 / IP-literal
        {
            int closeBracket = authority.IndexOf(']', hostStart);
            if (closeBracket < 0)
            {
                return -1;
            }
            int next = closeBracket + 1;
            return next < len && authority[next] == ':' ? next : -1;
        }
        return authority.IndexOf(':', hostStart);
    }

    /// <summary> Cut the string in 2 halves at the first 'deli'. The second halve is marked as processed, so unprocessedEnd will be updated to the index of 'deli'
    /// The second half will be extracted as the substring.
    /// </summary>
    private static string ExtractSubstringUsingDeli(string s, ref int unprocessedEnd, char deli, out bool hasSubstring)
    {
        int substringStartIndex = s.IndexOf(deli, 0, unprocessedEnd);
        hasSubstring = substringStartIndex >= 0;
        string substring = hasSubstring
            ? s.Substring(substringStartIndex + 1, unprocessedEnd - substringStartIndex - 1)
            : string.Empty;
        if (hasSubstring)
        {
            unprocessedEnd = substringStartIndex;
        }

        return substring;
    }

    /// <summary> Scheme is the part before the first ':'. If we reach '/' before ':', then no scheme exists in the given uri </summary>
    private static string ExtractScheme(string uri, ref int unprocessedStart, int unprocessedEnd, out bool hasScheme)
    {
        string scheme = string.Empty;
        hasScheme = false;

        for (int i = 0; i < unprocessedEnd; i++)
        {
            char c = uri[i];
            if (c == '/')
                break;

            if (c == ':')
            {
                if (i > 0)
                {
                    hasScheme = true;
                    scheme = uri.Substring(unprocessedStart, i);
                    unprocessedStart = i + 1;
                }
                break;
            }
        }

        return scheme;
    }

}

/// <summary>
/// Pure URI normalizer implementing RFC 3986 Sections 6.2.2 and 6.2.3
/// (including Section 5.2.4 dot-segment removal).
/// </summary>
public static class UriNormalizer
{
    private const string HexDigits = "0123456789ABCDEF";

    public static string Normalize(string uri)
    {
        var parsed = new UriParser(uri);

        string scheme = parsed.HasScheme
            ? NormalizeAsciiLower(parsed.Scheme)
            : parsed.Scheme;

        string userinfo = parsed.HasUserinfo
            ? NormalizePercentEncoding(parsed.Userinfo, false)
            : parsed.Userinfo;

        string host = NormalizePercentEncoding(parsed.Host, true);

        // 6.2.3: drop empty or scheme-default port (requires normalized scheme)
        bool hasPort = parsed.HasPort && !IsEmptyOrDefaultPort(scheme, parsed.Port);

        // 6.2.3: empty authority default for "file" when userinfo and port are absent
        if (parsed.HasScheme && string.Equals(scheme, "file") && !parsed.HasUserinfo && !hasPort && string.Equals(host, "localhost"))
            host = string.Empty;

        // Normalize path: percent-encoding (6.2.2.2) BEFORE dot-segments (6.2.2.3 / 5.2.4)
        string path = parsed.Path;
        if (parsed.HasScheme && scheme == "mailto" && !parsed.HasAuthority)
        {
            path = NormalizeMailtoPath(path); // 6.2.3
        }
        else
        {
            path = NormalizePercentEncoding(path, false);
            path = RemoveDotSegments(path, parsed.HasAuthority);
        }

        // 6.2.3: empty path with authority normalizes to "/"
        if (parsed.HasAuthority && path.Length == 0)
            path = "/";

        // 6.2.3: normalize query and fragment, but keep empty '?' and '#' delimiters
        string query = parsed.HasQuery
            ? NormalizePercentEncoding(parsed.Query, false)
            : parsed.Query;

        string fragment = parsed.HasFragment
            ? NormalizePercentEncoding(parsed.Fragment, false)
            : parsed.Fragment;

        return ReassembleNormalizedUri(uri, parsed, scheme, userinfo, host, hasPort, path, query, fragment);

        static string ReassembleNormalizedUri(string uri, UriParser parsed, string scheme, string userinfo, string host, bool hasPort, string path, string query, string fragment)
        {
            var output = new StringBuilder(uri.Length);
            if (parsed.HasScheme)
                output.Append(scheme).Append(':');

            if (parsed.HasAuthority)
            {
                output.Append("//");
                if (parsed.HasUserinfo)
                    output.Append(userinfo).Append('@');

                output.Append(host);
                if (hasPort)
                    output.Append(':').Append(parsed.Port);
            }
            output.Append(path);
            if (parsed.HasQuery)
                output.Append('?').Append(query);

            if (parsed.HasFragment)
                output.Append('#').Append(fragment);

            return output.ToString();
        }
    }

    /// <summary> 6.2.2.1 & 6.2.2.2: Decode unreserved %XX, uppercase reserved %XX. Optionally lowercase ASCII (including the decoded %XX) </summary>
    private static string NormalizePercentEncoding(string s, bool lowercaseAscii)
    {
        StringBuilder? sb = null;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            bool isPercentEncoding = c == '%' && i + 2 < s.Length;
            if (isPercentEncoding)
            {
                int hi = Utility.HexValue(s[i + 1]);
                int lo = Utility.HexValue(s[i + 2]);
                if (hi >= 0 && lo >= 0)
                {
                    int b = (hi << 4) | lo;
                    if (Utility.IsUnreserved(b))
                    {
                        DecodeLowercaseUnreserved(s, lowercaseAscii, ref sb, i, b);
                    }
                    else
                    {
                        UppercaseReserved(s, ref sb, i, hi, lo);
                    }

                    i += 2;
                    continue;
                }
            }

            bool shouldLowercaseAscii = lowercaseAscii && c >= 'A' && c <= 'Z';
            if (shouldLowercaseAscii)
            {
                if (sb == null)
                {
                    sb = new StringBuilder(s.Length);
                    sb.Append(s, 0, i);
                }
                sb.Append((char)(c + 32));
            }
            else if (sb != null)
            {
                sb.Append(c);
            }
        }

        return sb == null ? s : sb.ToString();

        static void UppercaseReserved(string s, ref StringBuilder? sb, int i, int hi, int lo)
        {
            char upperHi = HexDigits[hi];
            char upperLo = HexDigits[lo];
            if (sb != null || upperHi != s[i + 1] || upperLo != s[i + 2])
            {
                if (sb == null)
                {
                    sb = new StringBuilder(s.Length);
                    sb.Append(s, 0, i);
                }
                sb.Append('%').Append(upperHi).Append(upperLo);
            }
        }

        static void DecodeLowercaseUnreserved(string s, bool lowercaseAscii, ref StringBuilder? sb, int i, int b)
        {
            if (sb == null)
            {
                sb = new StringBuilder(s.Length);
                sb.Append(s, 0, i);
            }
            char decoded = (char)b;
            if (lowercaseAscii && decoded >= 'A' && decoded <= 'Z')
                decoded = (char)(decoded + 32);

            sb.Append(decoded);
        }
    }

    /// <summary>  Resolves . (current directory) and .. (parent directory) segments in a path
    ///     /a/b/c/./../../g → /a/g
    /// using the official RFC 3986 §5.2.4 algorithm
    /// </summary>
    private static string RemoveDotSegments(string path, bool hasAuthority)
    {
        if (path.IndexOf('.') < 0)
        {
            return path;
        }

        int len = path.Length;
        var output = new StringBuilder(len);
        int i = 0;

        while (i < len)
        {
            if (Utility.StartsWithAt(path, i, "../"))                          // 2A
            {
                i += 3;
            }
            else if (Utility.StartsWithAt(path, i, "./"))                      // 2A
            {
                i += 2;
            }
            else if (Utility.StartsWithAt(path, i, "/./")                      // 2B
                  && (hasAuthority || output.Length > 0 || !Utility.StartsWithAt(path, i, "/.//")))
            {
                i += 2;
            }
            else if (i + 2 == len && Utility.StartsWithAt(path, i, "/."))      // 2B
            {
                output.Append('/');
                break;
            }
            else if (Utility.StartsWithAt(path, i, "/../")                     // 2C
                  && (hasAuthority || Utility.LastSlashIndex(output) > 0 || !Utility.StartsWithAt(path, i, "/..//")))
            {
                int lastSlash = Utility.LastSlashIndex(output);
                output.Length = lastSlash >= 0 ? lastSlash : 0;
                i += 3;
            }
            else if (i + 3 == len && Utility.StartsWithAt(path, i, "/.."))     // 2C
            {
                int lastSlash = Utility.LastSlashIndex(output);
                output.Length = lastSlash >= 0 ? lastSlash : 0;
                output.Append('/');
                break;
            }
            else if ((i + 1 == len && path[i] == '.')                  // 2D
                  || (i + 2 == len && Utility.StartsWithAt(path, i, "..")))
            {
                break;
            }
            else                                                       // 2E
            {
                int start = i;
                if (path[i] == '/')
                {
                    i++;
                }
                int nextSlash = path.IndexOf('/', i);
                int segmentEnd = nextSlash < 0 ? len : nextSlash;
                output.Append(path, start, segmentEnd - start);
                i = segmentEnd;
            }
        }

        return output.ToString();
    }

    /// <summary> Handles the special mailto: rule. In mailto:Joe@Example.COM, the part before @ (Joe) is case-sensitive,
    /// while the domain after @ (Example.COM) is case-insensitive.
    /// </summary>
    private static string NormalizeMailtoPath(string path)
    {
        int atIdx = path.LastIndexOf('@');
        if (atIdx < 0)
            return NormalizePercentEncoding(path, false);

        return NormalizePercentEncoding(path.Substring(0, atIdx), false)
             + '@'
             + NormalizePercentEncoding(path.Substring(atIdx + 1), true);
    }

    /// <summary> Decides whether a port should be removed during normalization. Following Section 6.2.3 (Scheme-Based Normalization) </summary>
    private static bool IsEmptyOrDefaultPort(string scheme, string port)
    {
        if (port.Length == 0)
        {
            return true;
        }

        string defaultPort = Utility.DefaultPort(scheme);
        if (defaultPort.Length == 0)
        {
            return false;
        }

        int start = 0;
        int len = port.Length;
        while (start < len - 1 && port[start] == '0') // e.g. :080 -> 80
        {
            start++;
        }

        return (len - start) == defaultPort.Length
            && string.CompareOrdinal(port, start, defaultPort, 0, defaultPort.Length) == 0;
    }

    /// <summary> Converts only ASCII uppercase letters ('A'–'Z') to lowercase ('a'–'z') </summary>
    public static string NormalizeAsciiLower(string s)
    {
        int len = s.Length;
        StringBuilder? sb = null;
        for (int i = 0; i < len; i++)
        {
            char c = s[i];
            if (c >= 'A' && c <= 'Z')
            {
                if (sb == null)
                {
                    sb = new StringBuilder(len);
                    sb.Append(s, 0, i);
                }
                sb.Append((char)(c + 32));
            }
            else if (sb != null)
            {
                sb.Append(c);
            }
        }
        return sb == null ? s : sb.ToString();
    }
}


/// <summary> Helper for UriNormalizer. None of these methods modify any strings. </summary>
public static class Utility
{
    /// <summary> Converts a single hexadecimal character ('0'–'9', 'A'–'F', 'a'–'f') into its numeric value (0–15).
    /// Returns -1 if c is not a valid hex digit.</summary> 
    public static int HexValue(char c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        return -1;
    }

    /// <summary> Checks whether a byte value is an unreserved character in RFC 3986: A-Z, a-z, 0-9, -, ., _, or ~ </summary>
    public static bool IsUnreserved(int b)
    {
        return (b >= 'A' && b <= 'Z')
            || (b >= 'a' && b <= 'z')
            || (b >= '0' && b <= '9')
            || b == '-' || b == '.' || b == '_' || b == '~';
    }

    /// <summary> Checks if s contains prefix starting at position index, using raw character-by-character comparison (CompareOrdinal) </summary>
    public static bool StartsWithAt(string s, int index, string prefix)
    {
        return index + prefix.Length <= s.Length
            && string.CompareOrdinal(s, index, prefix, 0, prefix.Length) == 0;
    }

    /// <summary> Walks backwards from the end of a StringBuilder to find the index of the last '/' (or -1 if there isn't one) </summary>
    public static int LastSlashIndex(StringBuilder sb)
    {
        for (int i = sb.Length - 1; i >= 0; i--)
        {
            if (sb[i] == '/')
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary> Maps known schemes to their standard port strings: http/ws → "80", https/wss → "443", ftp → "21". Everything else returns "" </summary>
    public static string DefaultPort(string scheme)
    {
        switch (scheme)
        {
            case "http":
            case "ws":
                return "80";
            case "https":
            case "wss":
                return "443";
            case "ftp":
                return "21";
            default:
                return string.Empty;
        }
    }
}
