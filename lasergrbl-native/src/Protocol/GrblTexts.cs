using System.Globalization;

namespace Protocol;

/// <summary>What GRBL's numbers mean, from the original's tables in CSV/.</summary>
public static class GrblTexts
{
    private static readonly Lazy<Dictionary<int, string[]>> Errors = new(() => Read("error_codes.csv", 3));
    private static readonly Lazy<Dictionary<int, string[]>> Alarms = new(() => Read("alarm_codes.csv", 3));
    private static readonly Lazy<Dictionary<int, string[]>> Settings = new(() => Read("setting_codes.v1.1.csv", 4));

    /// <summary>The description of an error, or "Error 99" if the number is unknown.</summary>
    public static string Error(int code)
    { return Errors.Value.TryGetValue(code, out string[]? row) ? row[2] : string.Create(CultureInfo.InvariantCulture, $"Error {code}"); }

    /// <summary>The description of an alarm, or "Alarm 99" if the number is unknown.</summary>
    public static string Alarm(int code)
    { return Alarms.Value.TryGetValue(code, out string[]? row) ? row[2] : string.Create(CultureInfo.InvariantCulture, $"Alarm {code}"); }

    /// <summary>Name, unit and description of a setting. An unknown one is called "Setting 99", without unit and description.</summary>
    public static (string Name, string Unit, string Description) Setting(int number)
    {
        return Settings.Value.TryGetValue(number, out string[]? row)
            ? (row[1], row[2], row[3])
            : (string.Create(CultureInfo.InvariantCulture, $"Setting {number}"), "", "");
    }

    //Only the last column can contain commas. A heading has no number in the first column
    private static Dictionary<int, string[]> Read(string name, int count)
    {
        using var reader = new StreamReader(typeof(GrblTexts).Assembly.GetManifestResourceStream(name)!);
        var rows = new Dictionary<int, string[]>();
        while (reader.ReadLine() is { } line)
        {
            string[] columns = line.Split(',', count, StringSplitOptions.TrimEntries);
            if (columns.Length == count && int.TryParse(columns[0], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                rows[number] = columns;
        }
        return rows;
    }
}
