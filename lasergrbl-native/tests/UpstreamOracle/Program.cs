// Records what the original LaserGRBL parser does with every fixture. Run it with record.sh.
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Core.Tests;

static class Program
{
    static void Main(string[] args)
    {
        string fixtures = args[0], output = args[1];

        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        foreach (ParserCase c in ParserCase.All)
            Record(output, c.Name, ParserReport.ForFile(c, fixtures));
        Record(output, "api", ParserReport.ForApi());

        // Defect D4 shows only when Windows runs in a language with Turkish casing rules.
        Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
        Record(output, "D4-lowercase.turkish", ParserReport.ForFile(ParserCase.All.Single(c => c.Name == "D4-lowercase"), fixtures));
    }

    static void Record(string output, string name, string report)
    { File.WriteAllText(Path.Combine(output, name + ".expected.txt"), "# Recorded from the original LaserGRBL by UpstreamOracle/record.sh. Do not edit.\n" + report); }
}
