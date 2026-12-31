// Compiled twice: here against the port, and by ../UpstreamOracle/record.sh against the original LaserGRBL, with
// UPSTREAM defined. Both print the same report, so the tests can compare the port with the original.
// Mono's compiler builds the second one, so keep to C# 7 and leave out nullable annotations.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
#if UPSTREAM
using LaserGRBL;
#else
using Core.GCode;
#endif

namespace Core.Tests
{
    /// <summary>A G-code file and the settings to read it with.</summary>
    public sealed class ParserCase
    {
        /// <summary>Name of the expected results, and of the G-code file unless <see cref="File"/> is set.</summary>
        public readonly string Name;
        public string File;
        public decimal MaxRateX = 4000;
        public bool SupportPWM = true;

        /// <summary>A commented-out line to restore before reading the file.</summary>
        public string Restore = "";

        /// <summary>Report the totals but not every command.</summary>
        public bool SummaryOnly;

        public ParserCase(string name)
        {
            Name = name;
            File = name + ".nc";
        }

        public static readonly ParserCase[] All =
        {
            // Known defects of the original. KnownDefectTests explains each one.
            new ParserCase("D1-second-g-or-m-word"),
            new ParserCase("D2-inches"),
            new ParserCase("D3-arc-with-radius"),
            new ParserCase("D4-lowercase"),
            new ParserCase("D5-semicolon-in-comment"),
            new ParserCase("D6-arc-before-laser-on"),
            new ParserCase("D7-g10-offset"),
            new ParserCase("D8-g92.1"),
            new ParserCase("D9-parsing-stops"),
            new ParserCase("D10-misread-numbers"),
            new ParserCase("D11-long-arc-in-one-quadrant"),
            new ParserCase("D12-start-of-cut"),

            // Reading lines and files
            new ParserCase("words"),
            new ParserCase("crlf"),
            new ParserCase("cr"),
            new ParserCase("bom"),
            new ParserCase("no-final-newline"),
            new ParserCase("empty"),

            // State, ranges and time
            new ParserCase("modal"),
            new ParserCase("relative"),
            new ParserCase("offsets"),
            new ParserCase("dwell"),
            new ParserCase("feed"),
            new ParserCase("feed-slow-machine") { File = "feed.nc", MaxRateX = 1000 },
            new ParserCase("laser"),
            new ParserCase("laser-without-pwm") { File = "laser.nc", SupportPWM = false },
            new ParserCase("single-power"),
            new ParserCase("arcs"),
            new ParserCase("arcs-unusual"),
            new ParserCase("arc-from-zero"),
            new ParserCase("vector-job"),

            // A real raster job, from sample_gcode. As supplied, its only feed rate is commented out.
            new ParserCase("sailfish_point") { SummaryOnly = true },
            new ParserCase("sailfish_point-with-feed") { File = "sailfish_point.nc", Restore = "G0 X-16 Y-16 F3000" },
        };
    }

    public static class ParserReport
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>The state after each command is one line with these columns.</summary>
        public static readonly string[] Columns =
            { "n", "text", "sent", "words", "flags", "modal", "X", "Y", "Z", "F", "S", "offset", "ticks", "arc" };

        /// <summary>Everything the parser concludes about a file.</summary>
        public static string ForFile(ParserCase c, string folder)
        {
            GrblFile file = Load(c, folder);
            var report = new StringBuilder();

            Line(report, "count", file.Count);
            Line(report, "ticks", file.EstimatedTime.Ticks);
            Line(report, "quadrant", file.Quadrant);
            Line(report, "moving", Range(file.Range.MovingRange));
            Line(report, "drawing", Range(file.Range.DrawingRange));
            Line(report, "power", file.Range.SpindleRange.ValidRange
                ? Text(file.Range.SpindleRange.S.Min) + "\t" + Text(file.Range.SpindleRange.S.Max) : "invalid");

            if (!c.SummaryOnly)
            {
                Line(report, Columns);
                GrblCommand.StatePositionBuilder state = NewState(c.SupportPWM);
                for (int i = 0; i < file.Count; i++)
                {
                    GrblCommand cmd = file[i];
                    cmd.BuildHelper();
                    Analyze(state, cmd, c.MaxRateX);
                    Line(report, i + 1, Escape(cmd.Command), Escape(cmd.SerialData), Words(cmd), Flags(cmd, state), Modal(state),
                        Text(state.X.Number), Text(state.Y.Number), Text(state.Z.Number), Text(state.F.Number), Text(state.S.Number),
                        state.HasWCO ? Text(state.WcoX) + " " + Text(state.WcoY) + " " + Text(state.WcoZ) : "-",
                        cmd.TimeOffset.Ticks, state.LastArcHelperResult == null ? "-" : Arc(state.LastArcHelperResult));
                    cmd.DeleteHelper();
                }
            }
            return report.ToString();
        }

