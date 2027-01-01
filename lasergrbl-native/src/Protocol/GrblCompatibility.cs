using System.Globalization;
using System.Text.RegularExpressions;

namespace Protocol;

/// <summary>Only Supported controllers can move or run a job. It means that GRBL 1.1's rules are applied, not that this firmware was tested.</summary>
public enum ControllerCompatibility { Unknown, Supported, Unsupported }

public static partial class GrblCompatibility
{
    [GeneratedRegex(@"^([0-9]+)\.([0-9]+)", RegexOptions.CultureInvariant)]
    private static partial Regex VersionNumber();

    /// <param name="greeting">The first line of the controller, or null before it arrived.</param>
    /// <param name="version">The text of [VER:…], or null if it is not known.</param>
    /// <returns>The state, and a message for the user if the controller is not supported.</returns>
    public static (ControllerCompatibility State, string Reason) Judge(string? greeting, string? version)
    {
        if (greeting == null)
            return (ControllerCompatibility.Unknown, "");

        if (GrblResponseParser.ParseGreeting(greeting) is not { } known)
            return (ControllerCompatibility.Unknown, $"This controller was not recognized. It says: {greeting}. You can look at it, but not move it.");

        if (known is not { Family: "Grbl", Major: 1, Minor: 1 })
            return (ControllerCompatibility.Unsupported, $"This controller is not GRBL 1.1. It says: {greeting}. You can look at it, but not move it.");

        //Makers write their own versions there, such as V45.2. Only a plain number contradicts the greeting
        Match number = VersionNumber().Match(version ?? "");
        if (number.Success && !(Is(number.Groups[1], 1) && Is(number.Groups[2], 1)))
            return (ControllerCompatibility.Unknown, $"This controller was not recognized. It says: {greeting}, but its version is {version}. You can look at it, but not move it.");

        return (ControllerCompatibility.Supported, "");
    }

    private static bool Is(Group text, int number)
    { return int.TryParse(text.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value == number; }
}
