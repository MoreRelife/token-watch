using System;
using System.Collections.Generic;

namespace TokenWatch.Core;

public static class AlertCoordinator
{
    public static List<string> Check(this AlertState state, WatchView view, WindowTimes? previous)
    {
        var messages = new List<string>();
        state.Sent ??= new();
        bool Once(string key, DateTimeOffset reset)
        {
            var minute = reset.ToUnixTimeSeconds() / 60;
            if (state.Sent.TryGetValue(key, out var prior) && prior == minute) return false;
            state.Sent[key] = minute;
            return true;
        }
        if (previous != null)
        {
            void Cross(string name, DateTimeOffset? at)
            {
                if (at is { } time && time > previous.At && time <= view.Now && Once(name, time))
                    messages.Add($"{name}时间已到，正在核对额度");
            }
            Cross("GPT 周重置", previous.Gpt);
            Cross("GPT 5h 回满", previous.Short);
            if (view.IsDual) Cross("Gemini 周重置", previous.Gem);
            if (view.IsDual) Cross("Gemini 5h 回满", previous.Wave);
        }
        void Sprint(string label, BudgetPlan? plan, DateTimeOffset? reset, bool blocked)
        {
            if (plan == null || reset == null || blocked || view.BeforeWork || view.RestDay || view.AfterWork) return;
            if (plan.AlertDue && !(label == "GPT" && state.LastSurplusReset?.ToUnixTimeSeconds() / 60 == reset.Value.ToUnixTimeSeconds() / 60))
            {
                if (Once(label + "余量", reset.Value))
                    messages.Add($"{label} 预计收工余 {Display.Pct(plan.ProjectedSurplus)}，{Display.Stamp(reset.Value)} 重置");
                state.Sent[label + "冲刺"] = reset.Value.ToUnixTimeSeconds() / 60;
            }
            else if (plan.IsSurplusRisk && !plan.AlertDue && Once(label + "冲刺", reset.Value))
                messages.Add($"{label} 冲刺防浪费 · 周余 {Display.Compact(plan.WeeklyRemaining)}，{Display.Stamp(reset.Value)} 重置");
        }
        Sprint("GPT", view.Plan, view.Week?.Reset, view.ExpiredShort || view.Codex.Short?.Used >= 100 ||
            view.Codex.Status is CodexStatus.Pending or CodexStatus.Cached);
        if (view.IsDual) Sprint("Gemini", view.GeminiWeeklyPlan, view.Gemini.WeeklyResetAt,
            view.ExpiredWave || view.Gemini.WaveEnabled && view.Gemini.WaveRemainingPercent <= 0 ||
            view.Gemini.Source == GeminiSourceMode.AutoAgy && view.SyncStatus != AgyStatus.Online);
        return messages;
    }
}
