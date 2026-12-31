using System.Globalization;
using Core.GCode;
using Protocol;

namespace Desktop;

/// <summary>Loads files and holds what the window shows. Used on one thread; only the work of loading runs elsewhere.</summary>
public class MainViewModel : ObservableObject
{
    private const int MaxProblemsShown = 200;
    private const int MaxTextShown = 80;

    private string? path;
    private CancellationTokenSource? loading;

    /// <summary>What is loaded at once for a file.</summary>
    public sealed record Document(GrblFile File, Toolpath Toolpath, ToolpathRenderer Renderer);

    private Document? current;
    public Document? Current { get => current; private set => Set(ref current, value); }

    private string title = Texts.ApplicationName;
    public string Title { get => title; private set => Set(ref title, value); }

    private string fileName = Texts.None;
    public string FileName { get => fileName; private set => Set(ref fileName, value); }

    private string commands = Texts.None;
    public string Commands { get => commands; private set => Set(ref commands, value); }

    private string size = Texts.None;
    public string Size { get => size; private set => Set(ref size, value); }

    private string rangeX = Texts.None;
    public string RangeX { get => rangeX; private set => Set(ref rangeX, value); }

    private string rangeY = Texts.None;
    public string RangeY { get => rangeY; private set => Set(ref rangeY, value); }

    private string power = Texts.None;
    public string Power { get => power; private set => Set(ref power, value); }

    private string time = Texts.None;
    public string Time { get => time; private set => Set(ref time, value); }

    private string problemsTitle = Texts.Problems(0);
    public string ProblemsTitle { get => problemsTitle; private set => Set(ref problemsTitle, value); }

    private IReadOnlyList<string> problems = [];
    public IReadOnlyList<string> Problems { get => problems; private set => Set(ref problems, value); }

    private bool isUncertain;
    public bool IsUncertain { get => isUncertain; private set => Set(ref isUncertain, value); }

    private bool canReload;
    public bool CanReload { get => canReload; private set => Set(ref canReload, value); }

    private string message = Texts.NoFile;
    /// <summary>Progress or an error, or empty.</summary>
    public string Message { get => message; set => Set(ref message, value); }

    /// <summary>Loads a file. If another call follows before it is ready, only the last file is shown.</summary>
    public async Task OpenAsync(string file)
    {
        loading?.Cancel();
        using var mine = new CancellationTokenSource();
        loading = mine;
        CancellationToken cancel = mine.Token;
        Message = Texts.Loading;
        try
        {
            Document document = await Task.Run(() => Load(file, cancel), cancel);
            if (loading == mine)
                Show(file, document);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception e) // whatever is wrong with the file, the previous one stays
        {
            if (loading == mine)
                Message = Texts.CannotOpen(Path.GetFileName(file), e.Message);
        }
        finally
        {
            if (loading == mine)
                loading = null;
        }
    }

    public Task ReloadAsync()
    { return path == null ? Task.CompletedTask : OpenAsync(path); }

    private static Document Load(string file, CancellationToken cancel)
    {
        var program = new GrblFile();
        using (var reader = new StreamReader(file)) // not GrblFile.LoadFile, which does not report a missing file
            program.Load(reader, append: false, cancel: cancel);
        Toolpath toolpath = Toolpath.FromFile(program, cancel);
        return new Document(program, toolpath, new ToolpathRenderer(toolpath, program.Range.DrawingRange));
    }

    private void Show(string file, Document document)
    {
        GrblFile program = document.File;
        ProgramRange.XYRange drawn = program.Range.DrawingRange;
        ProgramRange.SRange.Range s = program.Range.SpindleRange.S;

        path = file;
        FileName = Path.GetFileName(file);
        Title = $"{FileName} – {Texts.ApplicationName}";
        Commands = program.Count.ToString(CultureInfo.InvariantCulture);
        Size = drawn.ValidRange ? Texts.SizeOf(Number(drawn.Width), Number(drawn.Height)) : Texts.None;
        RangeX = drawn.ValidRange ? Texts.RangeMm(Number(drawn.X.Min), Number(drawn.X.Max)) : Texts.None;
        RangeY = drawn.ValidRange ? Texts.RangeMm(Number(drawn.Y.Min), Number(drawn.Y.Max)) : Texts.None;
        Power = s.Max < s.Min ? Texts.None : s.Min == s.Max ? Number(s.Max) : Texts.Range(Number(s.Min), Number(s.Max));
        Time = FormatTime(program.EstimatedTime);
        ProblemsTitle = Texts.Problems(program.Problems.Count);
        Problems = DescribeProblems(program.Problems);
        IsUncertain = program.PositionIsUncertain;
        CanReload = true;
        Message = "";
        Current = document;
    }

    private static List<string> DescribeProblems(IReadOnlyList<GCodeProblem> problems)
    {
        List<string> texts = problems.Take(MaxProblemsShown).Select(p => Texts.Problem(p.LineNumber,
            p.Text.Length > MaxTextShown ? p.Text[..MaxTextShown] + "…" : p.Text, GrblTexts.Error(p.ErrorCode))).ToList();
        if (problems.Count > MaxProblemsShown)
            texts.Add(Texts.MoreProblems(problems.Count - MaxProblemsShown));
        return texts;
    }

    private static string Number(decimal value)
    { return value.ToString("0.##", CultureInfo.InvariantCulture); }

    private static string FormatTime(TimeSpan time)
    {
        long seconds = (long)Math.Round(time.TotalSeconds);
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }
}
