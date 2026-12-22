using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Services;

namespace RetroInboxWidget.Views;

public partial class SettingsWindow : Window
{
    private readonly App _app;
    private readonly MainWindow _mainWindow;
    private bool _loading;

    public SettingsWindow(App app, MainWindow mainWindow)
    {
        InitializeComponent();
        _app = app;
        _mainWindow = mainWindow;
        LoadState();
    }

    private void LoadState()
    {
        _loading = true;
        try
        {
            var hasCreds = _app.GmailService.HasCredentialsFile();
            CredentialsStatusText.Text = hasCreds
                ? $"credentials.json found in {_app.Paths.BaseDir}"
                : $"Missing credentials.json. Place your Google Cloud Desktop OAuth file inside {_app.Paths.BaseDir}";

            RefreshAccountLabels();

            var themes = _app.ConfigService.LoadAvailableThemes();
            ThemeComboBox.ItemsSource = themes;
            ThemeComboBox.SelectedValue = _app.Config.ThemeName;

            GmailRefreshBox.Text = _app.Config.GmailRefreshMinutes.ToString();
            EOfficeRefreshBox.Text = _app.Config.EOfficeRefreshMinutes.ToString();

            foreach (ComboBoxItem item in PinModeComboBox.Items)
            {
                if (string.Equals(item.Tag?.ToString(), _app.Config.PinMode, StringComparison.OrdinalIgnoreCase))
                {
                    PinModeComboBox.SelectedItem = item;
                    break;
                }
            }

            LockPositionCheckBox.IsChecked = _app.Config.LockPosition;
            AutoStartCheckBox.IsChecked = _app.Config.AutoStartWithWindows;
            NotificationsCheckBox.IsChecked = _app.Config.NotificationsEnabled;
        }
        finally
        {
            _loading = false;
        }
    }

    private void RefreshAccountLabels()
    {
        var campus = GetOrCreateAccount("campus", "Campus", "campus");
        var personal = GetOrCreateAccount("personal", "Personal", "personal");

        var campusConnected = _app.GmailService.IsAccountAuthorized(campus.Key);
        var personalConnected = _app.GmailService.IsAccountAuthorized(personal.Key);

        CampusStatusText.Text = campusConnected
            ? (string.IsNullOrWhiteSpace(campus.Email) ? "Connected" : campus.Email)
            : "Not connected";
        CampusDisconnectButton.IsEnabled = campusConnected;

        PersonalStatusText.Text = personalConnected
            ? (string.IsNullOrWhiteSpace(personal.Email) ? "Connected" : personal.Email)
            : "Not connected";
        PersonalDisconnectButton.IsEnabled = personalConnected;
    }

    private GmailAccountConfig GetOrCreateAccount(string key, string label, string type)
    {
        var acct = _app.Config.GmailAccounts.FirstOrDefault(a => a.Key == key);
        if (acct is null)
        {
            acct = new GmailAccountConfig { Key = key, DisplayLabel = label, AccountType = type, Enabled = true };
            _app.Config.GmailAccounts.Add(acct);
        }
        return acct;
    }

    private async void CampusConnect_Click(object sender, RoutedEventArgs e) =>
        await ConnectGmailAsync(GetOrCreateAccount("campus", "Campus", "campus"), CampusConnectButton);

    private async void PersonalConnect_Click(object sender, RoutedEventArgs e) =>
        await ConnectGmailAsync(GetOrCreateAccount("personal", "Personal", "personal"), PersonalConnectButton);

    private async Task ConnectGmailAsync(GmailAccountConfig account, System.Windows.Controls.Button btn)
    {
        btn.IsEnabled = false;
        StatusText.Text = $"Opening browser to authorize {account.DisplayLabel} Gmail...";
        try
        {
            var result = await _app.GmailService.AuthorizeAndSyncAsync(account, _app.Filters);
            if (result.Success)
            {
                account.Email = result.AccountEmail;
                _app.ConfigService.SaveConfig(_app.Config);
                _app.Cache.ReplaceGmailAccountItems(account.Key, result.Items);
                _mainWindow.ReloadViewsFromCache();
                StatusText.Text = $"Connected {account.Email} ({result.Items.Count} important emails synced).";
            }
            else
            {
                StatusText.Text = result.ErrorMessage;
            }
        }
        finally
        {
            btn.IsEnabled = true;
            RefreshAccountLabels();
        }
    }

