using AngleSharp.Html.Parser;

namespace Crawler.Domain;

public static class LinkExtractor
{
    /// <summary>Finds the distinct web links on a page, in the order they appear.</summary>
    public static IReadOnlyList<PageLink> Extract(string html, Uri pageUrl, Uri startUrl)
    {
        var document = new HtmlParser().ParseDocument(html);
        var baseUrl = GetBaseUrl(document.QuerySelector("base[href]")?.GetAttribute("href"), pageUrl);

        return document.QuerySelectorAll("a[href], area[href]")
            .Select(element => UrlRules.Normalize(element.GetAttribute("href")!, baseUrl))
            .OfType<string>()
            .Distinct()
            .Select(url => new PageLink(url, UrlRules.IsSameSite(new Uri(url), startUrl)))
            .ToList();
    }

    // A page can use <base href="..."> to change what its relative links are relative to.
    private static Uri GetBaseUrl(string? baseHref, Uri pageUrl)
    {
        var baseUrl = baseHref is null ? null : UrlRules.Normalize(baseHref, pageUrl);
        return baseUrl is null ? pageUrl : new Uri(baseUrl);
    }
}
