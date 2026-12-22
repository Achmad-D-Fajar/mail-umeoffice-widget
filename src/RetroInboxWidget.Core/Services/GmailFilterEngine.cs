using System.Text.RegularExpressions;
using RetroInboxWidget.Core.Models;

namespace RetroInboxWidget.Core.Services;

public sealed partial class GmailFilterEngine
{
    [GeneratedRegex(@"(?:code|kode|otp|pin|passcode|verif\w*|confirm\w*|sudo|security|token)[^0-9]{0,24}\b(\d{3}[-\s]\d{3}|\d{4,8})\b|\b(\d{3}[-\s]\d{3}|\d{4,8})\b[^0-9]{0,24}(?:is your|adalah|verification|confirmation|otp|code|kode)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ContextualCodeRegex();

    [GeneratedRegex(@"\b(\d{6})\b", RegexOptions.Compiled)]
    private static partial Regex SixDigitFallbackRegex();

    public FilterDecision Evaluate(GmailRawMessage message, FilterConfig config)
    {
        var senderEmail = ExtractEmail(message.SenderEmail, message.FromHeader);
        var senderDomain = ExtractDomain(senderEmail);
        var combinedText = $"{message.SenderName} {senderEmail} {message.Subject} {message.Snippet}".ToLowerInvariant();
        var isBulk = IsBulkMessage(message);

        // 1. User explicit ignore overrides always win.
        if (MatchesEmailOverride(senderEmail, senderDomain, config.AlwaysIgnoreSenders))
        {
            return FilterDecision.Skip("Ignored sender override");
        }

        // 2. Verification / confirmation / OTP codes are always kept and flagged so they can
        //    live in their own Codes tab or stay combined in Unread/Read.
        if (IsVerificationMessage(message, config))
        {
            return FilterDecision.Keep("Verification or confirmation code", isVerification: true);
        }

        if (MatchesEmailOverride(senderEmail, senderDomain, config.AlwaysImportantSenders))
        {
            return FilterDecision.Keep("Priority sender override");
        }

        var isCampus = string.Equals(message.AccountType, "campus", StringComparison.OrdinalIgnoreCase);
        var rule = isCampus ? config.Campus : config.Personal;

        // 2. Domain / keyword exclusions for known noise (checked before broad defaults,
        //    but after explicit domain/security whitelists for campus UM & transactional mail).
        if (MatchesDomain(senderDomain, rule.IncludeDomains))
        {
            // Still allow explicit ignore overrides (already handled above) and skip pure marketing
            // only when sender isn't a campus domain.
            return FilterDecision.Keep($"Included domain ({senderDomain})");
        }

        if (MatchesDomain(senderDomain, rule.ExcludeDomains))
        {
            // Allow security/auth alerts even from excluded dev/SaaS platforms (e.g. password/sudo).
            if (isCampus && MatchesKeyword(combinedText, rule.IncludeKeywords))
            {
                return FilterDecision.Keep("Security or campus keyword match");
            }

            return FilterDecision.Skip($"Excluded domain ({senderDomain})");
        }

        // Check include keywords (security/auth alerts, banking/payment, e-signatures, courses).
        if (MatchesKeyword(combinedText, rule.IncludeKeywords))
        {
            if (MatchesKeyword(combinedText, rule.ExcludeKeywords) && !IsHighPriorityAuthOrTransaction(combinedText))
            {
                return FilterDecision.Skip("Excluded marketing or survey keyword");
            }

            return FilterDecision.Keep("Important keyword match");
        }

        if (MatchesKeyword(combinedText, rule.ExcludeKeywords))
        {
            return FilterDecision.Skip("Excluded keyword");
        }

        if (rule.ExcludeBulkWhenNotIncluded && isBulk)
        {
            return FilterDecision.Skip("Bulk or mailing-list email");
        }

        // Personal 1-on-1 emails without bulk headers pass through.
        return FilterDecision.Keep(isCampus ? "Direct email" : "Primary direct email");
    }

    public bool IsVerificationMessage(GmailRawMessage message, FilterConfig config)
    {
        if (config.VerificationKeywords.Count == 0)
        {
            return false;
        }

        var haystack = $"{message.Subject} {message.Snippet} {message.SenderName}".ToLowerInvariant();
        return MatchesKeyword(haystack, config.VerificationKeywords);
    }

    public static string ExtractVerificationCode(string? subject, string? snippet, string? bodyPlain)
    {
        var candidates = new[]
        {
            subject ?? string.Empty,
            snippet ?? string.Empty,
            Truncate(bodyPlain, 1500)
        };

        foreach (var text in candidates)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;

            var contextual = ContextualCodeRegex().Match(text);
            if (contextual.Success)
            {
                var raw = !string.IsNullOrEmpty(contextual.Groups[1].Value)
                    ? contextual.Groups[1].Value
                    : contextual.Groups[2].Value;
                var normalized = raw.Replace("-", string.Empty).Replace(" ", string.Empty);
                if (!IsLikelyCalendarYear(normalized))
                {
                    return normalized;
                }
            }
        }

        foreach (var text in candidates.Take(2))
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var fallback = SixDigitFallbackRegex().Match(text);
            if (fallback.Success)
            {
                return fallback.Groups[1].Value;
            }
        }

        return string.Empty;
    }

