namespace Crawler.Domain;

public static class UrlRules
{
    // Longer addresses are ignored: they are usually generated junk, and the
    // database can't index text of unlimited length.
    public const int MaxLength = 2000;

    /// <summary>
    /// Turns a link found on a page into one standard absolute URL.
    /// Returns null when the link isn't a usable http(s) address.
    /// </summary>
    public static string? Normalize(string link, Uri baseUrl)
    {
        return Uri.TryCreate(baseUrl, link.Trim(), out var url) ? Normalize(url) : null;
    }

    /// <summary>Checks and normalizes an address typed by a user, which must be absolute.</summary>
    public static string? Normalize(string address)
    {
        return Uri.TryCreate(address.Trim(), UriKind.Absolute, out var url) ? Normalize(url) : null;
    }

    /// <summary>
    /// "www.example.com" and "example.com" are the same site. Other subdomains are not.
    /// </summary>
    public static bool IsSameSite(Uri url, Uri startUrl)
    {
        return WithoutWww(url.Host).Equals(WithoutWww(startUrl.Host), StringComparison.OrdinalIgnoreCase);
    }

    private static string? Normalize(Uri url)
    {
        var isWebAddress = url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps;
        if (!isWebAddress || url.Host.Length == 0)
        {
            return null;
        }

        // Uri already lower-cases the scheme and host, removes default ports and resolves "..".
        // Taking everything up to the query drops the #fragment.
        var normalized = url.GetLeftPart(UriPartial.Query);
        return normalized.Length <= MaxLength ? normalized : null;
    }

    private static string WithoutWww(string host)
    {
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }
}
