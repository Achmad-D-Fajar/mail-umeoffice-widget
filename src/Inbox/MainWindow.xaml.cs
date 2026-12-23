using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Inbox.Core.Models;
using Inbox.Services;
using Inbox.ViewModels;
using Inbox.Views;

namespace Inbox;

public partial class MainWindow : Window
{
    private readonly App _app;
    private readonly DesktopPinService _pinService;
    private readonly DispatcherTimer _gmailTimer;
    private readonly DispatcherTimer _eOfficeTimer;

    private string _selectedCategory = "All";
    private int _eOfficeLastPageLoaded;
    private bool _suppressEOfficeFilter;
    private bool _applyingLayoutMode;
    private bool _allowClose;
    private bool _gmailSyncRunning;
    private bool _eOfficeSyncRunning;
    private DateTime? _lastGmailSync;
    private DateTime? _lastEOfficeSync;
    private string _lastGmailError = string.Empty;
    private string _lastEOfficeError = string.Empty;
    private bool _eOfficeNeedsLogin;

    public MainWindow(App app)
    {
        _app = app;
        Resources["BoolToVis"] = new BooleanToVisibilityConverter();

        InitializeComponent();

        _pinService = new DesktopPinService(this);
        _gmailTimer = new DispatcherTimer();
        _gmailTimer.Tick += async (_, _) => await SyncGmailAllAsync();

        _eOfficeTimer = new DispatcherTimer();
        _eOfficeTimer.Tick += async (_, _) => await SyncEOfficeAsync(resetToInitial: false);

        Left = _app.Config.WindowLeft;
        Top = _app.Config.WindowTop;
        Width = _app.Config.WindowWidth;
        Height = _app.Config.WindowHeight;

        SourceInitialized += (_, _) =>
        {
            _pinService.ClampToVirtualScreen();
            _pinService.Initialize(IsDesktopPinnedMode());
        };

        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        LocationChanged += (_, _) => SaveBoundsDeferred();
        SizeChanged += (_, _) => SaveBoundsDeferred();

        _app.ThemeManager.FiltersFileChanged += () =>
        {
            _app.ReloadFilters();
            BuildCategoryChips();
            ReloadViewsFromCache();
        };
        _app.ThemeManager.ThemeChanged += _ => ReloadViewsFromCache();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyLockVisualState();
        ApplyViewModeLayout(resizeWindow: false);
        ConfigureTimers();
        BuildGmailAccountChips();
        BuildCategoryChips();
        ReloadViewsFromCache();
        UpdateStatusBar();

        await RefreshAllAsync();
    }

