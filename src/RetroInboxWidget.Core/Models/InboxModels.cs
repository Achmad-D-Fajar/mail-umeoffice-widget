using System.Text.Json.Serialization;

namespace RetroInboxWidget.Core.Models;

public sealed class GmailAccountConfig
{
    public string Key { get; set; } = string.Empty;
    public string DisplayLabel { get; set; } = string.Empty;
    public string AccountType { get; set; } = "personal"; // "campus" or "personal"
    public string Email { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}

public sealed class GmailItem
{
    public string AccountKey { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    public string ThreadId { get; set; } = string.Empty;
    public string AccountEmail { get; set; } = string.Empty;
    public string SourceBadge { get; set; } = string.Empty; // "Campus" or "Personal"
    public string AccountType { get; set; } = "personal";
    public string SenderName { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Snippet { get; set; } = string.Empty;
    public string BodyHtml { get; set; } = string.Empty;
    public string BodyPlain { get; set; } = string.Empty;
    public DateTime ReceivedAtUtc { get; set; }
    public bool IsUnread { get; set; }
    public string WebUrl { get; set; } = string.Empty;
    public bool HasAttachments { get; set; }
    public string MatchedRule { get; set; } = string.Empty;
    public bool IsVerification { get; set; }
    public string ExtractedCode { get; set; } = string.Empty;
}

public sealed class GmailRawMessage
{
    public string AccountKey { get; set; } = string.Empty;
    public string AccountType { get; set; } = "personal";
    public string AccountEmail { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    public string ThreadId { get; set; } = string.Empty;
    public string FromHeader { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Snippet { get; set; } = string.Empty;
    public string BodyHtml { get; set; } = string.Empty;
    public string BodyPlain { get; set; } = string.Empty;
    public string ListUnsubscribe { get; set; } = string.Empty;
    public string Precedence { get; set; } = string.Empty;
    public string AutoSubmitted { get; set; } = string.Empty;
    public IReadOnlyList<string> LabelIds { get; set; } = Array.Empty<string>();
    public DateTime ReceivedAtUtc { get; set; }
    public bool HasAttachments { get; set; }

    [JsonIgnore]
    public bool IsUnread => LabelIds.Contains("UNREAD", StringComparer.OrdinalIgnoreCase);
}

public sealed class FilterDecision
{
    public bool IsImportant { get; init; }
    public bool IsVerification { get; init; }
    public string Reason { get; init; } = string.Empty;

    public static FilterDecision Keep(string reason, bool isVerification = false) =>
        new() { IsImportant = true, IsVerification = isVerification, Reason = reason };

    public static FilterDecision Skip(string reason) =>
        new() { IsImportant = false, IsVerification = false, Reason = reason };
}

public sealed class EOfficeItem
{
    public string ItemKey { get; set; } = string.Empty;
    public string DateText { get; set; } = string.Empty;
    public DateTime? ParsedDate { get; set; }
    public string StudentNim { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string LetterNumber { get; set; } = string.Empty;
    public string Sender { get; set; } = string.Empty;
    public string FileSuratUrl { get; set; } = string.Empty;
    public string LampiranUrl { get; set; } = string.Empty;
    public List<string> Categories { get; set; } = new();
    public bool IsRead { get; set; }
    public DateTime FetchedAtUtc { get; set; }
}

public sealed class EOfficeRawRow
{
    public string DateHtml { get; set; } = string.Empty;
    public string DateText { get; set; } = string.Empty;
    public string SubjectHtml { get; set; } = string.Empty;
    public string SubjectText { get; set; } = string.Empty;
    public string LetterNumber { get; set; } = string.Empty;
    public string SenderText { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public string LampiranUrl { get; set; } = string.Empty;
}

public sealed class AppConfig
{
    public string ThemeName { get; set; } = "warm-win95";
    public string PinMode { get; set; } = "DesktopPinned"; // "DesktopPinned" or "NormalFloating"
    public bool LockPosition { get; set; }
    public bool AutoStartWithWindows { get; set; } = true;
    public bool NotificationsEnabled { get; set; } = true;
    public int GmailRefreshMinutes { get; set; } = 5;
    public int EOfficeRefreshMinutes { get; set; } = 15;
    public int EOfficeCachedPages { get; set; } = 2;
    public double WindowLeft { get; set; } = 80;
    public double WindowTop { get; set; } = 80;
    public double WindowWidth { get; set; } = 460;
    public double WindowHeight { get; set; } = 640;
    public bool SeparateVerificationTab { get; set; } = true;
    public bool SplitViewEnabled { get; set; }
    public double SinglePaneWidth { get; set; } = 460;
    public double SplitPaneWidth { get; set; } = 880;
    public string SelectedGmailAccountKey { get; set; } = string.Empty;
    public List<GmailAccountConfig> GmailAccounts { get; set; } = new();
}

public sealed class AccountFilterRule
{
    public List<string> IncludeDomains { get; set; } = new();
    public List<string> IncludeKeywords { get; set; } = new();
    public List<string> ExcludeDomains { get; set; } = new();
    public List<string> ExcludeKeywords { get; set; } = new();
    public bool ExcludeBulkWhenNotIncluded { get; set; } = true;
}

public sealed class EOfficeCategoryRule
{
    public string Name { get; set; } = string.Empty;
    public List<string> SubjectKeywords { get; set; } = new();
    public List<string> SenderKeywords { get; set; } = new();
    public bool MatchSenderWordBoundary { get; set; }
}

public sealed class FilterConfig
{
    public List<string> AlwaysImportantSenders { get; set; } = new();
    public List<string> AlwaysIgnoreSenders { get; set; } = new();
    public AccountFilterRule Campus { get; set; } = new();
    public AccountFilterRule Personal { get; set; } = new();
    public List<string> VerificationKeywords { get; set; } = new();
    public List<EOfficeCategoryRule> EOfficeCategories { get; set; } = new();
    public List<string> NotifyEOfficeCategories { get; set; } = new();
}

public sealed class RetroThemeConfig
{
    public string Name { get; set; } = "warm-win95";
    public string DisplayName { get; set; } = "Warm Classic Windows";
    public string Chrome { get; set; } = "#EFE6D5";
    public string Surface { get; set; } = "#FAF5EB";
    public string SurfaceAlt { get; set; } = "#F4ECDC";
    public string Rule { get; set; } = "#DDD0BA";
    public string TitleBarStart { get; set; } = "#6E352C";
    public string TitleBarEnd { get; set; } = "#9C523B";
    public string TitleBarText { get; set; } = "#FFF8EE";
    public string InkPrimary { get; set; } = "#2B2118";
    public string InkMuted { get; set; } = "#6E5E4F";
    public string BevelLight { get; set; } = "#FFFDF7";
    public string BevelDark { get; set; } = "#8C7A64";
    public string BevelOuterDark { get; set; } = "#4A3B2C";
    public string Accent { get; set; } = "#8B3A2B";
    public string AccentText { get; set; } = "#FFF8EE";
    public string SelectionBg { get; set; } = "#E5D4BA";
    public string HoverBg { get; set; } = "#F1E6D2";
    public string FocusRing { get; set; } = "#4A3B2C";
    public string BadgeCampusBg { get; set; } = "#2D5A6B";
    public string BadgeCampusText { get; set; } = "#FAF5EB";
    public string BadgePersonalBg { get; set; } = "#A65D2E";
    public string BadgePersonalText { get; set; } = "#FAF5EB";
    public string BadgeEOfficeBg { get; set; } = "#4F6D3A";
    public string BadgeEOfficeText { get; set; } = "#FAF5EB";
    public string WarningSurface { get; set; } = "#F6E3B4";
    public string WarningBorder { get; set; } = "#9E7328";
    public string UiFontFamily { get; set; } = "Segoe UI";
    public string MonoFontFamily { get; set; } = "Consolas";
}
