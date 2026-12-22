namespace RetroInboxWidget.Core.Services;

public sealed class AppPaths
{
    public string BaseDir { get; }
    public string ConfigPath => Path.Combine(BaseDir, "config.json");
    public string FiltersPath => Path.Combine(BaseDir, "filters.json");
    public string CredentialsPath => Path.Combine(BaseDir, "credentials.json");
    public string DatabasePath => Path.Combine(BaseDir, "cache.db");
    public string ThemesDir => Path.Combine(BaseDir, "themes");
    public string TokensDir => Path.Combine(BaseDir, "tokens");
    public string WebView2ProfileDir => Path.Combine(BaseDir, "WebView2Profile");
    public string ErrorLogPath => Path.Combine(BaseDir, "error.log");

    public AppPaths(string? baseDir = null)
    {
        BaseDir = string.IsNullOrWhiteSpace(baseDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RetroInboxWidget")
            : baseDir;
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(BaseDir);
        Directory.CreateDirectory(ThemesDir);
        Directory.CreateDirectory(TokensDir);
        Directory.CreateDirectory(WebView2ProfileDir);
    }

    public string GetThemePath(string themeName)
    {
        var safeName = Path.GetFileName(themeName);
        if (!safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            safeName += ".json";
        }
        return Path.Combine(ThemesDir, safeName);
    }
}
