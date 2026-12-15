using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TokenWatch.Core;

public sealed class CodexAppServerReader
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    readonly Func<string?> locate;

    public CodexAppServerReader() : this(() => CodexCliLocator.Locate(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("PATH")))
    { }

    internal CodexAppServerReader(Func<string?> locate) => this.locate = locate;

    internal static ProcessStartInfo Invocation(string file)
    {
        if (!Path.IsPathFullyQualified(file) || !string.Equals(Path.GetFileName(file), "codex.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("需要原生 codex.exe");
        return new()
        {
            FileName = file,
            ArgumentList = { "app-server" },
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

    public async Task<CodexReadResult> ReadAsync(CancellationToken stop, string? usageAlreadyReadFor = null)
    {
        if (!Gate.Wait(0)) return new(null, "正在同步");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        CodexReadResult? confirmed = null;
        var operation = Task.Run(() => RunAsync(token, usageAlreadyReadFor, r => Volatile.Write(ref confirmed, r)));
        try { return await operation.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            return Volatile.Read(ref confirmed) ?? new(null, stop.IsCancellationRequested ? "已取消" : "同步超时（15 秒）");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or Win32Exception or ArgumentException or NotSupportedException)
        { return new(null, "无法读取 Codex 官方用量"); }
        finally
        {
            // Discovery or process creation can outlast the timeout. Keep the gate until cleanup finishes.
            _ = operation.ContinueWith(t => { _ = t.Exception; Gate.Release(); }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    async Task<CodexReadResult> RunAsync(CancellationToken token, string? known, Action<CodexReadResult> confirm)
    {
        token.ThrowIfCancellationRequested();
        var exe = locate();
        if (exe == null) return new(null, "未找到 codex.exe");
        token.ThrowIfCancellationRequested();
        using var child = new Process { StartInfo = Invocation(exe) };
        if (!child.Start()) return new(null, "无法启动 codex.exe");
        using var registration = token.Register(Stop);
        try
        {
            _ = child.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            return await ExchangeAsync(child.StandardOutput, child.StandardInput, known, token, confirm).ConfigureAwait(false);
        }
        finally
        {
            Stop();
            try { child.WaitForExit(500); }
            catch (InvalidOperationException) { }
        }

        void Stop()
        {
            try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or AggregateException) { }
        }
    }

    internal static async Task<CodexReadResult> ExchangeAsync(TextReader input, TextWriter output, string? known, CancellationToken token,
        Action<CodexReadResult>? confirm = null)
    {
        async Task Send(string message, CancellationToken ct)
        {
            await output.WriteLineAsync(message.AsMemory(), ct).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);
        }
        async Task<JsonElement> Receive(int expected, CancellationToken ct)
        {
            while (await input.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var id = Field(root, "id");
                    if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var n) || n != expected ||
                        Field(root, "method").ValueKind != JsonValueKind.Undefined) continue;
                    return Field(root, "result") is { ValueKind: JsonValueKind.Object } result ? result.Clone() : default;
                }
                catch (JsonException) { }
            }
            return default;
        }

        await Send("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"clientInfo":{"name":"tokenwatch","title":"TokenWatch","version":"3.0.0"}}}""", token);
        if ((await Receive(1, token)).ValueKind != JsonValueKind.Object) return new(null, "Codex 初始化失败");
        await Send("""{"jsonrpc":"2.0","method":"initialized","params":{}}""", token);
        await Send("""{"jsonrpc":"2.0","id":2,"method":"account/rateLimits/read","params":{"skipResetCreditDetails":false}}""", token);
        var result = Parse(await Receive(2, token));
        if (result.Data == null || result.Data.AccountKey == known) return result;
        confirm?.Invoke(result);
        // Optional history must not invalidate a successful quota read.
        using var optional = CancellationTokenSource.CreateLinkedTokenSource(token);
        optional.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await Send("""{"jsonrpc":"2.0","id":3,"method":"account/usage/read","params":{}}""", optional.Token);
            var usage = await Receive(3, optional.Token).WaitAsync(optional.Token).ConfigureAwait(false);
            return result with { Usage = WorkdayWeightLearner.Parse(usage) };
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or InvalidOperationException)
        { return result; }
    }

    internal static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    public static CodexReadResult Decode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var body = doc.RootElement;
            return Parse(Field(body, "result").ValueKind == JsonValueKind.Object ? body.GetProperty("result") : body);
        }
        catch (JsonException) { return new(null, "Codex 返回格式异常"); }
    }

    static CodexReadResult Parse(JsonElement body)
    {
        static string? Str(JsonElement obj, string key) => Field(obj, key) is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
        var limits = Field(Field(body, "rateLimitsByLimitId"), "codex");
        if (limits.ValueKind != JsonValueKind.Object) limits = Field(body, "rateLimits");
        if (Str(limits, "limitId") is not (null or "codex")) return new(null, "缺少 Codex 额度");
        Rate? week = null, wave = null;
        foreach (var name in new[] { "primary", "secondary" })
        {
            var win = Field(limits, name);
            if (Field(win, "windowDurationMins") is not { ValueKind: JsonValueKind.Number } m || !m.TryGetInt32(out int width) ||
                Field(win, "usedPercent") is not { ValueKind: JsonValueKind.Number } p || !p.TryGetDouble(out var used) || !double.IsFinite(used) ||
                Field(win, "resetsAt") is not { ValueKind: JsonValueKind.Number } t || !t.TryGetInt64(out var unix) ||
                unix is <= 0 or > 253402300799) continue;
            var rate = new Rate(Math.Clamp(used, 0, 100), DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime(), width);
            if (width == 10080) week = rate;
            if (width == 300) wave = rate;
        }
        if (week == null) return new(null, "缺少有效的 Codex 周窗口");
        var count = Field(Field(body, "rateLimitResetCredits"), "availableCount");
        int credits = count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out int value) ? Math.Max(0, value) : 0;
        var key = Str(body, "accountId") is { Length: > 0 } id ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))) : "";
        return new(new(week, wave, Str(limits, "planType"), credits, key));
    }
}
