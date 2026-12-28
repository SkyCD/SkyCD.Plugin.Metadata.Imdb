using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Simple;
using SkyCD.Plugin.Metadata.Imdb.Configuration;
using SkyCD.Plugin.Metadata.Imdb.Sources;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SkyCD.Plugin.Metadata.Imdb.Tests;

public static class ImdbOptionsTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApplication>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    private sealed class TestApplication : Application
    {
        public override void Initialize()
        {
            Styles.Add(new SimpleTheme());
            Resources["SkySpaceSm"] = 8d;
            Resources["SkySpaceMd"] = 12d;
            Resources["SkyInsetLg"] = new Thickness(16);
        }
    }
}

public sealed class ImdbOptionsTests
{
    [Fact]
    public async Task OptionsValidatesAndCommitsOnlySavedEdits()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(ImdbOptionsTestApp));
        await session.Dispatch(async () =>
        {
            await VerifyOptionsAsync();
            return true;
        }, CancellationToken.None);
    }

    private static async Task VerifyOptionsAsync()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"options-{Guid.NewGuid():N}");
        try
        {
            await VerifyOptionsAsync(directory);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task VerifyOptionsAsync(string directory)
    {
        var database = new ImdbSettingsDatabase();
        var http = new ImdbMetadataPluginTests.DatasetHttpClient(url => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Compress(url.AbsolutePath.EndsWith(ImdbDataset.RatingsFile, StringComparison.Ordinal)
                ? "tconst\taverageRating\tnumVotes\ntt0133093\t8.7\t1234\n"
                : "tconst\ttitleType\tprimaryTitle\toriginalTitle\tisAdult\tstartYear\tendYear\truntimeMinutes\tgenres\n" +
                  "tt0133093\tmovie\tThe Matrix\tThe Matrix\t0\t1999\t\\N\t136\tAction,Sci-Fi\n"))
        });
        var refresh = new ImdbRefreshTask(http, new ImdbMetadataPluginTests.OnlineNetwork(), database, directory);
        var plugin = new ImdbMetadataPlugin(new RecordingTranslationService(), database, directory, refresh: refresh);
        var page = Assert.Single(plugin.ConfigurationPages).Value;
        using var session = await page.CreatePageAsync();
        var view = Assert.IsAssignableFrom<UserControl>(session.Content);
        using var window = new TestWindow(view);
        var schedule = view.FindControl<ComboBox>("Schedule")!;
        var button = view.FindControl<Button>("Download")!;
        var status = view.FindControl<TextBlock>("DownloadStatus")!;
        Assert.Empty(window.Owner.OwnedWindows);
        Assert.Equal(0, schedule.SelectedIndex);
        Assert.Equal(4, schedule.ItemCount);
        Assert.False(session.IsChanged);
        Assert.True(schedule.Bounds.Bottom <= button.Bounds.Top);

        schedule.SelectedIndex = (int)ImdbRefreshSchedule.Weekly;
        Assert.True(session.IsChanged);
        Assert.Equal(ImdbRefreshSchedule.Manual, database.Settings.Get().EffectiveSchedule);

        var complete = WaitForStatus("options.download_complete");
        Click(button);
        var dialog = Assert.Single(window.Owner.OwnedWindows);
        Assert.True(dialog.FindControl<ProgressBar>("DownloadProgress")!.IsIndeterminate);
        Assert.True(dialog.FindControl<Button>("CancelDownload")!.IsVisible);
        Assert.False(button.IsEnabled);
        await complete;
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal(ImdbRefreshSchedule.Manual, database.Settings.Get().EffectiveSchedule);
        var imported = database.Settings.Get().LastSuccessfulImportUtc;
        Assert.NotNull(imported);
        Assert.True(button.IsEnabled);
        Assert.Empty(window.Owner.OwnedWindows);

        http.ReturnUnavailable = true;
        var failed = WaitForStatus("options.download_failed");
        Click(button);
        await failed;
        Assert.True(button.IsEnabled);
        Assert.Empty(window.Owner.OwnedWindows);

        http.ReturnUnavailable = false;
        http.WaitForCancellation = true;
        var canceled = WaitForStatus("options.download_canceled");
        Click(button);
        var cancel = Assert.Single(window.Owner.OwnedWindows).FindControl<Button>("CancelDownload")!;
        Click(cancel);
        await canceled;
        Assert.Empty(window.Owner.OwnedWindows);
        Assert.Equal(imported, database.Settings.Get().LastSuccessfulImportUtc);

        await session.CommitAsync();
        Assert.False(session.IsChanged);
        Assert.Equal(ImdbRefreshSchedule.Weekly, database.Settings.Get().EffectiveSchedule);
        Assert.Equal(imported, database.Settings.Get().LastSuccessfulImportUtc);

        schedule.SelectedIndex = (int)ImdbRefreshSchedule.Manual;
        await session.AbortAsync();
        Assert.Equal(ImdbRefreshSchedule.Weekly, database.Settings.Get().EffectiveSchedule);

        Task WaitForStatus(string key)
        {
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            status.PropertyChanged += (_, change) =>
            {
                if (change.Property == TextBlock.TextProperty && status.Text == key)
                    reached.TrySetResult();
            };
            return reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        static void Click(Button control) =>
            control.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    }

    private static byte[] Compress(string text)
    {
        using var buffer = new MemoryStream();
        using (var writer = new StreamWriter(new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true)))
            writer.Write(text);
        return buffer.ToArray();
    }

    private sealed class TestWindow : IDisposable
    {
        internal Window Owner { get; }

        internal TestWindow(Control content)
        {
            Owner = new Window { Width = 360, Height = 240, Content = content };
            Owner.Show();
        }

        public void Dispose() => Owner.Close();
    }
}
