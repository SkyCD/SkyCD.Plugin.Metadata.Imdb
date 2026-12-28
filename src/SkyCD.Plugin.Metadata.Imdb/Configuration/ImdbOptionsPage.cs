using SkyCD.Plugin.Metadata.Imdb.Views;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.Localization;
using SkyCD.SDK.UI;
using SkyCD.SDK.UI.Configuration;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.Imdb.Configuration;

internal sealed class ImdbOptionsPage(IPluginSettingsCollection<ImdbRefreshSettings, string> settings,
    ITranslationService translations, IUserInterfaceService? userInterface) : IPluginConfigurationPage
{
    internal const string PageId = "imdb";
    public string Title => "IMDb";

    public Task OpenAsync(CancellationToken cancellationToken = default) =>
        userInterface?.AvailableConfigurationPages.TryGetValue($"plugin:skycd.metadata-imdb/{PageId}", out var page) == true
            ? page.OpenAsync(cancellationToken)
            : Task.CompletedTask;

    public Task<IPluginConfigurationPageInstance> CreatePageAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IPluginConfigurationPageInstance>(new Instance(settings, translations));
    }

    private sealed class Instance(IPluginSettingsCollection<ImdbRefreshSettings, string> settings,
        ITranslationService translations) : IPluginConfigurationPageInstance
    {
        private ImdbRefreshSettings saved = settings.Get();
        private ImdbOptionsView? view;

        public object Content => view ??= new ImdbOptionsView(saved, translations);
        public bool IsChanged => view is not null &&
            (view.DirectoryValue != saved.DatasetDirectory || view.RefreshEnabled != saved.DailyRefreshEnabled);

        public Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(view?.HasValidDirectory ?? true);
        }

        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (view is null || !view.HasValidDirectory || !IsChanged)
                return Task.CompletedTask;

            lock (ImdbRefreshSettings.WriteGate)
            {
                var current = settings.Get();
                var oldDirectory = current.EffectiveDirectory;
                current.DatasetDirectory = view.DirectoryValue;
                current.DailyRefreshEnabled = view.RefreshEnabled;
                if (oldDirectory != current.EffectiveDirectory)
                    current.LastSuccessfulImportUtc = null;
                settings.Save(current);
                saved = current;
            }

            return Task.CompletedTask;
        }
    }
}
