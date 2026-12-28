[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Metadata.Imdb?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Metadata.Imdb?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Metadata.Imdb/nuget.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/actions/workflows/nuget.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Metadata.Imdb/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# IMDb Metadata

SkyCD looks up movie and TV metadata in a local copy of IMDb's official datasets.
The plugin is intended for individual, personal, non-commercial use under
[IMDb's dataset terms](https://help.imdb.com/article/imdb/general-information/can-i-use-imdb-data-in-my-software/G5JTRESSHJBBHTGX).

Information courtesy of [IMDb](https://www.imdb.com). Used with permission.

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

## Dataset setup

1. Download `title.basics.tsv.gz` from the [official IMDb datasets](https://datasets.imdbws.com/).
   Download `title.ratings.tsv.gz` as well if you want ratings.
2. Keep the files compressed and put them in the `SkyCD/IMDb` subfolder of your local application
   data directory. On Windows this is `%LOCALAPPDATA%\SkyCD\IMDb`. On Linux it is
   `$XDG_DATA_HOME/SkyCD/IMDb`, or `~/.local/share/SkyCD/IMDb` when `XDG_DATA_HOME` is unset.
   To use another location, set `SKYCD_IMDB_DATASET_DIRECTORY` to the absolute folder path
   before starting SkyCD.
3. Start SkyCD. The plugin imports the files in the background into its local SQLite index.
   Existing downloads can be searched while the first import runs. Replace the compressed files
   with fresh copies to update a manual import.

### Optional daily refresh

Set `SKYCD_IMDB_DAILY_REFRESH=true` before starting SkyCD to allow the plugin to download and index
IMDb's official datasets in the background. SkyCD remembers the setting. To turn automatic
downloads off, start SkyCD with `SKYCD_IMDB_DAILY_REFRESH=false`. The plugin checks hourly while
SkyCD runs and downloads at most once per 24 hours after a successful refresh. It can retry a
failed refresh at the next check.

The plugin keeps one active SQLite snapshot in the dataset directory. Downloads and imports use
additional disk space while staging the replacement. Searches continue to use the previous
snapshot until the replacement finishes, and the previous snapshot stays available after an
unsuccessful refresh. Keep the files and index for your own personal, non-commercial use under
IMDb's terms.

## Usage

1. Add video files to your catalog, then choose **Tools → Fill in missing data for selected files**.
2. Select the correct match. To narrow an exact title search by release year, use a title such as
   `The Matrix (1999)`. SkyCD can also look up a stored IMDb ID such as `tt0133093` or an IMDb
   title URL.
3. IMDb supplies the primary title, original title, release year, runtime, genres, and optional rating
   where available. Plot summaries, posters, and cast details are unavailable in this workflow.

Lookups run locally and work offline after setup. Exact title searches offer separate suggestions
for same-name titles. Automatic gathering without an ID requires a unique exact title and a video
file with a resolved MIME type.

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Metadata.Imdb/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup requires the .NET 10 SDK and access to the SkyCD GitHub Packages feed.
- Build and test: `dotnet test tests/SkyCD.Plugin.Metadata.Imdb.Tests/SkyCD.Plugin.Metadata.Imdb.Tests.csproj -c Release`
  and `dotnet pack src/SkyCD.Plugin.Metadata.Imdb/SkyCD.Plugin.Metadata.Imdb.csproj -c Release`.

A version tag prefixed with `v` runs the shared plugin release checks and publishes the package.
