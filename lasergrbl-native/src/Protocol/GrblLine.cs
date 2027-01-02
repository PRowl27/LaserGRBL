using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Core.GCode;

namespace Protocol;

/// <summary>The rules for a line that is sent to GRBL. This is the only place that has them.</summary>
public static partial class GrblLine
{
    /// <summary>Why the line cannot be sent, or null if it can. The connection adds the line end itself.</summary>
    public static string? Problem(string line, int receiveBuffer)
    {
        if (line.AsSpan().ContainsAny('\n', '\r')) return "The text has more than one line.";
        foreach (char c in line)
        {
            //GRBL carries out ? ! ~ and everything from 0x80 at once, also inside a line or a comment
            if (c is '?' or '!' or < ' ' or > 'z')
                return string.Create(CultureInfo.InvariantCulture, $"The line has a character that cannot be sent: {(c is < ' ' or > '~' ? $"0x{(int)c:X2}" : c)}");
        }
        if (string.IsNullOrWhiteSpace(line)) return "The line is empty.";
        if (Stored(line).Length > GrblCheck.MaxLineLength)
            return $"The line is longer than {GrblCheck.MaxLineLength} characters.";
        if (line.Length + 1 > receiveBuffer - 1)
            return $"The line, with its spaces and comments, is longer than the controller can receive ({receiveBuffer - 2} characters).";
        return null;
    }

    /// <summary>The line as GRBL stores it: without comments, spaces and /, in capital letters.</summary>
    internal static string Stored(string line)
    {
        var stored = new StringBuilder(line.Length);
        bool comment = false;
        foreach (char c in line)
        {
            if (comment) comment = c != ')';
            else if (c == '(') comment = true;
            else if (c == ';') break;
            else if (c is > ' ' and not '/') stored.Append(char.ToUpperInvariant(c));
        }
        return stored.ToString();
    }

    //G10 always writes here: GRBL 1.1 knows only L2 and L20. GRBL reads 10, 010 and 10.0 as the same number
    [GeneratedRegex(@"G\+?0*(10(\.0*)?|(28|30)\.10*)(?![0-9.])", RegexOptions.CultureInvariant)]
    private static partial Regex StoringWord();

    [GeneratedRegex(@"^\$0*([0-9]{1,3})(\.[0-9]*)?=(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SettingLine();

    [GeneratedRegex(@"G\+?0*(5[4-9])(\.0*)?(?![0-9.])", RegexOptions.CultureInvariant)]
    private static partial Regex SystemWord();

    [GeneratedRegex(@"M\+?0*(2|30)(\.0*)?(?![0-9.])", RegexOptions.CultureInvariant)]
    private static partial Regex EndWord();

    //G92.1 clears the offset instead of setting it
    [GeneratedRegex(@"G\+?0*(10|92)(\.[0-9]*)?(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex OriginWord();

    [GeneratedRegex(@"G\+?0*92(\.0*)?(?![0-9.])|L\+?0*20(\.0*)?(?![0-9.])", RegexOptions.CultureInvariant)]
    private static partial Regex OriginHereWord();

    internal static LineKind Kind(string line)
    {
        string stored = Stored(line);
        if (!stored.StartsWith('$'))
        {
            bool origin = OriginWord().IsMatch(stored);
            return new LineKind
            {
                Moves = stored.Length > 0,
                Alone = StoringWord().IsMatch(stored),
                //The end of a program goes back to G54
                System = EndWord().IsMatch(stored) ? "G54" : SystemWord().Match(stored) is { Success: true } system ? "G" + system.Groups[1].Value : null,
                ChangesOrigin = origin,
                SetsOriginHere = origin && OriginHereWord().IsMatch(stored) && stored.Contains('X') && stored.Contains('Y')
            };
        }

        Match setting = SettingLine().Match(stored);
        bool jog = stored.StartsWith("$J=", StringComparison.Ordinal);
        bool homing = stored.StartsWith("$H", StringComparison.Ordinal);
        bool restore = stored.StartsWith("$RST=", StringComparison.Ordinal);
        return new LineKind
        {
            Moves = jog || homing,
            Homing = homing,
            Restores = restore,
            CheckMode = stored == "$C",
            Alone = stored == "$C" || (stored.Contains('=') && !jog),
            OnlyReads = stored is "$" or "$$" or "$I" or "$G" or "$#" or "$N",
            Setting = setting.Success
                ? new GrblResponse.Setting(int.Parse(setting.Groups[1].ValueSpan, CultureInfo.InvariantCulture), setting.Groups[3].Value)
                : null
        };
    }
}

/// <summary>What the connection has to know about a line.</summary>
internal readonly record struct LineKind
{
    /// <summary>G-code, jogging or homing: it may move the machine or needs to know the unit.</summary>
    public bool Moves { get; init; }
    public bool Homing { get; init; }
    /// <summary>Nothing may follow before its answer, because GRBL does not listen while it writes to its memory, and $C can restart it.</summary>
    public bool Alone { get; init; }
    /// <summary>$RST=: GRBL restarts after its ok, with other settings.</summary>
    public bool Restores { get; init; }
    public bool CheckMode { get; init; }
    public bool OnlyReads { get; init; }
    public GrblResponse.Setting? Setting { get; init; }
    /// <summary>The coordinate system that is selected after the line, or null if the line does not select one.</summary>
    public string? System { get; init; }
    public bool ChangesOrigin { get; init; }
    /// <summary>It gives X and Y new values where the machine stands. After that, lost steps do not matter any more.</summary>
    public bool SetsOriginHere { get; init; }
}
