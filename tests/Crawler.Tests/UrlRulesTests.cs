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
    [InlineData("https://example.com./about", "https://example.com/about")]
    [InlineData("https://bücher.de/a", "https://xn--bcher-kva.de/a")]
    [InlineData("/about?", "https://example.com/about")]
    [InlineData("/a/./b/../c", "https://example.com/a/c")]
    [InlineData("/a b", "https://example.com/a%20b")]
    [InlineData("/café", "https://example.com/caf%C3%A9")]
    [InlineData("/%7Euser", "https://example.com/~user")]
    [InlineData("/a%2fb", "https://example.com/a%2Fb")]
    [InlineData("/ab\n  out", "https://example.com/ab%20%20out")]
    [InlineData("/ab\r\n\tout", "https://example.com/about")]
    [InlineData("\\about", "https://example.com/about")]
    [InlineData("https://[::1]:8080/a", "https://[::1]:8080/a")]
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
    [InlineData("//")]
    [InlineData("http://./")]
    [InlineData("https://exa mple.com/")]
    [InlineData("https://exam\u200Dple.com/")]
    [InlineData("https://example.com:99999/")]
    [InlineData("data:text/html,hello")]
    [InlineData("file:///etc/hosts")]
    public void Links_that_are_not_web_addresses_are_ignored(string link)
    {
        Assert.Null(UrlRules.Normalize(link, Page));
    }

    [Theory]
    [InlineData("/x?b=2&a=1", "https://example.com/x?b=2&a=1")]
    [InlineData("/x?next=http://other.com/%23y", "https://example.com/x?next=http://other.com/%23y")]
    public void Query_strings_are_kept(string link, string expected)
    {
        Assert.Equal(expected, UrlRules.Normalize(link, Page));
    }

    [Theory]
    [InlineData("https://user:secret@example.com/a")]
    [InlineData("https://user@example.com/a")]
    public void Sign_in_details_are_never_kept(string link)
    {
        Assert.Equal("https://example.com/a", UrlRules.Normalize(link, Page));
    }

    [Fact]
    public void Addresses_over_2000_characters_are_ignored()
    {
        var longestAllowed = "https://example.com/" + new string('a', 1980);

        Assert.Equal(longestAllowed, UrlRules.Normalize(longestAllowed, Page));
        Assert.Null(UrlRules.Normalize(longestAllowed + "a", Page));
    }

    [Theory]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("  http://Example.com/a#b ", "http://example.com/a")]
    public void A_typed_web_address_is_accepted_and_normalized(string address, string expected)
    {
        Assert.Equal(expected, UrlRules.Normalize(address));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("/about")]
    [InlineData("")]
    [InlineData("ftp://example.com")]
    [InlineData("https://exam\u200Dple.com/")]
    public void A_typed_address_must_be_a_full_web_address(string address)
    {
        Assert.Null(UrlRules.Normalize(address));
    }

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("http://www.example.com/a", true)]
    [InlineData("https://example.com:8080/a", true)]
    [InlineData("https://blog.example.com/a", false)]
    [InlineData("https://notexample.com/a", false)]
    [InlineData("https://example.com.evil.com/a", false)]
    [InlineData("https://example.org/a", false)]
    public void Only_the_www_prefix_is_ignored_when_comparing_sites(string url, bool expected)
    {
        Assert.Equal(expected, UrlRules.IsSameSite(new Uri(url), Page));
        Assert.Equal(expected, UrlRules.IsSameSite(new Uri(url), new Uri("https://www.example.com")));
    }

    [Fact]
    public void International_names_match_their_encoded_form()
    {
        Assert.True(UrlRules.IsSameSite(new Uri("https://bücher.de"), new Uri("https://www.xn--bcher-kva.de")));
    }
}