        /// <summary>What no file shows: the other constructors, resuming, jogging, homing and quadrants.</summary>
        public static string ForApi()
        {
            var report = new StringBuilder();

            Command(report, "from words", new GrblCommand(new GrblCommand.Element[] { "g2", "i-5", "S500.50" }));
            Command(report, "from no words", new GrblCommand(new GrblCommand.Element[0]));
            Command(report, "word and command", new GrblCommand("i5", new GrblCommand("x5 y5")));
            Command(report, "case preserved", new GrblCommand("  $sta/ssid=My Net  ", 0, true));
            Command(report, "case not preserved", new GrblCommand("  $sta/ssid=My Net  "));
            Line(report, "repeat", new GrblCommand("G0", 3).RepeatCount);
            Line(report, "clone", ((GrblCommand)new GrblCommand("G0 X1", 2).Clone()).Command, ((GrblCommand)new GrblCommand("G0 X1", 2).Clone()).RepeatCount);

            foreach (string text in new[] { "$110=5000", "$110 = 5000", "$1", "$$", "$H", "$J=G91X1F100", "$N0=G21", "G1 X1", "110=5000" })
                Line(report, "writes eeprom", text, new GrblCommand(text).IsWriteEEPROM);

            Line(report, "equal", new GrblCommand.Element('X', 1.50m).Equals(new GrblCommand.Element('X', 1.5m)),
                new GrblCommand.Element('X', 1).Equals(new GrblCommand.Element('Y', 1)), new GrblCommand.Element('X', 1).Equals("X1"));

            Resume(report, "resume, one G word per line", "G90", "G0 X50 Y50", "G1 X60 F1000");
            Resume(report, "resume, two G words on a line", "G90 G0 X50 Y50", "G1 X60 F1000");
            Resume(report, "resume, inches", "G20", "G90", "G0 X2 Y2", "G1 X3 F40");
            Resume(report, "resume, settled modes", "G55", "G18", "G91", "G93", "M4 S250", "M8", "G1 X1 Y2 F500", "G92 X0");

            foreach (string text in new[] { "$J=G91 X10 F1000", "$J=G90 X5 Y5 F500", "$J=X5 F500", "$J=G91 X10", "$J=G91G21X10F1000" })
            {
                GrblCommand.StatePositionBuilder state = NewState(true);
                Analyze(state, new GrblCommand("G1 X1 Y1 F600"), 4000);
                TimeSpan time = Analyze(state, new JogCommand(text), 4000);
                Line(report, "jog", text, new JogCommand(text).Command, Modal(state), state.X, state.Y, state.F, Math.Round(time.TotalMilliseconds) + " ms");
            }

            GrblCommand.StatePositionBuilder homed = NewState(true);
            foreach (string text in new[] { "G0 X1 Y2 Z3", "G92 X0" }) Analyze(homed, new GrblCommand(text), 4000);
            Homing(homed);
            Line(report, "homing", homed.X, homed.Y, homed.Z, Text(homed.WcoX), homed.X.IsSettled, homed.X.IsDefault);

            foreach (string xy in new[] { "X1 Y1|X2 Y2", "X-1 Y1|X-2 Y2", "X-1 Y-1|X-2 Y-2", "X1 Y-1|X2 Y-2", "X0 Y0|X0 Y0", "X0 Y0|X-2 Y2", "X0 Y0|X-2 Y-2",
                "X0 Y0|X2 Y-2", "X-1 Y1|X2 Y2", "X-1 Y-1|X-2 Y2", "X-1 Y-1|X2 Y-2", "X1 Y-1|X2 Y2", "X-1 Y-1|X2 Y2" })
            {
                string[] p = xy.Split('|');
                GrblFile file = LoadText("G0 " + p[0] + "\nM3 S1\nG1 " + p[1] + " F600", 4000, true);
                System.Drawing.PointF center = file.Range.DrawingRange.Center;
                Line(report, "quadrant", xy, file.Quadrant, Text(file.Range.DrawingRange.Width), Text(file.Range.DrawingRange.Height),
                    center.X.ToString(Invariant), center.Y.ToString(Invariant));
            }
            GrblFile unlit = LoadText("G0 X1 Y1", 4000, true);
            Line(report, "quadrant", "laser off", unlit.Quadrant, unlit.Range.DrawingRange.Center.X, unlit.Range.DrawingRange.Center.Y);

            Line(report, "default maximum rate", DefaultMaxRateX);
            return report.ToString();
        }

