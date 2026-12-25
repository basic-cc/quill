namespace Quill.StressTests;

public sealed class Options
{
    /// <summary>Path to Quill.exe.</summary>
    public string App { get; set; } = "";
    /// <summary>Where screenshots, logs and results go.</summary>
    public string Out { get; set; } = "stress-results";
    /// <summary>Notes folder for the test (QUILL_DATA). Starts empty unless --keep-data.</summary>
    public string? Data { get; set; }
    /// <summary>Times to run the scripted scenarios.</summary>
    public int Rounds { get; set; } = 1;
    /// <summary>Minutes of random actions after the scenarios (0 for none).</summary>
    public double Minutes { get; set; } = 10;
    public int Seed { get; set; } = Environment.TickCount & 0x7FFFFFFF;
    /// <summary>Comma-separated scenario names to run (default all).</summary>
    public HashSet<string>? Only { get; set; }
    /// <summary>Use the mouse for ink even if the simulated pen works.</summary>
    public bool MouseInk { get; set; }
    public bool KeepData { get; set; }
    /// <summary>Another Quill.exe for the perf scenario to measure in turns with <see cref="App"/>.</summary>
    public string? Compare { get; set; }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--app": o.App = Next(); break;
                case "--out": o.Out = Next(); break;
                case "--data": o.Data = Next(); break;
                case "--rounds": o.Rounds = int.Parse(Next()); break;
                case "--minutes": o.Minutes = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--seed":
                    var s = Next();
                    if (s.Length > 0) o.Seed = int.Parse(s);
                    break;
                case "--only":
                    var list = Next();
                    if (list.Trim().Length > 0 && list.Trim() != "all")
                        o.Only = list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    break;
                case "--mouse-ink": o.MouseInk = true; break;
                case "--compare": o.Compare = Path.GetFullPath(Next()); break;
                case "--keep-data": o.KeepData = true; break;
                case "-h" or "--help":
                    Console.WriteLine("""
                        Quill.StressTests: drives the real Quill.exe looking for crashes, hangs and lost work.
                          --app <Quill.exe>     the app to test (required)
                          --out <dir>           results, screenshots and logs (default stress-results)
                          --data <dir>          test notes folder (default <out>/data, emptied first)
                          --rounds <n>          times to run the scripted scenarios (default 1)
                          --minutes <m>         minutes of random actions afterwards (default 10, 0 for none)
                          --seed <n>            seed for the random parts, to repeat a run
                          --only <a,b>          only these scenarios (see Scenarios.cs), or "all"
                          --mouse-ink           draw with the mouse instead of the simulated pen
                          --compare <Quill.exe> with --only perf: another build to measure in turns with --app
                          --keep-data           don't empty the notes folder first
                        """);
                    Environment.Exit(0);
                    break;
                default: throw new ArgumentException($"Unknown option {args[i]} (see --help)");
            }
        }
        if (o.App.Length == 0) throw new ArgumentException("--app <path to Quill.exe> is required");
        o.App = Path.GetFullPath(o.App);
        o.Out = Path.GetFullPath(o.Out);
        o.Data = Path.GetFullPath(o.Data ?? Path.Combine(o.Out, "data"));
        return o;
    }
}
