using Crawler.Domain;

namespace Crawler.Tests;

public class UrlRulesTests
{
    private static readonly Uri Page = new("https://example.com/docs/intro");

    [Theory]
    [InlineData("/about", "https://example.com/about")]
    [InlineData("setup", "https://example.com/docs/setup")]
    [InlineData("../about", "https://example.com/about")]
    [InlineData("//other.com/a", "https://other.com/a")]
    [InlineData("?page=2", "https://example.com/docs/intro?page=2")]
    [InlineData("  /about  ", "https://example.com/about")]
    public void Relative_links_are_resolved_against_the_page(string link, string expected)
    {
        Assert.Equal(expected, UrlRules.Normalize(link, Page));
    }

    [Theory]
    [InlineData("/about#team", "https://example.com/about")]
    [InlineData("/search?q=a#results", "https://example.com/search?q=a")]
    [InlineData("#top", "https://example.com/docs/intro")]
    public void Fragments_are_dropped(string link, string expected)
    {
        Assert.Equal(expected, UrlRules.Normalize(link, Page));
    }

    [Theory]
    [InlineData("HTTPS://Example.COM/About", "https://example.com/About")]
    [InlineData("https://example.com:443/about", "https://example.com/about")]
    [InlineData("http://example.com:8080/about", "http://example.com:8080/about")]
    [InlineData("https://example.com", "https://example.com/")]
    public void Different_spellings_of_an_address_become_one(string link, string expected)
    {
        Assert.Equal(expected, UrlRules.Normalize(link, Page));
    }

    [Theory]
    [InlineData("mailto:hi@example.com")]
    [InlineData("tel:+123456")]
    [InlineData("javascript:void(0)")]
    [InlineData("ftp://example.com/file")]
    [InlineData("http://")]
    public void Links_that_are_not_web_addresses_are_ignored(string link)
    {
        Assert.Null(UrlRules.Normalize(link, Page));
    }

    [Fact]
    public void Very_long_addresses_are_ignored()
    {
        Assert.Null(UrlRules.Normalize("/" + new string('a', UrlRules.MaxLength), Page));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("/about")]
    [InlineData("")]
    [InlineData("ftp://example.com")]
    public void A_typed_address_must_be_a_full_web_address(string address)
    {
        Assert.Null(UrlRules.Normalize(address));
    }

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("http://www.example.com/a", true)]
    [InlineData("https://blog.example.com/a", false)]
    [InlineData("https://notexample.com/a", false)]
    public void Only_the_www_prefix_is_ignored_when_comparing_sites(string url, bool expected)
    {
        Assert.Equal(expected, UrlRules.IsSameSite(new Uri(url), Page));
        Assert.Equal(expected, UrlRules.IsSameSite(new Uri(url), new Uri("https://www.example.com")));
    }
}
