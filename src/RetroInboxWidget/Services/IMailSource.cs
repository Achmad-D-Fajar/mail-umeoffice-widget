using RetroInboxWidget.Core.Models;

namespace RetroInboxWidget.Services;

public sealed class MailSyncResult
{
    public string AccountKey { get; init; } = string.Empty;
    public string AccountEmail { get; init; } = string.Empty;
    public bool Success { get; init; }
    public bool NeedsCredentialsFile { get; init; }
    public bool NeedsReconnect { get; init; }
    public bool AdminBlocked { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public IReadOnlyList<GmailItem> Items { get; init; } = Array.Empty<GmailItem>();
}

public interface IMailSource
{
    bool HasCredentialsFile();
    bool IsAccountAuthorized(string accountKey);
    Task<MailSyncResult> AuthorizeAndSyncAsync(GmailAccountConfig account, FilterConfig filters, CancellationToken ct = default);
    Task<MailSyncResult> SyncAccountAsync(GmailAccountConfig account, FilterConfig filters, CancellationToken ct = default);
    Task DisconnectAccountAsync(string accountKey, CancellationToken ct = default);
    Task<bool> SetReadStateAsync(GmailAccountConfig account, string messageId, bool isRead, CancellationToken ct = default);
}
