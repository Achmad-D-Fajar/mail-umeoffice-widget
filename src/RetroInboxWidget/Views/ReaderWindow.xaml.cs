using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Services;

namespace RetroInboxWidget.Views;

public partial class ReaderWindow : Window
{
    private readonly App _app;
    private readonly GmailItem? _gmailItem;
    private readonly EOfficeItem? _eOfficeItem;
    private bool _preferPlainText;
    private bool _webViewReady;

    public event Action? ItemStateChanged;

    public ReaderWindow(App app, GmailItem item)
    {
        InitializeComponent();
        _app = app;
        _gmailItem = item;
        ConfigureGmailHeader(item);
        Loaded += ReaderWindow_Loaded;
    }

    public ReaderWindow(App app, EOfficeItem item)
    {
        InitializeComponent();
        _app = app;
        _eOfficeItem = item;
        ConfigureEOfficeHeader(item);
        Loaded += ReaderWindow_Loaded;
    }

    private void ConfigureGmailHeader(GmailItem item)
    {
        var receivingEmail = !string.IsNullOrWhiteSpace(item.AccountEmail) ? item.AccountEmail : item.SourceBadge;
        WindowTitleText.Text = receivingEmail;
        SourceBadgeText.Text = receivingEmail;
        SourceBadgeBorder.ToolTip = receivingEmail;
        var isCampus = string.Equals(item.AccountType, "campus", StringComparison.OrdinalIgnoreCase);
        SourceBadgeBorder.Background = (System.Windows.Media.Brush)FindResource(isCampus ? "BadgeCampusBrush" : "BadgePersonalBrush");
        SourceBadgeText.Foreground = (System.Windows.Media.Brush)FindResource(isCampus ? "BadgeCampusTextBrush" : "BadgePersonalTextBrush");

        SubjectTextBlock.Text = item.Subject;
        DateTextBlock.Text = item.ReceivedAtUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm");
        MetaPrimaryText.Text = $"From: {item.SenderName} <{item.SenderEmail}>";
        MetaSecondaryText.Text = $"Account: {item.AccountEmail}    Rule: {item.MatchedRule}";
        ToggleReadButton.Content = item.IsUnread ? "Mark read" : "Mark unread";
        OpenBrowserButton.Content = "Open in browser";

        TogglePlainTextButton.Visibility = Visibility.Visible;
        PrioritizeSenderButton.Visibility = Visibility.Visible;
        IgnoreSenderButton.Visibility = Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(item.ExtractedCode))
        {
            CopyCodeButton.Content = $"Copy code ({item.ExtractedCode})";
            CopyCodeButton.Visibility = Visibility.Visible;
        }
    }

    private void ConfigureEOfficeHeader(EOfficeItem item)
    {
        WindowTitleText.Text = "E-Office UM";
        SourceBadgeText.Text = "E-Office";
        SourceBadgeBorder.Background = (System.Windows.Media.Brush)FindResource("BadgeEOfficeBrush");
        SourceBadgeText.Foreground = (System.Windows.Media.Brush)FindResource("BadgeEOfficeTextBrush");

        SubjectTextBlock.Text = item.Subject;
        DateTextBlock.Text = item.DateText;
        MetaPrimaryText.Text = $"Sender: {item.Sender}";
        var tags = item.Categories.Count > 0 ? string.Join(", ", item.Categories) : "Uncategorized";
        MetaSecondaryText.Text = $"Number: {(string.IsNullOrWhiteSpace(item.LetterNumber) ? "None" : item.LetterNumber)}    Categories: {tags}";

        ToggleReadButton.Content = item.IsRead ? "Mark unread" : "Mark read";
        OpenBrowserButton.Content = "Open PDF in browser";
        OpenBrowserButton.IsEnabled = !string.IsNullOrWhiteSpace(item.FileSuratUrl);
        OpenInboxButton.Visibility = Visibility.Visible;

        if (!string.IsNullOrWhiteSpace(item.LampiranUrl))
        {
            OpenLampiranButton.Visibility = Visibility.Visible;
        }
    }

    private async void ReaderWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ShowOverlay("Loading preview");
        try
        {
            var env = await _app.EOfficeService.GetSharedEnvironmentAsync();
            await ContentWebView.EnsureCoreWebView2Async(env);
            _webViewReady = true;

            ContentWebView.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                OpenExternalUrl(args.Uri);
            };

            if (_gmailItem is not null)
            {
                ContentWebView.CoreWebView2.NavigationStarting += (_, args) =>
                {
                    if (args.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                        args.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        args.Cancel = true;
                        OpenExternalUrl(args.Uri);
                    }
                };

                RenderGmailBody();
                HideOverlay();
                StatusText.Text = "Ready";
            }
            else if (_eOfficeItem is not null)
            {
                if (!string.IsNullOrWhiteSpace(_eOfficeItem.FileSuratUrl))
                {
                    ContentWebView.CoreWebView2.Navigate(_eOfficeItem.FileSuratUrl);
                    HideOverlay();
                    StatusText.Text = _eOfficeItem.FileSuratUrl;
                }
                else
                {
                    ShowOverlay("No PDF file is attached to this letter.");
                    StatusText.Text = "No file attached";
                }
            }
        }
        catch (Exception ex)
        {
            ShowOverlay($"Could not initialize preview: {ex.Message}. Use Open in browser instead.");
            StatusText.Text = "Preview unavailable";
        }
    }

    private void RenderGmailBody()
    {
        if (!_webViewReady || _gmailItem is null) return;
        var html = ReaderHtmlTemplate.BuildEmailDocument(_gmailItem, _app.ThemeManager.CurrentTheme, _preferPlainText);
        ContentWebView.CoreWebView2.NavigateToString(html);
    }

    private async void ToggleReadButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleReadButton.IsEnabled = false;
        try
        {
            if (_gmailItem is not null)
            {
                var markAsRead = _gmailItem.IsUnread;
                var account = _app.Config.GmailAccounts.FirstOrDefault(a => a.Key == _gmailItem.AccountKey);
                var synced = account is not null && await _app.GmailService.SetReadStateAsync(account, _gmailItem.MessageId, markAsRead);
                _gmailItem.IsUnread = !markAsRead;
                _app.Cache.UpdateGmailReadState(_gmailItem.AccountKey, _gmailItem.MessageId, _gmailItem.IsUnread);
                ItemStateChanged?.Invoke();

                if (markAsRead)
                {
                    Close();
                    return;
                }

                ToggleReadButton.Content = "Mark read";
                StatusText.Text = synced ? "Marked unread locally and synced with Gmail." : "Marked unread locally.";
            }
            else if (_eOfficeItem is not null)
            {
                _eOfficeItem.IsRead = !_eOfficeItem.IsRead;
                _app.Cache.SetEOfficeReadState(_eOfficeItem.ItemKey, _eOfficeItem.IsRead);
                ItemStateChanged?.Invoke();

                if (_eOfficeItem.IsRead)
                {
                    Close();
                    return;
                }

                ToggleReadButton.Content = "Mark read";
                StatusText.Text = "Marked unread locally.";
            }
        }
        finally
        {
            ToggleReadButton.IsEnabled = true;
        }
    }

    private void OpenBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        var url = _gmailItem?.WebUrl ?? _eOfficeItem?.FileSuratUrl;
        OpenExternalUrl(url);
    }

    private void OpenLampiranButton_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalUrl(_eOfficeItem?.LampiranUrl);
    }

    private void OpenInboxButton_Click(object sender, RoutedEventArgs e)
    {
        OpenExternalUrl(EOfficeWebViewService.InboxUrl);
    }

    private void CopyCodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gmailItem is null || string.IsNullOrWhiteSpace(_gmailItem.ExtractedCode)) return;
        try
        {
            System.Windows.Clipboard.SetText(_gmailItem.ExtractedCode);
            StatusText.Text = $"Copied code {_gmailItem.ExtractedCode}.";
        }
        catch
        {
            StatusText.Text = "Clipboard busy.";
        }
    }

    private void TogglePlainTextButton_Click(object sender, RoutedEventArgs e)
    {
        _preferPlainText = !_preferPlainText;
        TogglePlainTextButton.Content = _preferPlainText ? "Formatted view" : "Plain text";
        RenderGmailBody();
    }

    private void PrioritizeSenderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gmailItem is null) return;
        _app.ConfigService.AddSenderPriorityOverride(_gmailItem.SenderEmail);
        _app.ReloadFilters();
        StatusText.Text = $"Added {_gmailItem.SenderEmail} to priority senders.";
        ItemStateChanged?.Invoke();
    }

    private void IgnoreSenderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_gmailItem is null) return;
        _app.ConfigService.AddSenderIgnoreOverride(_gmailItem.SenderEmail);
        _app.Cache.DeleteGmailBySender(_gmailItem.SenderEmail);
        _app.ReloadFilters();
        StatusText.Text = $"Ignored {_gmailItem.SenderEmail}.";
        ItemStateChanged?.Invoke();
    }

    private void ShowOverlay(string text)
    {
        OverlayText.Text = text;
        ContentMessageOverlay.Visibility = Visibility.Visible;
    }

    private void HideOverlay()
    {
        ContentMessageOverlay.Visibility = Visibility.Collapsed;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    public static void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors.
        }
    }
}
