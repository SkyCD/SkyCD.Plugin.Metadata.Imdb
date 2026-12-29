using SkyCD.SDK.Database.Collections;
using System;

namespace SkyCD.Plugin.Metadata.Imdb.Models;

internal sealed record ImdbSnapshot(string Id, string Slot, string Version, DateTimeOffset ImportedAt) : IModel<string>;
