using SkyCD.SDK.Database.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace SkyCD.Plugin.Metadata.Imdb.Models;

internal sealed record ImdbTitle(string Id, string Title, string OriginalTitle, string Type,
    string Year, string RuntimeMinutes, string Genres, string? Rating = null) : IModel<string>
{
    internal string Url => $"https://www.imdb.com/title/tt{Id}/";

    internal IReadOnlyDictionary<string, string> ReadFacts(string? rating)
    {
        var facts = new Dictionary<string, string> { ["Title"] = Title };
        Add("OriginalTitle", OriginalTitle);
        Add("Year", Year);
        Add("Genre", Genres.Replace(',', '|'));
        if (int.TryParse(RuntimeMinutes, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) &&
            minutes > 0)
        {
            var hours = minutes / 60;
            var remainder = minutes % 60;
            facts["Runtime"] = hours == 0 ? $"{minutes} min"
                : remainder == 0 ? $"{hours} h" : $"{hours} h {remainder} min";
        }

        if (rating is not null)
            facts["Rating"] = $"{rating}/10";

        return facts;

        void Add(string key, string value)
        {
            if (value.Length > 0 && value != @"\N")
                facts.Add(key, value);
        }
    }
}
