using Crawler.Domain;

namespace Crawler.Tests;

public class LinkExtractorTests
{
    private static readonly Uri Page = new("https://example.com/");

    [Fact]
    public void Keeps_each_web_link_once_and_marks_internal_ones()
    {
        const string html = """
            <a href="/about">About</a>
            <a href="/about#team">Team</a>
            <a href="/pricing">Pricing</a>
            <a href="https://twitter.com/x">Twitter</a>
            <a href="mailto:hi@example.com">Email</a>
            <a name="no-href">Not a link</a>
            """;

        var links = LinkExtractor.Extract(html, Page, Page);

        Assert.Equal(
            [
                new PageLink("https://example.com/about", true),
                new PageLink("https://example.com/pricing", true),
                new PageLink("https://twitter.com/x", false),
            ],
            links);
        Assert.Equal(2.0 / 3, DomainLinkRatio.Calculate(links));
    }

    [Fact]
    public void Uses_the_base_tag_for_relative_links()
    {
        const string html = """<head><base href="/docs/"></head><a href="setup">Setup</a>""";

        var link = Assert.Single(LinkExtractor.Extract(html, Page, Page));

        Assert.Equal("https://example.com/docs/setup", link.Url);
    }

    [Fact]
    public void Broken_html_still_gives_its_links()
    {
        var link = Assert.Single(LinkExtractor.Extract("<div><a href='/a'>Open <p>", Page, Page));

        Assert.Equal("https://example.com/a", link.Url);
    }
}