        private static void Command(StringBuilder report, string name, GrblCommand cmd)
        { Line(report, name, Escape(cmd.Command), Escape(cmd.SerialData), cmd.IsEmpty); }

        // The commands that GrblCore.ContinueProgramFromKnown sends before it continues a job (GrblCore.cs:1430-1435).
        private static void Resume(StringBuilder report, string name, params string[] lines)
        {
            GrblCommand.StatePositionBuilder state = NewState(true);
            foreach (string line in lines) Analyze(state, new GrblCommand(line), 4000);
            Line(report, name, new GrblCommand(string.Format("M5 G0 {0} {1} {2} {3} {4}", state.X, state.Y, state.Z, state.F, state.S)),
                new GrblCommand(state.GetSettledModals()), new GrblCommand(state.MotionMode, new GrblCommand("X7")));
        }

        private static string Words(GrblCommand cmd)
        {
            var words = new List<string>();
            foreach (var word in new[] { cmd.G, cmd.M, cmd.T, cmd.S, cmd.P, cmd.X, cmd.Y, cmd.Z, cmd.I, cmd.J, cmd.F, cmd.R })
                if (word != null) words.Add(word.ToString());
            return Join(words);
        }

        private static string Flags(GrblCommand cmd, GrblCommand.StatePositionBuilder state)
        {
            var flags = new List<string>();
            Action<bool, string> add = (on, name) => { if (on) flags.Add(name); };
            add(cmd.IsEmpty, "empty");
            add(cmd.IsGrblCommand, "grbl");
            add(cmd.IsWriteEEPROM, "eeprom");
            add(cmd.IsLinearMovement, "linear");
            add(cmd.IsArcMovement, "arc");
            add(cmd.IsCW(false), "cw");
            add(!cmd.IsCW(true), "ccw");
            add(cmd.IsSetWCO, "wco");
            add(cmd.IsPause, "pause");
            add(cmd.IsAbsoluteCoord, "abs");
            add(cmd.IsRelativeCoord, "rel");
            add(cmd.IsM3, "m3");
            add(cmd.IsM4, "m4");
            add(cmd.IsLaserON, "on");
            add(cmd.IsLaserOFF, "off");
            add(state.LaserBurning, "burning");
            add(TrueMovement(state), "moved");
            return Join(flags);
        }

        private static string Modal(GrblCommand.StatePositionBuilder state)
        { return Join(new GrblCommand.Element[] { state.MotionMode }.Concat(state.GetSettledModals()).Select(e => e.ToString())); }

        private static string Arc(GrblCommand.G2G3Helper arc)
        {
            return Join(new[] { arc.CenterX, arc.CenterY, arc.Ray, arc.StartAngle, arc.EndAngle, arc.AngularWidth,
                arc.RectX, arc.RectY, arc.RectW, arc.RectH, arc.BBox.X, arc.BBox.Y, arc.BBox.Width, arc.BBox.Height, arc.Lenght }.Select(d => d.ToString("R", Invariant)));
        }

        private static string Range(ProgramRange.XYRange r)
        { return r.ValidRange ? Text(r.X.Min) + "\t" + Text(r.X.Max) + "\t" + Text(r.Y.Min) + "\t" + Text(r.Y.Max) : "invalid"; }

        private static string Text(decimal d)
        { return d.ToString(Invariant); }

