using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.Goodreads.Providers;

/// <summary>
/// Cover image provider backed by Goodreads.
/// </summary>
public class GoodreadsImageProvider : IRemoteImageProvider
{
    private readonly GoodreadsProvider _metadataProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="GoodreadsImageProvider"/> class.
    /// </summary>
    /// <param name="metadataProvider">Instance of the <see cref="GoodreadsProvider"/>.</param>
    public GoodreadsImageProvider(GoodreadsProvider metadataProvider)
    {
        _metadataProvider = metadataProvider;
    }

    /// <inheritdoc />
    public string Name => ExternalIds.Goodreads;

    /// <inheritdoc />
    public bool Supports(BaseItem item) => item is Book;

    /// <inheritdoc />
    public IEnumerable<ImageType> GetSupportedImages(BaseItem item) => [ImageType.Primary];

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
    {
        if (!item.TryGetProviderId(ExternalIds.Goodreads, out var bookId))
        {
            return [];
        }

        var details = await _metadataProvider.GetDetails(bookId, cancellationToken).ConfigureAwait(false);
        return details?.CoverUrl is null
            ? []
            : [new RemoteImageInfo { Url = details.CoverUrl, Type = ImageType.Primary, ProviderName = Name }];
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _metadataProvider.GetImageResponse(url, cancellationToken);
}
