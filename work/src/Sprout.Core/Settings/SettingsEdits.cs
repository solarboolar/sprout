using System.Globalization;
using System.Text;
using Sprout.Core.Apps;
using Sprout.Core.Moods;

namespace Sprout.Core.Settings;

/// <summary>What a plant may be called.</summary>
public static class PlantNames
{
    public const string Default = "Sprout";

    /// <summary>Long enough for a real name, short enough for the tray tooltip and a notification title.</summary>
    public const int MaxLength = 24;

    /// <summary>
    /// Tidies what was typed: line breaks and runs of spaces become one space, the ends are
    /// trimmed, and anything past <see cref="MaxLength"/> characters is cut. Null when
    /// nothing is left, so the caller can keep the name it had.
    /// </summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var tidy = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                pendingSpace = tidy.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                tidy.Append(' ');
                pendingSpace = false;
            }

            tidy.Append(rune.ToString());
        }

        if (tidy.Length == 0)
        {
            return null;
        }

        // Count what a person sees as one character, so an emoji is never cut in half.
        var name = tidy.ToString();
        var elements = new StringInfo(name);
        return elements.LengthInTextElements <= MaxLength
            ? name
            : elements.SubstringByTextElements(0, MaxLength).TrimEnd();
    }
}

/// <summary>
/// The never-quit list as the user edits it: executable names such as "code.exe", or full
/// paths. Matches how <see cref="Actions.ProtectedProcessPolicy"/> reads the list.
/// </summary>
public static class NeverQuitEntries
{
    private static readonly char[] NotInAName = ['<', '>', ':', '"', '|', '?', '*'];

    /// <summary>
    /// Tidies one entry. A bare name gets ".exe" ("code" becomes "code.exe"); a path keeps
    /// its folders and must be a full one (a drive or a network share). False when the text
    /// can't name a program.
    /// </summary>
    public static bool TryClean(string? text, out string entry)
    {
        entry = string.Empty;
        var tidy = text?.Trim().Trim('"').Trim() ?? string.Empty;
        if (tidy.Length == 0 || tidy.Any(char.IsControl))
        {
            return false;
        }

        if (IsPath(tidy))
        {
            tidy = tidy.Replace('/', '\\');
            var name = FileNameOf(tidy);
            var rooted = (tidy.Length > 3 && char.IsAsciiLetter(tidy[0]) && tidy[1] == ':' && tidy[2] == '\\')
                || tidy.StartsWith(@"\\", StringComparison.Ordinal);
            var rest = rooted && tidy[1] == ':' ? tidy[2..] : tidy;
            if (!rooted || name.Length == 0 || rest.IndexOfAny(NotInAName) >= 0)
            {
                return false;
            }

            entry = tidy;
            return true;
        }

        if (tidy.IndexOfAny(NotInAName) >= 0 || tidy.All(c => c == '.'))
        {
            return false;
        }

        entry = tidy.Contains('.') ? tidy : tidy + ".exe";
        return true;
    }

    /// <summary>The list with <paramref name="entry"/> added, unless it is already there ("Code" and "code.exe" are the same program).</summary>
    public static IReadOnlyList<string> Add(IReadOnlyList<string> list, string entry)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.Any(existing => Same(existing, entry)) ? list : [.. list, entry];
    }

    public static IReadOnlyList<string> Remove(IReadOnlyList<string> list, string entry)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Where(existing => !Same(existing, entry))];
    }

    /// <summary>The file name at the end of a Windows path ("C:\Apps\code.exe" gives "code.exe").</summary>
    public static string FileNameOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var cut = path.LastIndexOfAny(['\\', '/']);
        return cut >= 0 ? path[(cut + 1)..] : path;
    }

    private static bool IsPath(string entry) => entry.Contains('\\') || entry.Contains('/');

    private static bool Same(string a, string b) =>
        string.Equals(Key(a), Key(b), StringComparison.OrdinalIgnoreCase);

    private static string Key(string entry)
    {
        var tidy = entry.Trim().Trim('"').Trim();
        if (IsPath(tidy))
        {
            return tidy.Replace('/', '\\');
        }

        return tidy.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && tidy.Length > 4 ? tidy[..^4] : tidy;
    }
}

/// <summary>The "allowed to be busy" list as the user edits it.</summary>
public static class BusyAllowanceEdits
{
    /// <summary>Allowances that still count at <paramref name="now"/>: "for an hour" and "today" ones run out.</summary>
    public static IReadOnlyList<BusyAllowance> StillActive(IReadOnlyList<BusyAllowance> list, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(list);
        return list.All(allowance => allowance.IsActive(now)) ? list : [.. list.Where(allowance => allowance.IsActive(now))];
    }

    /// <summary>The list with <paramref name="app"/> always allowed to be busy. An earlier, shorter allowance for it is replaced.</summary>
    public static IReadOnlyList<BusyAllowance> AllowAlways(IReadOnlyList<BusyAllowance> list, AppId app, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Where(allowance => allowance.App != app), new BusyAllowance(app, BusyScope.Always, now)];
    }

    public static IReadOnlyList<BusyAllowance> Remove(IReadOnlyList<BusyAllowance> list, AppId app)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Where(allowance => allowance.App != app)];
    }

    /// <summary>How long an allowance lasts, in words: "Always", "Today", or "Until 15:40".</summary>
    public static string Describe(BusyAllowance allowance, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(allowance);
        return allowance.Scope switch
        {
            BusyScope.Always => "Always",
            BusyScope.Today => "Today",
            _ => "Until " + allowance.GrantedAt.AddHours(1).ToLocalTime().ToString("t", culture ?? CultureInfo.CurrentCulture),
        };
    }
}

/// <summary>The time of the daily recap, as typed.</summary>
public static class RecapTimes
{
    /// <summary>What the recap is set to when it is first switched on.</summary>
    public static readonly TimeOnly Suggested = new(21, 0);

    /// <summary>
    /// Reads a time of day: "21:00", "21.30", "9 pm", "2130" or just "21". Seconds are
    /// dropped: the recap is checked once per reading, not to the second.
    /// </summary>
    public static bool TryParse(string? text, CultureInfo? culture, out TimeOnly time)
    {
        time = default;
        var tidy = text?.Trim() ?? string.Empty;
        if (tidy.Length == 0)
        {
            return false;
        }

        if (tidy.All(char.IsAsciiDigit))
        {
            // "21" is an hour; "2130" and "930" are hour and minutes.
            var digits = int.Parse(tidy, CultureInfo.InvariantCulture);
            var (hour, minute) = tidy.Length <= 2 ? (digits, 0) : (digits / 100, digits % 100);
            if (tidy.Length > 4 || hour > 23 || minute > 59)
            {
                return false;
            }

            time = new TimeOnly(hour, minute);
            return true;
        }

        var candidate = tidy.Replace('.', ':');
        if (TimeOnly.TryParse(candidate, culture ?? CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed)
            || TimeOnly.TryParse(candidate, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
        {
            time = new TimeOnly(parsed.Hour, parsed.Minute);
            return true;
        }

        return false;
    }

    public static string Format(TimeOnly time, CultureInfo? culture = null) =>
        time.ToString("t", culture ?? CultureInfo.CurrentCulture);
}
