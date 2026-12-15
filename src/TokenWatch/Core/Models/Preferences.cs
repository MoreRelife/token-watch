using System;
using System.Collections.Generic;

namespace TokenWatch.Core;

public sealed class PinState
{
    public bool Visible { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
}
public sealed class AlertState
{
    public DateTimeOffset? LastSurplusReset { get; set; }
    public Dictionary<string, long> Sent { get; set; } = new();
}

public record WindowTimes(DateTimeOffset At, DateTimeOffset? Gpt, DateTimeOffset? Short, DateTimeOffset? Gem, DateTimeOffset? Wave)
{
    public static WindowTimes From(WatchView v) => new(v.Now, v.Codex.Week?.Reset, v.Codex.Short?.Reset,
        v.IsDual && v.Gemini.IsConfigured && v.Gemini.WeeklyEnabled ? v.Gemini.WeeklyResetAt : null,
        v.IsDual && v.Gemini.IsConfigured && v.Gemini.WaveEnabled ? v.Gemini.WaveResetAt : null);

    public bool Crossed(DateTimeOffset now) =>
        (Gpt > At && Gpt <= now) || (Short > At && Short <= now) || (Gem > At && Gem <= now) || (Wave > At && Wave <= now);

    public bool NeedsUpdate(DateTimeOffset now)
    {
        if (At.LocalDateTime.Date != now.LocalDateTime.Date || At.Minute != now.Minute || (now - At).Duration().TotalMinutes >= 1) return true;
        foreach (var reset in new[] { Gpt, Short, Gem, Wave })
            if (reset is { } t && t > At && (t <= now || Math.Ceiling((t - now).TotalMinutes) != Math.Ceiling((t - At).TotalMinutes))) return true;
        return false;
    }
}
