using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Simple;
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
        var before = Path.Combine(AppContext.BaseDirectory, "previous");
        var after = Path.Combine(AppContext.BaseDirectory, "selected");
        var database = new ImdbSettingsDatabase(before);
        var plugin = new ImdbMetadataPlugin(new RecordingTranslationService(), database);
        var page = Assert.Single(plugin.ConfigurationPages).Value;
        using var session = await page.CreatePageAsync();
        var view = Assert.IsAssignableFrom<UserControl>(session.Content);
        using var window = new TestWindow(view);
        var folder = view.FindControl<TextBox>("DatasetFolder")!;
        var refresh = view.FindControl<CheckBox>("DailyRefresh")!;
        var browse = view.FindControl<Button>("Browse")!;
        Assert.Equal(before, folder.Text);
        Assert.False(refresh.IsChecked);
        Assert.False(session.IsChanged);
        Assert.True(folder.Bounds.Right <= browse.Bounds.Left);

        folder.Text = "relative";
        Assert.False(await session.ValidateAsync());
        folder.Text = after;
        refresh.IsChecked = true;
        Assert.True(await session.ValidateAsync());
        Assert.True(session.IsChanged);
        Assert.Equal(before, database.Settings.Get().DatasetDirectory);

        var latest = database.Settings.Get();
        latest.LastSuccessfulImportUtc = "2026-12-01T00:00:00.0000000+00:00";
        database.Settings.Save(latest);

        await session.CommitAsync();
        Assert.False(session.IsChanged);
        Assert.Equal(after, database.Settings.Get().DatasetDirectory);
        Assert.True(database.Settings.Get().DailyRefreshEnabled);
        Assert.Null(database.Settings.Get().LastSuccessfulImportUtc);

        folder.Text = "";
        refresh.IsChecked = false;
        await session.AbortAsync();
        Assert.Equal(after, database.Settings.Get().DatasetDirectory);
        Assert.True(database.Settings.Get().DailyRefreshEnabled);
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
