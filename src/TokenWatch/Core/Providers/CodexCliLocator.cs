using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TokenWatch.Core;

public static class CodexCliLocator
{
    public static string? Locate(string local, string? path)
    {
        try
        {
            var bin = new DirectoryInfo(Path.Combine(local, "OpenAI", "Codex", "bin"));
            if (bin.Exists)
            {
                var versions = bin.EnumerateDirectories()
                    .OrderByDescending(d => Version.TryParse(d.Name.TrimStart('v').Split('-')[0], out var v) ? v : null)
                    .ThenByDescending(d => d.LastWriteTimeUtc);
                foreach (var folder in versions)
                    if (Native(folder.FullName) is { } installed) return installed;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }

        var folders = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"')))
            .Where(LocalPath).ToArray();
        foreach (var folder in folders)
            if (Native(folder) is { } exe) return exe;
        foreach (var folder in folders)
            if (ResolveWrapper(folder) is { } target) return target;
        return null;
    }

    static bool LocalPath(string path) => Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\") && !path.StartsWith("//");

    static string? Native(string folder)
    {
        var file = Path.Combine(folder, "codex.exe");
        return File.Exists(file) ? Path.GetFullPath(file) : null;
    }

    // Read a direct native invocation only. Never evaluate a batch command or run the wrapper.
    static string? ResolveWrapper(string folder)
    {
        try
        {
            var shim = new FileInfo(Path.Combine(folder, "codex.cmd"));
            if (!shim.Exists || shim.Length > 65536) return null;
            foreach (var line in File.ReadLines(shim.FullName))
            {
                var match = Regex.Match(line,
                    """^\s*@?\s*(?:call\s+)?(?:"(?<file>[^"]*[/\\]codex\.exe)"|(?<file>[^\s"]*[/\\]codex\.exe))(?:\s|$)""",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!match.Success) continue;
                var directory = folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                var file = match.Groups["file"].Value
                    .Replace("%~dp0", directory, StringComparison.OrdinalIgnoreCase)
                    .Replace("%dp0%", directory, StringComparison.OrdinalIgnoreCase);
                file = Environment.ExpandEnvironmentVariables(file);
                if (LocalPath(file) && File.Exists(file)) return Path.GetFullPath(file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }
}
