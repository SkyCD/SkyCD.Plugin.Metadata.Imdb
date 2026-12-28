using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.SDK.Localization;
using System.IO;
using System.Linq;

namespace SkyCD.Plugin.Metadata.Imdb.Views;

internal sealed partial class ImdbOptionsView : UserControl
{
    internal ImdbOptionsView(ImdbRefreshSettings settings, ITranslationService translations)
    {
        InitializeComponent();
        DatasetLabel.Text = translations.Get("options.dataset_folder");
        DatasetFolder.Text = settings.DatasetDirectory;
        DatasetFolder.PlaceholderText = ImdbRefreshSettings.DefaultDirectory;
        DatasetFolder.SetValue(AutomationProperties.NameProperty, DatasetLabel.Text);
        Browse.Content = translations.Get("options.browse");
        DailyRefresh.Content = translations.Get("options.daily_refresh");
        DailyRefresh.IsChecked = settings.DailyRefreshEnabled;
        RefreshHelp.Text = translations.Get("options.refresh_help");
        InvalidDirectory.Text = translations.Get("options.invalid_directory");

        DatasetFolder.TextChanged += (_, _) => InvalidDirectory.IsVisible = !HasValidDirectory;
        Browse.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } picker)
                return;

            var folders = await picker.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = DatasetLabel.Text
            });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path)
                DatasetFolder.Text = path;
        };
    }

    internal string? DirectoryValue => string.IsNullOrWhiteSpace(DatasetFolder.Text) ? null : DatasetFolder.Text.Trim();
    internal bool RefreshEnabled => DailyRefresh.IsChecked == true;

    internal bool HasValidDirectory => DirectoryValue is not { } path ||
        (Path.IsPathFullyQualified(path) && path.IndexOfAny(Path.GetInvalidPathChars()) < 0);
}
