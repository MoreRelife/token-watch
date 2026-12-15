using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace TokenWatch.Core;

public static class CodexParser
{
    static long? Tokens(JsonElement info, string name) =>
        info.ValueKind == JsonValueKind.Object && info.TryGetProperty(name, out var usage) &&
        usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("total_tokens", out var n) &&
        n.ValueKind == JsonValueKind.Number && n.TryGetInt64(out var number) && number >= 0 ? number : null;

    public static TokenEvent? Parse(ReadOnlyMemory<byte> line)
    {
        try
        {
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (!root.GetProperty("type").ValueEquals("event_msg") ||
                !root.GetProperty("timestamp").TryGetDateTimeOffset(out var at)) return null;
            var payload = root.GetProperty("payload");
            if (!payload.GetProperty("type").ValueEquals("token_count")) return null;
            payload.TryGetProperty("info", out var info);
            Rate? week = null, wave = null;
            string? plan = null;
            if (payload.TryGetProperty("rate_limits", out var limits) && limits.ValueKind == JsonValueKind.Object &&
                (!limits.TryGetProperty("limit_id", out var id) || id.ValueKind == JsonValueKind.Null || id.ValueEquals("codex")))
            {
                if (limits.TryGetProperty("plan_type", out var type) && type.ValueKind == JsonValueKind.String)
                    plan = type.GetString();
                ReadWindow("primary");
                ReadWindow("secondary");
                void ReadWindow(string name)
                {
                    if (!limits.TryGetProperty(name, out var win) || win.ValueKind != JsonValueKind.Object ||
                        !win.TryGetProperty("window_minutes", out var m) || m.ValueKind != JsonValueKind.Number || !m.TryGetInt32(out int width) ||
                        !win.TryGetProperty("used_percent", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out double used) || !double.IsFinite(used) ||
                        !win.TryGetProperty("resets_at", out var r) || r.ValueKind != JsonValueKind.Number || !r.TryGetInt64(out long unix) ||
                        unix is <= 0 or > 253402300799) return;
                    var reset = DateTimeOffset.FromUnixTimeSeconds(unix);
                    if (reset < at.AddMinutes(-2) || (reset - at).TotalDays > 31) return;
                    var rate = new Rate(Math.Clamp(used, 0, 100), reset, width);
                    if (width >= 7200) week ??= rate;
                    if (width is >= 180 and <= 600) wave ??= rate;
                }
            }
            return new(at, Tokens(info, "total_token_usage"), Tokens(info, "last_token_usage"), week, wave, plan);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentOutOfRangeException)
        { return null; }
    }
}

