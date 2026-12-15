using System;
using System.Linq;

namespace TokenWatch.Core;

public enum Tone { Teal, Blue, Amber, Red, Neutral }
public record AdvisorRecommendation(string Badge, Tone Tone, string Title, string Reason, string Formation, int? GeminiShare = null)
{
    public string? Forecast { get; init; }
    public int? GptShare => 100 - GeminiShare;
    public string Ratio => GeminiShare.HasValue ? $"GEM {GeminiShare}%  /  GPT {GptShare}%" : "";
}
public record WatchView(DateTimeOffset Now, AppSettings Settings, CodexSnapshot Codex,
    GeminiQuotaState Gemini, int? Active, DateTimeOffset? Synced, GeminiBaseline? GeminiStart = null,
    AgyStatus SyncStatus = AgyStatus.Pending, string? SyncNote = null, bool AgyInstalled = false)
{
    public bool IsDual { get; } = Settings.UseDual(Gemini.IsConfigured, AgyInstalled);
    public string Title => IsDual ? "双核用量 · Codex × Gemini" : "Codex 用量助手";
    public Rate? Week => Codex.Week is { } week && week.Reset > Now ? week : null;
    public BudgetPlan? Plan { get; } = Codex.Week is { } w && w.Reset > Now ?
        BudgetPlanner.Plan(Settings, Now.LocalDateTime, w.Reset.LocalDateTime, Codex.Sample?.LocalDateTime.Date < Now.LocalDateTime.Date ? w.Used : Codex.StartUsed, w.Used) : null;
    public bool ExpiredWave => Gemini.WaveEnabled && Gemini.WaveResetAt <= Now;
    public bool ExpiredWeek => Gemini.WeeklyEnabled && Gemini.WeeklyResetAt <= Now;
    public BudgetPlan? GeminiWeeklyPlan { get; } = Settings.UseDual(Gemini.IsConfigured, AgyInstalled) ? PlanGemini(Now, Settings, Gemini, GeminiStart) : null;
    static BudgetPlan? PlanGemini(DateTimeOffset now, AppSettings settings, GeminiQuotaState gem, GeminiBaseline? start)
    {
        if (!gem.IsConfigured || !gem.WeeklyEnabled || gem.WeeklyResetAt is not { } reset ||
            reset <= now || (reset - now).TotalDays > 8) return null;
        var current = 100 - gem.WeeklyRemainingPercent;
        bool match = start != null && start.LocalDate == DateOnly.FromDateTime(now.LocalDateTime) &&
                     start.WeeklyResetAtUnixMinute == reset.ToUnixTimeSeconds() / 60;
        return BudgetPlanner.Plan(settings, now.LocalDateTime, reset.LocalDateTime,
            match ? start!.DayStartUsedPercent : current, current);
    }

    public bool ExpiredShort => Codex.Short?.Reset <= Now;
    public bool RestDay => Settings.DayWeights[((int)Now.LocalDateTime.DayOfWeek + 6) % 7] <= 0;
    public bool AfterWork => Now.LocalDateTime.TimeOfDay.TotalMinutes >= Settings.WorkEndMinutes;
    public bool BeforeWork => Now.LocalDateTime.TimeOfDay.TotalMinutes < Settings.WorkStartMinutes;
    public string NextEvent
    {
        get
        {
            var events = new (DateTimeOffset? At, string Label)[] {
                (Week?.Reset,"GPT 周重置"), (Codex.Short?.Reset,"GPT 5h 回满"),
                (IsDual && Gemini.IsConfigured && Gemini.WeeklyEnabled ? Gemini.WeeklyResetAt : null,"Gemini 周重置"),
                (IsDual && Gemini.IsConfigured && Gemini.WaveEnabled ? Gemini.WaveResetAt : null,$"Gemini {Gemini.WindowLabel} 回满") };
            var next = events.Where(e => e.At > Now).OrderBy(e => e.At).FirstOrDefault();
            return next.At is { } at ? $"{next.Label}  {at.LocalDateTime:MM/dd HH:mm} · {Display.FriendlyCountdown(at, Now)}" : "";
        }
    }

    public AdvisorRecommendation Advice => UsageAdvisor.Recommend(this);
}

public static class Display
{
    public static string Day(DayOfWeek day) => "周" + "日一二三四五六"[(int)day];
    public static string Stamp(DateTimeOffset reset) => $"{reset.LocalDateTime:MM/dd} {Day(reset.LocalDateTime.DayOfWeek)} {reset.LocalDateTime:HH:mm}";
    public static string Time(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
    public static string Pct(double value) => $"{value:0.##}%";
    public static string Compact(double value) => $"{value:0.#}%";
    public static string Whole(double value) => $"{Math.Round(value):0}%";
    public static string Tokens(long count) => count >= 1_000_000_000 ? $"{count / 1e9:0.##}B"
        : count >= 1_000_000 ? $"{count / 1e6:0.#}M"
        : count >= 1_000 ? $"{count / 1e3:0.#}K"
        : count.ToString("N0");
    public static string PlanLabel(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        null or "" => "",
        "prolite" or "pro_lite" or "pro-lite" => "ProLite",
        "plus" => "Plus",
        "pro" => "Pro",
        "team" => "Team",
        "business" => "Business",
        "enterprise" => "Enterprise",
        "free" => "Free",
        "edu" => "Edu",
        _ => raw.Trim()
    };
    public static string Countdown(DateTimeOffset? end, DateTimeOffset now)
    {
        if (end == null) return "";
        var min = Math.Max(0, (int)Math.Ceiling((end.Value - now).TotalMinutes));
        return min < 60 ? $"{min}m" : $"{min / 60}h{min % 60:00}m";
    }
    public static string FriendlyCountdown(DateTimeOffset? end, DateTimeOffset now)
    {
        if (end == null) return "";
        var min = Math.Max(0, (int)Math.Ceiling((end.Value - now).TotalMinutes));
        if (min < 60) return $"{min}m";
        int hours = min / 60;
        if (hours < 24) return $"{hours}h{min % 60:00}m";
        int days = hours / 24;
        int remHours = hours % 24;
        return remHours > 0 ? $"{days}天 {remHours}h" : $"{days}天";
    }
}
