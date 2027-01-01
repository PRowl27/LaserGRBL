using System.Globalization;
using System.Text.RegularExpressions;

namespace Protocol;

/// <summary>Reads one line from GRBL 1.1, without its line end.</summary>
public static partial class GrblResponseParser
{
    private const decimal LargestNumber = 1_000_000_000;

    [GeneratedRegex(@"^(Grbl|GrblHAL|Grbl-Vigo)[ :]([0-9]+)\.([0-9]+)([A-Za-z]?)", RegexOptions.CultureInvariant)]
    private static partial Regex GreetingPattern();

    [GeneratedRegex(@"^\$([0-9]+)=([^(]*)", RegexOptions.CultureInvariant)]
    private static partial Regex SettingPattern();

    [GeneratedRegex("^(G5[4-9]|G28|G30|G92|TLO|PRB)$", RegexOptions.CultureInvariant)]
    private static partial Regex OffsetName();

    /// <summary>Never throws. A line that it does not understand, or that is cut off, is Unknown.</summary>
    public static GrblResponse Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return new GrblResponse.Empty();
        //Exactly this. The original accepts any text with "ok" in it, for example the startup line ">G0X0:ok"
        if (line == "ok") return new GrblResponse.Ok();
        if (line.StartsWith("error:", StringComparison.Ordinal))
        {
            string text = line[6..].Trim();
            return Whole(text, out int code) ? new GrblResponse.Error(code) : new GrblResponse.Error(0, text);
        }
        if (line.StartsWith("ALARM:", StringComparison.Ordinal))
            return new GrblResponse.Alarm(Whole(line[6..].Trim(), out int code) ? code : 0);

        return line[0] switch
        {
            '<' => ParseStatus(line),
            '[' => ParseMessage(line),
            '$' => ParseSetting(line),
            'G' => ParseGreeting(line),
            _ => null
        } ?? new GrblResponse.Unknown(line);
    }

    internal static GrblResponse.Greeting? ParseGreeting(string line)
    {
        Match match = GreetingPattern().Match(line);
        return match.Success && Whole(match.Groups[2].Value, out int major) && Whole(match.Groups[3].Value, out int minor)
            ? new GrblResponse.Greeting(line, match.Groups[1].Value, major, minor, match.Groups[4].Value)
            : null;
    }

    //Some makers add a description in parentheses
    private static GrblResponse.Setting? ParseSetting(string line)
    {
        Match match = SettingPattern().Match(line);
        return match.Success && Whole(match.Groups[1].Value, out int number) && match.Groups[2].Value.Trim() is { Length: > 0 } value
            ? new GrblResponse.Setting(number, value)
            : null;
    }

    private static GrblResponse? ParseMessage(string line)
    {
        int colon = line.IndexOf(':');
        if (colon < 0 || line[^1] != ']') return null;
        string name = line[1..colon], text = line[(colon + 1)..^1];

        switch (name)
        {
            case "MSG": return new GrblResponse.Message(text);
            case "VER": return new GrblResponse.Version(text.TrimEnd(':'));
            case "GC": return new GrblResponse.ParserState(text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            case "OPT":
                string[] options = text.Split(',');
                return options.Length >= 3 && Whole(options[1], out int blocks) && Whole(options[2], out int bytes)
                    ? new GrblResponse.Options(options[0], blocks, bytes)
                    : null;
        }

        if (!OffsetName().IsMatch(name)) return null;
        if (name == "TLO") return Number(text, out decimal length) ? new GrblResponse.Offset(name, new Vector3m(0, 0, length)) : null;
        bool? success = null;
        if (name == "PRB")
        {
            if (text.EndsWith(":1", StringComparison.Ordinal)) success = true;
            else if (text.EndsWith(":0", StringComparison.Ordinal)) success = false;
            else return null;
            text = text[..^2];
        }
        return Vector(text) is { } value ? new GrblResponse.Offset(name, value, success) : null;
    }

    private static GrblResponse.Status? ParseStatus(string line)
    {
        if (line.Length < 3 || line[^1] != '>') return null;
        string[] fields = line[1..^1].Split('|');

        string word = fields[0];
        int? subState = null;
        int colon = word.IndexOf(':');
        if (colon >= 0)
        {
            if (Whole(word[(colon + 1)..], out int number)) subState = number;
            word = word[..colon];
        }
        if (word.Length == 0) return null;
        MachineState state = word switch
        {
            "Idle" => MachineState.Idle, "Run" => MachineState.Run, "Hold" => MachineState.Hold, "Jog" => MachineState.Jog,
            "Alarm" => MachineState.Alarm, "Door" => MachineState.Door, "Check" => MachineState.Check, "Home" => MachineState.Home,
            "Sleep" => MachineState.Sleep, _ => MachineState.Unknown
        };
        var status = new GrblResponse.Status(state, fields[0], subState);

        //A field that cannot be read counts as not sent
        foreach (string field in fields.Skip(1))
        {
            colon = field.IndexOf(':');
            if (colon < 0) continue;
            string text = field[(colon + 1)..];
            string[] values = text.Split(',');
            switch (field[..colon])
            {
                case "MPos": status = status with { MachinePosition = Vector(text) ?? status.MachinePosition }; break;
                case "WPos": status = status with { WorkPosition = Vector(text) ?? status.WorkPosition }; break;
                case "WCO": status = status with { WorkOffset = Vector(text) ?? status.WorkOffset }; break;
                case "F" when Number(text, out decimal feed): status = status with { Feed = feed }; break;
                case "FS" when values.Length >= 2 && Number(values[0], out decimal feed) && Number(values[1], out decimal power):
                    status = status with { Feed = feed, Power = power }; break;
                case "Ov" when values.Length == 3 && Whole(values[0], out int f) && Whole(values[1], out int r) && Whole(values[2], out int s):
                    status = status with { Overrides = (f, r, s) }; break;
                case "Bf" when values.Length == 2 && Whole(values[0], out int blocks) && Whole(values[1], out int bytes):
                    status = status with { Buffer = (blocks, bytes) }; break;
                case "Pn": status = status with { Pins = text }; break;
                case "A": status = status with { Accessories = text }; break;
                case "Ln" when Whole(text, out int number): status = status with { LineNumber = number }; break;
            }
        }
        return status;
    }

    //2 to 6 axes, of which the first three are used
    private static Vector3m? Vector(string text)
    {
        string[] values = text.Split(',');
        if (values.Length is < 2 or > 6) return null;
        var numbers = new decimal[Math.Max(3, values.Length)];
        for (int i = 0; i < values.Length; i++)
            if (!Number(values[i], out numbers[i])) return null;
        return new Vector3m(numbers[0], numbers[1], numbers[2]);
    }

    private static bool Whole(string text, out int number)
    { return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number); }

    //The limit keeps later calculations from overflowing
    internal static bool Number(string text, out decimal number)
    {
        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)
            && Math.Abs(number) <= LargestNumber;
    }
}
