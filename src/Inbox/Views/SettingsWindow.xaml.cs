using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Inbox.Core.Models;
using Inbox.Services;

namespace Inbox.Views;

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
        SourceInitialized += (_, _) => DesktopPinService.ApplyDwmRetroFrame(this);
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

            SeparateCodesCheckBox.IsChecked = _app.Config.SeparateVerificationTab;
            SplitViewCheckBox.IsChecked = _app.Config.SplitViewEnabled;
            LockPositionCheckBox.IsChecked = _app.Config.LockPosition;
            AutoStartCheckBox.IsChecked = _app.Config.AutoStartWithWindows;
            NotificationsCheckBox.IsChecked = _app.Config.NotificationsEnabled;
        }
        finally
        {
            _loading = false;
        }
    }

    private sealed class AccountRowVm
    {
        public GmailAccountConfig Account { get; }
        public string DisplayLabel => Account.DisplayLabel;
        public bool IsConnected { get; }
        public string StatusText => IsConnected
            ? (string.IsNullOrWhiteSpace(Account.Email) ? "Connected" : Account.Email)
            : "Not connected";
        public bool CanRemove =>
            !string.Equals(Account.Key, "campus", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Account.Key, "personal", StringComparison.OrdinalIgnoreCase);
        public Visibility CanRemoveVisibility => CanRemove ? Visibility.Visible : Visibility.Collapsed;

        public AccountRowVm(GmailAccountConfig account, bool isConnected)
        {
            Account = account;
            IsConnected = isConnected;
        }
    }

    private void RefreshAccountLabels()
    {
        var rows = _app.Config.GmailAccounts
            .Select(a => new AccountRowVm(a, _app.GmailService.IsAccountAuthorized(a.Key)))
            .ToList();
        GmailAccountsList.ItemsSource = rows;
    }

    private async void AccountConnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is AccountRowVm row)
        {
            await ConnectGmailAsync(row.Account, btn);
        }
    }

    private async void AccountDisconnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is AccountRowVm row)
        {
            await DisconnectGmailAsync(row.Account.Key);
        }
    }

    private void AccountRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.DataContext is AccountRowVm row)
        {
            _ = _app.GmailService.DisconnectAccountAsync(row.Account.Key);
            _app.Cache.DeleteGmailAccountItems(row.Account.Key);
            _app.ConfigService.RemovePersonalAccount(_app.Config, row.Account.Key);
            _mainWindow.BuildGmailAccountChips();
            _mainWindow.ReloadViewsFromCache();
            RefreshAccountLabels();
            StatusText.Text = $"Removed {row.DisplayLabel}.";
        }
    }

    private void AddPersonalAccount_Click(object sender, RoutedEventArgs e)
    {
        var added = _app.ConfigService.AddPersonalAccount(_app.Config);
        _mainWindow.BuildGmailAccountChips();
        RefreshAccountLabels();
        StatusText.Text = $"Added {added.DisplayLabel}. Click Connect to sign in (remember to add the email as a Test user in Google Cloud Console).";
    }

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
                _mainWindow.BuildGmailAccountChips();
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
        _mainWindow.BuildGmailAccountChips();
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

        var modeChanged =
            _app.Config.SplitViewEnabled != (SplitViewCheckBox.IsChecked == true) ||
            _app.Config.SeparateVerificationTab != (SeparateCodesCheckBox.IsChecked == true);

        _app.Config.SeparateVerificationTab = SeparateCodesCheckBox.IsChecked == true;
        _app.Config.SplitViewEnabled = SplitViewCheckBox.IsChecked == true;
        _app.Config.LockPosition = LockPositionCheckBox.IsChecked == true;
        _app.Config.AutoStartWithWindows = AutoStartCheckBox.IsChecked == true;
        _app.Config.NotificationsEnabled = NotificationsCheckBox.IsChecked == true;

        _app.ConfigService.SaveConfig(_app.Config);
        StartupAndTrayService.SetAutoStart(_app.Config.AutoStartWithWindows);
        _mainWindow.ApplyConfigChanges(viewModeChanged: modeChanged);

        StatusText.Text = "Settings saved.";
        Close();
    }

    private void TestToast_Click(object sender, RoutedEventArgs e)
    {
        _app.NotificationService.ShowTestToast();
        StatusText.Text = "Sent a test notification.";
    }

    private void CreateShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (StartupAndTrayService.CreateDesktopShortcut(out var path, out var error))
        {
            StatusText.Text = $"Desktop shortcut created: {path}";
        }
        else
        {
            StatusText.Text = $"Could not create shortcut: {error}";
        }
    }

    private void ExitWidget_Click(object sender, RoutedEventArgs e) => _app.ExitCleanly();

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
