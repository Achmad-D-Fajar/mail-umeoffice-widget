using System.Text.Json;
using Inbox.Core.Models;

namespace Inbox.Core.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public AppPaths Paths { get; }

    public ConfigService(AppPaths paths)
    {
        Paths = paths;
    }

    public void EnsureDefaults()
    {
        Paths.EnsureDirectories();

        if (!File.Exists(Paths.ConfigPath))
        {
            SaveConfig(CreateDefaultConfig());
        }

        if (!File.Exists(Paths.FiltersPath))
        {
            SaveFilters(CreateDefaultFilters());
        }

        SeedThemeIfMissing(CreateWarmWin95Theme());
        SeedThemeIfMissing(CreateClassicWin95Theme());
        SeedThemeIfMissing(CreateAmberCrtTheme());
        SeedThemeIfMissing(CreateThrowbackRybAeroTheme());
        SeedThemeIfMissing(CreateThrowbackRybContrastTheme());
    }

    public AppConfig LoadConfig()
    {
        EnsureDefaults();
        try
        {
            var json = File.ReadAllText(Paths.ConfigPath);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (cfg is null)
            {
                return CreateDefaultConfig();
            }

            if (cfg.GmailAccounts.Count == 0)
            {
                cfg.GmailAccounts = CreateDefaultConfig().GmailAccounts;
            }

            NormalizeAccountLabels(cfg);

            cfg.GmailRefreshMinutes = Math.Clamp(cfg.GmailRefreshMinutes, 1, 120);
            cfg.EOfficeRefreshMinutes = Math.Clamp(cfg.EOfficeRefreshMinutes, 5, 240);
            cfg.EOfficeCachedPages = Math.Clamp(cfg.EOfficeCachedPages, 1, 10);
            cfg.SinglePaneWidth = Math.Clamp(cfg.SinglePaneWidth <= 0 ? cfg.WindowWidth : cfg.SinglePaneWidth, 360, 1400);
            cfg.SplitPaneWidth = Math.Clamp(cfg.SplitPaneWidth <= 0 ? 880 : cfg.SplitPaneWidth, 720, 1800);
            return cfg;
        }
        catch
        {
            return CreateDefaultConfig();
        }
    }

    public GmailAccountConfig AddPersonalAccount(AppConfig config)
    {
        var existingKeys = new HashSet<string>(config.GmailAccounts.Select(a => a.Key), StringComparer.OrdinalIgnoreCase);
        var personalCount = config.GmailAccounts.Count(a => string.Equals(a.AccountType, "personal", StringComparison.OrdinalIgnoreCase));
        var nextIndex = Math.Max(2, personalCount + 1);
        var key = $"personal-{nextIndex}";
        while (existingKeys.Contains(key))
        {
            nextIndex++;
            key = $"personal-{nextIndex}";
        }

        var account = new GmailAccountConfig
        {
            Key = key,
            DisplayLabel = $"Personal Email {personalCount + 1}",
            AccountType = "personal",
            Email = string.Empty,
            Enabled = true
        };

        config.GmailAccounts.Add(account);
        RenumberPersonalAccountLabels(config);
        SaveConfig(config);
        return account;
    }

    public bool RemovePersonalAccount(AppConfig config, string accountKey)
    {
        if (string.Equals(accountKey, "campus", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(accountKey, "personal", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var target = config.GmailAccounts.FirstOrDefault(a =>
            string.Equals(a.Key, accountKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(a.AccountType, "personal", StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            return false;
        }

        config.GmailAccounts.Remove(target);
        RenumberPersonalAccountLabels(config);
        SaveConfig(config);
        return true;
    }

    private static void NormalizeAccountLabels(AppConfig config)
    {
        foreach (var account in config.GmailAccounts)
        {
            if (string.Equals(account.Key, "campus", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(account.DisplayLabel, "Campus", StringComparison.OrdinalIgnoreCase))
            {
                account.DisplayLabel = "Campus Email";
            }
            else if (string.Equals(account.Key, "personal", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(account.DisplayLabel, "Personal", StringComparison.OrdinalIgnoreCase))
            {
                account.DisplayLabel = "Personal Email 1";
            }
        }

        RenumberPersonalAccountLabels(config);
    }

    private static void RenumberPersonalAccountLabels(AppConfig config)
    {
        var idx = 1;
        foreach (var account in config.GmailAccounts.Where(a =>
                     string.Equals(a.AccountType, "personal", StringComparison.OrdinalIgnoreCase)))
        {
            account.DisplayLabel = $"Personal Email {idx}";
            idx++;
        }
    }

    public void SaveConfig(AppConfig config)
    {
        Paths.EnsureDirectories();
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(Paths.ConfigPath, json);
    }

    public FilterConfig LoadFilters()
    {
        EnsureDefaults();
        try
        {
            var json = File.ReadAllText(Paths.FiltersPath);
            var loaded = JsonSerializer.Deserialize<FilterConfig>(json, JsonOptions) ?? CreateDefaultFilters();
            if (loaded.VerificationKeywords.Count == 0)
            {
                loaded.VerificationKeywords = CreateDefaultFilters().VerificationKeywords;
            }
            return loaded;
        }
        catch
        {
            return CreateDefaultFilters();
        }
    }

    public void SaveFilters(FilterConfig filters)
    {
        Paths.EnsureDirectories();
        var json = JsonSerializer.Serialize(filters, JsonOptions);
        File.WriteAllText(Paths.FiltersPath, json);
    }

    public void AddSenderPriorityOverride(string senderEmail)
    {
        var normalized = NormalizeEmail(senderEmail);
        if (string.IsNullOrEmpty(normalized)) return;

        var filters = LoadFilters();
        filters.AlwaysIgnoreSenders.RemoveAll(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase));
        if (!filters.AlwaysImportantSenders.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            filters.AlwaysImportantSenders.Add(normalized);
        }
        SaveFilters(filters);
    }

    public void AddSenderIgnoreOverride(string senderEmail)
    {
        var normalized = NormalizeEmail(senderEmail);
        if (string.IsNullOrEmpty(normalized)) return;

        var filters = LoadFilters();
        filters.AlwaysImportantSenders.RemoveAll(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase));
        if (!filters.AlwaysIgnoreSenders.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            filters.AlwaysIgnoreSenders.Add(normalized);
        }
        SaveFilters(filters);
    }

    public IReadOnlyList<RetroThemeConfig> LoadAvailableThemes()
    {
        EnsureDefaults();
        var themes = new List<RetroThemeConfig>();
        foreach (var file in Directory.GetFiles(Paths.ThemesDir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var theme = JsonSerializer.Deserialize<RetroThemeConfig>(File.ReadAllText(file), JsonOptions);
                if (theme is not null)
                {
                    if (string.IsNullOrWhiteSpace(theme.Name))
                    {
                        theme.Name = Path.GetFileNameWithoutExtension(file);
                    }
                    themes.Add(theme);
                }
            }
            catch
            {
                // Skip malformed user theme files without crashing the widget.
            }
        }

        if (themes.Count == 0)
        {
            themes.Add(CreateWarmWin95Theme());
        }

        return themes;
    }

    public RetroThemeConfig LoadTheme(string themeName)
    {
        EnsureDefaults();
        var path = Paths.GetThemePath(themeName);
        if (File.Exists(path))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<RetroThemeConfig>(File.ReadAllText(path), JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
            catch
            {
                // Fallback to default warm theme.
            }
        }

        return CreateWarmWin95Theme();
    }

    private void SeedThemeIfMissing(RetroThemeConfig theme)
    {
        var path = Paths.GetThemePath(theme.Name);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, JsonSerializer.Serialize(theme, JsonOptions));
        }
    }

    private static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static AppConfig CreateDefaultConfig() => new()
    {
        ThemeName = "warm-win95",
        PinMode = "DesktopPinned",
        LockPosition = false,
        AutoStartWithWindows = true,
        NotificationsEnabled = true,
        GmailRefreshMinutes = 5,
        EOfficeRefreshMinutes = 15,
        EOfficeCachedPages = 2,
        WindowLeft = 60,
        WindowTop = 60,
        WindowWidth = 460,
        WindowHeight = 640,
        GmailAccounts =
        [
            new GmailAccountConfig
            {
                Key = "campus",
                DisplayLabel = "Campus Email",
                AccountType = "campus",
                Email = string.Empty,
                Enabled = true
            },
            new GmailAccountConfig
            {
                Key = "personal",
                DisplayLabel = "Personal Email 1",
                AccountType = "personal",
                Email = string.Empty,
                Enabled = true
            }
        ]
    };

    public static FilterConfig CreateDefaultFilters() => new()
    {
        AlwaysImportantSenders = [],
        AlwaysIgnoreSenders = [],
        VerificationKeywords =
        [
            "verification code",
            "confirmation code",
            "kode verifikasi",
            "kode konfirmasi",
            "kode otp",
            "otp",
            "one-time password",
            "one-time code",
            "passcode",
            "security code",
            "sign-in code",
            "login code",
            "auth code",
            "2fa",
            "two-factor",
            "sudo verification",
            "verify your email",
            "confirm your email",
            "device verification",
            "reset your password",
            "password reset"
        ],
        Campus = new AccountFilterRule
        {
            IncludeDomains = ["um.ac.id", "students.um.ac.id", "classroom.google.com"],
            IncludeKeywords =
            [
                "verification",
                "sudo",
                "security alert",
                "sign-in",
                "password",
                "personal access token",
                "activation",
                "otp",
                "kode verifikasi",
                "e-office um",
                "event um",
                "admin um"
            ],
            ExcludeDomains =
            [
                "figma.com",
                "supabase.com",
                "supabase.io",
                "unity.com",
                "unity3d.com",
                "tryhackme.com",
                "codeforces.com",
                "substack.com",
                "medium.com"
            ],
            ExcludeKeywords =
            [
                "newsletter",
                "weekly digest",
                "monthly update",
                "waitlist",
                "product update",
                "webinar promo"
            ],
            ExcludeBulkWhenNotIncluded = true
        },
        Personal = new AccountFilterRule
        {
            IncludeDomains =
            [
                "bri.co.id",
                "flip.id",
                "adobesign.com",
                "echosign.com",
                "docusign.net",
                "docusign.com",
                "cisco.com",
                "netacad.com"
            ],
            IncludeKeywords =
            [
                "bri",
                "brimo",
                "flip",
                "qris",
                "transfer",
                "bank",
                "adobe sign",
                "docusign",
                "cisco",
                "netacad",
                "invoice",
                "receipt",
                "tagihan",
                "pembayaran",
                "otp",
                "verification",
                "security",
                "authorized",
                "transaction"
            ],
            ExcludeDomains = ["reddit.com", "cinepolis.co.id", "cinepolis.com"],
            ExcludeKeywords =
            [
                "survei",
                "survey",
                "feedback",
                "how was your",
                "rate your",
                "digest",
                "trending",
                "unsubscribe"
            ],
            ExcludeBulkWhenNotIncluded = true
        },
        EOfficeCategories =
        [
            new EOfficeCategoryRule
            {
                Name = "Events & Undangan",
                SubjectKeywords =
                [
                    "undangan", "kuliah tamu", "seminar", "webinar", "expo", "festival",
                    "talkshow", "sosialisasi", "kegiatan", "dies natalis", "pameran", "konferensi"
                ]
            },
            new EOfficeCategoryRule
            {
                Name = "Magang & Beasiswa",
                SubjectKeywords =
                [
                    "magang", "internship", "beasiswa", "mbkm", "msib", "pertukaran",
                    "exchange", "taiwan", "karir", "lowongan", "rekruitmen", "kkn"
                ]
            },
            new EOfficeCategoryRule
            {
                Name = "Pelatihan & Lomba",
                SubjectKeywords =
                [
                    "pelatihan", "workshop", "bootcamp", "ukbing", "toefl", "ielts",
                    "lomba", "kompetisi", "hackathon", "pkm", "olimpiade", "pilmapres"
                ]
            },
            new EOfficeCategoryRule
            {
                Name = "Akademik",
                SubjectKeywords =
                [
                    "monevjar", "epbm", "krs", "uts", "uas", "wisuda", "yudisium",
                    "skripsi", "semester", "ukt", "herregistrasi", "jadwal", "kuliah"
                ]
            },
            new EOfficeCategoryRule
            {
                Name = "FT",
                SenderKeywords = ["FT", "Teknik"],
                MatchSenderWordBoundary = true
            }
        ],
        NotifyEOfficeCategories =
        [
            "Events & Undangan",
            "Magang & Beasiswa",
            "Pelatihan & Lomba"
        ]
    };

    public static RetroThemeConfig CreateWarmWin95Theme() => new()
    {
        Name = "warm-win95",
        DisplayName = "Warm Classic Windows",
        Chrome = "#EFE6D5",
        Surface = "#FAF5EB",
        SurfaceAlt = "#F4ECDC",
        Rule = "#DDD0BA",
        TitleBarStart = "#6E352C",
        TitleBarEnd = "#9C523B",
        TitleBarText = "#FFF8EE",
        InkPrimary = "#2B2118",
        InkMuted = "#6E5E4F",
        BevelLight = "#FFFDF7",
        BevelDark = "#8C7A64",
        BevelOuterDark = "#4A3B2C",
        Accent = "#8B3A2B",
        AccentText = "#FFF8EE",
        SelectionBg = "#E5D4BA",
        HoverBg = "#F1E6D2",
        FocusRing = "#4A3B2C",
        BadgeCampusBg = "#2D5A6B",
        BadgeCampusText = "#FAF5EB",
        BadgePersonalBg = "#A65D2E",
        BadgePersonalText = "#FAF5EB",
        BadgeEOfficeBg = "#4F6D3A",
        BadgeEOfficeText = "#FAF5EB",
        WarningSurface = "#F6E3B4",
        WarningBorder = "#9E7328",
        UiFontFamily = "Segoe UI",
        MonoFontFamily = "Consolas"
    };

    public static RetroThemeConfig CreateClassicWin95Theme() => new()
    {
        Name = "classic-win95",
        DisplayName = "Classic Windows 95",
        Chrome = "#C0C0C0",
        Surface = "#FFFFFF",
        SurfaceAlt = "#ECECEC",
        Rule = "#B8B8B8",
        TitleBarStart = "#000080",
        TitleBarEnd = "#1084D0",
        TitleBarText = "#FFFFFF",
        InkPrimary = "#141414",
        InkMuted = "#545454",
        BevelLight = "#FFFFFF",
        BevelDark = "#808080",
        BevelOuterDark = "#000000",
        Accent = "#000080",
        AccentText = "#FFFFFF",
        SelectionBg = "#D2DEF5",
        HoverBg = "#EFEFEF",
        FocusRing = "#000000",
        BadgeCampusBg = "#004D61",
        BadgeCampusText = "#FFFFFF",
        BadgePersonalBg = "#7A4212",
        BadgePersonalText = "#FFFFFF",
        BadgeEOfficeBg = "#2B5B2B",
        BadgeEOfficeText = "#FFFFFF",
        WarningSurface = "#FFF4CE",
        WarningBorder = "#8A6D1F",
        UiFontFamily = "Segoe UI",
        MonoFontFamily = "Consolas"
    };

    public static RetroThemeConfig CreateAmberCrtTheme() => new()
    {
        Name = "amber-crt",
        DisplayName = "Amber CRT Terminal",
        Chrome = "#1F1A14",
        Surface = "#15120E",
        SurfaceAlt = "#1B1712",
        Rule = "#3A2F20",
        TitleBarStart = "#4A2E08",
        TitleBarEnd = "#7A4D10",
        TitleBarText = "#FFE2A6",
        InkPrimary = "#FFC14D",
        InkMuted = "#B88C44",
        BevelLight = "#4B3B24",
        BevelDark = "#0D0B08",
        BevelOuterDark = "#050403",
        Accent = "#FFB000",
        AccentText = "#15120E",
        SelectionBg = "#342716",
        HoverBg = "#251E14",
        FocusRing = "#FFD479",
        BadgeCampusBg = "#2C5866",
        BadgeCampusText = "#EAF7FA",
        BadgePersonalBg = "#8A4A16",
        BadgePersonalText = "#FFEBD2",
        BadgeEOfficeBg = "#3A5A2A",
        BadgeEOfficeText = "#E6F5DF",
        WarningSurface = "#3B2B10",
        WarningBorder = "#C48B22",
        UiFontFamily = "Consolas",
        MonoFontFamily = "Consolas"
    };

    public static RetroThemeConfig CreateThrowbackRybAeroTheme() => new()
    {
        Name = "throwback-ryb-aero",
        DisplayName = "Throwback RYB 85 (Aero Dark)",
        Chrome = "#282A30",
        Surface = "#1E1F24",
        SurfaceAlt = "#23252C",
        Rule = "#3F424B",
        TitleBarStart = "#C8123B",
        TitleBarEnd = "#A50E32",
        TitleBarText = "#F4F2E8",
        InkPrimary = "#F4F2E8",
        InkMuted = "#A9B0C0",
        BevelLight = "#525662",
        BevelDark = "#3F424B",
        BevelOuterDark = "#121318",
        Accent = "#FFD447",
        AccentText = "#121318",
        SelectionBg = "#0031A7",
        HoverBg = "#2E3446",
        FocusRing = "#00B0EC",
        BadgeCampusBg = "#0031A7",
        BadgeCampusText = "#F4F2E8",
        BadgePersonalBg = "#C8123B",
        BadgePersonalText = "#F4F2E8",
        BadgeEOfficeBg = "#00B0EC",
        BadgeEOfficeText = "#061030",
        WarningSurface = "#3B3116",
        WarningBorder = "#FFD447",
        UiFontFamily = "Segoe UI",
        MonoFontFamily = "Cascadia Mono"
    };

    public static RetroThemeConfig CreateThrowbackRybContrastTheme() => new()
    {
        Name = "throwback-ryb-contrast",
        DisplayName = "Throwback RYB 85 (Flat Contrast)",
        Chrome = "#0B1B4D",
        Surface = "#061030",
        SurfaceAlt = "#112566",
        Rule = "#2A52C8",
        TitleBarStart = "#C8123B",
        TitleBarEnd = "#C8123B",
        TitleBarText = "#F4F2E8",
        InkPrimary = "#F4F2E8",
        InkMuted = "#9EB4E8",
        BevelLight = "#F5C368",
        BevelDark = "#2A52C8",
        BevelOuterDark = "#060A18",
        Accent = "#F5C368",
        AccentText = "#061030",
        SelectionBg = "#0031A7",
        HoverBg = "#162E75",
        FocusRing = "#00B0EC",
        BadgeCampusBg = "#0031A7",
        BadgeCampusText = "#F4F2E8",
        BadgePersonalBg = "#C8123B",
        BadgePersonalText = "#F4F2E8",
        BadgeEOfficeBg = "#00B0EC",
        BadgeEOfficeText = "#061030",
        WarningSurface = "#3A2B0E",
        WarningBorder = "#F5C368",
        UiFontFamily = "Segoe UI",
        MonoFontFamily = "Cascadia Mono"
    };
}
