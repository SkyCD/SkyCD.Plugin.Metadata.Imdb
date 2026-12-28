using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.Metadata.Imdb.Configuration;

public sealed class ImdbRefreshSettings : IModel<string>
{
    public string Id => "imdb";
    public bool DailyRefreshEnabled { get; set; }
    public string? LastSuccessfulImportUtc { get; set; }
}
