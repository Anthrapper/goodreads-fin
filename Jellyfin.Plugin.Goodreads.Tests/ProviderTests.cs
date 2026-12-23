using System.Net;
using Jellyfin.Plugin.Goodreads.Providers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Goodreads.Tests;

public class GoodreadsProviderTests
{
    [Fact]
    public async Task SearchMapsGoodreadsHits()
    {
        const string Json = """[{"bookId":"129915654","title":"Pride and Prejudice","imageUrl":"https://example.com/p.jpg"},{"bookId":"5907","title":"The Hobbit"}]""";

        var results = (await CreateProvider(Json).GetSearchResults(new BookInfo { Name = "pride" }, CancellationToken.None)).ToList();

        Assert.Equal(2, results.Count);
        Assert.Equal("Pride and Prejudice", results[0].Name);
        Assert.Equal("129915654", results[0].ProviderIds[ExternalIds.Goodreads]);
        Assert.Equal("https://example.com/p.jpg", results[0].ImageUrl);
    }

    [Fact]
    public async Task SearchByGoodreadsUrlReturnsDirectHit()
    {
        var html = File.ReadAllText("Fixtures/book-page.html");

        var results = (await CreateProvider(html).GetSearchResults(
            new BookInfo { Name = "https://www.goodreads.com/book/show/1885.Pride_and_Prejudice" },
            CancellationToken.None)).ToList();

        Assert.Single(results);
        Assert.Equal("1885", results[0].ProviderIds[ExternalIds.Goodreads]);
        Assert.Equal("Pride and Prejudice", results[0].Name);
    }

    [Fact]
    public async Task SearchByBareGoodreadsIdReturnsDirectHit()
    {
        var html = File.ReadAllText("Fixtures/book-page.html");

        var results = (await CreateProvider(html).GetSearchResults(new BookInfo { Name = "1885" }, CancellationToken.None)).ToList();

        Assert.Single(results);
        Assert.Equal("1885", results[0].ProviderIds[ExternalIds.Goodreads]);
    }

    [Fact]
    public async Task SearchUsesIsbnWhenProvided()
    {
        const string Json = """[{"bookId":"4671","title":"The Great Gatsby"}]""";
        var info = new BookInfo { Name = "The Great Gatsby" };
        info.ProviderIds["Isbn"] = "9780743273565";

        var results = (await CreateProvider(Json).GetSearchResults(info, CancellationToken.None)).ToList();

        Assert.Single(results);
        Assert.Equal("4671", results[0].ProviderIds[ExternalIds.Goodreads]);
    }

    [Fact]
    public async Task MetadataByProviderIdFillsFields()
    {
        var html = File.ReadAllText("Fixtures/book-page.html");
        var info = new BookInfo { Name = "Pride and Prejudice" };
        info.ProviderIds[ExternalIds.Goodreads] = "1885";

        var result = await CreateProvider(html).GetMetadata(info, CancellationToken.None);

        Assert.True(result.HasMetadata);
        Assert.Equal("Pride and Prejudice", result.Item.Name);
        Assert.Equal(1813, result.Item.ProductionYear);
        Assert.Equal(4.3f, result.Item.CommunityRating!.Value, 3);
        Assert.NotNull(result.Item.Overview);
        Assert.Equal("1885", result.Item.ProviderIds[ExternalIds.Goodreads]);
        Assert.Contains(result.People, p => p.Name == "Jane Austen" && p.Type == Jellyfin.Data.Enums.PersonKind.Author);
        Assert.Single(result.RemoteImages);
    }

