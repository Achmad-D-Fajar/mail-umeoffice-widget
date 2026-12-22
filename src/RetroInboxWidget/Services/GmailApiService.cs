using System.IO;
using System.Text;
using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Gmail.v1;
using Google.Apis.Gmail.v1.Data;
using Google.Apis.Services;
using RetroInboxWidget.Core.Models;
using RetroInboxWidget.Core.Services;

namespace RetroInboxWidget.Services;

public sealed class GmailApiService : IMailSource
{
    private const string ApplicationName = "RetroInboxWidget";
    private const int MaxMessagesPerAccount = 60;
    private static readonly string[] Scopes = [GmailService.Scope.GmailModify];

    private readonly AppPaths _paths;
    private readonly DpapiDataStore _dataStore;
    private readonly GmailFilterEngine _filterEngine;

    public GmailApiService(AppPaths paths, GmailFilterEngine filterEngine)
    {
        _paths = paths;
        _filterEngine = filterEngine;
        _dataStore = new DpapiDataStore(paths.TokensDir);
    }

    public bool HasCredentialsFile() => File.Exists(_paths.CredentialsPath);

    public bool IsAccountAuthorized(string accountKey) => _dataStore.HasTokenForKey(accountKey);

    public async Task<MailSyncResult> AuthorizeAndSyncAsync(GmailAccountConfig account, FilterConfig filters, CancellationToken ct = default)
    {
        if (!HasCredentialsFile())
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                NeedsCredentialsFile = true,
                ErrorMessage = "Missing credentials.json. Add your Google Cloud Desktop OAuth file in the config folder."
            };
        }

        try
        {
            var service = await CreateServiceAsync(account.Key, interactive: true, ct);
            return await FetchMessagesAsync(service, account, filters, ct);
        }
        catch (TokenResponseException ex) when (ex.Error?.Error == "access_denied")
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                AdminBlocked = string.Equals(account.AccountType, "campus", StringComparison.OrdinalIgnoreCase),
                ErrorMessage = string.Equals(account.AccountType, "campus", StringComparison.OrdinalIgnoreCase)
                    ? "Access denied. Check that this account is listed as a Test User, or campus IT may block unverified OAuth apps."
                    : "Sign-in cancelled or access denied by Google."
            };
        }
        catch (Exception ex)
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                NeedsReconnect = true,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<MailSyncResult> SyncAccountAsync(GmailAccountConfig account, FilterConfig filters, CancellationToken ct = default)
    {
        if (!HasCredentialsFile())
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                NeedsCredentialsFile = true,
                ErrorMessage = "Missing credentials.json."
            };
        }

        if (!IsAccountAuthorized(account.Key))
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                NeedsReconnect = true,
                ErrorMessage = $"{account.DisplayLabel} Gmail is not connected yet."
            };
        }

        try
        {
            var service = await CreateServiceAsync(account.Key, interactive: false, ct);
            return await FetchMessagesAsync(service, account, filters, ct);
        }
        catch (TokenResponseException ex)
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                NeedsReconnect = true,
                ErrorMessage = $"Session expired for {account.DisplayLabel}: {ex.Error?.ErrorDescription ?? ex.Message}"
            };
        }
        catch (GoogleApiException ex)
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                ErrorMessage = $"Gmail API error ({account.DisplayLabel}): {ex.Message}"
            };
        }
        catch (Exception ex)
        {
            return new MailSyncResult
            {
                AccountKey = account.Key,
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task DisconnectAccountAsync(string accountKey, CancellationToken ct = default)
    {
        await _dataStore.DeleteAsync<TokenResponse>(accountKey);
    }

    public async Task<bool> SetReadStateAsync(GmailAccountConfig account, string messageId, bool isRead, CancellationToken ct = default)
    {
        if (!HasCredentialsFile() || !IsAccountAuthorized(account.Key))
        {
            return false;
        }

        try
        {
            var service = await CreateServiceAsync(account.Key, interactive: false, ct);
            var modify = new ModifyMessageRequest();
            if (isRead)
            {
                modify.RemoveLabelIds = ["UNREAD"];
            }
            else
            {
                modify.AddLabelIds = ["UNREAD"];
            }

            await service.Users.Messages.Modify(modify, "me", messageId).ExecuteAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<GmailService> CreateServiceAsync(string accountKey, bool interactive, CancellationToken ct)
    {
        await using var stream = new FileStream(_paths.CredentialsPath, FileMode.Open, FileAccess.Read);
        var secrets = (await GoogleClientSecrets.FromStreamAsync(stream, ct)).Secrets;

        UserCredential credential;
        if (interactive)
        {
            credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                secrets,
                Scopes,
                accountKey,
                ct,
                _dataStore);
        }
        else
        {
            var token = await _dataStore.GetAsync<TokenResponse>(accountKey)
                        ?? throw new InvalidOperationException("No saved OAuth token.");

            var flow = new Google.Apis.Auth.OAuth2.Flows.GoogleAuthorizationCodeFlow(
                new Google.Apis.Auth.OAuth2.Flows.GoogleAuthorizationCodeFlow.Initializer
                {
                    ClientSecrets = secrets,
                    Scopes = Scopes,
                    DataStore = _dataStore
                });

            credential = new UserCredential(flow, accountKey, token);
            if (credential.Token.IsStale)
            {
                await credential.RefreshTokenAsync(ct);
            }
        }

        return new GmailService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = ApplicationName
        });
    }

    private async Task<MailSyncResult> FetchMessagesAsync(
        GmailService service,
        GmailAccountConfig account,
        FilterConfig filters,
        CancellationToken ct)
    {
        var profile = await service.Users.GetProfile("me").ExecuteAsync(ct);
        var emailAddress = profile.EmailAddress ?? account.Email;

        var query = string.Equals(account.AccountType, "personal", StringComparison.OrdinalIgnoreCase)
            ? "in:inbox category:primary newer_than:60d"
            : "in:inbox newer_than:60d";

        var listReq = service.Users.Messages.List("me");
        listReq.Q = query;
        listReq.MaxResults = MaxMessagesPerAccount;
        var listResp = await listReq.ExecuteAsync(ct);

        var items = new List<GmailItem>();
        if (listResp.Messages is not null)
        {
            foreach (var msgRef in listResp.Messages)
            {
                ct.ThrowIfCancellationRequested();

                var getReq = service.Users.Messages.Get("me", msgRef.Id);
                getReq.Format = UsersResource.MessagesResource.GetRequest.FormatEnum.Full;
                var msg = await getReq.ExecuteAsync(ct);

                var raw = MapToRawMessage(msg, account, emailAddress);
                var decision = _filterEngine.Evaluate(raw, filters);
                if (!decision.IsImportant)
                {
                    continue;
                }

                items.Add(new GmailItem
                {
                    AccountKey = account.Key,
                    MessageId = raw.MessageId,
                    ThreadId = raw.ThreadId,
                    AccountEmail = emailAddress,
                    SourceBadge = string.IsNullOrWhiteSpace(account.DisplayLabel)
                        ? (string.Equals(account.AccountType, "campus", StringComparison.OrdinalIgnoreCase) ? "Campus" : "Personal")
                        : account.DisplayLabel,
                    AccountType = account.AccountType,
                    SenderName = raw.SenderName,
                    SenderEmail = raw.SenderEmail,
                    Subject = string.IsNullOrWhiteSpace(raw.Subject) ? "(No subject)" : raw.Subject,
                    Snippet = raw.Snippet,
                    BodyHtml = raw.BodyHtml,
                    BodyPlain = raw.BodyPlain,
                    ReceivedAtUtc = raw.ReceivedAtUtc,
                    IsUnread = raw.IsUnread,
                    HasAttachments = raw.HasAttachments,
                    MatchedRule = decision.Reason,
                    IsVerification = decision.IsVerification,
                    ExtractedCode = decision.IsVerification
                        ? GmailFilterEngine.ExtractVerificationCode(raw.Subject, raw.Snippet, raw.BodyPlain)
                        : string.Empty,
                    WebUrl = BuildGmailWebUrl(emailAddress, raw.ThreadId)
                });
            }
        }

        return new MailSyncResult
        {
            AccountKey = account.Key,
            AccountEmail = emailAddress,
            Success = true,
            Items = items
        };
    }

    private static GmailRawMessage MapToRawMessage(Google.Apis.Gmail.v1.Data.Message msg, GmailAccountConfig account, string accountEmail)
    {
        var headers = msg.Payload?.Headers ?? Array.Empty<MessagePartHeader>();
        var fromHeader = GetHeader(headers, "From");
        var senderEmail = GmailFilterEngine.ExtractEmail(string.Empty, fromHeader);
        var senderName = GmailFilterEngine.ExtractDisplayName(fromHeader, senderEmail);

        string html = string.Empty;
        string plain = string.Empty;
        bool hasAttachments = false;
        ExtractBodyParts(msg.Payload, ref html, ref plain, ref hasAttachments);

        var receivedUtc = msg.InternalDate.HasValue
            ? DateTimeOffset.FromUnixTimeMilliseconds(msg.InternalDate.Value).UtcDateTime
            : DateTime.UtcNow;

        return new GmailRawMessage
        {
            AccountKey = account.Key,
            AccountType = account.AccountType,
            AccountEmail = accountEmail,
            MessageId = msg.Id ?? string.Empty,
            ThreadId = msg.ThreadId ?? msg.Id ?? string.Empty,
            FromHeader = fromHeader,
            SenderName = senderName,
            SenderEmail = senderEmail,
            Subject = GetHeader(headers, "Subject"),
            Snippet = System.Net.WebUtility.HtmlDecode(msg.Snippet ?? string.Empty),
            BodyHtml = html,
            BodyPlain = plain,
            ListUnsubscribe = GetHeader(headers, "List-Unsubscribe"),
            Precedence = GetHeader(headers, "Precedence"),
            AutoSubmitted = GetHeader(headers, "Auto-Submitted"),
            LabelIds = msg.LabelIds?.ToList() ?? new List<string>(),
            ReceivedAtUtc = receivedUtc,
            HasAttachments = hasAttachments
        };
    }

    private static string GetHeader(IList<MessagePartHeader> headers, string name) =>
        headers.FirstOrDefault(h => string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

    private static void ExtractBodyParts(MessagePart? part, ref string html, ref string plain, ref bool hasAttachments)
    {
        if (part is null) return;

        if (!string.IsNullOrWhiteSpace(part.Filename))
        {
            hasAttachments = true;
        }

        var mime = part.MimeType?.ToLowerInvariant() ?? string.Empty;
        if (mime == "text/html" && !string.IsNullOrWhiteSpace(part.Body?.Data) && string.IsNullOrEmpty(html))
        {
            html = DecodeBase64Url(part.Body.Data);
        }
        else if (mime == "text/plain" && !string.IsNullOrWhiteSpace(part.Body?.Data) && string.IsNullOrEmpty(plain))
        {
            plain = DecodeBase64Url(part.Body.Data);
        }

        if (part.Parts is not null)
        {
            foreach (var child in part.Parts)
            {
                ExtractBodyParts(child, ref html, ref plain, ref hasAttachments);
            }
        }
    }

    private static string DecodeBase64Url(string input)
    {
        try
        {
            var base64 = input.Replace('-', '+').Replace('_', '/');
            switch (base64.Length % 4)
            {
                case 2: base64 += "=="; break;
                case 3: base64 += "="; break;
            }
            var bytes = Convert.FromBase64String(base64);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string BuildGmailWebUrl(string accountEmail, string threadId) =>
        $"https://mail.google.com/mail/u/?authuser={Uri.EscapeDataString(accountEmail)}#all/{Uri.EscapeDataString(threadId)}";
}
