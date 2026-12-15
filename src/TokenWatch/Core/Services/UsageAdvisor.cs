using System;
using System.Linq;

namespace TokenWatch.Core;

public static class UsageAdvisor
{
    static int Share(double gem, double gpt) => gem + gpt <= 0 ? 50 :
        Math.Clamp((int)Math.Round(20 * gem / (gem + gpt), MidpointRounding.AwayFromZero) * 5, 20, 80);

    public static AdvisorRecommendation Recommend(WatchView v)
    {
        var advice = v.IsDual ? RecommendDual(v) : RecommendGpt(v);
        var next = v.NextEvent;
        return next.Length == 0 ? advice : advice with { Reason = advice.Reason + "\n下一次  " + next };
    }

    static AdvisorRecommendation RecommendGpt(WatchView v)
    {
        if (v.Plan is not { } plan)
            return new("等待用量", Tone.Neutral, "在 Codex 中完成一次对话", "登录 Codex 后发送消息，再点击「立即刷新」。", "");
        if (v.ExpiredShort)
            return new("更新中", Tone.Neutral, "正在确认新的短窗额度", "使用 Codex 后会自动更新。", "");
        if (plan.WeeklyRemaining <= 0 || v.Codex.Short?.Used >= 100)
            return new("额度用完", Tone.Red, "请等待额度恢复", "以各窗口实际恢复时间为准。", "");
        if (v.AfterWork || v.RestDay)
            return new(v.RestDay ? "休息日" : "今日已收工", Tone.Teal,
                plan.Unallocated > 0 ? "本周期已无排班" : "余量已分配到后续工作日", "额外用量将从周剩余中扣除。", "");
        if (v.BeforeWork)
            return new("未开工", Tone.Teal, "今日预算已就绪", "开工后按实际用量调整节奏。", "");
        if (v.Codex.Short?.Used >= 80 || plan.Pace == Pace.Fast)
            return new("用量偏快", Tone.Amber, "优先处理重要任务", "短窗余量较低或用量超过当前进度。", "");
        if (plan.IsSurplusRisk)
            return new("预计有富余", Tone.Teal, "可以安排更多任务", "重置前仍有可用额度。", "");
        return new("单核监测", Tone.Teal, plan.Pace == Pace.Plenty ? "今日余量充裕" : "按当前节奏继续即可", "按工作时段和权重分配额度。", "");
    }

