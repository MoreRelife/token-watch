using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TokenWatch.Core;

public sealed class AgyUsageReader
{
    readonly SemaphoreSlim gate = new(1, 1);
    public static bool IsInstalled() => FindExecutable() != null;

    static string? FindExecutable() => Locate(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string? Locate(string local, string? path, string profile)
    {
        static string? Native(string directory)
        {
            if (!Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\") || directory.StartsWith("//")) return null;
            var file = Path.Combine(directory, "agy.exe");
            return File.Exists(file) ? Path.GetFullPath(file) : null;
        }
        if (Native(Path.Combine(local, "agy", "bin")) is { } installed) return installed;
        foreach (var part in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string folder = part.Trim().Trim('"');
            if (Native(folder) is { } executable) return executable;
            // A script shim alone is not executable without a shell. Only accept a native sibling.
            if (Path.IsPathFullyQualified(folder) && !folder.StartsWith(@"\\") && !folder.StartsWith("//") &&
                File.Exists(Path.Combine(folder, "agy.cmd")) && Native(Path.Combine(folder, "bin")) is { } sibling)
                return sibling;
        }
        return Native(Path.Combine(profile, ".local", "bin"));
    }

    internal static ProcessStartInfo Invocation(string file)
    {
        if (!Path.IsPathFullyQualified(file) || !string.Equals(Path.GetFileName(file), "agy.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("需要原生 agy.exe");
        return new ProcessStartInfo
        {
            FileName = file,
            ArgumentList = { "usage", "--json" },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
    }

    public async Task<AgyReadResult> ReadAsync(CancellationToken stop)
    {
        if (!await gate.WaitAsync(0).ConfigureAwait(false)) return new(null, "正在同步");
        try
        {
            // Discovery and native process creation may block even before the first pipe read.
            return await Task.Run(() => RunAsync(stop)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                        or Win32Exception or ArgumentException or NotSupportedException)
        { return new(null, "无法读取本机 agy 用量"); }
        finally { gate.Release(); }
    }

    static async Task<AgyReadResult> RunAsync(CancellationToken stop)
    {
        if (FindExecutable() is not { } exe) return new(null, "未找到原生 agy.exe");
        if (stop.IsCancellationRequested) return new(null, "同步取消");
        using var child = new Process { StartInfo = Invocation(exe) };
        if (!child.Start()) return new(null, "无法启动 agy");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = timeout.Token;
        // Also cancel synchronously on application exit, before the UI dispatcher shuts down.
        using var registration = token.Register(StopChild);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            child.StandardInput.Close();
            var output = child.StandardOutput.ReadToEndAsync(token);
            var error = child.StandardError.ReadToEndAsync(token);
            await Task.WhenAll(output, error, child.WaitForExitAsync(token)).WaitAsync(token).ConfigureAwait(false);
            if (child.ExitCode != 0) return new(null, $"agy 返回码 {child.ExitCode}");
            return Decode(await output.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        { return new(null, stop.IsCancellationRequested ? "同步取消" : "同步超时（20 秒）"); }
        finally { StopChild(); }

        void StopChild()
        {
            // Only this owned invocation can be terminated. Never enumerate or target other instances.
            try { if (!child.HasExited) child.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
    }

    public static AgyReadResult Decode(string text)
    {
        static AgyReadResult Bad() => new(null, "agy 用量数据不完整");
        int start = text.IndexOf('{'), end = text.LastIndexOf('}');
        if (start < 0 || end < start) return Bad();
        try
        {
            using var doc = JsonDocument.Parse(text.AsMemory(start, end - start + 1));
            var root = doc.RootElement;
            if (StringAt(root, "status") != "SUCCESS") return new(null, "agy 未返回成功状态");
            if (!root.TryGetProperty("command", out var command) || command.ValueKind != JsonValueKind.Object ||
                !command.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("groups", out var groups) || groups.ValueKind != JsonValueKind.Array) return Bad();
            var result = new GeminiQuotaState { Source = GeminiSourceMode.AutoAgy, IsConfigured = true };
            bool wave = false, week = false;
            foreach (var group in groups.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object || !group.TryGetProperty("buckets", out var buckets) ||
                    buckets.ValueKind != JsonValueKind.Array) continue;
                string? name = StringAt(group, "name");
                if (name == "Gemini Models" && string.IsNullOrEmpty(result.ModelGroupLabel))
                    result.ModelGroupLabel = ExtractFamily(StringAt(group, "description"));
                foreach (var bucket in buckets.EnumerateArray())
                {
                    if (bucket.ValueKind != JsonValueKind.Object ||
                        !bucket.TryGetProperty("remaining_fraction", out var fraction) || fraction.ValueKind != JsonValueKind.Number ||
                        !fraction.TryGetDouble(out double raw) || !double.IsFinite(raw)) continue;
                    var id = StringAt(bucket, "id");
                    if (id is not ("gemini-weekly" or "gemini-5h" or "3p-weekly" or "3p-5h"))
                    {
                        string? prefix = name switch { "Gemini Models" => "gemini-", "Claude and GPT models" => "3p-", _ => null };
                        if (prefix == null) continue;
                        id = prefix + StringAt(bucket, "window");
                    }
                    var percent = Math.Clamp(raw, 0, 1) * 100;
                    DateTimeOffset? reset = null;
                    if (bucket.TryGetProperty("reset_time", out var time) && time.ValueKind != JsonValueKind.Null)
                    {
                        if (time.ValueKind != JsonValueKind.String || !time.TryGetDateTimeOffset(out var timestamp))
                        {
                            if (id is "gemini-weekly" or "gemini-5h") return Bad();
                        }
                        else reset = timestamp.ToLocalTime();
                    }
                    switch (id)
                    {
                        case "gemini-weekly":
                            week = true; result.WeeklyRemainingPercent = percent; result.WeeklyResetAt = reset; break;
                        case "gemini-5h":
                            wave = true; result.WaveRemainingPercent = percent; result.WaveResetAt = reset; break;
                        case "3p-weekly":
                            result.ThirdPartyWeeklyPercent = percent; result.ThirdPartyWeeklyResetAt = reset; break;
                        case "3p-5h":
                            result.ThirdPartyWavePercent = percent; break;
                    }
                }
            }
            return wave && week ? new(result) : Bad();
        }
        catch (JsonException) { return Bad(); }
    }

    static string? StringAt(JsonElement obj, string key) => obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static string? ExtractFamily(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        int idx = description.IndexOf("Gemini ", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var span = description.AsSpan(idx + 7).TrimStart();
        int end = 0;
        while (end < span.Length && (char.IsDigit(span[end]) || span[end] == '.')) end++;
        return end > 0 ? "Gemini " + span[..end].ToString() : null;
    }
}
