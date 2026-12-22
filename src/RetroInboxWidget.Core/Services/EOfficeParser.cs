using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using RetroInboxWidget.Core.Models;

namespace RetroInboxWidget.Core.Services;

public static partial class EOfficeParser
{
    public const string BaseOrigin = "https://eofficev2.um.ac.id";

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"(\d{8,16})$", RegexOptions.Compiled)]
    private static partial Regex TrailingNimRegex();

    public static IReadOnlyList<EOfficeItem> ParseFromHtml(string html, DateTime? fetchedAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return Array.Empty<EOfficeItem>();
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var rows = doc.DocumentNode.SelectNodes("//table[@id='inbox']/tbody/tr");
        if (rows is null || rows.Count == 0)
        {
            return Array.Empty<EOfficeItem>();
        }

        var now = fetchedAtUtc ?? DateTime.UtcNow;
        var results = new List<EOfficeItem>(rows.Count);

        foreach (var tr in rows)
        {
            var tds = tr.SelectNodes("./td");
            if (tds is null || tds.Count < 4)
            {
                continue;
            }

            var dateCell = tds[0];
            var subjectCell = tds[1];
            var senderCell = tds[2];
            var actionCell = tds[3];

            var dateSpan = dateCell.SelectSingleNode(".//span[contains(@class,'font-bold')]");
            var dateText = CleanText(dateSpan?.InnerText ?? dateCell.InnerText);
            var fullDateCellText = CleanText(dateCell.InnerText);
            var nim = ExtractStudentNim(dateText, fullDateCellText);

            var letterNumberNode = subjectCell.SelectSingleNode(".//span[contains(@class,'text-info')]");
            var letterNumber = CleanText(letterNumberNode?.InnerText ?? string.Empty);

            var rawSubject = CleanText(subjectCell.InnerText);
            var subject = StripLetterNumberFromSubject(rawSubject, letterNumber);

            var sender = CleanText(senderCell.InnerText);

            var fileLink = actionCell.SelectSingleNode(".//a[contains(@class,'File')]")
                           ?? actionCell.SelectSingleNode(".//a[contains(.,'File Surat')]");
            var lampiranLink = actionCell.SelectSingleNode(".//a[@title='Lampiran Surat']")
                               ?? actionCell.SelectSingleNode(".//a[contains(.,'Lampiran')]");

            var fileUrl = NormalizeUrl(fileLink?.GetAttributeValue("href", string.Empty));
            var lampiranUrl = NormalizeUrl(lampiranLink?.GetAttributeValue("href", string.Empty));

            if (string.IsNullOrWhiteSpace(subject) && string.IsNullOrWhiteSpace(fileUrl))
            {
                continue;
            }

            results.Add(new EOfficeItem
            {
                ItemKey = BuildItemKey(letterNumber, fileUrl, dateText, subject, sender),
                DateText = dateText,
                ParsedDate = IndonesianDateParser.Parse(dateText),
                StudentNim = nim,
                Subject = subject,
                LetterNumber = letterNumber,
                Sender = sender,
                FileSuratUrl = fileUrl,
                LampiranUrl = lampiranUrl,
                FetchedAtUtc = now
            });
        }

        return results;
    }

    public static IReadOnlyList<EOfficeItem> ParseFromRawRows(IEnumerable<EOfficeRawRow> rows, DateTime? fetchedAtUtc = null)
    {
        var now = fetchedAtUtc ?? DateTime.UtcNow;
        var results = new List<EOfficeItem>();

        foreach (var row in rows)
        {
            var dateText = CleanText(row.DateText);
            var nim = string.Empty;

            if (!string.IsNullOrWhiteSpace(row.DateHtml))
            {
                var doc = new HtmlDocument();
                doc.LoadHtml(row.DateHtml);
                var span = doc.DocumentNode.SelectSingleNode(".//span[contains(@class,'font-bold')]");
                if (span is not null)
                {
                    dateText = CleanText(span.InnerText);
                    nim = ExtractStudentNim(dateText, CleanText(doc.DocumentNode.InnerText));
                }
            }

            if (string.IsNullOrEmpty(nim))
            {
                var match = TrailingNimRegex().Match(dateText);
                if (match.Success && dateText.Length > match.Value.Length)
                {
                    nim = match.Value;
                    dateText = dateText.Substring(0, dateText.Length - nim.Length).Trim();
                }
            }

            var letterNumber = CleanText(row.LetterNumber);
            var subject = StripLetterNumberFromSubject(CleanText(row.SubjectText), letterNumber);
            var sender = CleanText(row.SenderText);
            var fileUrl = NormalizeUrl(row.FileUrl);
            var lampiranUrl = NormalizeUrl(row.LampiranUrl);

            if (string.IsNullOrWhiteSpace(subject) && string.IsNullOrWhiteSpace(fileUrl))
            {
                continue;
            }

            results.Add(new EOfficeItem
            {
                ItemKey = BuildItemKey(letterNumber, fileUrl, dateText, subject, sender),
                DateText = dateText,
                ParsedDate = IndonesianDateParser.Parse(dateText),
                StudentNim = nim,
                Subject = subject,
                LetterNumber = letterNumber,
                Sender = sender,
                FileSuratUrl = fileUrl,
                LampiranUrl = lampiranUrl,
                FetchedAtUtc = now
            });
        }

        return results;
    }

    public static string NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        var trimmed = WebUtility.HtmlDecode(url.Trim());
        if (trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            trimmed = BaseOrigin + trimmed;
        }

        // Collapse accidental double slashes in the path (e.g. eofficev2.um.ac.id//upload/...)
        // while preserving the scheme delimiter "://".
        var schemeEnd = trimmed.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0)
        {
            var schemePart = trimmed.Substring(0, schemeEnd + 3);
            var rest = trimmed.Substring(schemeEnd + 3);
            while (rest.Contains("//", StringComparison.Ordinal))
            {
                rest = rest.Replace("//", "/", StringComparison.Ordinal);
            }
            return schemePart + rest;
        }

        return trimmed;
    }

    public static string BuildItemKey(string letterNumber, string fileUrl, string dateText, string subject, string sender)
    {
        if (!string.IsNullOrWhiteSpace(letterNumber))
        {
            return letterNumber.Trim();
        }

        var source = !string.IsNullOrWhiteSpace(fileUrl)
            ? fileUrl.Trim()
            : $"{dateText}|{subject}|{sender}";

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(source));
        return "h_" + Convert.ToHexString(bytes.AsSpan(0, 10)).ToLowerInvariant();
    }

    private static string ExtractStudentNim(string dateText, string fullCellText)
    {
        if (string.IsNullOrWhiteSpace(fullCellText))
        {
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(dateText) && fullCellText.StartsWith(dateText, StringComparison.OrdinalIgnoreCase))
        {
            return fullCellText.Substring(dateText.Length).Trim();
        }

        var match = TrailingNimRegex().Match(fullCellText);
        return match.Success ? match.Value : string.Empty;
    }

    private static string StripLetterNumberFromSubject(string rawSubject, string letterNumber)
    {
        if (string.IsNullOrWhiteSpace(rawSubject))
        {
            return string.Empty;
        }

        var subject = rawSubject;
        if (!string.IsNullOrEmpty(letterNumber))
        {
            var idx = subject.LastIndexOf(letterNumber, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                subject = subject.Substring(0, idx).Trim();
            }
        }

        subject = subject.TrimEnd('|', ' ', '-');
        return subject.Trim();
    }

    private static string CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decoded = WebUtility.HtmlDecode(value);
        return WhitespaceRegex().Replace(decoded, " ").Trim();
    }
}
