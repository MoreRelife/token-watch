using System;
using System.Collections.Generic;
using System.Linq;

namespace TokenWatch.Core;

public record GeminiBaseline(DateOnly LocalDate, long WeeklyResetAtUnixMinute, double DayStartUsedPercent,
    DateTimeOffset FirstObservedAt);

public sealed class GeminiHistory
{
    public List<GeminiBaseline> Entries { get; set; } = [];

    public GeminiBaseline? Find(DateTimeOffset now, DateTimeOffset? reset)
    {
        if (reset == null) return null;
        var day = DateOnly.FromDateTime(now.LocalDateTime);
        long cycle = reset.Value.ToUnixTimeSeconds() / 60;
        Entries ??= [];
        return Entries.Where(b => b != null && b.LocalDate == day && b.WeeklyResetAtUnixMinute == cycle &&
            b.DayStartUsedPercent is >= 0 and <= 100).MinBy(b => b.FirstObservedAt);
    }

    public bool Observe(GeminiQuotaState state, DateTimeOffset at)
    {
        if (!state.IsConfigured || state.Source != GeminiSourceMode.AutoAgy || !state.WeeklyEnabled ||
            state.WeeklyResetAt is not { } reset || reset <= at) return false;
        var previous = Find(at, reset);
        if (previous != null && previous.FirstObservedAt <= at) return false;
        var day = DateOnly.FromDateTime(at.LocalDateTime);
        long cycle = reset.ToUnixTimeSeconds() / 60;
        Entries.RemoveAll(b => b == null || b.LocalDate < day.AddDays(-35) ||
            b.LocalDate == day && b.WeeklyResetAtUnixMinute == cycle);
        Entries.Add(new(day, cycle, Math.Clamp(100 - state.WeeklyRemainingPercent, 0, 100), at));
        return true;
    }
}

public enum AgyStatus { Pending, Online, Offline, Manual }
