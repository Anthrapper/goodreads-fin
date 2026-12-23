# Goodreads Metadata Plugin for Jellyfin

Metadata provider for Jellyfin book libraries that fetches book details from [Goodreads](https://www.goodreads.com).

## Features

- Search books by title from the Identify dialog.
- Paste a Goodreads book URL or book id into the Identify search box to match a specific edition.
- Fetch title, authors, description, cover image, community rating and first publication date.
- Re-identify by the stored Goodreads id without searching again.

## Build

Requires the .NET 10 SDK.

```bash
dotnet build Jellyfin.Plugin.Goodreads/Jellyfin.Plugin.Goodreads.csproj -c Release
```

## Test

```bash
dotnet test Jellyfin.Plugin.Goodreads.Tests/Jellyfin.Plugin.Goodreads.Tests.csproj
```

## Install

### From the plugin repository

Add this URL as a repository in Dashboard → Plugins → Repositories:

```text
https://raw.githubusercontent.com/Anthrapper/goodreads-fin/main/manifest.json
```

Then install Goodreads from the plugin catalog.

### Manually

1. Copy `Jellyfin.Plugin.Goodreads.dll` from `Jellyfin.Plugin.Goodreads/bin/Release/net10.0/` into `<jellyfin-data-dir>/plugins/Goodreads/`.
2. Restart Jellyfin.
3. Open the metadata settings of your Books library and enable Goodreads.

## Limitations

- Goodreads retired its public API in 2020, so this plugin reads the public book pages. Requests are rate limited to one per second.
- Goodreads occasionally serves an empty bot-check page under heavy use. Refresh the metadata again later if a book comes back empty.
- Series information and genres are not fetched.

## License

Licensed under the [GPL-3.0](LICENSE).