    private static bool IsLikelyCalendarYear(string digits) =>
        digits.Length == 4 && int.TryParse(digits, out var n) && n >= 2015 && n <= 2039;

    private static string Truncate(string? text, int maxLen) =>
        string.IsNullOrEmpty(text) ? string.Empty : (text.Length <= maxLen ? text : text[..maxLen]);

    public static string ExtractEmail(string senderEmail, string fromHeader)
    {
        if (!string.IsNullOrWhiteSpace(senderEmail))
        {
            return senderEmail.Trim().ToLowerInvariant();
        }

        if (string.IsNullOrWhiteSpace(fromHeader))
        {
            return string.Empty;
        }

        var lt = fromHeader.IndexOf('<');
        var gt = fromHeader.IndexOf('>');
        if (lt >= 0 && gt > lt)
        {
            return fromHeader.Substring(lt + 1, gt - lt - 1).Trim().ToLowerInvariant();
        }

        var trimmed = fromHeader.Trim().ToLowerInvariant();
        return trimmed.Contains('@') ? trimmed : string.Empty;
    }

    public static string ExtractDisplayName(string fromHeader, string fallbackEmail)
    {
        if (string.IsNullOrWhiteSpace(fromHeader))
        {
            return fallbackEmail;
        }

        var lt = fromHeader.IndexOf('<');
        if (lt > 0)
        {
            var name = fromHeader.Substring(0, lt).Trim().Trim('"').Trim();
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
        }

        return string.IsNullOrWhiteSpace(fallbackEmail) ? fromHeader.Trim() : fallbackEmail;
    }

    private static string ExtractDomain(string email)
    {
        var at = email.LastIndexOf('@');
        return at >= 0 && at < email.Length - 1
            ? email.Substring(at + 1).Trim().ToLowerInvariant()
            : string.Empty;
    }

    private static bool IsBulkMessage(GmailRawMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.ListUnsubscribe))
        {
            return true;
        }

        var prec = message.Precedence?.Trim().ToLowerInvariant() ?? string.Empty;
        if (prec is "bulk" or "list" or "junk")
        {
            return true;
        }

        var autoSub = message.AutoSubmitted?.Trim().ToLowerInvariant() ?? string.Empty;
        if (autoSub.Contains("auto-bulk") || autoSub.Contains("auto-replied"))
        {
            return true;
        }

        return false;
    }

    private static bool MatchesEmailOverride(string email, string domain, IEnumerable<string> entries)
    {
        foreach (var raw in entries)
        {
            var entry = raw.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(entry)) continue;

            if (entry.StartsWith("@"))
            {
                var d = entry.TrimStart('@');
                if (domain == d || domain.EndsWith("." + d, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            else if (email == entry)
            {
                return true;
            }
            else if (!entry.Contains('@') && (domain == entry || domain.EndsWith("." + entry, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesDomain(string domain, IEnumerable<string> patterns)
    {
        if (string.IsNullOrEmpty(domain)) return false;

        foreach (var raw in patterns)
        {
            var pattern = raw.Trim().TrimStart('@').ToLowerInvariant();
            if (string.IsNullOrEmpty(pattern)) continue;

            if (domain == pattern || domain.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesKeyword(string lowerText, IEnumerable<string> keywords)
    {
        foreach (var raw in keywords)
        {
            var keyword = raw.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(keyword) && lowerText.Contains(keyword, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsHighPriorityAuthOrTransaction(string lowerText)
    {
        string[] critical =
        [
            "otp", "sudo", "verification code", "kode verifikasi", "security alert",
            "password", "personal access token", "authorized", "qris", "brimo",
            "transfer", "invoice", "receipt", "adobe sign", "docusign"
        ];
        return critical.Any(k => lowerText.Contains(k, StringComparison.Ordinal));
    }
}
