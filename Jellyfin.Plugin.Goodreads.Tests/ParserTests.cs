using Jellyfin.Plugin.Goodreads.Providers;
using Xunit;

namespace Jellyfin.Plugin.Goodreads.Tests;

public class GoodreadsPageParserTests
{
    private static readonly GoodreadsPageDetails Details =
        GoodreadsPageParser.Parse(File.ReadAllText("Fixtures/book-page.html"));

    [Fact]
    public void ParsesTitleAndAuthors()
    {
        Assert.Equal("Pride and Prejudice", Details.Title);
        Assert.Contains("Jane Austen", Details.Authors);
    }

    [Fact]
    public void ParsesDescription()
    {
        Assert.NotNull(Details.Description);
        Assert.StartsWith("This comedy of manners", Details.Description);
    }

    [Fact]
    public void ParsesFirstPublishedDate()
    {
        Assert.Equal(new DateTime(1813, 1, 28), Details.FirstPublished);
    }

    [Fact]
    public void ParsesCoverAndRating()
    {
        Assert.StartsWith("https://", Details.CoverUrl);
        Assert.Equal(4.3f, Details.Rating!.Value, 3);
    }

    [Fact]
    public void ParsesNextDataPayload()
    {
        var details = GoodreadsPageParser.ParseJson(File.ReadAllText("Fixtures/next-data.json"), "1885");

        Assert.NotNull(details);
        Assert.Equal("Pride and Prejudice", details.Title);
        Assert.Equal(["Jane Austen", "Anna Quindlen"], details.Authors);
        Assert.Equal("This comedy of manners about the games of Eros. Second paragraph.", details.Description);
        Assert.Equal(new DateTime(1813, 1, 28), details.FirstPublished);
        Assert.Equal(4.3f, details.Rating!.Value, 3);
        Assert.StartsWith("https://", details.CoverUrl);
    }
}
