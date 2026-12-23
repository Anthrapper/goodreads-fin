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
    /// <returns>The extracted details. <see cref="GoodreadsPageDetails.Title"/> is null when the page was not a book page.</returns>
    internal static GoodreadsPageDetails Parse(string html)
    {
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

    private static string? ExtractDescription(string html)
    {
        var match = DescriptionRegex.Match(html);
        if (!match.Success)
        {
            return null;
        }

        var text = WebUtility.HtmlDecode(TagRegex.Replace(match.Groups[1].Value, " "));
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
