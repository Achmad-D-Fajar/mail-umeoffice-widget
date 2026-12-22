using System.Text.RegularExpressions;
using RetroInboxWidget.Core.Models;

namespace RetroInboxWidget.Core.Services;

public sealed class EOfficeClassifier
{
    public List<string> Classify(EOfficeItem item, FilterConfig config)
    {
        var matched = new List<string>();
        var subjectLower = (item.Subject ?? string.Empty).ToLowerInvariant();
        var senderText = item.Sender ?? string.Empty;

        foreach (var rule in config.EOfficeCategories)
        {
            if (string.IsNullOrWhiteSpace(rule.Name)) continue;

            var hit = false;

            if (rule.SubjectKeywords.Count > 0)
            {
                hit = rule.SubjectKeywords.Any(kw =>
                {
                    var trimmed = kw.Trim().ToLowerInvariant();
                    return !string.IsNullOrEmpty(trimmed) && subjectLower.Contains(trimmed, StringComparison.Ordinal);
                });
            }

            if (!hit && rule.SenderKeywords.Count > 0)
            {
                hit = rule.SenderKeywords.Any(kw =>
                {
                    var trimmed = kw.Trim();
                    if (string.IsNullOrEmpty(trimmed)) return false;

                    if (rule.MatchSenderWordBoundary)
                    {
                        return Regex.IsMatch(senderText, $@"\b{Regex.Escape(trimmed)}\b", RegexOptions.IgnoreCase);
                    }

                    return senderText.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
                });
            }

            if (hit && !matched.Contains(rule.Name, StringComparer.OrdinalIgnoreCase))
            {
                matched.Add(rule.Name);
            }
        }

        return matched;
    }

    public void ClassifyAll(IEnumerable<EOfficeItem> items, FilterConfig config)
    {
        foreach (var item in items)
        {
            item.Categories = Classify(item, config);
        }
    }

    public bool ShouldNotify(EOfficeItem item, FilterConfig config)
    {
        if (config.NotifyEOfficeCategories.Count == 0 || item.Categories.Count == 0)
        {
            return false;
        }

        return item.Categories.Any(cat =>
            config.NotifyEOfficeCategories.Contains(cat, StringComparer.OrdinalIgnoreCase));
    }
}
