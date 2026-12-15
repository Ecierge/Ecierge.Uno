namespace Ecierge.Uno.Navigation;

using System;
using System.Buffers;
using System.Linq;

using Ecierge.Uno.Navigation.Routing;

/// <summary>
/// Turns a link that opens the application into the text of a route.
/// </summary>
/// <remarks>
/// <para>
/// Two kinds of links open a page: the links of the custom scheme of the application, such as
/// <c>ecierge-console://Building/3f2a/Assets</c>, whose first segment stands where a host would be, and the links of the
/// web, such as <c>https://console.example.com/Building/3f2a/Assets</c>, whose path is the route.
/// </para>
/// <para>
/// A link names pages. It cannot give the commands of the text of a route, such as going back (<c>-</c>), clearing
/// the history (<c>-/</c>) or starting in another region (<c>/</c>, <c>../</c>, <c>./</c>), because a link comes from
/// outside and must not steer the application.
/// </para>
/// <para>
/// A link writes a dialog and a value as the text of a route does: the qualifier of a dialog as it is, as in
/// <c>!AddAsset</c>, and the same character at the start of a value escaped, as in <c>%21private</c>.
/// </para>
/// </remarks>
public static class DeepLinkMapper
{
    private static readonly SearchValues<char> QueryOrFragment = SearchValues.Create("?#");

    /// <summary>
    /// Reads the route that a link names.
    /// </summary>
    /// <param name="uri">The link.</param>
    /// <param name="options">The scheme and the base path that identify the links of the application.</param>
    /// <returns>
    /// The text of the route, or <see langword="null"/> if the link does not name a page of the application.
    /// </returns>
    public static string? ToRoutePath(Uri uri, NavigationOptions options)
    {
        uri = uri ?? throw new ArgumentNullException(nameof(uri));
        options = options ?? throw new ArgumentNullException(nameof(options));
        if (!uri.IsAbsoluteUri) return null;

        string? rawPath;
        if (uri.Scheme is "http" or "https")
        {
            rawPath = RemoveBasePath(uri.AbsolutePath, options.BasePath);
        }
        else if (options.DeepLinkScheme is { Length: > 0 } scheme && string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
        {
            rawPath = ReadCustomSchemePath(uri);
        }
        else
        {
            return null;
        }

        if (rawPath is null) return null;
        // A slash before or after the route changes nothing. An empty segment inside it is a value that is missing:
        // leaving it out would take the next segment for the value
        var inner = rawPath.Trim('/');
        if (inner.Length == 0) return null;
        var segments = inner.Split('/');
        if (segments.Any(segment => segment.Length == 0)) return null;

        // The page that the web host serves for every address is the application itself, not a page in it
        if (segments is [var only] && string.Equals(only, "index.html", StringComparison.OrdinalIgnoreCase)) return null;

        var text = string.Join('/', segments.Select(ToRouteToken));
        // Blanks name no page, and the route that waits for the first page of a window must have a text
        if (string.IsNullOrWhiteSpace(text)) return null;
        return RoutePath.TryParse(text, out var path) && path.Start == RoutePathStart.Local && path.Query is null
            ? text
            : null;
    }

    /// <summary>
    /// A segment whose text in the link starts with the dialog qualifier is a dialog, as in the text of a route. A
    /// decoded value may hold the characters of the route syntax, so every other segment is written as a route writes a
    /// value, which leaves the names of the segments as they are and escapes a leading qualifier that the link escaped.
    /// </summary>
    private static string ToRouteToken(string segment)
     => segment.Length > Qualifiers.Dialog.Length && segment.StartsWith(Qualifiers.Dialog, StringComparison.Ordinal)
        ? Qualifiers.Dialog + RoutePath.EscapeValue(Uri.UnescapeDataString(segment[Qualifiers.Dialog.Length..]))
        : RoutePath.EscapeValue(Uri.UnescapeDataString(segment));

    private static string? RemoveBasePath(string absolutePath, string basePath)
    {
        // "/console" and "/console/" are the same base; the path of a page is what follows it
        var prefix = "/" + basePath.Trim('/');
        if (prefix == "/") return absolutePath;
        if (string.Equals(absolutePath, prefix, StringComparison.OrdinalIgnoreCase)) return string.Empty;
        return absolutePath.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase)
            ? absolutePath[prefix.Length..]
            : null;
    }

    private static string ReadCustomSchemePath(Uri uri)
    {
        // The name of the first segment is read as a host and Uri writes a host in lower case, so the text of the link
        // is read. What follows the scheme is cut off first: the query may hold an address with slashes of its own.
        // The slashes before the route are removed by the caller
        var text = uri.OriginalString.AsSpan();
        text = text[(text.IndexOf(':') + 1)..];
        var end = text.IndexOfAny(QueryOrFragment);
        return (end >= 0 ? text[..end] : text).ToString();
    }
}
