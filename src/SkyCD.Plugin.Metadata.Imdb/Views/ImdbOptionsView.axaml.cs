using Avalonia.Automation;
using Avalonia.Controls;
using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.Plugin.Metadata.Imdb.Sources;
using SkyCD.SDK.Localization;
using SkyCD.SDK.Plugins;
using SkyCD.SDK.UI;
using System;
using System.IO;
using System.Net.Http;
using System.Threading;

namespace SkyCD.Plugin.Metadata.Imdb.Views;

internal sealed partial class ImdbOptionsView : UserControl
{
    internal ImdbOptionsView(ImdbRefreshSchedule saved, ITranslationService translations, ImdbRefreshTask? refresh,
        IUserInterfaceService? userInterface)
    {
        InitializeComponent();
        ScheduleLabel.Text = translations.Get("options.schedule");
        Schedule.SetValue(AutomationProperties.NameProperty, ScheduleLabel.Text);
        Schedule.ItemsSource = new[]
        {
            translations.Get("options.manual"),
            translations.Get("options.daily"),
            translations.Get("options.weekly"),
            translations.Get("options.every_thirty_days")
        };
        Schedule.SelectedIndex = (int)saved;
        Download.Content = translations.Get("options.download");
        Download.IsEnabled = refresh is not null;
        CancelDownload.Content = translations.Get("options.cancel");
        RefreshHelp.Text = translations.Get("options.refresh_help");

        if (refresh is null)
            return;

        CancellationTokenSource? activeDownload = null;
        CancelDownload.Click += (_, _) => activeDownload?.Cancel();
        Download.Click += async (_, _) =>
        {
            if (activeDownload is not null)
                return;

            using var cancellation = new CancellationTokenSource();
            activeDownload = cancellation;
            Download.IsEnabled = false;
            CancelDownload.IsVisible = true;
            DownloadStatus.IsVisible = false;

            string outcome;
            try
            {
                using var progress = userInterface?.ShowStatusProgressBar(100, translations.Get("options.downloading"));
                outcome = await refresh.DownloadNowAsync(cancellation.Token, progress is null ? null : progress.Report)
                    ? "options.download_complete" : "options.download_busy";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                outcome = "options.download_canceled";
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or
                InvalidDataException or UnauthorizedAccessException)
            {
                outcome = "options.download_failed";
            }
            catch (Exception exception)
            {
                PluginFailure.Publish(typeof(ImdbMetadataPlugin), "refresh", exception);
                outcome = "options.download_failed";
            }
            finally
            {
                activeDownload = null;
                CancelDownload.IsVisible = false;
                Download.IsEnabled = true;
            }

            ShowStatus(outcome);
        };

        void ShowStatus(string key)
        {
            DownloadStatus.Text = translations.Get(key);
            DownloadStatus.IsVisible = true;
        }
    }

    internal ImdbRefreshSchedule SelectedSchedule => Schedule.SelectedIndex >= 0
        ? (ImdbRefreshSchedule)Schedule.SelectedIndex : ImdbRefreshSchedule.Manual;
}
