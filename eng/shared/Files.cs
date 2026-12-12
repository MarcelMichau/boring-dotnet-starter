using System.Text;
using System.Text.RegularExpressions;

static class Files
{
    public static void Edit(string path, Func<string, string> transform)
    {
        var bytes = File.ReadAllBytes(path);
        var bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        var text = Encoding.UTF8.GetString(bom ? bytes[3..] : bytes);
        File.WriteAllText(path, transform(text), new UTF8Encoding(bom));
    }

    public static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    public static string NewLine(string text) => text.Contains("\r\n") ? "\r\n" : "\n";

    public static string Replace(string text, string oldValue, string newValue, bool firstOnly = false)
    {
        var index = text.IndexOf(oldValue, StringComparison.Ordinal);
        if (index < 0)
        {
            throw new InvalidOperationException($"'{oldValue}' not found.");
        }

        return firstOnly
            ? string.Concat(text.AsSpan(0, index), newValue, text.AsSpan(index + oldValue.Length))
            : text.Replace(oldValue, newValue, StringComparison.Ordinal);
    }

    public static string ReplacePattern(string text, string pattern, string replacement) =>
        Regex.IsMatch(text, pattern)
            ? Regex.Replace(text, pattern, replacement)
            : throw new InvalidOperationException($"/{pattern}/ not found.");

    public static string ReplaceLines(string text, Func<string, bool> match, Func<string, IEnumerable<string>> replacement)
    {
        var newline = NewLine(text);
        var found = false;
        var lines = text.Split('\n').SelectMany(IEnumerable<string> (line) =>
        {
            var content = line.TrimEnd('\r');
            if (!match(content))
            {
                return [line];
            }

            found = true;
            return replacement(content).Select(added => added + (line.EndsWith('\r') ? "\r" : ""));
        }).ToList();
        return found
            ? string.Join('\n', lines)
            : throw new InvalidOperationException("No line matched.");
    }

    public static string InsertAfter(string text, Func<string, bool> match, params string[] lines) =>
        ReplaceLines(text, match, line => [line, .. lines]);
}

sealed class FileGuard : IDisposable
{
    static readonly List<FileGuard> Open = [];
    readonly List<(string Path, byte[]? Content)> files = [];
    readonly List<string> directories = [];

    static FileGuard()
    {
        Console.CancelKeyPress += (_, _) => RestoreAll();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreAll();
    }

    public FileGuard()
    {
        lock (Open)
        {
            Open.Add(this);
        }
    }

    public FileGuard Keep(params string[] paths)
    {
        foreach (var path in paths.Select(Path.GetFullPath).Where(path => files.All(file => file.Path != path)))
        {
            files.Add((path, File.Exists(path) ? File.ReadAllBytes(path) : null));
        }

        return this;
    }

    public FileGuard Create(string directory)
    {
        var path = Path.GetFullPath(directory);
        if (!Directory.Exists(path))
        {
            directories.Add(path);
        }

        Directory.CreateDirectory(path);
        return this;
    }

    public FileGuard Write(string path, string content)
    {
        Keep(path);
        File.WriteAllText(path, content);
        return this;
    }

    public void Dispose()
    {
        lock (Open)
        {
            if (!Open.Remove(this))
            {
                return;
            }
        }

        Restore();
    }

    void Restore()
    {
        foreach (var (path, content) in Enumerable.Reverse(files))
        {
            if (content is null)
            {
                File.Delete(path);
            }
            else
            {
                File.WriteAllBytes(path, content);
            }
        }

        foreach (var directory in directories)
        {
            Files.DeleteDirectory(directory);
        }
    }

    static void RestoreAll()
    {
        FileGuard[] open;
        lock (Open)
        {
            open = [.. Open];
            Open.Clear();
        }

        foreach (var guard in open.Reverse())
        {
            guard.Restore();
        }
    }
}
