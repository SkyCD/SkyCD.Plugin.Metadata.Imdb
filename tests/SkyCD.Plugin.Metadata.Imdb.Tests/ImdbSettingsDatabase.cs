using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.SDK.Database.Collections;
using SkyCD.SDK.Database.PluginData;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

internal sealed class ImdbSettingsDatabase : IPluginDatabaseService
{
    private readonly Dictionary<string, object> tables = new();

    internal SettingsCollection Settings { get; } = new();

    public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>()
        where TSettings : class, IModel<TId>, new() where TId : notnull =>
        (IPluginSettingsCollection<TSettings, TId>)(object)Settings;

    public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull
    {
        if (!tables.TryGetValue(name, out var table))
            tables[name] = table = new Table<TRecord, TId>(name);
        return (IPluginCollection<TRecord, TId>)table;
    }

    public ITemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name)
        where TRecord : class, IModel<TId> where TId : notnull => throw new NotSupportedException();

    private sealed class Table<T, TId>(string name) : IPluginCollection<T, TId>
        where T : class, IModel<TId> where TId : notnull
    {
        private readonly Dictionary<TId, T> rows = new();
        private IQueryable<T> Items => rows.Values.AsQueryable();

        public string Name => name;
        public Type ElementType => Items.ElementType;
        public Expression Expression => Items.Expression;
        public IQueryProvider Provider => Items.Provider;
        public bool IsReadOnly => false;
        public event EventHandler<T>? Changed;

        public T? this[TId id]
        {
            get => FindById(id);
            set
            {
                if (value is null)
                    rows.Remove(id);
                else
                    rows[id] = value;
            }
        }

        public T? FindById(TId id) => rows.GetValueOrDefault(id);
        public void Add(T item)
        {
            rows.Add(item.Id, item);
            Changed?.Invoke(this, item);
        }

        public void Clear() => rows.Clear();
        public bool Contains(T item) => rows.ContainsKey(item.Id);
        public bool Remove(T item) => rows.Remove(item.Id);
        public IEnumerator<T> GetEnumerator() => rows.Values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public Task<TResult> InTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation,
            Func<Task>? onRollback = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return operation(cancellationToken);
        }
    }

    internal sealed class SettingsCollection : IPluginSettingsCollection<ImdbRefreshSettings, string>
    {
        private ImdbRefreshSettings value = new();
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
            Schedule = value.Schedule,
            DailyRefreshEnabled = value.DailyRefreshEnabled,
            LastSuccessfulImportUtc = value.LastSuccessfulImportUtc
        };
    }
}
