using Crawler.Domain;

namespace Crawler.Tests;

public class DomainLinkRatioTests
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(4, 0, 1)]
    [InlineData(0, 3, 0)]
    [InlineData(1, 3, 0.25)]
    public void Is_internal_links_divided_by_all_links(int internalCount, int externalCount, double expected)
    {
        var links = Enumerable.Repeat(new PageLink("https://example.com/", true), internalCount)
            .Concat(Enumerable.Repeat(new PageLink("https://other.com/", false), externalCount))
            .ToList();

        Assert.Equal(expected, DomainLinkRatio.Calculate(links));
    }
}
