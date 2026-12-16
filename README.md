[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Metadata.Imdb?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Metadata.Imdb?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Metadata.Imdb/nuget.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/actions/workflows/nuget.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Metadata.Imdb/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# IMDb Metadata

SkyCD keeps a catalog of your movie and TV video files. This plugin connects that catalog to
[IMDb](https://www.imdb.com/), the online database of film and television titles, so each entry
can carry real details: title, genre, year, runtime, director, cast and rating. SkyCD's description
generators use these facts as source material, so a generated summary describes the actual film
instead of guessing from the file name.

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "IMDb Metadata" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Metadata.Imdb.<version>.nupkg` from the
   [releases page](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/releases).
2. A `.nupkg` file is a ZIP archive. Extract it and copy the plugin files into a new folder under
   your SkyCD plugin folder (set under **Options → Plugins → Plugin folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

The plugin also publishes a [marketplace manifest](https://skycd.github.io/SkyCD.Plugin.Metadata.Imdb/plugins.json)
and a [NuGet feed](https://skycd.github.io/SkyCD.Plugin.Metadata.Imdb/index.json) through GitHub Pages.

## Usage

1. Add video files to your catalog, for example `The Matrix (1999).mkv`.
2. Select the files and choose **Tools → Fill in missing data for selected files**. SkyCD
   searches IMDb for the file name and offers candidate matches such as
   `The Matrix (tt0133093)`.
3. Pick the correct match. SkyCD saves the IMDb ID on the entry and fetches the title page, then
   fills the entry's properties: Title, Original title, Plot, Rating, Genre, Year, Runtime,
   Director, Cast, Studio, and episode counts for series entries.
4. Later lookups use the saved IMDb ID directly, so they stay accurate even when file names are
   messy. You can also paste an IMDb detail URL or a stored ID (`tt0133093`) into an entry's
   properties instead of relying on the title search.

When a search finds no single exact title match, SkyCD reports that and leaves the entry
unchanged rather than attaching the wrong film. When the network is down or IMDb cannot be
reached, the lookup reports an error and your catalog stays as it was. Lookups need a video file
with a resolved file type, so audio or document entries are skipped.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK; check out [SkyCD](https://github.com/SkyCD/SkyCD) at `main`
  under `.host/SkyCD` (or point the MSBuild property `SkyCDHostRoot` at that checkout);
  restore requires access to the SkyCD GitHub Packages feed.
- Build and test: `dotnet test tests/SkyCD.Plugin.Metadata.Imdb.Tests/SkyCD.Plugin.Metadata.Imdb.Tests.csproj -c Release`
  and `dotnet pack src/SkyCD.Plugin.Metadata.Imdb/SkyCD.Plugin.Metadata.Imdb.csproj -c Release`.

A version tag prefixed with `v` runs the shared plugin release checks and publishes the package.

## License

[MIT](LICENSE)