using System;

namespace TokenWatch.Core;

// A null store is an in-memory session, used by previews. No sample data crosses into the live cache.
public sealed class GeminiSyncService
{
    readonly StorageService? store;
    readonly GeminiHistory history;
    public GeminiQuotaState State { get; private set; }
    public AgyStatus Status { get; private set; } = AgyStatus.Pending;
    public string? Detail { get; private set; }
    public bool SaveFailed { get; private set; }
    bool pendingHistory;

    public GeminiSyncService(StorageService? store = null)
    {
        this.store = store;
        State = store?.Load<GeminiQuotaState>("gemini-state.json") ?? new();
        State.Normalize();
        history = store?.Load<GeminiHistory>("gemini-history.json") ?? new();
        if (State.LastSyncedAt is { } last) pendingHistory = history.Observe(State, last);
    }

    public GeminiBaseline? Baseline(DateTimeOffset now) => State.Source == GeminiSourceMode.AutoAgy ?
        history.Find(now, State.WeeklyResetAt) : null;

    public void Accept(AgyReadResult result, DateTimeOffset now)
    {
        if (result.Data is not { Source: GeminiSourceMode.AutoAgy, IsConfigured: true } data)
        {
            Status = AgyStatus.Offline;
            Detail = result.Error ?? "未取得本次用量";
            return;
        }
        data.LastSyncedAt = now;
        State = data;
        Status = AgyStatus.Online;
        Detail = null;
        pendingHistory |= history.Observe(data, now);
        if (store == null) return;
        if (pendingHistory) pendingHistory = !store.Save("gemini-history.json", history);
        SaveFailed = !store.Save("gemini-state.json", data) || pendingHistory;
    }

    public void UseManual(GeminiQuotaState data)
    {
        data.Source = GeminiSourceMode.Manual;
        data.LastSyncedAt = null;
        State = data;
        Status = AgyStatus.Manual;
        Detail = "下次官方同步成功后自动更新";
        SaveFailed = store?.Save("gemini-state.json", data) == false;
    }
}
