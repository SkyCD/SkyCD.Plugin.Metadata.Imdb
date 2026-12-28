using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.SDK.Database.Collections;
using SkyCD.SDK.Database.PluginData;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

internal sealed class ImdbSettingsDatabase(string? datasetDirectory = null) : IPluginDatabaseService
{
    internal SettingsCollection Settings { get; } = new(datasetDirectory);

    public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>()
        where TSettings : class, IModel<TId>, new() where TId : notnull =>
        (IPluginSettingsCollection<TSettings, TId>)(object)Settings;

    public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull => throw new NotSupportedException();

    public ITemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull => throw new NotSupportedException();

    internal sealed class SettingsCollection(string? directory) : IPluginSettingsCollection<ImdbRefreshSettings, string>
    {
        private ImdbRefreshSettings value = new() { DatasetDirectory = directory };
        private IQueryable<ImdbRefreshSettings> Items => new[] { Get() }.AsQueryable();

        public event EventHandler<ImdbRefreshSettings>? Changed;
        public Type ElementType => Items.ElementType;
        public Expression Expression => Items.Expression;
        public IQueryProvider Provider => Items.Provider;
        public bool IsReadOnly => false;
        public ImdbRefreshSettings Get() => Copy(value);
        public ImdbRefreshSettings? FindById(string id) => id == value.Id ? Get() : null;
        public void Add(ImdbRefreshSettings item) => Save(item);
        public void Clear() => Save(new ImdbRefreshSettings());
        public bool Contains(ImdbRefreshSettings item) => item.Id == value.Id;
        public bool Remove(ImdbRefreshSettings item) => throw new NotSupportedException();
        public IEnumerator<ImdbRefreshSettings> GetEnumerator() => Items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Save(ImdbRefreshSettings settings)
        {
            value = Copy(settings);
            Changed?.Invoke(this, Get());
        }

        private static ImdbRefreshSettings Copy(ImdbRefreshSettings value) => new()
        {
            DatasetDirectory = value.DatasetDirectory,
            DailyRefreshEnabled = value.DailyRefreshEnabled,
            LastSuccessfulImportUtc = value.LastSuccessfulImportUtc
        };
    }
}
