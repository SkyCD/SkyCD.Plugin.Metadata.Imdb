using Avalonia.Automation;
using Avalonia.Controls;
using SkyCD.SDK.Localization;
using System.Threading;

namespace SkyCD.Plugin.Metadata.Imdb.Views;

internal sealed partial class ImdbDownloadView : UserControl
{
    internal ImdbDownloadView(ITranslationService translations, CancellationTokenSource cancellation)
    {
        InitializeComponent();
        StatusText.Text = translations.Get("options.downloading");
        DownloadProgress.SetValue(AutomationProperties.NameProperty, StatusText.Text);
        CancelDownload.Content = translations.Get("options.cancel");
        CancelDownload.Click += (_, _) => cancellation.Cancel();
        DetachedFromVisualTree += (_, _) => cancellation.Cancel();
    }
}
