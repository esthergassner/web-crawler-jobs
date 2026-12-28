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

    [Theory]
    [InlineData("<a href='/a?x=1&amp;y=2'>", "https://example.com/a?x=1&y=2")]
    [InlineData("<A HREF='/upper'>", "https://example.com/upper")]
    [InlineData("<map><area href='/area'></map>", "https://example.com/area")]
    [InlineData("<noscript><a href='/plain'></a></noscript>", "https://example.com/plain")]
    [InlineData("<base href='mailto:x'><a href='/a'>", "https://example.com/a")]
    [InlineData("<base target='_blank'><base href='/1/'><base href='/2/'><a href='a'>", "https://example.com/1/a")]
    public void Finds_links_the_way_a_browser_does(string html, string expected)
    {
        Assert.Equal(expected, Assert.Single(LinkExtractor.Extract(html, Page, Page)).Url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!-- <a href='/a'> -->")]
    [InlineData("<script>var html = \"<a href='/a'>\";</script>")]
    [InlineData("<link href='/a.css'><img src='/a.png'><iframe src='/a'></iframe>")]
    public void Things_that_are_not_clickable_links_are_ignored(string html)
    {
        Assert.Empty(LinkExtractor.Extract(html, Page, Page));
    }
}