public sealed class CodexLogReader(string home)
{
    public static string Home => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } h ? h :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
    readonly Dictionary<string, Entry> cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    // Only numerical observations survive a read. Incomplete tail lines are revisited on append.
    sealed class Entry
    {
        public string Id = "";
        public long Length, Offset;
        public int Signature;
        public DateTime Modified, Day;
        public TokenEvent? Previous, Weekly, Short, Tail;
        public readonly List<TokenEvent> Today = [];

        public void Add(TokenEvent row)
        {
            if (row.Week != null && (Weekly == null || row.At >= Weekly.At)) Weekly = row;
            if (row.Short != null && (Short == null || row.At >= Short.At)) Short = row;
            if (row.At.LocalDateTime.Date == Day) Today.Add(row);
            else if (row.At.LocalDateTime.Date < Day && row.Total != null && (Previous == null || row.At >= Previous.At)) Previous = row;
        }
        public void Rollover(DateTime day)
        {
            if (Day == day) return;
            foreach (var row in Today)
                if (row.Total != null && (Previous == null || row.At >= Previous.At)) Previous = row;
            Today.Clear();
            Day = day;
        }
    }

    static int Signature(FileStream input, long boundary)
    {
        // Verify append-only writes without keeping any original text in cache.
        Span<byte> sample = stackalloc byte[128];
        int size = (int)Math.Min(sample.Length, boundary);
        input.Position = boundary - size;
        input.ReadExactly(sample[..size]);
        var hash = new HashCode();
        hash.AddBytes(sample[..size]);
        return hash.ToHashCode();
    }

    static Entry Read(FileInfo file, Entry? entry, DateTime day)
    {
        using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        if (entry == null || entry.Day > day || file.Length <= entry.Length ||
            entry.Signature != Signature(input, entry.Offset))
        {
            var name = Path.GetFileNameWithoutExtension(file.Name);
            entry = new()
            {
                Id = name.Length >= 36 && Guid.TryParse(name[^36..], out var id) ? id.ToString() : name,
                Day = day
            };
        }
        entry.Rollover(day);
        input.Position = entry.Offset;
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        int filled = 0;
        bool skip = false;
        entry.Tail = null;
        try
        {
            while (input.Position < file.Length)
            {
                if (filled == buffer.Length)
                {
                    if (filled >= 1024 * 1024) { filled = 0; skip = true; }
                    else
                    {
                        var larger = ArrayPool<byte>.Shared.Rent(filled * 2);
                        buffer.AsSpan().CopyTo(larger);
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = larger;
                    }
                }
                int n = input.Read(buffer, filled, (int)Math.Min(buffer.Length - filled, file.Length - input.Position));
                if (n == 0) throw new EndOfStreamException();
                filled += n;
                int begin = 0, len;
                while ((len = buffer.AsSpan(begin, filled - begin).IndexOf((byte)'\n')) >= 0)
                {
                    if (!skip && ParseLine(buffer.AsMemory(begin, len)) is { } row) entry.Add(row);
                    begin += len + 1;
                    skip = false;
                }
                filled -= begin;
                if (filled > 0 && begin > 0) buffer.AsSpan(begin, filled).CopyTo(buffer);
                if (!skip) entry.Offset = input.Position - filled;
            }
            if (!skip && filled > 0) entry.Tail = ParseLine(buffer.AsMemory(0, filled));
            entry.Modified = file.LastWriteTimeUtc;
            entry.Length = file.Length;
            entry.Signature = Signature(input, entry.Offset);
            return entry;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }

        TokenEvent? ParseLine(ReadOnlyMemory<byte> bytes)
        {
            if (bytes.Length >= 3 && bytes.Span[0] == 239 && bytes.Span[1] == 187 && bytes.Span[2] == 191) bytes = bytes[3..];
            if (bytes.Span.IndexOf("\"token_count\""u8) >= 0) return CodexParser.Parse(bytes);
            if (bytes.Span[..Math.Min(bytes.Length, 160)].IndexOf("\"session_meta\""u8) >= 0)
            {
                try
                {
                    using var doc = JsonDocument.Parse(bytes);
                    var root = doc.RootElement;
                    if (root.GetProperty("type").ValueEquals("session_meta") &&
                        root.GetProperty("payload").GetProperty("id").GetString() is { Length: > 0 } id)
                        entry.Id = id;
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
            }
            return null;
        }
    }

    public CodexSnapshot Scan(DateTime now)
    {
        int reads = 0, errors = 0;
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<FileInfo>();
        foreach (var folder in new[] { "sessions", "archived_sessions" })
        {
            var directory = new DirectoryInfo(Path.Combine(home, folder));
            try
            {
                if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                files.AddRange(directory.EnumerateFiles("*.jsonl", Options));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { errors++; }
        }
        DateTime? newest = null;
        bool needBaseline = false;
        // Read current files concurrently. Commit on the scan thread only, so cache
        // entries never get enumerated while the dictionary is being modified.
        void Batch(FileInfo[] batch)
        {
            var results = new Entry?[batch.Length];
            void ReadOne(int i)
            {
                var file = batch[i];
                try
                {
                    if (cache.TryGetValue(file.FullName, out var entry) && entry.Day <= now.Date &&
                        file.Length == entry.Length && file.LastWriteTimeUtc == entry.Modified)
                    {
                        entry.Rollover(now.Date);
                        results[i] = entry;
                        return;
                    }
                    results[i] = Read(file, entry, now.Date);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            reads += batch.Count(f => !cache.TryGetValue(f.FullName, out var e) || e.Day > now.Date ||
                                      e.Length != f.Length || e.Modified != f.LastWriteTimeUtc);
            if (batch.Length > 1 && reads > 1)
                Parallel.For(0, batch.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, ReadOne);
            else for (int i = 0; i < batch.Length; i++) ReadOne(i);
            for (int i = 0; i < batch.Length; i++)
            {
                if (results[i] is not { } entry) { errors++; continue; }
                var path = batch[i].FullName;
                cache[path] = entry;
                live.Add(path);
                foreach (var sample in new[] { entry.Weekly, entry.Tail })
                    if (sample?.Week != null && (newest == null || sample.At.UtcDateTime > newest))
                        newest = sample.At.UtcDateTime;
                if (entry.Previous == null && (entry.Today.FirstOrDefault(r => r.Total.HasValue) ?? entry.Tail)
                    is { Total: not null, Last: null } firstRow && firstRow.At.LocalDateTime.Date == now.Date)
                    needBaseline = true;
            }
        }
        Batch(files.Where(f => f.LastWriteTime.Date >= now.Date).OrderByDescending(f => f.Length).ToArray());
        foreach (var older in files.Where(f => f.LastWriteTime.Date < now.Date).OrderByDescending(f => f.LastWriteTimeUtc).Chunk(4))
        {
            // Fall back to history for a missing baseline or a day without a new weekly observation.
            if (!needBaseline && older[0].LastWriteTimeUtc < newest) break;
            Batch(older);
        }
        foreach (var path in cache.Keys.Where(k => !live.Contains(k)).ToArray()) cache.Remove(path);
        TokenEvent? latest = null, wave = null;
        var events = new List<(string Id, TokenEvent Row)>();
        foreach (var item in cache.Values)
        {
            Observe(item.Weekly);
            Observe(item.Short);
            if (item.Previous != null) events.Add((item.Id, item.Previous));
            foreach (var row in item.Today) events.Add((item.Id, row));
            if (item.Tail != null)
            {
                Observe(item.Tail);
                events.Add((item.Id, item.Tail));
            }
        }
        void Observe(TokenEvent? e)
        {
            if (e?.Week != null && (latest == null || e.At > latest.At)) latest = e;
            if (e?.Short != null && (wave == null || e.At > wave.At)) wave = e;
        }

        long tokens = 0;
        double start = latest?.Week?.Used ?? 0;
        var first = DateTimeOffset.MaxValue;
        foreach (var group in events.GroupBy(x => x.Id))
        {
            long? previous = null;
            var seen = new HashSet<(DateTimeOffset, long?, long?)>();
            foreach (var (_, row) in group.OrderBy(x => x.Row.At))
            {
                if (row.At.LocalDateTime.Date < now.Date) { if (row.Total != null) previous = row.Total; continue; }
                if (row.At.LocalDateTime.Date != now.Date) continue;
                if (row.Week is { } week && latest?.Week is { } current && row.At < first &&
                    Math.Abs((week.Reset - current.Reset).TotalSeconds) <= 120)
                {
                    first = row.At;
                    start = week.Used;
                }
                if (!seen.Add((row.At, row.Total, row.Last))) continue;
                long delta = row.Total is long total && previous is long prior && total >= prior
                    ? total - prior : row.Last ?? row.Total ?? 0;
                if (row.Total != null) previous = row.Total;
                else if (previous != null) previous += delta;
                tokens += delta;
            }
        }
        // Keep the short window associated with the latest account/cycle where possible.
        var shortRate = wave?.Short;
        if (latest?.PlanType?.Equals("prolite", StringComparison.OrdinalIgnoreCase) == true) shortRate = null;
        if (wave?.Week is { } waveWeek && latest?.Week is { } latestWeek &&
            waveWeek.Reset.ToUnixTimeSeconds() / 60 != latestWeek.Reset.ToUnixTimeSeconds() / 60) shortRate = null;
        return new(latest?.Week, shortRate, start, tokens, latest?.At, files.Count, reads, errors, PlanType: latest?.PlanType);
    }
}