    private async void CampusDisconnect_Click(object sender, RoutedEventArgs e) =>
        await DisconnectGmailAsync("campus");

    private async void PersonalDisconnect_Click(object sender, RoutedEventArgs e) =>
        await DisconnectGmailAsync("personal");

    private async Task DisconnectGmailAsync(string accountKey)
    {
        await _app.GmailService.DisconnectAccountAsync(accountKey);
        _app.Cache.DeleteGmailAccountItems(accountKey);
        var acct = _app.Config.GmailAccounts.FirstOrDefault(a => a.Key == accountKey);
        if (acct is not null)
        {
            acct.Email = string.Empty;
        }
        _app.ConfigService.SaveConfig(_app.Config);
        _mainWindow.ReloadViewsFromCache();
        RefreshAccountLabels();
        StatusText.Text = $"Disconnected {accountKey} Gmail.";
    }

    private async void EOfficeSignIn_Click(object sender, RoutedEventArgs e)
    {
        var loginWin = new EOfficeLoginWindow(_app.EOfficeService) { Owner = this };
        if (loginWin.ShowDialog() == true)
        {
            StatusText.Text = "Signed in to E-Office. Syncing letters...";
            await _mainWindow.SyncEOfficeAsync(resetToInitial: true);
            StatusText.Text = "E-Office sync finished.";
        }
    }

    private async void EOfficeClear_Click(object sender, RoutedEventArgs e)
    {
        await _mainWindow.ClearEOfficeSessionAsync();
        StatusText.Text = "Cleared E-Office browser session.";
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ThemeComboBox.SelectedValue is string themeName)
        {
            _app.Config.ThemeName = themeName;
            _app.ThemeManager.ApplyTheme(themeName);
            _app.ConfigService.SaveConfig(_app.Config);
            StatusText.Text = $"Applied theme: {themeName}";
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(GmailRefreshBox.Text.Trim(), out var gmailMins))
        {
            _app.Config.GmailRefreshMinutes = Math.Clamp(gmailMins, 1, 120);
        }

        if (int.TryParse(EOfficeRefreshBox.Text.Trim(), out var eofficeMins))
        {
            _app.Config.EOfficeRefreshMinutes = Math.Clamp(eofficeMins, 5, 240);
        }

        if (PinModeComboBox.SelectedItem is ComboBoxItem pinItem && pinItem.Tag is string pinMode)
        {
            _app.Config.PinMode = pinMode;
        }

        _app.Config.LockPosition = LockPositionCheckBox.IsChecked == true;
        _app.Config.AutoStartWithWindows = AutoStartCheckBox.IsChecked == true;
        _app.Config.NotificationsEnabled = NotificationsCheckBox.IsChecked == true;

        _app.ConfigService.SaveConfig(_app.Config);
        StartupAndTrayService.SetAutoStart(_app.Config.AutoStartWithWindows);
        _mainWindow.ApplyConfigChanges();

        StatusText.Text = "Settings saved.";
        Close();
    }

    private void TestToast_Click(object sender, RoutedEventArgs e)
    {
        _app.NotificationService.ShowTestToast();
        StatusText.Text = "Sent a test notification.";
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        _app.Paths.EnsureDirectories();
        OpenPath(_app.Paths.BaseDir);
    }

    private void OpenThemesFolder_Click(object sender, RoutedEventArgs e)
    {
        _app.Paths.EnsureDirectories();
        OpenPath(_app.Paths.ThemesDir);
    }

    private void OpenReadme_Click(object sender, RoutedEventArgs e)
    {
        var candidate = Path.Combine(AppContext.BaseDirectory, "README.md");
        if (!File.Exists(candidate))
        {
            candidate = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "README.md"));
        }
        OpenPath(File.Exists(candidate) ? candidate : _app.Paths.BaseDir);
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open failures.
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
