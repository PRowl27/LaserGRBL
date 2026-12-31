namespace Desktop;

/// <summary>All text that the application shows, in one place so that it can be translated later.</summary>
public static class Texts
{
    public const string ApplicationName = "LaserGRBL";
    public const string Open = "Open…";
    public const string Reload = "Reload";
    public const string Fit = "Fit";
    public const string GCodeFiles = "G-code files";
    public const string AllFiles = "All files";
    public const string NoFile = "Open a G-code file, or drop one here.";
    public const string Loading = "Loading…";
    public const string DropOneFile = "Drop only one file.";
    public const string FileName = "File";
    public const string Commands = "Commands";
    public const string Size = "Size";
    public const string RangeX = "X";
    public const string RangeY = "Y";
    public const string Power = "Power (S)";
    public const string Time = "Estimated time";
    public const string None = "–";
    public const string Uncertain = "This file uses positions stored in the controller. The preview may be wrong.";

    public static string CannotOpen(string name, string reason) => $"Cannot open {name}: {reason}";
    public static string SizeOf(string width, string height) => $"{width} × {height} mm";
    public static string Range(string from, string to) => $"{from} to {to}";
    public static string RangeMm(string from, string to) => $"{from} to {to} mm";
    public static string Problems(int count) => $"Problems ({count})";
    public static string Problem(int line, string text, string reason) => $"Line {line}: {text}\n{reason}";
    public static string MoreProblems(int count) => $"… and {count} more";
    public static string Position(string x, string y) => $"X {x}  Y {y} mm";
}
