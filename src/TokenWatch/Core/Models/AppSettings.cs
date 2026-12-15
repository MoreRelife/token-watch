using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TokenWatch.Core;

[JsonConverter(typeof(JsonStringEnumConverter<DisplayMode>))]
public enum DisplayMode { Auto, GptOnly, Dual }

public enum SaturdayMode { Full, Half, Off, Custom }
public enum Pace { Fast, Normal, Plenty }

public sealed class AppSettings
{
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public DisplayMode DisplayMode { get; set; } = DisplayMode.Auto;
    public string? GeminiTier { get; set; }

    public bool UseDual(bool configured, bool installed) => DisplayMode switch
    {
        DisplayMode.GptOnly => false,
        DisplayMode.Dual => true,
        _ => configured || installed
    };

    public int WorkStartMinutes { get; set; } = 600;
    public int WorkEndMinutes { get; set; } = 1200;
    public double[] DayWeights { get; set; } = [1, 1, 1, 1, 1, .5, 0];
    public double SurplusAlertThresholdPercent { get; set; } = 5;
    public int SurplusAlertBeforeWorkEndMinutes { get; set; } = 150;

    [JsonIgnore]
    public SaturdayMode SaturdayOverrideMode
    {
        get => DayWeights[5] switch { 1 => SaturdayMode.Full, .5 => SaturdayMode.Half, 0 => SaturdayMode.Off, _ => SaturdayMode.Custom };
        set => DayWeights[5] = value switch { SaturdayMode.Full => 1, SaturdayMode.Half => .5, SaturdayMode.Off => 0, _ => DayWeights[5] };
    }

    public void Normalize()
    {
        if (!Enum.IsDefined(DisplayMode)) DisplayMode = DisplayMode.Auto;
        GeminiTier = string.IsNullOrWhiteSpace(GeminiTier) ? null : GeminiTier.Trim();
        if (GeminiTier?.Length > 20) GeminiTier = GeminiTier[..20];
        if (WorkStartMinutes < 0 || WorkEndMinutes >= 1440 || WorkEndMinutes <= WorkStartMinutes)
            (WorkStartMinutes, WorkEndMinutes) = (600, 1200);
        if (DayWeights is not { Length: 7 }) DayWeights = new AppSettings().DayWeights;
        for (int i = 0; i < 7; i++) DayWeights[i] = Math.Clamp(DayWeights[i], 0, 1.5);
        SurplusAlertThresholdPercent = Math.Clamp(SurplusAlertThresholdPercent, 0, 100);
        SurplusAlertBeforeWorkEndMinutes = Math.Clamp(SurplusAlertBeforeWorkEndMinutes, 0, 1440);
    }
}

public record WorkDay(DateTime Date, DateTime Start, DateTime End, double Minutes, double Weight, double Budget = 0);
public record WorkSchedule(List<WorkDay> Days, double HoursLeft, double WeightedDaysLeft, DateTime? LastEnd);
public record BudgetPlan(WorkSchedule Work, double WeeklyRemaining, double TodayUsed, double TodayRemaining,
    double IdealUsed, Pace Pace, bool AlertDue, double ProjectedSurplus)
{
    public double EffectiveTodayRemaining { get; init; }
    public double Unallocated { get; init; }
    public double TodayBudget => Work.Days[0].Budget;
    public IReadOnlyList<WorkDay> DailyAllocations => Work.Days;
    public double RemainingEffectiveHours => Work.HoursLeft;
    public bool IsSurplusRisk => AlertDue || (RemainingEffectiveHours <= 12 && WeeklyRemaining >= 12);
    public double DailyAvailable => WeeklyRemaining / Math.Max(1, Work.WeightedDaysLeft);
}
