using System.Globalization;
using System.Text.RegularExpressions;

namespace RetroInboxWidget.Core.Services;

public static partial class IndonesianDateParser
{
    private static readonly Dictionary<string, int> MonthMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["januari"] = 1, ["jan"] = 1, ["january"] = 1,
        ["februari"] = 2, ["feb"] = 2, ["february"] = 2,
        ["maret"] = 3, ["mar"] = 3, ["march"] = 3,
        ["april"] = 4, ["apr"] = 4,
        ["mei"] = 5, ["may"] = 5,
        ["juni"] = 6, ["jun"] = 6, ["june"] = 6,
        ["juli"] = 7, ["jul"] = 7, ["july"] = 7,
        ["agustus"] = 8, ["agt"] = 8, ["agu"] = 8, ["aug"] = 8, ["august"] = 8,
        ["september"] = 9, ["sep"] = 9, ["sept"] = 9,
        ["oktober"] = 10, ["okt"] = 10, ["oct"] = 10, ["october"] = 10,
        ["november"] = 11, ["nov"] = 11,
        ["desember"] = 12, ["des"] = 12, ["dec"] = 12, ["december"] = 12
    };

    [GeneratedRegex(@"^\s*(\d{1,2})\s+([A-Za-z]+)\s+(\d{4})", RegexOptions.Compiled)]
    private static partial Regex DayMonthYearRegex();

    public static DateTime? Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        var match = DayMonthYearRegex().Match(input);
        if (match.Success &&
            int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var day) &&
            MonthMap.TryGetValue(match.Groups[2].Value, out var month) &&
            int.TryParse(match.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year))
        {
            if (year >= 1990 && year <= 2100 && month >= 1 && month <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
            {
                return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
            }
        }

        if (DateTime.TryParse(input.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }
}