    static AdvisorRecommendation RecommendDual(WatchView v)
    {
        var g = v.Gemini;
        if (v.Plan is not { } plan || v.Week is not { } week)
            return new(g.IsConfigured ? "等待同步" : "单核监测", Tone.Neutral,
                v.Codex.Week == null ? "等待 Codex 周额度" : "等待新周期用量",
                "正在自动同步官方用量，离线时尝试读取本机日志和缓存。", g.IsConfigured ? "Gemini 单核" : "等待数据");
        double shortLeft = v.Codex.Short is { } shortRate ? 100 - shortRate.Used : 100;
        if (v.ExpiredShort)
            return new("等待新额度", Tone.Neutral, "GPT 5h 已到回满时间", "等待 Codex 确认最新短窗额度。", "等待同步");
        if (!g.IsConfigured || !(g.WaveEnabled || g.WeeklyEnabled))
            return new("单核监测", Tone.Teal, shortLeft <= 0 || plan.WeeklyRemaining <= 0 ? "GPT 额度已用完" : v.AfterWork || v.RestDay ? "加班可用 GPT" : "今天先用 Codex",
                $"GPT 周剩 {Display.Pct(plan.WeeklyRemaining)}，{week.Reset.LocalDateTime:MM/dd HH:mm} 重置。等待 Agy 同步 Gemini 额度。", "GPT 主导");

        var other = v.GeminiWeeklyPlan;
        double left = plan.WeeklyRemaining, wave = g.WaveEnabled ? g.WaveRemainingPercent : 100;
        double gem = g.WeeklyEnabled ? g.WeeklyRemainingPercent : 100;
        double gptDaily = plan.DailyAvailable, gemDaily = other?.DailyAvailable ?? 0;
        bool stale = v.ExpiredWeek || v.ExpiredWave;
        int? ratio = other != null && !stale ? Share(gemDaily, gptDaily) : null;
        int? TiltToGem(int min) => ratio is int r ? Math.Max(min, r) : null;
        int? TiltToGpt(int max) => ratio is int r ? Math.Min(max, r) : null;
        var gemAt = g.WeeklyResetAt?.LocalDateTime;
        var gptAt = week.Reset.LocalDateTime;
        string daily = $"按剩余工时折算，Gemini 日均 {Display.Compact(gemDaily)}，GPT 日均 {Display.Compact(gptDaily)}。";
        bool gemSprint = other?.IsSurplusRisk == true && wave > 20 && !stale;
        bool gptSprint = plan.IsSurplusRisk && shortLeft > 20;
        if (stale)
            return new("等待新额度", Tone.Neutral, "Gemini 已到重置时间",
                $"正在等待 Agy 确认最新余量。GPT 周剩 {Display.Compact(left)}。", "暂用 GPT");

        bool noGpt = left <= 0 || shortLeft <= 0, noGem = gem <= 0 || wave <= 0;
        if (noGpt && noGem)
            return new("双核暂停", Tone.Red, "双方额度均已用完", "等下一次可用窗口再继续。", "等待回满");
        if (v.RestDay || v.AfterWork || v.BeforeWork)
        {
            bool early = v.BeforeWork && !v.RestDay;
            var forecast = early ? "今日配比预告" : "明日配比预告";
            double Day(BudgetPlan p) => early ? p.EffectiveTodayRemaining : p.Work.Days.ElementAtOrDefault(1)?.Budget ?? 0;
            var nextGpt = Day(plan);
            var nextGem = other == null ? 0 : Day(other);
            int split = noGpt ? 100 : noGem ? 0 : shortLeft <= 20 && wave > 20 ? 75 : wave <= 20 && shortLeft > 20 ? 25 :
                gemSprint && (!gptSprint || g.WeeklyResetAt < week.Reset) ? 75 : gptSprint ? 25 : Share(gemDaily, gptDaily);
            var leader = split > 50 ? "优先用 Gemini" : split < 50 ? "优先用 GPT" : "两边均衡使用";
            var prediction = other == null ? "等待 Gemini 周重置时间" : nextGpt > 0 && nextGem > 0 ? $"Gemini {Share(nextGem, nextGpt)}% / GPT {100 - Share(nextGem, nextGpt)}%" :
                "休息或跨周期，待新排班";
            var status = v.RestDay ? "休息日" : early ? "未开工" : "已收工";
            return new(status + " · " + forecast, split > 50 ? Tone.Blue : Tone.Teal, (early ? "提前开工" : "加班") + leader,
                $"{forecast}  {prediction}。", "此刻", other == null ? null : split)
            { Forecast = prediction };
        }
        if (noGpt || noGem)
            return new("单核可用", noGpt ? Tone.Blue : Tone.Teal, noGpt ? "主用 Gemini" : "主用 GPT",
                (noGpt ? "GPT" : "Gemini") + " 当前窗口已用完。", "等待回满", noGpt ? 100 : 0);
        if (shortLeft <= 20 && wave > 20 && gem >= 15)
            return new("主用 Gemini · 等 GPT 回满", Tone.Blue, "先把任务交给 Gemini",
                $"GPT 5h 仅剩 {Display.Compact(shortLeft)}，{v.Codex.Short!.Reset.LocalDateTime:HH:mm} 回满。", "Gemini 主导", TiltToGem(75));
        if (shortLeft <= 20 && wave <= 20)
            return new("双核余量较低", Tone.Red, "两侧短窗都吃紧",
                $"GPT 5h 余 {Display.Compact(shortLeft)}，Gemini 余 {Display.Compact(wave)}。", "按需使用", Share(wave, shortLeft));

        // When both qualify, compare the actual instants, not their rounded workday counts.
        if (gemSprint && (!gptSprint || g.WeeklyResetAt < week.Reset))
            return new("冲刺 Gemini · 防浪费", Tone.Blue, "重度推理和调研优先给 Gemini",
                $"Gemini 周剩 {Display.Compact(gem)}，{gemAt:MM/dd HH:mm} 重置，长文档也可以先交给它。", "Gemini 主导", TiltToGem(75));
        if (gptSprint)
            return new("冲刺 GPT · 防浪费", Tone.Amber, "开发、排查和审查交给 GPT",
                $"GPT 周剩 {Display.Compact(left)}，{gptAt:MM/dd HH:mm} 重置，仅余 {plan.RemainingEffectiveHours:0.#} 小时可用工时。", "GPT 主导", TiltToGpt(25));
        bool tightGpt = shortLeft <= 20 || left <= 10 || plan.TodayRemaining <= 1.5;
        bool tightGem = wave <= 20 || gem < 15 || other?.TodayRemaining <= 1.5;
        if (tightGpt && tightGem && (left < 25 || other?.TodayRemaining <= 1.5 && wave > 20))
            return new("双核余量较低", Tone.Red, "先处理最重要的任务",
                $"GPT 周剩 {Display.Compact(left)}，Gemini 波次剩 {Display.Compact(wave)}、周剩 {Display.Compact(gem)}。降低推理强度，减少重试。",
                "按需单核", wave <= 20 && left > 0 ? TiltToGpt(40) : ratio);
        if ((wave <= 20 || gem < 10 || other?.TodayRemaining <= 1.5) && left > 0)
        {
            var reason = wave <= 20 ? $"Gemini {g.WindowLabel} 剩 {Display.Compact(wave)}" +
                (g.WaveResetAt is { } r ? $"，{r.LocalDateTime:HH:mm} 回满（还需 {Display.Countdown(r, v.Now)}）" : "，恢复时间待同步") :
                gem < 10 ? $"Gemini 周余量仅 {Display.Compact(gem)}" :
                $"Gemini 今日仅剩 {Display.Pct(other!.TodayRemaining)}";
            return new(wave <= 20 ? "主用 GPT · 等 Gemini 回满" : "主用 GPT · 省用 Gemini", Tone.Teal, "优先使用 GPT",
                $"{reason}。GPT 周剩 {Display.Compact(left)}。", "GPT 主导", TiltToGpt(25));
        }
        if (plan.TodayRemaining <= 1.5 && wave >= 40 && gem >= 20)
            return new("主用 Gemini · 省用 GPT", Tone.Blue, "文档、策划和原型先用 Gemini",
                $"GPT 今日仅剩 {Display.Pct(plan.TodayRemaining)}。Gemini 周剩 {Display.Compact(gem)}" +
                (gemAt.HasValue ? $"，{gemAt:MM/dd HH:mm} 重置。" : "，周重置时间待同步。"), "Gemini 主导", TiltToGem(65));
        if (other == null)
            return new("双核监测", Tone.Neutral, "等待 Gemini 周重置时间",
                $"GPT 周剩 {Display.Compact(left)}，{gptAt:MM/dd HH:mm} 重置。收到另一侧的重置时间后再分配。", "按需使用");
        // React to today's relative burn before either side hits the low-balance threshold.
        double Capacity(BudgetPlan p) => p.TodayBudget > 0 ? p.EffectiveTodayRemaining / p.TodayBudget : 0;
        double gap = Capacity(other) - Capacity(plan);
        if (Math.Abs(gap) >= .3 && (plan.Pace == Pace.Fast || other.Pace == Pace.Fast))
        {
            int share = Share(other.EffectiveTodayRemaining, plan.EffectiveTodayRemaining);
            if (share != 50)
                return new("按今日余量调整", share > 50 ? Tone.Blue : Tone.Teal, share > 50 ? "此刻优先用 Gemini" : "此刻优先用 GPT",
                    $"今日可用 Gemini {Display.Compact(other.EffectiveTodayRemaining)}，GPT {Display.Compact(plan.EffectiveTodayRemaining)}。",
                    share > 50 ? "Gemini 主导" : "GPT 主导", share);
        }
        if (Math.Abs(gemDaily - gptDaily) >= 3)
        {
            bool moreGem = gemDaily > gptDaily;
            return new(moreGem ? "优先多用 Gemini" : "优先多用 GPT", moreGem ? Tone.Blue : Tone.Teal,
                moreGem ? "长文档和调研优先给 Gemini" : "开发和审查优先给 GPT",
                daily + $"重置时间为 {gemAt:MM/dd HH:mm} 和 {gptAt:MM/dd HH:mm}。",
                moreGem ? "Gemini 主导" : "GPT 主导", moreGem ? TiltToGem(55) : TiltToGpt(45));
        }
        return new("双核并行 · 全速推进", Tone.Teal, "开发用 GPT，调研用 Gemini",
            daily + $"两边分别于 {gemAt:MM/dd HH:mm}、{gptAt:MM/dd HH:mm} 重置。", "双核并行", 50);
    }
}
