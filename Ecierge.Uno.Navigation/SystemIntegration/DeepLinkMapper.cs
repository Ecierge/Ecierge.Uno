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
/// web, such as <c>https://console.example.com/Building/3f2a/Assets</c>, whose path is the route. A link of the custom
/// scheme with a user before its first segment, as in <c>ecierge-console://user:password@Building</c>, names no page.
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
    /// <exception cref="ArgumentNullException">
    /// <paramref name="uri"/> or <paramref name="options"/> is <see langword="null"/>.
    /// </exception>
    public static string? ToRoutePath(Uri uri, NavigationOptions options)
    {
        uri = uri ?? throw new ArgumentNullException(nameof(uri));
        options = options ?? throw new ArgumentNullException(nameof(options));
        if (!uri.IsAbsoluteUri) return null;

        string? rawPath;
        var isWeb = uri.Scheme is "http" or "https";
        if (isWeb)
        {
            rawPath = RemoveBasePath(uri.AbsolutePath, options.BasePath);
        }
        else if (options.DeepLinkScheme is { Length: > 0 } scheme && string.Equals(uri.Scheme, scheme, StringComparison.OrdinalIgnoreCase))
        {
            // The first segment stands where a host would be, so a user and a password before it would be read as a
            // part of its name, and the reason of the failure would hold them
            if (uri.UserInfo.Length > 0) return null;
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

        // The page that the web host serves for every address is the application itself, not a page in it. No web host
        // serves a link of the custom scheme
        if (isWeb && segments is [var only] && string.Equals(only, "index.html", StringComparison.OrdinalIgnoreCase)) return null;

        // Only an address of the browser drops a segment of dots, so only there a value of dots is written behind a mark
        Func<string, string> unescape = isWeb ? UnescapeSegment : Uri.UnescapeDataString;
        var tokens = segments.Select(segment => ToRouteToken(segment, unescape)).ToList();
        // Blanks name no page, however many segments they are written in, and the route that waits for the first page of a
        // window must have a text
        if (tokens.TrueForAll(string.IsNullOrWhiteSpace)) return null;

        var text = string.Join('/', tokens);
        return RoutePath.TryParse(text, out var path) && path.Start == RoutePathStart.Local && path.Query is null
            ? text
            : null;
    }

    /// <summary>
    /// An address of the web drops a segment of dots, also an escaped one, so a value of dots is written behind a mark
    /// there. A value that starts with the mark itself has it escaped, so the two are told apart. A link of the custom
    /// scheme is read as it is written.
    /// </summary>
    private const char DotsMark = '*';

    /// <summary>
    /// Writes a name or a value as a segment of an address.
    /// </summary>
    /// <param name="value">The name or the value, as it is without escapes.</param>
    /// <returns>The segment, which a link reads back as the same text.</returns>
    internal static string EscapeSegment(string value)
     => value is "." or ".." ? DotsMark + value : Uri.EscapeDataString(value);

    /// <summary>
    /// Reads what <see cref="EscapeSegment"/> writes.
    /// </summary>
    private static string UnescapeSegment(string segment)
     => segment.Length > 1 && segment[0] == DotsMark && segment[1..] is "." or ".."
        ? segment[1..]
        : Uri.UnescapeDataString(segment);

    /// <summary>
    /// A segment whose text in the link starts with the dialog qualifier is a dialog, as in the text of a route. A
    /// decoded value may hold the characters of the route syntax, so every other segment is written as a route writes a
    /// value, which leaves the names of the segments as they are and escapes a leading qualifier that the link escaped.
    /// </summary>
    private static string ToRouteToken(string segment, Func<string, string> unescape)
     => segment.Length > Qualifiers.Dialog.Length && segment.StartsWith(Qualifiers.Dialog, StringComparison.Ordinal)
        ? Qualifiers.Dialog + RoutePath.EscapeValue(Uri.UnescapeDataString(segment[Qualifiers.Dialog.Length..]))
        : RoutePath.EscapeValue(unescape(segment));

    private static string? RemoveBasePath(string absolutePath, string basePath)
    {
        // "/console" and "/console/" are the same base; the path of a page is what follows it
        var prefix = basePath.Trim('/');
        if (prefix.Length == 0) return absolutePath;

        // An address is always escaped and the option may be written either way, so the names are compared without escapes
        var expected = prefix.Split('/');
        var segments = absolutePath[1..].Split('/');
        var isUnderBase = segments.Length >= expected.Length
            && expected.Zip(segments).All(pair => string.Equals(
                Uri.UnescapeDataString(pair.First),
                Uri.UnescapeDataString(pair.Second),
                StringComparison.OrdinalIgnoreCase
            ));
        return isUnderBase ? string.Join('/', segments[expected.Length..]) : null;
    }

    /// <summary>
    /// Gives the text of a link without the parts that can hold a secret, such as the code of a sign-in: the user, the
    /// query and the fragment. A log and the reason of a failure name a link this way.
    /// </summary>
    /// <param name="uri">The link.</param>
    /// <returns>The scheme, the host and the path of the link.</returns>
    internal static string WithoutSecrets(this Uri uri)
    {
        // The query and the fragment are cut off the text, as Uri takes a query for a part of the path in some schemes
        var text = uri.OriginalString;
        var end = text.AsSpan().IndexOfAny(QueryOrFragment);
        if (end >= 0) text = text[..end];
        // Uri gives these components without the user. A relative link has none and stays as it is
        return Uri.TryCreate(text, UriKind.Absolute, out var bare)
            ? bare.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped)
            : text;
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
