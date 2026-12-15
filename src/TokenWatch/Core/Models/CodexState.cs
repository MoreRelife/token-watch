using System;
using System.Collections.Generic;
using System.Linq;

namespace TokenWatch.Core;

public enum CodexStatus { Pending, Online, Local, Cached, Unavailable }

public sealed class CodexState
{
    public CodexLimits? Limits { get; set; }
    public DateTimeOffset ObservedAt { get; set; }
    public UsageDay[]? Days { get; set; }
    public DateOnly? UsageDate { get; set; }
}

public record CodexBaseline(DateOnly LocalDate, long WeeklyResetAtUnixMinute, double DayStartUsedPercent,
    DateTimeOffset FirstObservedAt, string AccountKey);

public sealed class CodexHistory
{
    public List<CodexBaseline> Entries { get; set; } = [];

    public CodexBaseline? Find(DateTimeOffset now, CodexLimits limits)
    {
        var day = DateOnly.FromDateTime(now.LocalDateTime);
        long cycle = limits.Week.Reset.ToUnixTimeSeconds() / 60;
        Entries ??= [];
        return Entries.Where(b => b != null && b.LocalDate == day && b.WeeklyResetAtUnixMinute == cycle &&
            b.AccountKey == limits.AccountKey && b.DayStartUsedPercent is >= 0 and <= 100).MinBy(b => b.FirstObservedAt);
    }

    public bool Observe(CodexLimits limits, DateTimeOffset at)
    {
        if (limits.Week.Reset <= at || Find(at, limits)?.FirstObservedAt <= at) return false;
        var day = DateOnly.FromDateTime(at.LocalDateTime);
        long cycle = limits.Week.Reset.ToUnixTimeSeconds() / 60;
        Entries.RemoveAll(b => b == null || b.LocalDate < day.AddDays(-35) ||
            b.LocalDate == day && b.WeeklyResetAtUnixMinute == cycle && b.AccountKey == limits.AccountKey);
        // Until first use the server advances the reset minute on each poll.
        if (limits.Week.Used == 0)
        {
            int index = Entries.FindLastIndex(b => b.LocalDate == day && b.AccountKey == limits.AccountKey &&
                b.DayStartUsedPercent == 0 && b.FirstObservedAt <= at &&
                b.WeeklyResetAtUnixMinute >= at.ToUnixTimeSeconds() / 60);
            if (index >= 0)
            {
                Entries[index] = Entries[index] with { WeeklyResetAtUnixMinute = cycle };
                return true;
            }
        }
        Entries.Add(new(day, cycle, limits.Week.Used, at, limits.AccountKey));
        return true;
    }
}