    public void AllowCloseForExit() => _allowClose = true;

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            // Hide to tray instead of killing the widget unless Exit or session end was requested.
            e.Cancel = true;
            SaveWindowBounds();
            Hide();
        }
    }

    private bool IsDesktopPinnedMode() =>
        string.Equals(_app.Config.PinMode, "DesktopPinned", StringComparison.OrdinalIgnoreCase);

    private void ConfigureTimers()
    {
        _gmailTimer.Stop();
        _gmailTimer.Interval = TimeSpan.FromMinutes(Math.Clamp(_app.Config.GmailRefreshMinutes, 1, 120));
        _gmailTimer.Start();

        _eOfficeTimer.Stop();
        _eOfficeTimer.Interval = TimeSpan.FromMinutes(Math.Clamp(_app.Config.EOfficeRefreshMinutes, 5, 240));
        _eOfficeTimer.Start();
    }

    public async Task RefreshAllAsync()
    {
        await Task.WhenAll(
            SyncGmailAllAsync(),
            SyncEOfficeAsync(resetToInitial: _app.Cache.GetEOfficeTotalCount() == 0));
    }

    public async Task SyncGmailAllAsync()
    {
        if (_gmailSyncRunning) return;
        _gmailSyncRunning = true;
        UpdateStatusBar("Syncing Gmail");

        try
        {
            if (!_app.GmailService.HasCredentialsFile())
            {
                _lastGmailError = "Add credentials.json in Settings to connect your Gmail accounts.";
                ReloadViewsFromCache();
                return;
            }

            var errors = new List<string>();
            bool anySuccess = false;
            var newItems = new List<GmailItem>();

            foreach (var account in _app.Config.GmailAccounts.Where(a => a.Enabled))
            {
                if (!_app.GmailService.IsAccountAuthorized(account.Key))
                {
                    continue;
                }

                var result = await _app.GmailService.SyncAccountAsync(account, _app.Filters);
                if (result.Success)
                {
                    anySuccess = true;
                    if (!string.IsNullOrWhiteSpace(result.AccountEmail) && account.Email != result.AccountEmail)
                    {
                        account.Email = result.AccountEmail;
                        _app.ConfigService.SaveConfig(_app.Config);
                    }

                    var added = _app.Cache.ReplaceGmailAccountItems(account.Key, result.Items);
                    newItems.AddRange(added);
                }
                else if (!string.IsNullOrWhiteSpace(result.ErrorMessage))
                {
                    errors.Add(result.ErrorMessage);
                }
            }

            _lastGmailError = string.Join(" ", errors);
            if (anySuccess)
            {
                _lastGmailSync = DateTime.Now;
            }

            if (_app.Config.NotificationsEnabled)
            {
                foreach (var item in newItems.Take(4))
                {
                    var notifyKey = $"{item.AccountKey}:{item.MessageId}";
                    if (!_app.Cache.HasBeenNotified("gmail", notifyKey))
                    {
                        _app.Cache.MarkNotified("gmail", notifyKey);
                        _app.NotificationService.ShowNewEmailToast(item.SourceBadge, item.SenderName, item.Subject, notifyKey);
                    }
                }
            }

            ReloadViewsFromCache();
        }
        finally
        {
            _gmailSyncRunning = false;
            UpdateStatusBar();
        }
    }

    public async Task SyncEOfficeAsync(bool resetToInitial)
    {
        if (_eOfficeSyncRunning) return;
        _eOfficeSyncRunning = true;
        UpdateStatusBar("Syncing E-Office");

        try
        {
            var pages = resetToInitial ? Math.Clamp(_app.Config.EOfficeCachedPages, 1, 5) : 1;
            var result = await _app.EOfficeService.SyncFromHiddenWebViewAsync(
                BackgroundEOfficeWebView,
                _app.Filters,
                startPage: 1,
                pagesToFetch: pages);

            if (result.Success)
            {
                _eOfficeNeedsLogin = false;
                _lastEOfficeError = string.Empty;
                _lastEOfficeSync = DateTime.Now;
                _eOfficeLastPageLoaded = Math.Max(_eOfficeLastPageLoaded, result.LastPageFetched);
                LoadOlderButton.IsEnabled = result.HasMorePages;

                var newlyAdded = _app.Cache.UpsertEOfficeItems(result.Items);

                if (_app.Config.NotificationsEnabled && !resetToInitial)
                {
                    foreach (var letter in newlyAdded.Where(x => _app.Classifier.ShouldNotify(x, _app.Filters)).Take(3))
                    {
                        if (!_app.Cache.HasBeenNotified("eoffice", letter.ItemKey))
                        {
                            _app.Cache.MarkNotified("eoffice", letter.ItemKey);
                            var label = letter.Categories.FirstOrDefault() ?? "Campus letter";
                            _app.NotificationService.ShowNewEOfficeToast(label, letter.Sender, letter.Subject, letter.ItemKey);
                        }
                    }
                }

                ReloadViewsFromCache();
            }
            else if (result.SessionExpired)
            {
                _eOfficeNeedsLogin = true;
                _lastEOfficeError = result.ErrorMessage;
                ReloadViewsFromCache();
            }
            else
            {
                _lastEOfficeError = result.ErrorMessage;
                ReloadViewsFromCache();
            }
        }
        finally
        {
            _eOfficeSyncRunning = false;
            UpdateStatusBar();
        }
    }

    public async Task ClearEOfficeSessionAsync()
    {
        await _app.EOfficeService.ClearSessionAsync(BackgroundEOfficeWebView);
        _eOfficeNeedsLogin = true;
        _lastEOfficeError = "Signed out of E-Office. Sign in again to refresh letters.";
        ReloadViewsFromCache();
    }

    public void ReloadViewsFromCache()
    {
        var separateCodes = _app.Config.SeparateVerificationTab;
        var selectedAccount = string.IsNullOrWhiteSpace(_app.Config.SelectedGmailAccountKey)
            ? null
            : _app.Config.SelectedGmailAccountKey;

        var isCodesTab = separateCodes && CodesTabRadio.IsChecked == true;
        var showUnread = UnreadTabRadio.IsChecked == true;

        var gmailItems = isCodesTab
            ? _app.Cache.GetVerificationGmailItems(selectedAccount)
            : _app.Cache.GetGmailItems(showUnread, selectedAccount, excludeVerification: separateCodes);

        var unreadCount = _app.Cache.GetGmailUnreadCount(selectedAccount, excludeVerification: separateCodes);
        var codesUnread = _app.Cache.GetVerificationUnreadCount(selectedAccount);
        var eOfficeUnread = _app.Cache.GetEOfficeUnreadCount();

        UnreadTabCount.Text = unreadCount > 0 ? $"({unreadCount})" : string.Empty;
        CodesTabCount.Text = codesUnread > 0 ? $"({codesUnread})" : string.Empty;
        EOfficeTabCount.Text = eOfficeUnread > 0 ? $"({eOfficeUnread})" : string.Empty;
        SplitEOfficeCount.Text = eOfficeUnread > 0 ? $"({eOfficeUnread})" : string.Empty;

        var totalGmailUnread = _app.Cache.GetGmailUnreadCount();
        TitleCountText.Text = totalGmailUnread > 0 ? $"{totalGmailUnread} unread" : string.Empty;
        _app.TrayService.UpdateUnreadTooltip(totalGmailUnread);

        GmailListBox.ItemsSource = gmailItems.Select(x => new GmailRowViewModel(x)).ToList();

        if (!string.IsNullOrWhiteSpace(_lastGmailError))
        {
            GmailBannerText.Text = _lastGmailError;
            GmailBanner.Visibility = Visibility.Visible;
        }
        else
        {
            GmailBanner.Visibility = Visibility.Collapsed;
        }

        GmailLoadingState.Visibility = _gmailSyncRunning && gmailItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var showGmailEmpty = !_gmailSyncRunning && gmailItems.Count == 0;
        GmailEmptyState.Visibility = showGmailEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (showGmailEmpty)
        {
            var anyConnected = _app.Config.GmailAccounts.Any(a => _app.GmailService.IsAccountAuthorized(a.Key));
            if (!_app.GmailService.HasCredentialsFile() || !anyConnected)
            {
                GmailEmptyTitle.Text = "No Gmail accounts connected";
                GmailEmptyDescription.Text = "Open Settings to add credentials.json and sign in to your campus and personal Gmail accounts.";
                GmailEmptyCta.Visibility = Visibility.Visible;
            }
            else if (isCodesTab)
            {
                GmailEmptyTitle.Text = "No verification codes";
                GmailEmptyDescription.Text = selectedAccount is null
                    ? "Verification, confirmation, and OTP emails will appear here."
                    : "No verification code emails cached for this account.";
                GmailEmptyCta.Visibility = Visibility.Collapsed;
            }
            else if (showUnread)
            {
                GmailEmptyTitle.Text = "All caught up";
                GmailEmptyDescription.Text = "No unread important emails right now.";
                GmailEmptyCta.Visibility = Visibility.Collapsed;
            }
            else
            {
                GmailEmptyTitle.Text = "No read emails cached";
                GmailEmptyDescription.Text = "Important emails you read will appear here.";
                GmailEmptyCta.Visibility = Visibility.Collapsed;
            }
        }

        RefreshEOfficeSenderDropdown();
        ApplyEOfficeFilters();
    }

    public void BuildGmailAccountChips()
    {
        GmailAccountChipsPanel.Children.Clear();
        var validKeys = new HashSet<string>(
            _app.Config.GmailAccounts.Where(a => a.Enabled).Select(a => a.Key),
            StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(_app.Config.SelectedGmailAccountKey) &&
            !validKeys.Contains(_app.Config.SelectedGmailAccountKey))
        {
            _app.Config.SelectedGmailAccountKey = string.Empty;
        }

        void AddChip(string key, string label, string tooltip)
        {
            var chip = new System.Windows.Controls.RadioButton
            {
                Content = new TextBlock
                {
                    Text = label,
                    MaxWidth = 148,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                ToolTip = tooltip,
                GroupName = "GmailAccountFilter",
                Style = (Style)FindResource("RetroFilterChip"),
                IsChecked = string.Equals(_app.Config.SelectedGmailAccountKey, key, StringComparison.OrdinalIgnoreCase)
            };
            chip.Checked += (_, _) =>
            {
                if (_app.Config.SelectedGmailAccountKey == key) return;
                _app.Config.SelectedGmailAccountKey = key;
                _app.ConfigService.SaveConfig(_app.Config);
                ReloadViewsFromCache();
            };
            GmailAccountChipsPanel.Children.Add(chip);
        }

        AddChip(string.Empty, "All", "Show emails from all connected accounts");
        foreach (var account in _app.Config.GmailAccounts.Where(a => a.Enabled))
        {
            var label = !string.IsNullOrWhiteSpace(account.Email) ? account.Email : account.DisplayLabel;
            AddChip(account.Key, label, $"{account.DisplayLabel}: {label}");
        }
    }

    private void ApplyViewModeLayout(bool resizeWindow)
    {
        _applyingLayoutMode = true;
        try
        {
            var split = _app.Config.SplitViewEnabled;
            var separateCodes = _app.Config.SeparateVerificationTab;

            SplitModeToggle.IsChecked = split;
            SeparateCodesToggle.IsChecked = separateCodes;

            CodesTabRadio.Visibility = separateCodes ? Visibility.Visible : Visibility.Collapsed;
            if (!separateCodes && CodesTabRadio.IsChecked == true)
            {
                UnreadTabRadio.IsChecked = true;
            }

            if (split)
            {
                if (resizeWindow)
                {
                    _app.Config.SinglePaneWidth = Math.Clamp(ActualWidth > 100 ? ActualWidth : Width, 360, 1400);
                }

                EOfficeTabRadio.Visibility = Visibility.Collapsed;
                if (EOfficeTabRadio.IsChecked == true)
                {
                    UnreadTabRadio.IsChecked = true;
                }

                LeftColumn.Width = new GridLength(1, GridUnitType.Star);
                SplitterColumn.Width = GridLength.Auto;
                RightColumn.Width = new GridLength(1, GridUnitType.Star);
                RightColumn.MinWidth = 260;

                MainSplitter.Visibility = Visibility.Visible;
                SplitEOfficeHeader.Visibility = Visibility.Visible;

                GmailChromeFrame.Visibility = Visibility.Visible;
                Grid.SetColumn(EOfficeChromeFrame, 2);
                EOfficeChromeFrame.Visibility = Visibility.Visible;

                if (resizeWindow)
                {
                    Width = Math.Clamp(_app.Config.SplitPaneWidth, 720, SystemParameters.VirtualScreenWidth);
                    var rightEdge = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
                    if (Left + Width > rightEdge)
                    {
                        Left = Math.Max(SystemParameters.VirtualScreenLeft, rightEdge - Width);
                    }
                    _pinService.ClampToVirtualScreen();
                }
            }
            else
            {
                if (resizeWindow)
                {
                    _app.Config.SplitPaneWidth = Math.Clamp(ActualWidth > 100 ? ActualWidth : Width, 720, 1800);
                }

                EOfficeTabRadio.Visibility = Visibility.Visible;
                MainSplitter.Visibility = Visibility.Collapsed;
                SplitEOfficeHeader.Visibility = Visibility.Collapsed;

                SplitterColumn.Width = new GridLength(0);
                RightColumn.MinWidth = 0;
                RightColumn.Width = new GridLength(0);
                LeftColumn.Width = new GridLength(1, GridUnitType.Star);

                Grid.SetColumn(EOfficeChromeFrame, 0);

                var showingEOffice = EOfficeTabRadio.IsChecked == true;
                GmailChromeFrame.Visibility = showingEOffice ? Visibility.Collapsed : Visibility.Visible;
                EOfficeChromeFrame.Visibility = showingEOffice ? Visibility.Visible : Visibility.Collapsed;

                if (resizeWindow)
                {
                    Width = Math.Clamp(_app.Config.SinglePaneWidth, 360, SystemParameters.VirtualScreenWidth);
                    _pinService.ClampToVirtualScreen();
                }
            }
        }
        finally
        {
            _applyingLayoutMode = false;
        }
    }

    private void RefreshEOfficeSenderDropdown()
    {
        var previous = EOfficeSenderCombo.SelectedItem as string ?? "All senders";
        var senders = new List<string> { "All senders" };
        senders.AddRange(_app.Cache.GetDistinctEOfficeSenders());

        _suppressEOfficeFilter = true;
        try
        {
            EOfficeSenderCombo.ItemsSource = senders;
            EOfficeSenderCombo.SelectedItem = senders.Contains(previous) ? previous : "All senders";
        }
        finally
        {
            _suppressEOfficeFilter = false;
        }
    }

    private void BuildCategoryChips()
    {
        EOfficeChipsPanel.Children.Clear();
        var names = new List<string> { "All" };
        names.AddRange(_app.Filters.EOfficeCategories.Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)));

        foreach (var name in names)
        {
            var chip = new System.Windows.Controls.RadioButton
            {
                Content = name,
                GroupName = "EOfficeCategories",
                Style = (Style)FindResource("RetroFilterChip"),
                IsChecked = string.Equals(_selectedCategory, name, StringComparison.OrdinalIgnoreCase)
            };
            chip.Checked += (_, _) =>
            {
                _selectedCategory = name;
                ApplyEOfficeFilters();
            };
            EOfficeChipsPanel.Children.Add(chip);
        }
    }

    private void ApplyEOfficeFilters()
    {
        if (_suppressEOfficeFilter) return;

        var search = EOfficeSearchBox.Text;
        var sender = EOfficeSenderCombo.SelectedItem as string;
        var unreadOnly = EOfficeUnreadOnlyCheck.IsChecked == true;

        var items = _app.Cache.QueryEOfficeItems(search, sender, _selectedCategory, unreadOnly, limit: 800);
        var total = _app.Cache.GetEOfficeTotalCount();

        EOfficeListBox.ItemsSource = items.Select(x => new EOfficeRowViewModel(x)).ToList();
        EOfficeCountText.Text = $"Showing {items.Count} of {total} cached";

        if (_eOfficeNeedsLogin || !string.IsNullOrWhiteSpace(_lastEOfficeError))
        {
            EOfficeBannerText.Text = string.IsNullOrWhiteSpace(_lastEOfficeError)
                ? "Sign in to E-Office via UM SSO to load campus letters."
                : _lastEOfficeError;
            EOfficeBanner.Visibility = Visibility.Visible;
        }
        else
        {
            EOfficeBanner.Visibility = Visibility.Collapsed;
        }

        EOfficeEmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count == 0)
        {
            if (total == 0)
            {
                EOfficeEmptyTitle.Text = "No E-Office letters cached yet";
                EOfficeEmptyDesc.Text = "Sign in once via UM SSO to cache campus letters for fast local search and filtering.";
                EOfficeEmptyCta.Visibility = Visibility.Visible;
            }
            else
            {
                EOfficeEmptyTitle.Text = "No matching letters";
                EOfficeEmptyDesc.Text = "Try clearing your search or switching category filters.";
                EOfficeEmptyCta.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void UpdateStatusBar(string? activeState = null)
    {
        var gmailTime = _lastGmailSync.HasValue ? _lastGmailSync.Value.ToString("HH:mm") : "not synced";
        var eOfficeTime = _lastEOfficeSync.HasValue ? _lastEOfficeSync.Value.ToString("HH:mm") : "not synced";
        StatusTimestampsText.Text = $"Gmail: {gmailTime}    E-Office: {eOfficeTime}";
        StatusSyncStateText.Text = activeState ?? string.Empty;
    }

    public void ApplyConfigChanges(bool viewModeChanged = false)
    {
        ApplyLockVisualState();
        ApplyViewModeLayout(resizeWindow: viewModeChanged);
        ConfigureTimers();
        _pinService.ApplyPinMode(IsDesktopPinnedMode());
        _app.TrayService.UpdateLockState(_app.Config.LockPosition);
        BuildGmailAccountChips();
        BuildCategoryChips();
        ReloadViewsFromCache();
    }

    public void ToggleLockPosition()
    {
        _app.Config.LockPosition = !_app.Config.LockPosition;
        _app.ConfigService.SaveConfig(_app.Config);
        ApplyLockVisualState();
        _app.TrayService.UpdateLockState(_app.Config.LockPosition);
    }

    private void ApplyLockVisualState()
    {
        var locked = _app.Config.LockPosition;
        var pinned = IsDesktopPinnedMode();
        ResizeMode = locked ? ResizeMode.NoResize : ResizeMode.CanResizeWithGrip;
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome)
        {
            chrome.ResizeBorderThickness = locked ? new Thickness(0) : new Thickness(5);
        }
        TitleBarBorder.Cursor = locked ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.SizeAll;
        PinToggle.IsChecked = pinned;
        LockButton.IsChecked = locked;
        LockButton.ToolTip = locked ? "Unlock position and size" : "Lock position and size";
        LockIconPath.Data = (Geometry)FindResource(locked ? "IconLockGeo" : "IconUnlockGeo");
    }

    private void PinToggle_Click(object sender, RoutedEventArgs e)
    {
        var nextPinned = !IsDesktopPinnedMode();
        _app.Config.PinMode = nextPinned ? "DesktopPinned" : "NormalFloating";
        _app.ConfigService.SaveConfig(_app.Config);
        _pinService.ApplyPinMode(nextPinned);
        ApplyLockVisualState();
    }

    public void SaveWindowBounds()
    {
        if (WindowState == WindowState.Normal)
        {
            _app.Config.WindowLeft = Left;
            _app.Config.WindowTop = Top;
            _app.Config.WindowWidth = ActualWidth > 100 ? ActualWidth : Width;
            _app.Config.WindowHeight = ActualHeight > 100 ? ActualHeight : Height;
            _app.ConfigService.SaveConfig(_app.Config);
        }
    }

    private void SaveBoundsDeferred()
    {
        if (!IsLoaded || _applyingLayoutMode) return;
        SaveWindowBounds();
    }

    public void ShowFromTray()
    {
        _pinService.BringTemporarilyToFront();
    }

    public void OpenSettings()
    {
        var win = new SettingsWindow(_app, this);
        win.Show();
        win.Activate();
    }

    public void OpenFromNotification(string source, string key)
    {
        if (source == "gmail")
        {
            var sep = key.IndexOf(':');
            if (sep <= 0) return;
            var acct = key[..sep];
            var msgId = key[(sep + 1)..];
            var item = _app.Cache.GetGmailItems(unreadOnly: true, limit: 300)
                .Concat(_app.Cache.GetGmailItems(unreadOnly: false, limit: 300))
                .FirstOrDefault(x => x.AccountKey == acct && x.MessageId == msgId);
            if (item is not null)
            {
                OpenGmailReader(item);
            }
        }
        else if (source == "eoffice")
        {
            var item = _app.Cache.QueryEOfficeItems(limit: 1000).FirstOrDefault(x => x.ItemKey == key);
            if (item is not null)
            {
                OpenEOfficeReader(item);
            }
        }
    }

    private void OpenGmailReader(GmailItem item)
    {
        var reader = new ReaderWindow(_app, item);
        reader.ItemStateChanged += ReloadViewsFromCache;
        reader.Show();
        reader.Activate();
    }

    private void OpenEOfficeReader(EOfficeItem item)
    {
        var reader = new ReaderWindow(_app, item);
        reader.ItemStateChanged += ReloadViewsFromCache;
        reader.Show();
        reader.Activate();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_app.Config.LockPosition && e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
            SaveWindowBounds();
        }
    }

    private void SeparateCodesToggle_Click(object sender, RoutedEventArgs e)
    {
        _app.Config.SeparateVerificationTab = SeparateCodesToggle.IsChecked == true;
        _app.ConfigService.SaveConfig(_app.Config);
        ApplyViewModeLayout(resizeWindow: false);
        ReloadViewsFromCache();
    }

    private void SplitModeToggle_Click(object sender, RoutedEventArgs e)
    {
        _app.Config.SplitViewEnabled = SplitModeToggle.IsChecked == true;
        ApplyViewModeLayout(resizeWindow: true);
        _app.ConfigService.SaveConfig(_app.Config);
        ReloadViewsFromCache();
    }

    private void GmailCopyCode_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: GmailRowViewModel vm } && !string.IsNullOrWhiteSpace(vm.ExtractedCode))
        {
            try
            {
                System.Windows.Clipboard.SetText(vm.ExtractedCode);
                StatusSyncStateText.Text = $"Copied {vm.ExtractedCode}";
            }
            catch
            {
                StatusSyncStateText.Text = "Clipboard busy";
            }
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();
    private void LockButton_Click(object sender, RoutedEventArgs e) => ToggleLockPosition();
    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();
    private void HideButton_Click(object sender, RoutedEventArgs e)
    {
        SaveWindowBounds();
        Hide();
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e) => _app.ExitCleanly();

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _applyingLayoutMode) return;
        if (!_app.Config.SplitViewEnabled)
        {
            var isEOffice = EOfficeTabRadio.IsChecked == true;
            GmailChromeFrame.Visibility = isEOffice ? Visibility.Collapsed : Visibility.Visible;
            EOfficeChromeFrame.Visibility = isEOffice ? Visibility.Visible : Visibility.Collapsed;
        }
        ReloadViewsFromCache();
    }

    private void GmailRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindAncestor<System.Windows.Controls.Button>(d) is not null)
        {
            return;
        }
        if (sender is FrameworkElement { DataContext: GmailRowViewModel vm })
        {
            OpenGmailReader(vm.Item);
        }
    }

    private void GmailListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GmailListBox.SelectedItem is GmailRowViewModel vm)
        {
            OpenGmailReader(vm.Item);
        }
    }

    private async void GmailQuickToggleRead_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: GmailRowViewModel vm })
        {
            await ToggleGmailReadAsync(vm.Item);
        }
    }

    private void GmailMenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is GmailRowViewModel vm)
        {
            OpenGmailReader(vm.Item);
        }
    }

    private async void GmailMenuToggleRead_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is GmailRowViewModel vm)
        {
            await ToggleGmailReadAsync(vm.Item);
        }
    }

    private void GmailMenuBrowser_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is GmailRowViewModel vm)
        {
            ReaderWindow.OpenExternalUrl(vm.Item.WebUrl);
        }
    }

    private void GmailMenuPrioritize_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is GmailRowViewModel vm)
        {
            _app.ConfigService.AddSenderPriorityOverride(vm.Item.SenderEmail);
            _app.ReloadFilters();
            ReloadViewsFromCache();
        }
    }

    private void GmailMenuIgnore_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as MenuItem)?.DataContext is GmailRowViewModel vm)
        {
            _app.ConfigService.AddSenderIgnoreOverride(vm.Item.SenderEmail);
            _app.Cache.DeleteGmailBySender(vm.Item.SenderEmail);
            _app.ReloadFilters();
            ReloadViewsFromCache();
        }
    }

    private async Task ToggleGmailReadAsync(GmailItem item)
    {
        var markAsRead = item.IsUnread;
        var account = _app.Config.GmailAccounts.FirstOrDefault(a => a.Key == item.AccountKey);
        if (account is not null)
        {
            await _app.GmailService.SetReadStateAsync(account, item.MessageId, markAsRead);
        }
        _app.Cache.UpdateGmailReadState(item.AccountKey, item.MessageId, !markAsRead);
        ReloadViewsFromCache();
    }

    private void EOfficeFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyEOfficeFilters();
    }

    private void EOfficeClearSearch_Click(object sender, RoutedEventArgs e)
    {
        EOfficeSearchBox.Text = string.Empty;
        EOfficeSenderCombo.SelectedItem = "All senders";
        EOfficeUnreadOnlyCheck.IsChecked = false;
        _selectedCategory = "All";
        BuildCategoryChips();
        ApplyEOfficeFilters();
    }

    private void EOfficeRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindAncestor<System.Windows.Controls.Button>(d) is not null)
        {
            return;
        }
        if (sender is FrameworkElement { DataContext: EOfficeRowViewModel vm })
        {
            OpenEOfficeReader(vm.Item);
        }
    }

    private void EOfficeListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EOfficeListBox.SelectedItem is EOfficeRowViewModel vm)
        {
            OpenEOfficeReader(vm.Item);
        }
    }

    private void EOfficeOpenPdf_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: EOfficeRowViewModel vm })
        {
            OpenEOfficeReader(vm.Item);
        }
    }

    private void EOfficeOpenLampiran_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: EOfficeRowViewModel vm })
        {
            ReaderWindow.OpenExternalUrl(vm.Item.LampiranUrl);
        }
    }

    private void EOfficeQuickToggleRead_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: EOfficeRowViewModel vm })
        {
            _app.Cache.SetEOfficeReadState(vm.Item.ItemKey, !vm.Item.IsRead);
            ReloadViewsFromCache();
        }
    }

    private async void EOfficeSignInButton_Click(object sender, RoutedEventArgs e)
    {
        var loginWin = new EOfficeLoginWindow(_app.EOfficeService);
        if (loginWin.ShowDialog() == true)
        {
            await SyncEOfficeAsync(resetToInitial: true);
        }
    }

    private async void LoadOlderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_eOfficeSyncRunning) return;
        LoadOlderButton.IsEnabled = false;
        _eOfficeSyncRunning = true;
        UpdateStatusBar("Loading older E-Office letters");

        try
        {
            var nextPage = Math.Max(2, _eOfficeLastPageLoaded + 1);
            var result = await _app.EOfficeService.SyncFromHiddenWebViewAsync(
                BackgroundEOfficeWebView,
                _app.Filters,
                startPage: nextPage,
                pagesToFetch: 1);

            if (result.Success)
            {
                _eOfficeLastPageLoaded = result.LastPageFetched;
                _app.Cache.UpsertEOfficeItems(result.Items);
                LoadOlderButton.IsEnabled = result.HasMorePages;
                ReloadViewsFromCache();
            }
            else if (result.SessionExpired)
            {
                _eOfficeNeedsLogin = true;
                _lastEOfficeError = result.ErrorMessage;
                ReloadViewsFromCache();
            }
        }
        finally
        {
            _eOfficeSyncRunning = false;
            UpdateStatusBar();
        }
    }

    private static T? FindAncestor<T>(DependencyObject current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
