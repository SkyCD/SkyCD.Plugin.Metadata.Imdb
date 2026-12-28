using Avalonia.Automation;
using Avalonia.Controls;
using SkyCD.SDK.Localization;
using System.Threading;

namespace SkyCD.Plugin.Metadata.Imdb.Views;

internal sealed partial class ImdbDownloadWindow : Window
{
    internal ImdbDownloadWindow(ITranslationService translations, CancellationTokenSource cancellation)
    {
        InitializeComponent();
        Title = translations.Get("options.download_title");
        StatusText.Text = translations.Get("options.downloading");
        DownloadProgress.SetValue(AutomationProperties.NameProperty, StatusText.Text);
        CancelDownload.Content = translations.Get("options.cancel");
        CancelDownload.Click += (_, _) => cancellation.Cancel();
        Closing += (_, _) => cancellation.Cancel();
    }
}
