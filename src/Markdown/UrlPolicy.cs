using System.Globalization;
using System.Text;

namespace Squire.Obverse;

/// <summary>
///   Validates and canonicalizes link and resource URLs from untrusted documents,
///   applying the anti-obfuscation rules from the security design.
/// </summary>
///
public static class UrlPolicy
{
    /// <summary>The virtual host that serves files from the document folder.</summary>
    public const string DocumentHost = "doc.obverse.invalid";

    /// <summary>File extensions that may be served from the document folder as images.</summary>
    public static readonly IReadOnlySet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".bmp", ".ico", ".svg",
    };

    /// <summary>File extensions that may be served from the document folder as video or audio.</summary>
    public static readonly IReadOnlySet<string> MediaExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm", ".mov", ".mp3", ".ogg", ".wav", ".m4a",
    };
    /// <summary>Remote hosts allowed for images without user approval.</summary>
    public static readonly IReadOnlySet<string> BuiltInImageHosts = new HashSet<string>(StringComparer.Ordinal)
    {
        "raw.githubusercontent.com",
        "user-images.githubusercontent.com",
        "avatars.githubusercontent.com",
        "github.com",
    };

    /// <summary>
    ///   Parses a link destination into a canonical, navigable target.
    /// </summary>
    ///
    /// <param name="raw">The destination as written in the document, with entities already decoded.</param>
    ///
    /// <returns>The canonical target, or <c>null</c> when the destination is not allowed.</returns>
    ///
    public static LinkTarget? ParseLink(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var value = raw.Trim(' ', '\t', '\n', '\r', '\f');

        if (value.Length == 0 || ContainsForbiddenCharacter(value))
        {
            return null;
        }

        if (value[0] == '#')
        {
            return new LinkTarget(value, LinkKind.Fragment, value[1..]);
        }

        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = "https:" + value;
        }

        var scheme = GetScheme(value);

        if (scheme is null)
        {
            return TryNormalizeRelativePath(value, out var path)
                ? new LinkTarget(value, LinkKind.LocalFile, path)
                : null;
        }

        return scheme switch
        {
            "https" or "http" => ParseWebLink(value),
            "mailto" => ParseMailLink(value),
            _ => null,
        };
    }

    /// <summary>
    ///   Evaluates an image source against the resource loading policy.
    /// </summary>
    ///
    /// <param name="raw">The source as written in the document.</param>
    /// <param name="isHostAllowed">Returns whether a remote host was approved by the user.</param>
    ///
    /// <returns>The decision, including the URL to load when allowed.</returns>
    ///
    public static ResourceDecision ParseImage(string raw, Func<string, bool> isHostAllowed) =>
        ParseResource(raw, isHostAllowed, ImageExtensions);

    /// <summary>
    ///   Evaluates a video or audio source against the resource loading policy.
    /// </summary>
    ///
    /// <param name="raw">The source as written in the document.</param>
    /// <param name="isHostAllowed">Returns whether a remote host was approved by the user.</param>
    ///
    /// <returns>The decision, including the URL to load when allowed.</returns>
    ///
    public static ResourceDecision ParseMedia(string raw, Func<string, bool> isHostAllowed) =>
        ParseResource(raw, isHostAllowed, MediaExtensions);

    /// <summary>
    ///   Normalizes a relative document path, rejecting anything that could leave the document folder.
    /// </summary>
    ///
    /// <param name="value">The relative path, possibly percent-encoded, with an optional query or fragment.</param>
    /// <param name="path">The normalized path with forward slashes and no query or fragment.</param>
    ///
    /// <returns><c>true</c> if the path is a safe relative path; otherwise, <c>false</c>.</returns>
    ///
    public static bool TryNormalizeRelativePath(string value, out string path)
    {
        ArgumentNullException.ThrowIfNull(value);

        path = string.Empty;
        var end = value.IndexOfAny(['?', '#']);
        var encoded = end >= 0 ? value[..end] : value;
        string decoded;

        try
        {
            decoded = Uri.UnescapeDataString(encoded);
        }
        catch (UriFormatException)
        {
            return false;
        }

        if (decoded.Length == 0
            || decoded[0] == '/'
            || decoded.Contains(':', StringComparison.Ordinal)
            || ContainsForbiddenCharacter(decoded))
        {
            return false;
        }

        var segments = new List<string>();

        foreach (var segment in decoded.Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    return false;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        if (segments.Count == 0)
        {
            return false;
        }

        path = string.Join('/', segments);
        return true;
    }

    /// <summary>
    ///   Describes a link target for the status bar so the real destination is always visible.
    /// </summary>
    ///
    /// <param name="target">The link target.</param>
    ///
    /// <returns>The description and whether it carries a warning.</returns>
    ///
    public static (string Text, bool IsWarning) Describe(LinkTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        switch (target.Kind)
        {
            case LinkKind.Fragment:
                return ($"Go to section #{target.Value}", false);

            case LinkKind.LocalFile:
                return ($"Open file {target.Value}", false);

            case LinkKind.Mail:
                return ($"Email {target.Value}", false);
        }

        var uri = new Uri(target.Url);
        var text = new StringBuilder();
        var warning = false;

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            text.Append("Not encrypted  ");
        }

        text.Append(uri.Scheme).Append("://");

        if (uri.UserInfo.Length > 0)
        {
            var user = Uri.UnescapeDataString(uri.UserInfo.Split(':')[0]);
            text.Append(user);

            if (uri.UserInfo.Contains(':', StringComparison.Ordinal))
            {
                text.Append(":***");
            }

            text.Append('@');
            warning = IsDomainLike(user);
        }

        text.Append(uri.IdnHost);

        if (!uri.IsDefaultPort)
        {
            text.Append(':').Append(uri.Port.ToString(CultureInfo.InvariantCulture));
        }

        text.Append(uri.PathAndQuery).Append(uri.Fragment);

        if (!string.Equals(uri.IdnHost, uri.Host, StringComparison.Ordinal))
        {
            text.Append("  (international name ").Append(uri.Host).Append(')');
        }

        if (warning)
        {
            text.Insert(0, $"Warning: the user name looks like a site, but this link goes to {uri.IdnHost}  ");
        }

        return (text.ToString(), warning);
    }

    /// <summary>
    ///   Creates the document virtual host URL for a normalized relative path.
    /// </summary>
    ///
    /// <param name="path">The normalized relative path.</param>
    ///
    /// <returns>The absolute URL on the document host.</returns>
    ///
    public static string CreateDocumentUrl(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return $"https://{DocumentHost}/" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
    }

    private static ResourceDecision ParseResource(string raw, Func<string, bool> isHostAllowed, IReadOnlySet<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(isHostAllowed);

        var value = raw.Trim(' ', '\t', '\n', '\r', '\f');

        if (value.Length == 0 || ContainsForbiddenCharacter(value))
        {
            return ResourceDecision.Invalid;
        }

        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = "https:" + value;
        }

        var scheme = GetScheme(value);

        if (scheme is null)
        {
            if (!TryNormalizeRelativePath(value, out var path)
                || !extensions.Contains(Path.GetExtension(path)))
            {
                return ResourceDecision.Invalid;
            }

            return ResourceDecision.Allow(CreateDocumentUrl(path));
        }

        if (scheme is not ("https" or "http")
            || !value.AsSpan(scheme.Length + 1).StartsWith("//", StringComparison.Ordinal)
            || !TryGetAuthority(value, scheme.Length + 3, out var authority)
            || authority.Contains('@', StringComparison.Ordinal)
            || authority.Contains('%', StringComparison.Ordinal))
        {
            return ResourceDecision.Invalid;
        }

        var writtenHost = StripPort(authority).ToLowerInvariant();

        if (writtenHost is "localhost" or "127.0.0.1")
        {
            return Uri.TryCreate(value, UriKind.Absolute, out var loopback)
                ? ResourceDecision.Allow(loopback.AbsoluteUri)
                : ResourceDecision.Invalid;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.HostNameType != UriHostNameType.Dns
            || EndsInNumber(uri.Host)
            || !uri.IsDefaultPort
            || !TryGetIdnHost(uri, out var host)
            || !host.Contains('.', StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal))
        {
            return ResourceDecision.Invalid;
        }

        var builder = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1, Host = host };
        var canonical = builder.Uri.AbsoluteUri;

        if (BuiltInImageHosts.Contains(host) && (host != "github.com" || IsAllowedGitHubImagePath(builder.Uri)))
        {
            return ResourceDecision.Allow(canonical);
        }

        if (host == "github.com")
        {
            return ResourceDecision.Invalid;
        }

        return isHostAllowed(host)
            ? ResourceDecision.Allow(canonical)
            : ResourceDecision.Blocked(host, canonical);
    }

    private static LinkTarget? ParseWebLink(string value)
    {
        var schemeLength = value.IndexOf(':', StringComparison.Ordinal);

        if (!value.AsSpan(schemeLength + 1).StartsWith("//", StringComparison.Ordinal)
            || !TryGetAuthority(value, schemeLength + 3, out var authority)
            || authority.Contains('%', StringComparison.Ordinal)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.HostNameType != UriHostNameType.Dns
            || EndsInNumber(uri.Host)
            || !TryGetIdnHost(uri, out var host))
        {
            return null;
        }

        var builder = new UriBuilder(uri) { Host = host };
        return new LinkTarget(builder.Uri.AbsoluteUri, LinkKind.Web, host);
    }

    private static LinkTarget? ParseMailLink(string value)
    {
        var body = value[(value.IndexOf(':', StringComparison.Ordinal) + 1)..];
        var queryStart = body.IndexOf('?', StringComparison.Ordinal);
        var recipients = queryStart >= 0 ? body[..queryStart] : body;
        var kept = new List<string>();

        if (queryStart >= 0)
        {
            foreach (var pair in body[(queryStart + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var name = pair.Split('=')[0];

                if (name.Equals("subject", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("body", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("cc", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("bcc", StringComparison.OrdinalIgnoreCase))
                {
                    kept.Add(pair);
                }
            }
        }

        string decodedRecipients;

        try
        {
            decodedRecipients = Uri.UnescapeDataString(recipients);
        }
        catch (UriFormatException)
        {
            return null;
        }

        if (decodedRecipients.Length == 0 || ContainsForbiddenCharacter(decodedRecipients))
        {
            return null;
        }

        var url = "mailto:" + recipients + (kept.Count > 0 ? "?" + string.Join('&', kept) : string.Empty);
        var description = decodedRecipients.Replace(",", ", ", StringComparison.Ordinal)
            + (kept.Count > 0 ? " (with a prefilled subject, body, or copy list)" : string.Empty);

        return new LinkTarget(url, LinkKind.Mail, description);
    }

    private static bool IsAllowedGitHubImagePath(Uri uri)
    {
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        return segments switch
        {
            ["user-attachments", "assets", var id] => Guid.TryParse(id, out _),
            [_, _, "raw", ..] => segments.Length > 3,
            [_, _, "blob", ..] => segments.Length > 3 && uri.Query.Contains("raw=true", StringComparison.Ordinal),
            [var user] => user.EndsWith(".png", StringComparison.Ordinal),
            _ => false,
        };
    }

    private static bool IsDomainLike(string user)
    {
        string ascii;

        try
        {
            ascii = new IdnMapping().GetAscii(user.TrimEnd('.'));
        }
        catch (ArgumentException)
        {
            return false;
        }

        var labels = ascii.Split('.');
        var last = labels[^1];

        return labels.Length >= 2 && last.Length >= 2 && last.All(char.IsAsciiLetter);
    }

    private static string? GetScheme(string value)
    {
        var colon = value.IndexOf(':', StringComparison.Ordinal);

        if (colon <= 0 || !char.IsAsciiLetter(value[0]))
        {
            return null;
        }

        for (var index = 1; index < colon; index++)
        {
            var character = value[index];

            if (character is '/' or '?' or '#')
            {
                return null;
            }

            if (!char.IsAsciiLetterOrDigit(character) && character is not ('+' or '.' or '-'))
            {
                return null;
            }
        }

        return value[..colon].ToLowerInvariant();
    }

    private static bool TryGetAuthority(string value, int start, out string authority)
    {
        var end = value.IndexOfAny(['/', '?', '#'], start);
        authority = end >= 0 ? value[start..end] : value[start..];
        return authority.Length > 0;
    }

    private static string StripPort(string authority)
    {
        var colon = authority.LastIndexOf(':');
        return colon >= 0 && !authority.Contains(']', StringComparison.Ordinal) ? authority[..colon] : authority;
    }

    private static bool TryGetIdnHost(Uri uri, out string host)
    {
        try
        {
            host = uri.IdnHost.ToLowerInvariant().TrimEnd('.');
            return host.Length > 0;
        }
        catch (UriFormatException)
        {
            host = string.Empty;
            return false;
        }
    }

    // Mirrors the URL standard's "ends in a number" check, which treats such hosts as IPv4.
    private static bool EndsInNumber(string host)
    {
        var labels = host.TrimEnd('.').Split('.');
        var last = labels[^1];

        if (last.Length > 0 && last.All(char.IsAsciiDigit))
        {
            return true;
        }

        return last.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && last[2..].All(char.IsAsciiHexDigit);
    }

    private static bool ContainsForbiddenCharacter(string value)
    {
        foreach (var character in value)
        {
            if (character < 0x20
                || character == 0x7F
                || character == '\\'
                || character == '\u00AD'
                || character is >= '\u200B' and <= '\u200F'
                || character is >= '\u202A' and <= '\u202E'
                || character is >= '\u2060' and <= '\u2069'
                || character == '\uFEFF')
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>The kind of navigable link target.</summary>
public enum LinkKind
{
    /// <summary>An <c>http</c> or <c>https</c> URL.</summary>
    Web,

    /// <summary>A <c>mailto</c> URL.</summary>
    Mail,

    /// <summary>A fragment within the current document.</summary>
    Fragment,

    /// <summary>A relative path inside the document folder.</summary>
    LocalFile,
}

/// <summary>
///   A canonical link target.
/// </summary>
///
/// <param name="Url">The canonical URL or path.</param>
/// <param name="Kind">The kind of target.</param>
/// <param name="Value">The host, fragment, normalized path, or recipient description.</param>
///
public sealed record LinkTarget(string Url, LinkKind Kind, string Value);

/// <summary>
///   The result of evaluating an image source.
/// </summary>
///
/// <param name="Url">The URL to load, or the blocked URL for display.</param>
/// <param name="BlockedHost">The host that needs approval, when blocked.</param>
/// <param name="IsAllowed">Whether the resource may load.</param>
///
public sealed record ResourceDecision(string? Url, string? BlockedHost, bool IsAllowed)
{
    /// <summary>A source that is never allowed.</summary>
    public static readonly ResourceDecision Invalid = new(null, null, false);

    /// <summary>Creates an allowed decision.</summary>
    /// <param name="url">The URL to load.</param>
    /// <returns>The decision.</returns>
    public static ResourceDecision Allow(string url) => new(url, null, true);

    /// <summary>Creates a decision blocked until the host is approved.</summary>
    /// <param name="host">The host needing approval.</param>
    /// <param name="url">The blocked URL.</param>
    /// <returns>The decision.</returns>
    public static ResourceDecision Blocked(string host, string url) => new(url, host, false);
}
