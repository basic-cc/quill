using System.Diagnostics;
using Quill.App.Ink;
using Quill.Core.Model;

namespace Quill.StressTests
{
    /// <summary>
    /// Reads made-up handwriting over and over with Quill's own reader, on a busy PC. A crash in Windows' recogniser ends
    /// the process, so the readings run in a process of their own: this program, started with <see cref="Argument"/>.
    /// </summary>
    public static class RecognitionStress
    {
        public const string Argument = "--read-handwriting";
        private const int Seconds = 60;

        public static void Run(StressRun run) => run.Step("recognition", () =>
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, Argument) { RedirectStandardOutput = true, UseShellExecute = false };
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit((Seconds + 60) * 1000)) { p.Kill(); throw new StressFailure("Reading handwriting got stuck."); }
            Console.WriteLine("  recognition: " + output.Result.Trim());
            if (p.ExitCode != 0) throw new StressFailure($"Reading handwriting over and over {(p.ExitCode == 1 ? "failed (see the output above)" : $"crashed (0x{p.ExitCode:X8})")}.");
        });

        /// <summary>The other process.</summary>
        public static async Task<int> ReadAsync()
        {
            var until = Stopwatch.StartNew();
            bool Going() => until.Elapsed < TimeSpan.FromSeconds(Seconds);
            for (var i = 0; i < Environment.ProcessorCount; i++)
                new Thread(() => { while (Going()) Thread.SpinWait(1000); }) { IsBackground = true }.Start();
            var rng = new Random(1);
            int readings = 0, words = 0;
            while (Going())
            {
                var text = await Handwriting.RecognizeAsync(Line(rng));
                readings++;
                if (text.Length > 0) words++;
                if (readings % 100 == 0) Console.WriteLine($"{readings} readings...");
            }
            await Task.Delay(Handwriting.KeepFor + TimeSpan.FromSeconds(1));
            Console.WriteLine($"{readings} readings, {words} with text");
            Console.Out.Flush();
            // End the way Quill does (MainWindow's Closed handler): Windows' recogniser can crash while a process that
            // used it a lot shuts down step by step.
            Native.EndProcess(words > 0 && Quill.App.App.Logged == 0 ? 0u : 1u);
            return 0;
        }

        private static List<Stroke> Line(Random rng) => Enumerable.Range(0, 6).Select(n =>
        {
            var s = new Stroke();
            var height = 10 + rng.Next(25);
            for (var i = 0; i < 40; i++)
                s.Points.Add(new StrokePoint(n * 60 + i, 50 + (float)(height * Math.Sin(i / 4.0 + n))));
            return s;
        }).ToList();
    }
}

namespace Quill.App
{
    /// <summary>Stands in for the app's log, which <see cref="Handwriting"/> writes to.</summary>
    internal static class App
    {
        public static int Logged { get; private set; }
        public static void Log(string message) { Logged++; Console.WriteLine(message); }
    }
}
