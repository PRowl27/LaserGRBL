using System.Globalization;

namespace Protocol;

/// <summary>What GRBL's numbers mean, from the original's tables in CSV/.</summary>
public static class GrblTexts
{
    private static readonly Lazy<Dictionary<int, string>> Errors = new(() => Read("error_codes.csv"));

    /// <summary>The description of an error, or "Error 99" if the number is unknown.</summary>
    public static string Error(int code)
    { return Errors.Value.TryGetValue(code, out string? text) ? text : string.Create(CultureInfo.InvariantCulture, $"Error {code}"); }

    //Each line has a number, a short name and a description. Only the description can contain commas
    private static Dictionary<int, string> Read(string name)
    {
        using var reader = new StreamReader(typeof(GrblTexts).Assembly.GetManifestResourceStream(name)!);
        var texts = new Dictionary<int, string>();
        while (reader.ReadLine() is { } line)
        {
            string[] columns = line.Split(',', 3);
            if (columns.Length == 3)
                texts[int.Parse(columns[0], CultureInfo.InvariantCulture)] = columns[2].Trim();
        }
        return texts;
    }
}
