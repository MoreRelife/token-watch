using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace TokenWatch.Core;

public sealed class CodexSyncService
{
    readonly CodexAppServerReader official = new();
    CodexLogReader? logReader;
    public int? ActiveToday { get; private set; }

    public async Task RefreshAsync(bool dual, CancellationToken stop, Action notify)
    {
        var reader = logReader ??= new CodexLogReader(CodexLogReader.Home);
        var now = DateTimeOffset.Now;
        var response = official.ReadAsync(stop, UsageAlreadyReadFor(now));
        var stats = Task.Run(() =>
        {
            CodexSnapshot log;
            try
            {
                log = reader.Scan(now.LocalDateTime);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                log = CodexSnapshot.Empty with { Errors = 1 };
            }
            return (log, active: dual ? GeminiTracker.ActiveToday(now.LocalDateTime) : null);
        });
        var result = await response;
        if (stop.IsCancellationRequested) return;
        var sampled = DateTimeOffset.Now;
        // Large local archives must not delay the official account or overwrite its windows.
        bool displayed = result.Data is { } limits && limits.Week.Reset > sampled &&
            (limits.Week.Reset - sampled).TotalDays <= 8 && !stats.IsCompleted;
        if (displayed)
        {
            Accept(result, CodexSnapshot.Empty, sampled);
            notify();
        }
        var local = await stats;
        if (stop.IsCancellationRequested) return;
        ActiveToday = local.active;
        if (displayed) UpdateTokenStats(local.log);
        else Accept(result, local.log, sampled);
        notify();
    }

    readonly StorageService? store;
    readonly CodexState state;
    readonly CodexHistory history;
    bool dirty;
    public CodexSnapshot Snapshot { get; private set; } = CodexSnapshot.Empty;

    public CodexSyncService(StorageService? store = null)
    {
        this.store = store;
        state = store?.Load<CodexState>("codex-state.json") ?? new();
        history = store?.Load<CodexHistory>("codex-history.json") ?? new();
        if (state.Limits is { Week: { Window: 10080, Used: >= 0 and <= 100 } week } limits &&
            week.Reset > state.ObservedAt && (week.Reset - state.ObservedAt).TotalDays <= 8)
        {
            dirty = history.Observe(limits, state.ObservedAt);
            Snapshot = FromOfficial(DateTimeOffset.Now, CodexStatus.Cached, CodexSnapshot.Empty, null);
        }
        else state = new();
    }

    public string? UsageAlreadyReadFor(DateTimeOffset now) =>
        state.UsageDate == DateOnly.FromDateTime(now.LocalDateTime) ? state.Limits?.AccountKey : null;
    public WeightSuggestion? Suggest(DateTimeOffset now) =>
        WorkdayWeightLearner.Suggest(state.Days, DateOnly.FromDateTime(now.LocalDateTime));

    CodexSnapshot FromOfficial(DateTimeOffset now, CodexStatus status, CodexSnapshot local, string? note)
    {
        var data = state.Limits!;
        var baseline = history.Find(now, data);
        return local with
        {
            Week = data.Week,
            Short = data.Short,
            Sample = state.ObservedAt,
            Status = status,
            StartUsed = baseline?.DayStartUsedPercent ?? data.Week.Used,
            BaselineAt = baseline?.FirstObservedAt,
            PlanType = data.PlanType,
            ResetCredits = data.ResetCredits,
            Detail = note
        };
    }

    public void UpdateTokenStats(CodexSnapshot local) =>
        Snapshot = Snapshot with { Tokens = local.Tokens, Files = local.Files, FilesRead = local.FilesRead, Errors = local.Errors };

    public void Accept(CodexReadResult result, CodexSnapshot local, DateTimeOffset now)
    {
        var previous = state.Limits;
        if (result.Data is { } data && data.Week.Reset > now && (data.Week.Reset - now).TotalDays <= 8)
        {
            if (previous?.AccountKey != data.AccountKey) { state.Days = null; state.UsageDate = null; }
            if (result.Usage != null)
            {
                state.Days = result.Usage;
                state.UsageDate = DateOnly.FromDateTime(now.LocalDateTime);
            }
            state.Limits = data;
            state.ObservedAt = now;
            dirty |= history.Observe(data, now);
            if (dirty && store != null) dirty = !store.Save("codex-history.json", history);
            bool failed = store != null && (!store.Save("codex-state.json", state) || dirty);
            Snapshot = FromOfficial(now, CodexStatus.Online, local, failed ? "本地缓存写入失败" : null);
            return;
        }

        string detail = result.Error ?? "等待官方确认新周期";
        // A different reset in a log can belong to an old account. Never replace a live official cycle with it.
        if (local.Week is { } week && week.Reset > now && local.Sample is { } sample && sample <= now &&
            (previous == null || sample > state.ObservedAt && (sample >= previous.Week.Reset ||
                week.Reset.ToUnixTimeSeconds() / 60 == previous.Week.Reset.ToUnixTimeSeconds() / 60)))
        {
            bool same = previous != null && previous.Week.Reset > now;
            Snapshot = local with
            {
                Status = CodexStatus.Local,
                Detail = null,
                PlanType = local.PlanType ?? (same ? previous?.PlanType : null),
                ResetCredits = same ? previous!.ResetCredits : 0,
                Week = same ? week with { Reset = previous!.Week.Reset } : week,
                Short = local.Short?.Reset <= now || same && previous!.Short == null ? null : local.Short,
                StartUsed = same ? history.Find(now, previous!)?.DayStartUsedPercent ?? local.StartUsed : local.StartUsed
            };
        }
        else Snapshot = previous != null ? FromOfficial(now, CodexStatus.Cached, local, detail) :
            CodexSnapshot.Empty with { Status = CodexStatus.Unavailable, Tokens = local.Tokens, Errors = local.Errors, Detail = null };
    }
}
