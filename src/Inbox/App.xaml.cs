using System.IO;
using System.Windows;
using System.Windows.Threading;
using Inbox.Core.Data;
using Inbox.Core.Models;
using Inbox.Core.Services;
using Inbox.Services;

namespace Inbox;

public partial class App : System.Windows.Application
{
    public AppPaths Paths { get; private set; } = null!;
    public ConfigService ConfigService { get; private set; } = null!;
    public AppConfig Config { get; private set; } = null!;
    public FilterConfig Filters { get; private set; } = null!;
    public ThemeManager ThemeManager { get; private set; } = null!;
    public CacheRepository Cache { get; private set; } = null!;
    public GmailFilterEngine FilterEngine { get; private set; } = null!;
    public EOfficeClassifier Classifier { get; private set; } = null!;
    public GmailApiService GmailService { get; private set; } = null!;
    public EOfficeWebViewService EOfficeService { get; private set; } = null!;
    public StartupAndTrayService TrayService { get; private set; } = null!;
    public NotificationService NotificationService { get; private set; } = null!;

    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        SessionEnding += (_, _) => ExitCleanly();

        Paths = new AppPaths();
        ConfigService = new ConfigService(Paths);
        ConfigService.EnsureDefaults();
        Config = ConfigService.LoadConfig();
        Filters = ConfigService.LoadFilters();

        ThemeManager = new ThemeManager(ConfigService, Config.ThemeName);
        ThemeManager.ApplyTheme(Config.ThemeName);

        Cache = new CacheRepository(Paths.DatabasePath);
        FilterEngine = new GmailFilterEngine();
        Classifier = new EOfficeClassifier();
        Cache.ReclassifyCachedGmail(Filters, FilterEngine);
        GmailService = new GmailApiService(Paths, FilterEngine);
        EOfficeService = new EOfficeWebViewService(Paths, Classifier);

        StartupAndTrayService.SetAutoStart(Config.AutoStartWithWindows);

        NotificationService = new NotificationService();
        NotificationService.Initialize();

        TrayService = new StartupAndTrayService();
        TrayService.InitializeTray(Config.LockPosition);

        _mainWindow = new MainWindow(this);
        MainWindow = _mainWindow;

        TrayService.ShowRequested += () => Dispatcher.Invoke(() => _mainWindow.ShowFromTray());
        TrayService.RefreshRequested += () => Dispatcher.Invoke(() => _ = _mainWindow.RefreshAllAsync());
        TrayService.ToggleLockRequested += () => Dispatcher.Invoke(() => _mainWindow.ToggleLockPosition());
        TrayService.SettingsRequested += () => Dispatcher.Invoke(() => _mainWindow.OpenSettings());
        TrayService.ExitRequested += () => Dispatcher.Invoke(ExitCleanly);

        NotificationService.NotificationActivated += (source, key) =>
            Dispatcher.Invoke(() => _mainWindow.OpenFromNotification(source, key));

        _mainWindow.Show();
    }

    public void ReloadFilters()
    {
        Filters = ConfigService.LoadFilters();
        Cache.ReclassifyAllEOffice(Filters, Classifier);
        Cache.ReclassifyCachedGmail(Filters, FilterEngine);
    }

    public void ExitCleanly()
    {
        _mainWindow?.SaveWindowBounds();
        _mainWindow?.AllowCloseForExit();
        TrayService?.Dispose();
        ThemeManager?.Dispose();
        NotificationService?.Dispose();
        Shutdown(0);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("DispatcherUnhandledException", e.Exception);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogError("UnhandledException", ex);
        }
    }

    public void LogError(string context, Exception ex)
    {
        try
        {
            Paths?.EnsureDirectories();
            var line = $"[{DateTime.Now:O}] {context}: {ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(Paths?.ErrorLogPath ?? "error.log", line);
        }
        catch
        {
            // Swallow logging errors so we never crash in an error handler.
        }
    }
}
