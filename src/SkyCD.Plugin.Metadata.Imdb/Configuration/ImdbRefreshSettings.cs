using System;
using System.IO;
using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.Metadata.Imdb.Configuration;

public sealed class ImdbRefreshSettings : IModel<string>
{
    internal static readonly object WriteGate = new();
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCD", "IMDb");

    public string Id => "imdb";
    public string? DatasetDirectory { get; set; }
    internal string EffectiveDirectory => string.IsNullOrWhiteSpace(DatasetDirectory) ? DefaultDirectory : DatasetDirectory;

    public bool DailyRefreshEnabled { get; set; }
    public string? LastSuccessfulImportUtc { get; set; }
}
