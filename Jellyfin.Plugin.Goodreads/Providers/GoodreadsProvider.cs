using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Goodreads.Providers;

/// <summary>
/// Book metadata provider backed by Goodreads.
/// </summary>
public class GoodreadsProvider : IRemoteMetadataProvider<Book, BookInfo>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<GoodreadsProvider> _logger;
    private string? _buildId;

    /// <summary>
    /// Initializes a new instance of the <see cref="GoodreadsProvider"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Instance of the <see cref="IHttpClientFactory"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{GoodreadsProvider}"/> interface.</param>
    public GoodreadsProvider(IHttpClientFactory httpClientFactory, ILogger<GoodreadsProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => ExternalIds.Goodreads;

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(BookInfo searchInfo, CancellationToken cancellationToken)
    {
        var results = new List<RemoteSearchResult>();

        var bookId = searchInfo.ProviderIds.TryGetValue(ExternalIds.Goodreads, out var knownId) && !string.IsNullOrWhiteSpace(knownId)
            ? knownId
            : ExtractBookId(searchInfo.Name);

        if (bookId is not null)
        {
            var details = await GetDetails(bookId, cancellationToken).ConfigureAwait(false);
            if (details is not null)
            {
                results.Add(new RemoteSearchResult
                {
                    Name = details.Title,
                    ImageUrl = details.CoverUrl,
                    ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [ExternalIds.Goodreads] = bookId },
                    SearchProviderName = Name,
                });
            }

            return results;
        }

        if (string.IsNullOrWhiteSpace(searchInfo.Name))
        {
            return results;
        }

        var isbn = searchInfo.ProviderIds
            .FirstOrDefault(kv => kv.Key.Equals("Isbn", StringComparison.OrdinalIgnoreCase)).Value;
        var query = string.IsNullOrWhiteSpace(isbn) ? searchInfo.Name : isbn;
        _logger.LogInformation("Goodreads search for: {Query}", query);

        var json = await GetAsync($"/book/auto_complete?format=json&q={Uri.EscapeDataString(query)}", cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            return results;
        }

        try
        {
            var hits = JsonSerializer.Deserialize<List<SearchHit>>(json, JsonOptions) ?? [];
            foreach (var hit in hits.Take(10))
            {
                if (string.IsNullOrWhiteSpace(hit.BookId))
                {
                    continue;
                }

                results.Add(new RemoteSearchResult
                {
                    Name = hit.Title,
                    ImageUrl = hit.ImageUrl,
                    SearchProviderName = Name,
                    ProviderIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [ExternalIds.Goodreads] = hit.BookId },
                });
            }
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse Goodreads search response for {Title}", searchInfo.Name);
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<MetadataResult<Book>> GetMetadata(BookInfo info, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<Book>();

        var bookId = info.ProviderIds.TryGetValue(ExternalIds.Goodreads, out var knownId) && !string.IsNullOrWhiteSpace(knownId)
            ? knownId
            : null;
        if (bookId is null && !string.IsNullOrWhiteSpace(info.Name))
        {
            var hits = await GetSearchResults(info, cancellationToken).ConfigureAwait(false);
            bookId = hits.FirstOrDefault()?.ProviderIds.GetValueOrDefault(ExternalIds.Goodreads);
        }

        if (bookId is null)
        {
            _logger.LogInformation("Goodreads: no match found for '{Name}'", info.Name);
            return result;
        }

        _logger.LogInformation("Goodreads: fetching metadata for book id {BookId}", bookId);

        var details = await GetDetails(bookId, cancellationToken).ConfigureAwait(false);
        if (details is null)
        {
            return result;
        }

        var book = new Book
        {
            Name = details.Title ?? info.Name,
            Overview = details.Description,
            PremiereDate = details.FirstPublished,
            ProductionYear = details.FirstPublished?.Year,
        };
        if (details.Rating is float rating)
        {
            book.CommunityRating = rating;
        }

        book.SetProviderId(ExternalIds.Goodreads, bookId);

        foreach (var author in details.Authors)
        {
            result.AddPerson(new PersonInfo { Name = author, Type = PersonKind.Author });
        }

        if (details.CoverUrl is not null)
        {
            result.RemoteImages.Add((details.CoverUrl, ImageType.Primary));
        }

        result.Item = book;
        result.HasMetadata = true;
        return result;
    }

    /// <inheritdoc />
    public async Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        var client = _httpClientFactory.CreateClient(PluginServiceRegistrator.HttpClientName);
        return await client.GetAsync(url, cancellationToken).ConfigureAwait(false);
    }

    private static string? ExtractBookId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var trimmed = input.Trim();
        if (trimmed.All(char.IsDigit))
        {
            return trimmed;
        }

        var match = System.Text.RegularExpressions.Regex.Match(trimmed, @"goodreads\.com/book/show/(\d+)");
        return match.Success ? match.Groups[1].Value : null;
    }

    internal async Task<GoodreadsPageDetails?> GetDetails(string bookId, CancellationToken cancellationToken)
    {
        if (_buildId is { } buildId)
        {
            var json = await GetAsync($"/_next/data/{buildId}/book/show/{bookId}.json", cancellationToken).ConfigureAwait(false);
            if (json is not null && GoodreadsPageParser.ParseJson(json, bookId) is { } nextData)
            {
                return nextData;
            }

            // The build id changes on Goodreads deploys; rediscover it from the page.
            _buildId = null;
        }

        // Goodreads' AWS WAF challenges the clean /book/show/{id} path with an empty 202;
        // the .xml suffix serves the same Next.js book page without the challenge.
        var html = await GetAsync($"/book/show/{bookId}.xml", cancellationToken).ConfigureAwait(false);
        if (html is not null)
        {
            _buildId = GoodreadsPageParser.ExtractBuildId(html);
            var details = GoodreadsPageParser.Parse(html, bookId);
            if (details.Title is not null)
            {
                return details;
            }
        }

        // Last resort: the original clean book page, in case the .xml route changes.
        var legacyHtml = await GetAsync($"/book/show/{bookId}", cancellationToken).ConfigureAwait(false);
        if (legacyHtml is not null)
        {
            var legacyDetails = GoodreadsPageParser.Parse(legacyHtml, bookId);
            if (legacyDetails.Title is not null)
            {
                return legacyDetails;
            }
        }

        _logger.LogWarning("No book metadata found on Goodreads page {BookId}", bookId);
        return null;
    }

    private async Task<string?> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var client = _httpClientFactory.CreateClient(PluginServiceRegistrator.HttpClientName);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0)
            {
                await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
            }

            using var response = await client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Goodreads request {Path} failed with {StatusCode}", path, response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(body))
            {
                return body;
            }

            // An empty 202 is Goodreads' bot-check; one retry after a pause is usually enough.
            _logger.LogWarning("Goodreads returned an empty bot-check page for {Path} (attempt {Attempt})", path, attempt + 1);
        }

        return null;
    }

    private sealed class SearchHit
    {
        public string? BookId { get; set; }

        public string? Title { get; set; }

        public string? ImageUrl { get; set; }
    }
}
