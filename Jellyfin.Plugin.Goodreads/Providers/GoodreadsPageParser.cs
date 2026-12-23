using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Goodreads.Providers;

/// <summary>
/// Extracts book metadata from a Goodreads book page.
/// </summary>
internal static class GoodreadsPageParser
{
    private static readonly Regex LdJsonRegex = new(
        "<script[^>]*type=\"application/ld\\+json\"[^>]*>(.*?)</script>",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex NextDataRegex = new(
        "<script[^>]*id=\"__NEXT_DATA__\"[^>]*>(.*?)</script>",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex BuildIdRegex = new(
        "\"buildId\":\"([^\"]+)\"",
        RegexOptions.Compiled);
    private static readonly Regex DescriptionRegex = new(
        "data-testid=\"description\".*?>(.*?)</div>\\s*</div>",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex PublicationInfoRegex = new(
        "data-testid=\"publicationInfo\"[^>]*>(.*?)<",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex FirstPublishedRegex = new("First published\\s+(.+)", RegexOptions.Compiled);
    private static readonly Regex TagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new("\\s+", RegexOptions.Compiled);

    /// <summary>
    /// Parses the metadata out of a Goodreads book page.
    /// </summary>
    /// <param name="html">The book page HTML.</param>
    /// <param name="bookId">The Goodreads legacy book id, used to pick the book out of Next.js state.</param>
    /// <returns>The extracted details. <see cref="GoodreadsPageDetails.Title"/> is null when the page was not a book page.</returns>
    internal static GoodreadsPageDetails Parse(string html, string? bookId = null)
    {
        var nextData = NextDataRegex.Match(html);
        if (nextData.Success && TryParseNextData(nextData.Groups[1].Value, bookId) is { } fromNextData)
        {
            return fromNextData;
        }

        var details = new GoodreadsPageDetails
        {
            Description = ExtractDescription(html),
            FirstPublished = ExtractFirstPublished(html),
        };

        var ldMatch = LdJsonRegex.Match(html);
        if (!ldMatch.Success)
        {
            return details;
        }

        try
        {
            using var doc = JsonDocument.Parse(ldMatch.Groups[1].Value);
            var root = doc.RootElement;
            if (!root.TryGetProperty("@type", out var type) || type.GetString() != "Book")
            {
                return details;
            }

            if (root.TryGetProperty("name", out var name))
            {
                details.Title = name.GetString();
            }

            if (root.TryGetProperty("image", out var image))
            {
                details.CoverUrl = image.GetString();
            }

            if (root.TryGetProperty("aggregateRating", out var ratingElement)
                && ratingElement.TryGetProperty("ratingValue", out var ratingValue)
                && ratingValue.TryGetDouble(out var rating))
            {
                details.Rating = (float)rating;
            }

            if (root.TryGetProperty("author", out var authors) && authors.ValueKind == JsonValueKind.Array)
            {
                foreach (var author in authors.EnumerateArray())
                {
                    if (author.TryGetProperty("name", out var authorName) && authorName.GetString() is { } authorString)
                    {
                        details.Authors.Add(authorString);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Leave whatever was extracted from the HTML; the caller treats a missing title as no result.
        }

        return details;
    }

    /// <summary>
    /// Parses a Next.js data payload returned by <c>/_next/data/{buildId}/book/show/{id}.json</c>.
    /// </summary>
    /// <param name="json">The JSON payload.</param>
    /// <param name="bookId">The Goodreads legacy book id.</param>
    /// <returns>The extracted details, or null when the payload has no book.</returns>
    internal static GoodreadsPageDetails? ParseJson(string json, string? bookId = null) => TryParseNextData(json, bookId);

    /// <summary>
    /// Reads the Next.js build id from an embedded <c>__NEXT_DATA__</c> payload.
    /// </summary>
    /// <param name="html">The book page HTML.</param>
    /// <returns>The build id, or null when absent.</returns>
    internal static string? ExtractBuildId(string html)
    {
        var match = BuildIdRegex.Match(html);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static GoodreadsPageDetails? TryParseNextData(string json, string? bookId)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var pageProps = root.TryGetProperty("props", out var props) && props.TryGetProperty("pageProps", out var embedded)
                ? embedded
                : root.TryGetProperty("pageProps", out var direct) ? direct : default;
            if (pageProps.ValueKind != JsonValueKind.Object
                || !pageProps.TryGetProperty("apolloState", out var state)
                || state.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return ParseApolloState(state, bookId);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static GoodreadsPageDetails? ParseApolloState(JsonElement state, string? bookId)
    {
        JsonElement? book = null;
        if (int.TryParse(bookId, NumberStyles.None, CultureInfo.InvariantCulture, out var legacyId))
        {
            foreach (var prop in state.EnumerateObject())
            {
                if (prop.Name.StartsWith("Book:", StringComparison.Ordinal)
                    && prop.Value.TryGetProperty("legacyId", out var id)
                    && id.ValueKind == JsonValueKind.Number
                    && id.TryGetInt32(out var idValue)
                    && idValue == legacyId)
                {
                    book = prop.Value;
                    break;
                }
            }
        }

        if (book is null
            && state.TryGetProperty("ROOT_QUERY", out var rootQuery))
        {
            foreach (var prop in rootQuery.EnumerateObject())
            {
                if (prop.Name.StartsWith("getBookByLegacyId(", StringComparison.Ordinal)
                    && prop.Value.TryGetProperty("__ref", out var reference)
                    && reference.GetString() is { } refName
                    && state.TryGetProperty(refName, out var entity))
                {
                    book = entity;
                    break;
                }
            }
        }

        if (book is not { } bookElement
            || GetString(bookElement, "title") is not { Length: > 0 } title)
        {
            return null;
        }

        var details = new GoodreadsPageDetails
        {
            Title = title,
            Description = ToPlainText(GetString(bookElement, "description")),
            CoverUrl = GetString(bookElement, "imageUrl"),
        };

        if (bookElement.TryGetProperty("primaryContributorEdge", out var primary))
        {
            AddContributor(primary, state, details.Authors);
        }

        if (bookElement.TryGetProperty("secondaryContributorEdges", out var secondary)
            && secondary.ValueKind == JsonValueKind.Array)
        {
            foreach (var edge in secondary.EnumerateArray())
            {
                AddContributor(edge, state, details.Authors);
            }
        }

        if (bookElement.TryGetProperty("work", out var workRef)
            && workRef.TryGetProperty("__ref", out var workRefName)
            && workRefName.GetString() is { } workKey
            && state.TryGetProperty(workKey, out var work))
        {
            if (work.TryGetProperty("stats", out var stats)
                && stats.TryGetProperty("averageRating", out var averageRating)
                && averageRating.TryGetDouble(out var rating))
            {
                details.Rating = (float)rating;
            }

            if (work.TryGetProperty("details", out var workDetails)
                && TryGetPublicationDate(workDetails, out var firstPublished))
            {
                details.FirstPublished = firstPublished;
            }
        }

        if (details.FirstPublished is null
            && bookElement.TryGetProperty("details", out var bookDetails)
            && TryGetPublicationDate(bookDetails, out var published))
        {
            details.FirstPublished = published;
        }

        return details;
    }

    private static void AddContributor(JsonElement edge, JsonElement state, List<string> authors)
    {
        if (edge.TryGetProperty("node", out var node)
            && node.TryGetProperty("__ref", out var reference)
            && reference.GetString() is { } contributorKey
            && state.TryGetProperty(contributorKey, out var contributor)
            && GetString(contributor, "name") is { Length: > 0 } name)
        {
            authors.Add(name);
        }
    }

    private static bool TryGetPublicationDate(JsonElement details, out DateTime date)
    {
        if (details.TryGetProperty("publicationTime", out var publicationTime)
            && publicationTime.ValueKind == JsonValueKind.Number
            && publicationTime.TryGetInt64(out var milliseconds))
        {
            date = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime.Date;
            return true;
        }

        date = default;
        return false;
    }

    private static string? GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? ExtractDescription(string html)
    {
        var match = DescriptionRegex.Match(html);
        return match.Success ? ToPlainText(match.Groups[1].Value) : null;
    }

    private static string? ToPlainText(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        var text = WebUtility.HtmlDecode(TagRegex.Replace(html, " "));
        text = WhitespaceRegex.Replace(text, " ").Trim();
        return text.Length == 0 ? null : text;
    }

    private static DateTime? ExtractFirstPublished(string html)
    {
        var info = PublicationInfoRegex.Match(html);
        if (!info.Success)
        {
            return null;
        }

        var match = FirstPublishedRegex.Match(WebUtility.HtmlDecode(info.Groups[1].Value));
        if (!match.Success)
        {
            return null;
        }

        return DateTime.TryParse(match.Groups[1].Value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }
}

/// <summary>
/// Book details extracted from a Goodreads page.
/// </summary>
internal sealed class GoodreadsPageDetails
{
    public string? Title { get; set; }

    public string? Description { get; set; }

    public string? CoverUrl { get; set; }

    public float? Rating { get; set; }

    public DateTime? FirstPublished { get; set; }

    public List<string> Authors { get; } = [];
}