    [Fact]
    public async Task MetadataRequestsXmlBookRoute()
    {
        var html = File.ReadAllText("Fixtures/book-page.html");
        Uri? requested = null;
        var provider = new GoodreadsProvider(
            new StubHttpClientFactory(new StubHandler(request =>
            {
                requested = request.RequestUri;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) };
            })),
            NullLogger<GoodreadsProvider>.Instance);

        await provider.GetMetadata(new BookInfo { Name = "1885" }, CancellationToken.None);

        Assert.Equal("/book/show/1885.xml", requested?.AbsolutePath);
    }

    [Fact]
    public async Task MetadataUsesNextDataApiAfterBuildIdIsKnown()
    {
        var fixture = File.ReadAllText("Fixtures/next-data.json");
        var emulatedPage = $"<html><script id=\"__NEXT_DATA__\" type=\"application/json\">{{\"buildId\":\"test-build\",\"props\":{fixture}}}</script></html>";
        var requested = new List<string>();
        var provider = new GoodreadsProvider(
            new StubHttpClientFactory(new StubHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                requested.Add(path);
                var body = path.EndsWith(".xml", StringComparison.Ordinal)
                    ? emulatedPage
                    : path == "/_next/data/test-build/book/show/1885.json" ? fixture : "{}";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
            })),
            NullLogger<GoodreadsProvider>.Instance);
        var info = new BookInfo { Name = "Pride and Prejudice" };
        info.ProviderIds[ExternalIds.Goodreads] = "1885";

        var first = await provider.GetMetadata(info, CancellationToken.None);
        var second = await provider.GetMetadata(info, CancellationToken.None);

        Assert.Equal("Pride and Prejudice", first.Item.Name);
        Assert.Equal("Pride and Prejudice", second.Item.Name);
        Assert.Equal(["/book/show/1885.xml", "/_next/data/test-build/book/show/1885.json"], requested);
    }

    [Fact]
    public async Task MetadataFallsBackToCleanBookPage()
    {
        var html = File.ReadAllText("Fixtures/book-page.html");
        var requested = new List<string>();
        var provider = new GoodreadsProvider(
            new StubHttpClientFactory(new StubHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                requested.Add(path);
                return new HttpResponseMessage(path.EndsWith(".xml", StringComparison.Ordinal) ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
                {
                    Content = new StringContent(html),
                };
            })),
            NullLogger<GoodreadsProvider>.Instance);
        var info = new BookInfo { Name = "Pride and Prejudice" };
        info.ProviderIds[ExternalIds.Goodreads] = "1885";

        var result = await provider.GetMetadata(info, CancellationToken.None);

        Assert.True(result.HasMetadata);
        Assert.Equal(["/book/show/1885.xml", "/book/show/1885"], requested);
    }

    private static GoodreadsProvider CreateProvider(string body) =>
        new(
            new StubHttpClientFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })),
            NullLogger<GoodreadsProvider>.Instance);
}

public class GoodreadsImageProviderTests
{
    [Fact]
    public async Task ReturnsCoverForKnownBook()
    {
        var html = File.ReadAllText("Fixtures/book-page.html");
        var metadata = new GoodreadsProvider(
            new StubHttpClientFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) })),
            NullLogger<GoodreadsProvider>.Instance);
        var provider = new GoodreadsImageProvider(metadata);
        var book = new Book();
        book.ProviderIds[ExternalIds.Goodreads] = "1885";

        var images = (await provider.GetImages(book, CancellationToken.None)).ToList();

        Assert.Single(images);
        Assert.Equal(ImageType.Primary, images[0].Type);
        Assert.StartsWith("https://", images[0].Url);
    }

    [Fact]
    public async Task ReturnsNothingWithoutProviderId()
    {
        var metadata = new GoodreadsProvider(
            new StubHttpClientFactory(new StubHandler(_ => throw new InvalidOperationException("no HTTP call expected"))),
            NullLogger<GoodreadsProvider>.Instance);
        var provider = new GoodreadsImageProvider(metadata);

        Assert.Empty(await provider.GetImages(new Book(), CancellationToken.None));
    }
}

internal sealed class StubHttpClientFactory : IHttpClientFactory
{
    private readonly HttpMessageHandler _handler;

    public StubHttpClientFactory(HttpMessageHandler handler) => _handler = handler;

    public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false) { BaseAddress = new Uri("https://www.goodreads.com") };
}

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

    public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(_respond(request));
}
