using System.Globalization;

namespace Core.Tests;

internal static class TestCulture
{
    /// <summary>Runs code as if the system used another language, and restores the culture afterwards.</summary>
    public static T Run<T>(string culture, Func<T> code)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try { return code(); }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}
