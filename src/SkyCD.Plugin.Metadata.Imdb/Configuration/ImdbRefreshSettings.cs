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
    public ImdbRefreshSchedule? Schedule { get; set; }
    public bool DailyRefreshEnabled { get; set; }
    public string? LastSuccessfulImportUtc { get; set; }

    internal ImdbRefreshSchedule EffectiveSchedule =>
        Schedule ?? (DailyRefreshEnabled ? ImdbRefreshSchedule.Daily : ImdbRefreshSchedule.Manual);
}
