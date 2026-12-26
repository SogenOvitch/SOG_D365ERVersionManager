using System.Globalization;
using System.Text.RegularExpressions;

namespace D365ERVersionManager.Core.Service;

/// <summary>A condition on the versions to list. The environment applies it, with the syntax of the filters of D365.</summary>
/// <param name="Field">One of <see cref="Fields"/>.</param>
/// <param name="Range">For instance <c>GST*</c>, <c>!Draft</c>, <c>10..20</c>, <c>2026-01-31..</c>.</param>
public sealed partial record ErVersionFilter(string Field, string Range)
{
    private static readonly string[] Statuses = ["Draft", "Completed", "Shared", "Discontinued"];

    /// <summary>The fields SOG_ER filters on.</summary>
    public static IReadOnlyList<string> Fields { get; } =
    [
        "Name", "Description", "Vendor", "ConfigurationGuid", "Status", "PublicVersionNumber", "VersionNumber",
        "VersionDescription", "VersionDateTime", "ModifiedDateTime", "ModifiedBy",
    ];

    /// <summary>How to write a range on a field.</summary>
    public static string HintOf(string field) => field switch
    {
        "Status" => "Draft, Completed, Shared or Discontinued; several with commas; !Draft for all but the drafts",
        "VersionNumber" => "The internal number: 12, >12, 10..20 or 1,5,9",
        "VersionDateTime" or "ModifiedDateTime" => "UTC: 2026-01-31, 2026-01-01..2026-01-31, or 2026-01-31T08:00:00..",
        "ConfigurationGuid" => "The whole id of the configuration",
        _ => "The syntax of D365: GST*, *mapping*, !Test*, A..F, or several with commas",
    };

    /// <summary>
    /// The filter as SOG_ER reads it. A service of D365 that refuses a call does not say why: what it cannot read is
    /// refused here, with a reason.
    /// </summary>
    /// <exception cref="FormatException">The range cannot be read.</exception>
    public ErVersionFilter ToService()
    {
        string range = Range.Trim();
        return this with
        {
            Range = Field switch
            {
                "VersionDateTime" or "ModifiedDateTime" => DateRange(range),
                "VersionNumber" when !NumberRange().IsMatch(range) => throw Unreadable(),
                "ConfigurationGuid" => Guid.TryParse(range, out Guid guid) ? guid.ToString("B") : throw Unreadable(),
                "Status" => StatusRange(range),
                _ => range,
            },
        };
    }

    private string StatusRange(string range) => string.Join(',', range.Split(',').Select(part =>
    {
        string name = part.Trim();
        string not = name.StartsWith('!') ? "!" : string.Empty;
        return not + (Statuses.FirstOrDefault(s => s.Equals(name[not.Length..].Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw Unreadable());
    }));

    /// <summary>A date without a time is the whole day.</summary>
    private string DateRange(string range)
    {
        int separator = range.IndexOf("..", StringComparison.Ordinal);
        string lower = separator < 0 ? range : range[..separator].Trim();
        string upper = separator < 0 ? range : range[(separator + 2)..].Trim();
        if (lower.Length == 0 && upper.Length == 0) throw Unreadable();
        return separator < 0 && lower.Contains('T')
            ? DateOf(lower, string.Empty)
            : $"{DateOf(lower, "T00:00:00")}..{DateOf(upper, "T23:59:59")}";
    }

    private string DateOf(string text, string time)
    {
        if (text.Length == 0) return text;
        string full = (text.Contains('T') ? text : text + time).TrimEnd('Z');
        return DateTime.TryParseExact(full, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? full : throw Unreadable();
    }

    private FormatException Unreadable() => new($"The filter on {Field} cannot be read: '{Range}'. {HintOf(Field)}.");

    [GeneratedRegex(@"^([!<>]?\d+|\d+(,\d+)+|\d+\.\.\d*|\.\.\d+)$")]
    private static partial Regex NumberRange();
}
