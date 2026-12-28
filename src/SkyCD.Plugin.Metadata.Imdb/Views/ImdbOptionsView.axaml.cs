using Avalonia.Automation;
using Avalonia.Controls;
using Microsoft.Data.Sqlite;
using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.Plugin.Metadata.Imdb.Sources;
using SkyCD.SDK.Localization;
using SkyCD.UI.Dialogs;
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SkyCD.Plugin.Metadata.Imdb.Views;

internal sealed partial class ImdbOptionsView : UserControl
{
    internal ImdbOptionsView(ImdbRefreshSchedule saved, ITranslationService translations, ImdbRefreshTask? refresh)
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
        RefreshHelp.Text = translations.Get("options.refresh_help");

        if (refresh is null)
            return;

        Download.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not Window)
                return;

            Download.IsEnabled = false;
            DownloadStatus.IsVisible = false;
            using var cancellation = new CancellationTokenSource();
            var shown = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dialogClosed = ContentDialog.ShowAsync(translations.Get("options.download_title"), 400, 180, close =>
            {
                var content = new ImdbDownloadView(translations, cancellation);
                shown.SetResult(close);
                return content;
            });

            string? outcome = null;
            try
            {
                if (await Task.WhenAny(shown.Task, dialogClosed) == dialogClosed)
                    return;

                outcome = await refresh.DownloadNowAsync(cancellation.Token)
                    ? "options.download_complete" : "options.download_busy";
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                outcome = "options.download_canceled";
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or
                InvalidDataException or UnauthorizedAccessException or SqliteException)
            {
                outcome = "options.download_failed";
            }
            finally
            {
                if (!dialogClosed.IsCompleted && shown.Task.IsCompletedSuccessfully)
                    (await shown.Task)();
                await dialogClosed;
                Download.IsEnabled = true;
            }

            if (outcome is not null)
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