        private static string Escape(string s)
        { return s.Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n"); }

        private static string Join(IEnumerable<string> parts)
        {
            string joined = string.Join(" ", parts.ToArray());
            return joined.Length == 0 ? "-" : joined;
        }

        private static void Line(StringBuilder report, params object[] fields)
        { report.Append(string.Join("\t", fields.Select(f => Convert.ToString(f, Invariant)).ToArray())).Append('\n'); }

        private static GrblFile Load(ParserCase c, string folder)
        {
            string path = Path.Combine(folder, c.File);
            if (!File.Exists(path)) throw new FileNotFoundException("Missing fixture", path);
#if !UPSTREAM
            if (c.Restore.Length == 0)
            {
                var file = new GrblFile();
                file.LoadFile(path, false, c.MaxRateX, c.SupportPWM);
                return file;
            }
#endif
            string text = File.ReadAllText(path);
            if (c.Restore.Length > 0)
            {
                if (!text.Contains("\n;" + c.Restore)) throw new InvalidDataException("The line to restore is not in " + path);
                text = text.Replace("\n;" + c.Restore, "\n" + c.Restore);
            }
            return LoadText(text, c.MaxRateX, c.SupportPWM);
        }

#if UPSTREAM
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private static GrblFile LoadText(string text, decimal maxRateX, bool supportPWM)
        {
            Settings.SetObject("Support Hardware PWM", supportPWM);
            GrblCore.Configuration = Configuration(maxRateX);

            // GrblFile.LoadFile needs kernel32.dll for its timer. This is its reading loop (GrblFile.cs:138-148).
            var file = new GrblFile();
            using (var sr = new StringReader(text))
            {
                string line = null;
                while ((line = sr.ReadLine()) != null)
                    if ((line = line.Trim()).Length > 0)
                    {
                        GrblCommand cmd = new GrblCommand(line);
                        if (!cmd.IsEmpty)
                            file.Commands.Add(cmd);
                    }
            }
            typeof(GrblFile).GetMethod("Analyze", Hidden).Invoke(file, null);
            return file;
        }

        // Always holds a value, because GrblCore.Configuration ignores an empty one and keeps the one before it.
        private static GrblConfST Configuration(decimal maxRateX)
        { return new GrblConfST(new GrblCore.GrblVersionInfo(1, 1), new Dictionary<int, string> { { 110, maxRateX.ToString(Invariant) } }); }

        private static decimal DefaultMaxRateX
        { get { return new GrblConfST().MaxRateX; } }

        private static GrblCommand.StatePositionBuilder NewState(bool supportPWM)
        {
            Settings.SetObject("Support Hardware PWM", supportPWM);
            return new GrblCommand.StatePositionBuilder();
        }

        private static TimeSpan Analyze(GrblCommand.StatePositionBuilder state, GrblCommand cmd, decimal maxRateX)
        { return state.AnalyzeCommand(cmd, true, Configuration(maxRateX)); }

        private static bool TrueMovement(GrblCommand.StatePositionBuilder state)
        { return (bool)typeof(GrblCommand.StatePositionBuilder).GetMethod("TrueMovement", Hidden).Invoke(state, null); }

        private static void Homing(GrblCommand.StatePositionBuilder state)
        { typeof(GrblCommand.StatePositionBuilder).GetMethod("Homing", Hidden).Invoke(state, null); }
#else
        private static decimal DefaultMaxRateX
        { get { return GrblCommand.StatePositionBuilder.DefaultMaxRateX; } }

        private static GrblFile LoadText(string text, decimal maxRateX, bool supportPWM)
        {
            var file = new GrblFile();
            file.Load(new StringReader(text), false, maxRateX, supportPWM);
            return file;
        }

        private static GrblCommand.StatePositionBuilder NewState(bool supportPWM)
        { return new GrblCommand.StatePositionBuilder(supportPWM); }

        private static TimeSpan Analyze(GrblCommand.StatePositionBuilder state, GrblCommand cmd, decimal maxRateX)
        { return state.AnalyzeCommand(cmd, true, maxRateX); }

        private static bool TrueMovement(GrblCommand.StatePositionBuilder state)
        { return state.TrueMovement(); }

        private static void Homing(GrblCommand.StatePositionBuilder state)
        { state.Homing(); }
#endif
    }
}
