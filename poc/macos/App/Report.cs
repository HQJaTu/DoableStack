namespace DoableStack.Poc;

/// <summary>What the prototype found out, one line per fact, to copy back into the work on the port.</summary>
internal static class Report
{
    private static readonly List<string> Lines = [];
    public static event Action? Added;

    public static void Ok(string what) => Add("OK  ", what);
    public static void Fail(string what) => Add("FAIL", what);
    public static void Info(string what) => Add("    ", what);

    // Also to standard error, which Build-Poc.ps1 -Run collects: a crash at start leaves no window to read.
    private static void Add(string mark, string what)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {mark} {what}";
        lock (Lines) Lines.Add(line);
        Console.Error.WriteLine(line);
        Added?.Invoke();
    }

    public static string Text() { lock (Lines) return string.Join("\n", Lines); }
}
