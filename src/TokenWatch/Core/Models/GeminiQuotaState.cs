using System;
using System.Text.Json.Serialization;

namespace TokenWatch.Core;

[JsonConverter(typeof(JsonStringEnumConverter<GeminiSourceMode>))]
public enum GeminiSourceMode { Manual, AutoAgy }

public sealed class GeminiQuotaState
{
    public GeminiSourceMode Source { get; set; }
    public DateTimeOffset? LastSyncedAt { get; set; }
    public double? ThirdPartyWeeklyPercent { get; set; }
    public double? ThirdPartyWavePercent { get; set; }
    public DateTimeOffset? ThirdPartyWeeklyResetAt { get; set; }
    public string? ModelGroupLabel { get; set; }
    public bool WaveStandby => WaveEnabled && WaveResetAt == null && WaveRemainingPercent >= 99.9;
    public bool IsConfigured { get; set; }
    public bool WaveEnabled { get; set; } = true;
    public int WaveWindowMinutes { get; set; } = 300;
    public double WaveRemainingPercent { get; set; } = 100;
    public DateTimeOffset? WaveResetAt { get; set; }
    public bool WeeklyEnabled { get; set; } = true;
    public double WeeklyRemainingPercent { get; set; } = 100;
    public DateTimeOffset? WeeklyResetAt { get; set; }
    public DateTimeOffset? LastCalibratedAt { get; set; }
    public bool WeeklyAdvanced { get; set; }
    public string WindowLabel => WaveWindowMinutes % 60 == 0 ? $"{WaveWindowMinutes / 60}h" : $"{WaveWindowMinutes}m";
    public void Normalize()
    {
        WaveWindowMinutes = Math.Clamp(WaveWindowMinutes, 1, 1440);
        WaveRemainingPercent = Math.Clamp(WaveRemainingPercent, 0, 100);
        WeeklyRemainingPercent = Math.Clamp(WeeklyRemainingPercent, 0, 100);
    }
}
