using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using RetroInboxWidget.Services;

namespace RetroInboxWidget.Views;

public partial class EOfficeLoginWindow : Window
{
    private readonly EOfficeWebViewService _eOfficeService;
    private readonly DispatcherTimer _pollTimer;
    private bool _checking;

    public EOfficeLoginWindow(EOfficeWebViewService eOfficeService)
    {
        InitializeComponent();
        _eOfficeService = eOfficeService;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pollTimer.Tick += async (_, _) => await CheckIfLoggedInAsync();

        Loaded += EOfficeLoginWindow_Loaded;
        Closed += (_, _) => _pollTimer.Stop();
    }

    private async void EOfficeLoginWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var env = await _eOfficeService.GetSharedEnvironmentAsync();
            await LoginWebView.EnsureCoreWebView2Async(env);
            LoginWebView.CoreWebView2.SourceChanged += (_, _) =>
            {
                StatusText.Text = LoginWebView.CoreWebView2.Source ?? string.Empty;
            };
            LoginWebView.CoreWebView2.Navigate(EOfficeWebViewService.InboxUrl);
            _pollTimer.Start();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Could not start WebView2: {ex.Message}";
        }
    }

    private async Task CheckIfLoggedInAsync()
    {
        if (_checking || LoginWebView.CoreWebView2 is null) return;
        _checking = true;

        try
        {
            var source = LoginWebView.CoreWebView2.Source ?? string.Empty;
            if (!source.Contains("eofficev2.um.ac.id/inbox_mahasiswa", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var raw = await LoginWebView.CoreWebView2.ExecuteScriptAsync(
                "document.querySelector('#inbox tbody tr') ? 'ready' : 'waiting'");
            var result = JsonSerializer.Deserialize<string>(raw);
            if (result == "ready")
            {
                _pollTimer.Stop();
                StatusText.Text = "Signed in. Returning to widget.";
                DialogResult = true;
                Close();
            }
        }
        catch
        {
            // Keep polling while redirects settle.
        }
        finally
        {
            _checking = false;
        }
    }

    private void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        if (LoginWebView.CoreWebView2 is not null)
        {
            LoginWebView.CoreWebView2.Navigate(EOfficeWebViewService.InboxUrl);
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
