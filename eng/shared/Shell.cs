using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

static class Shell
{
    public const int TimedOut = 124;
    static readonly TimeSpan StepTimeout = TimeSpan.FromMinutes(30);

    public static int Run(string fileName, IEnumerable<string> arguments) => Execute(fileName, arguments, null, null);

    public static bool Log(
        string log, string fileName, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment = null) =>
        WriteLog(log, fileName, arguments, environment) == 0;

    public static (int ExitCode, string Output) Capture(
        string fileName, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        var log = Path.GetTempFileName();
        try
        {
            var exitCode = WriteLog(log, fileName, arguments, environment);
            return (exitCode, File.ReadAllText(log));
        }
        finally
        {
            File.Delete(log);
        }
    }

    public static ProcessTextOutput Read(string fileName, IEnumerable<string> arguments)
    {
        using var input = File.OpenNullHandle();
        var start = Start(fileName, arguments, null);
        start.StandardInputHandle = input;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        return Process.RunAndCaptureText(start, StepTimeout);
    }

    public static void Quiet(string fileName, IEnumerable<string> arguments)
    {
        using var output = File.OpenNullHandle();
        Execute(fileName, arguments, null, output);
    }

    public static bool OnPath(string name) => Resolve(name) != name;

    static int WriteLog(string log, string fileName, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment)
    {
        int exitCode;
        using (var output = File.OpenHandle(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            exitCode = Execute(fileName, arguments, environment, output);
        }

        if (exitCode == TimedOut)
        {
            File.AppendAllText(log, $"\n{fileName} timed out after {StepTimeout} and was killed.\n");
        }

        return exitCode;
    }

    static int Execute(
        string fileName, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment, SafeFileHandle? output)
    {
        using var input = File.OpenNullHandle();
        var start = Start(fileName, arguments, environment);
        start.StandardInputHandle = input;
        if (output is not null)
        {
            start.StandardOutputHandle = output;
            start.StandardErrorHandle = output;
        }

        try
        {
            return Process.Run(start, StepTimeout).ExitCode;
        }
        catch (TimeoutException)
        {
            return TimedOut;
        }
    }

    static ProcessStartInfo Start(string fileName, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment)
    {
        var start = new ProcessStartInfo(Resolve(fileName));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            start.KillOnParentExit = true;
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }

        return start;
    }

    static string Resolve(string name)
    {
        if (name.IndexOfAny(['/', '\\']) >= 0)
        {
            return name;
        }

        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(directory => extensions.Select(extension => Path.Combine(directory, name + extension)))
            .FirstOrDefault(File.Exists) ?? name;
    }
}

static class Text
{
    public static string[] Lines(string text) =>
        text.Length == 0 ? [] : text.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    public static IEnumerable<string> Grep(string text, string pattern) =>
        Lines(text).Where(line => Regex.IsMatch(line, pattern));

    public static void Print(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            Console.WriteLine(line);
        }
    }

    public static void Show(string text, string pattern, int take) => Print(Grep(text, pattern).Take(take));
}
