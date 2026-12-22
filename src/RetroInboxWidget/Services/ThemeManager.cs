using System.IO;
using System.Windows;
using System.Windows.Media;
using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Core.Services;

namespace RetroInboxWidget.Services;

public sealed class ThemeManager : IDisposable
{
    private readonly ConfigService _configService;
    private readonly FileSystemWatcher? _themesWatcher;
    private readonly FileSystemWatcher? _filtersWatcher;
    private readonly object _debounceLock = new();
    private System.Threading.Timer? _themeDebounce;
    private System.Threading.Timer? _filterDebounce;

    public RetroThemeConfig CurrentTheme { get; private set; }
    public event Action<RetroThemeConfig>? ThemeChanged;
    public event Action? FiltersFileChanged;

    public ThemeManager(ConfigService configService, string initialThemeName)
    {
        _configService = configService;
        CurrentTheme = _configService.LoadTheme(initialThemeName);

        try
        {
            _configService.Paths.EnsureDirectories();

            _themesWatcher = new FileSystemWatcher(_configService.Paths.ThemesDir, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _themesWatcher.Changed += OnThemeFileEvent;
            _themesWatcher.Created += OnThemeFileEvent;

            _filtersWatcher = new FileSystemWatcher(_configService.Paths.BaseDir, "filters.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            _filtersWatcher.Changed += OnFilterFileEvent;
            _filtersWatcher.Created += OnFilterFileEvent;
        }
        catch
        {
            // File watching is optional; manual theme switches still work.
        }
    }

    public void ApplyTheme(string themeName)
    {
        var theme = _configService.LoadTheme(themeName);
        ApplyTheme(theme);
    }

    public void ApplyTheme(RetroThemeConfig theme)
    {
        CurrentTheme = theme;
        var res = System.Windows.Application.Current?.Resources;
        if (res is null) return;

        SetBrush(res, "ChromeBrush", theme.Chrome);
        SetBrush(res, "SurfaceBrush", theme.Surface);
        SetBrush(res, "SurfaceAltBrush", theme.SurfaceAlt);
        SetBrush(res, "RuleBrush", theme.Rule);
        SetColor(res, "TitleBarStartColor", theme.TitleBarStart);
        SetColor(res, "TitleBarEndColor", theme.TitleBarEnd);
        SetBrush(res, "TitleBarTextBrush", theme.TitleBarText);
        SetBrush(res, "InkPrimaryBrush", theme.InkPrimary);
        SetBrush(res, "InkMutedBrush", theme.InkMuted);
        SetBrush(res, "BevelLightBrush", theme.BevelLight);
        SetBrush(res, "BevelDarkBrush", theme.BevelDark);
        SetBrush(res, "BevelOuterDarkBrush", theme.BevelOuterDark);
        SetBrush(res, "AccentBrush", theme.Accent);
        SetBrush(res, "AccentTextBrush", theme.AccentText);
        SetBrush(res, "SelectionBrush", theme.SelectionBg);
        SetBrush(res, "HoverBrush", theme.HoverBg);
        SetBrush(res, "FocusRingBrush", theme.FocusRing);
        SetBrush(res, "BadgeCampusBrush", theme.BadgeCampusBg);
        SetBrush(res, "BadgeCampusTextBrush", theme.BadgeCampusText);
        SetBrush(res, "BadgePersonalBrush", theme.BadgePersonalBg);
        SetBrush(res, "BadgePersonalTextBrush", theme.BadgePersonalText);
        SetBrush(res, "BadgeEOfficeBrush", theme.BadgeEOfficeBg);
        SetBrush(res, "BadgeEOfficeTextBrush", theme.BadgeEOfficeText);
        SetBrush(res, "WarningSurfaceBrush", theme.WarningSurface);
        SetBrush(res, "WarningBorderBrush", theme.WarningBorder);

        if (!string.IsNullOrWhiteSpace(theme.UiFontFamily))
        {
            res["UiFontFamily"] = new System.Windows.Media.FontFamily(theme.UiFontFamily);
        }

        if (!string.IsNullOrWhiteSpace(theme.MonoFontFamily))
        {
            res["MonoFontFamily"] = new System.Windows.Media.FontFamily(theme.MonoFontFamily);
        }

        ThemeChanged?.Invoke(theme);
    }

    private void OnThemeFileEvent(object sender, FileSystemEventArgs e)
    {
        lock (_debounceLock)
        {
            _themeDebounce?.Dispose();
            _themeDebounce = new System.Threading.Timer(_ =>
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    var changedName = Path.GetFileNameWithoutExtension(e.Name ?? string.Empty);
                    if (string.Equals(changedName, CurrentTheme.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyTheme(CurrentTheme.Name);
                    }
                });
            }, null, 250, Timeout.Infinite);
        }
    }

    private void OnFilterFileEvent(object sender, FileSystemEventArgs e)
    {
        lock (_debounceLock)
        {
            _filterDebounce?.Dispose();
            _filterDebounce = new System.Threading.Timer(_ =>
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => FiltersFileChanged?.Invoke());
            }, null, 250, Timeout.Infinite);
        }
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var color = ParseColor(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }

    private static void SetColor(ResourceDictionary res, string key, string hex)
    {
        res[key] = ParseColor(hex);
    }

    private static System.Windows.Media.Color ParseColor(string hex)
    {
        try
        {
            return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return System.Windows.Media.Colors.DimGray;
        }
    }

    public void Dispose()
    {
        _themesWatcher?.Dispose();
        _filtersWatcher?.Dispose();
        _themeDebounce?.Dispose();
        _filterDebounce?.Dispose();
    }
}
