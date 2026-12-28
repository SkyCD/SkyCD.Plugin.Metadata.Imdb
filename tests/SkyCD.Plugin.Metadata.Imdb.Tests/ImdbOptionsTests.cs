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
        var progress = view.FindControl<ProgressBar>("DownloadProgress")!;
        Assert.False(progress.IsVisible);
        Assert.Equal(0, schedule.SelectedIndex);
        Assert.Equal(4, schedule.ItemCount);
        Assert.False(session.IsChanged);
        Assert.True(schedule.Bounds.Bottom <= button.Bounds.Top);

        schedule.SelectedIndex = (int)ImdbRefreshSchedule.Weekly;
        Assert.True(session.IsChanged);
        Assert.Equal(ImdbRefreshSchedule.Manual, database.Settings.Get().EffectiveSchedule);

        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        status.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBlock.TextProperty && status.Text == "options.download_complete")
                complete.TrySetResult();
        };
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(progress.IsVisible);
        Assert.True(progress.IsIndeterminate);
        Assert.False(button.IsEnabled);
        await complete.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal(ImdbRefreshSchedule.Manual, database.Settings.Get().EffectiveSchedule);
        var imported = database.Settings.Get().LastSuccessfulImportUtc;
        Assert.NotNull(imported);
        Assert.True(button.IsEnabled);
        Assert.False(progress.IsVisible);

        http.ReturnUnavailable = true;
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("options.download_failed", status.Text);
        Assert.True(button.IsEnabled);
        Assert.False(progress.IsVisible);

        await session.CommitAsync();
        Assert.False(session.IsChanged);
        Assert.Equal(ImdbRefreshSchedule.Weekly, database.Settings.Get().EffectiveSchedule);
        Assert.Equal(imported, database.Settings.Get().LastSuccessfulImportUtc);

        schedule.SelectedIndex = (int)ImdbRefreshSchedule.Manual;
        await session.AbortAsync();
        Assert.Equal(ImdbRefreshSchedule.Weekly, database.Settings.Get().EffectiveSchedule);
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
        private readonly Window window;

        internal TestWindow(Control content)
        {
            window = new Window { Width = 360, Height = 240, Content = content };
            window.Show();
        }

        public void Dispose() => window.Close();
    }
}
