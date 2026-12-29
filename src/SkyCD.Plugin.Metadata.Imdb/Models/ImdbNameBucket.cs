using SkyCD.SDK.Database.Collections;

namespace SkyCD.Plugin.Metadata.Imdb.Models;

internal sealed record ImdbNameBucket(string Id, string[] TitleIds) : IModel<string>;
