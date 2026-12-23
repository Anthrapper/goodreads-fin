using Jellyfin.Plugin.Goodreads.Providers;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Providers;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Goodreads;

/// <summary>
/// Registers the Goodreads metadata provider.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <summary>
    /// Name of the HTTP client used for Goodreads requests.
    /// </summary>
    public const string HttpClientName = "Goodreads";

    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient(HttpClientName)
            .ConfigureHttpClient(client =>
            {
                client.BaseAddress = new Uri("https://www.goodreads.com");
                client.DefaultRequestHeaders.UserAgent.ParseAdd(
                    "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0 Safari/537.36");
            })
            .AddHttpMessageHandler(() => new RateLimitHandler());

        serviceCollection.AddSingleton<GoodreadsProvider>();
        serviceCollection.AddSingleton<IRemoteMetadataProvider<Book, BookInfo>>(sp => sp.GetRequiredService<GoodreadsProvider>());
        serviceCollection.AddSingleton<IRemoteImageProvider, GoodreadsImageProvider>();
    }
}
