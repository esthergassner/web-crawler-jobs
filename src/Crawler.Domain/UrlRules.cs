using System.Text.RegularExpressions;

namespace Crawler.Domain;

public static partial class UrlRules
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
        return Uri.TryCreate(baseUrl, RemoveLineBreaks(link), out var url) ? Normalize(url) : null;
    }

    /// <summary>Checks and normalizes an address typed by a user, which must be absolute.</summary>
    public static string? Normalize(string address)
    {
        return Uri.TryCreate(RemoveLineBreaks(address), UriKind.Absolute, out var url) ? Normalize(url) : null;
    }

    /// <summary>
    /// "www.example.com" and "example.com" are the same site. Other subdomains are not.
    /// </summary>
    public static bool IsSameSite(Uri url, Uri startUrl)
    {
        return SiteName(url) == SiteName(startUrl);
    }

    private static string? Normalize(Uri url)
    {
        var isWebAddress = url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps;
        if (!isWebAddress || HostName(url).Length == 0)
        {
            return null;
        }

        // Uri already lower-cases the scheme and resolves "..".
        var cleaned = new UriBuilder(url)
        {
            Host = HostName(url),
            Port = url.IsDefaultPort ? -1 : url.Port,
            UserName = "",
            Password = "",
            Query = url.Query == "?" ? "" : url.Query,
            Fragment = "",
        };

        var normalized = UpperCaseEscapes(cleaned.Uri.AbsoluteUri);
        return normalized.Length <= MaxLength ? normalized : null;
    }

    private static string SiteName(Uri url)
    {
        var host = HostName(url);
        return host.StartsWith("www.") ? host[4..] : host;
    }

    // IdnHost gives international names one spelling: "bücher.de" becomes "xn--bcher-kva.de".
    // A final dot is legal but means the same host.
    private static string HostName(Uri url)
    {
        return url.IdnHost.TrimEnd('.').ToLowerInvariant();
    }

    // Browsers drop line breaks and tabs inside a link, which appear when HTML is wrapped.
    private static string RemoveLineBreaks(string link)
    {
        return link.Replace("\r", "").Replace("\n", "").Replace("\t", "").Trim();
    }

    // "%2f" and "%2F" mean the same thing.
    private static string UpperCaseEscapes(string url)
    {
        return PercentEscape().Replace(url, match => match.Value.ToUpperInvariant());
    }

    [GeneratedRegex("%[0-9a-fA-F]{2}")]
    private static partial Regex PercentEscape();
}
