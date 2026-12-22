using System.Windows;
using System.Windows.Media;
using RetroInboxWidget.Core.Models;

namespace RetroInboxWidget.ViewModels;

public sealed class GmailRowViewModel
{
    public GmailItem Item { get; }
    public string ReceivingEmail => !string.IsNullOrWhiteSpace(Item.AccountEmail) ? Item.AccountEmail : Item.SourceBadge;
    public string SourceBadge => ReceivingEmail;
    public string SenderDisplay => string.IsNullOrWhiteSpace(Item.SenderName) ? Item.SenderEmail : Item.SenderName;
    public string Subject => Item.Subject;
    public string Snippet => Item.Snippet;
    public string TimeLabel => FormatRelativeTime(Item.ReceivedAtUtc);
    public bool IsUnread => Item.IsUnread;
    public bool IsVerification => Item.IsVerification;
    public string ExtractedCode => Item.ExtractedCode;
    public bool HasExtractedCode => !string.IsNullOrWhiteSpace(Item.ExtractedCode);
    public FontWeight SubjectWeight => Item.IsUnread ? FontWeights.SemiBold : FontWeights.Normal;
    public string ToggleReadTooltip => Item.IsUnread ? "Mark read" : "Mark unread";
    public string ToggleReadLabel => Item.IsUnread ? "Read" : "Unread";

    public Geometry? ToggleReadIcon
    {
        get
        {
            var key = Item.IsUnread ? "IconCheckGeo" : "IconUndoGeo";
            return System.Windows.Application.Current?.TryFindResource(key) as Geometry;
        }
    }

    public System.Windows.Media.Brush BadgeBackground
    {
        get
        {
            var key = string.Equals(Item.AccountType, "campus", StringComparison.OrdinalIgnoreCase)
                ? "BadgeCampusBrush"
                : "BadgePersonalBrush";
            return System.Windows.Application.Current?.TryFindResource(key) as System.Windows.Media.Brush
                   ?? System.Windows.Media.Brushes.SlateGray;
        }
    }

    public System.Windows.Media.Brush BadgeForeground
    {
        get
        {
            var key = string.Equals(Item.AccountType, "campus", StringComparison.OrdinalIgnoreCase)
                ? "BadgeCampusTextBrush"
                : "BadgePersonalTextBrush";
            return System.Windows.Application.Current?.TryFindResource(key) as System.Windows.Media.Brush
                   ?? System.Windows.Media.Brushes.White;
        }
    }

    public GmailRowViewModel(GmailItem item) => Item = item;

    public static string FormatRelativeTime(DateTime utc)
    {
        var local = utc.ToLocalTime();
        var span = DateTime.Now - local;
        if (span.TotalMinutes < 1) return "Just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m ago";
        if (local.Date == DateTime.Today) return local.ToString("HH:mm");
        if (local.Date == DateTime.Today.AddDays(-1)) return "Yesterday";
        if (local.Year == DateTime.Today.Year) return local.ToString("dd MMM");
        return local.ToString("dd MMM yy");
    }
}

public sealed class EOfficeRowViewModel
{
    public EOfficeItem Item { get; }
    public string Subject => Item.Subject;
    public string Sender => Item.Sender;
    public string LetterNumber => Item.LetterNumber;
    public string DateText => Item.DateText;
    public bool IsRead => Item.IsRead;
    public FontWeight SubjectWeight => Item.IsRead ? FontWeights.Normal : FontWeights.SemiBold;
    public bool HasFile => !string.IsNullOrWhiteSpace(Item.FileSuratUrl);
    public bool HasLampiran => !string.IsNullOrWhiteSpace(Item.LampiranUrl);
    public IReadOnlyList<string> Categories => Item.Categories;
    public bool HasCategories => Item.Categories.Count > 0;
    public string ToggleReadLabel => Item.IsRead ? "Unread" : "Read";
    public string ToggleReadTooltip => Item.IsRead ? "Mark unread" : "Mark read";

    public Geometry? ToggleReadIcon
    {
        get
        {
            var key = Item.IsRead ? "IconUndoGeo" : "IconCheckGeo";
            return System.Windows.Application.Current?.TryFindResource(key) as Geometry;
        }
    }

    public EOfficeRowViewModel(EOfficeItem item) => Item = item;
}
