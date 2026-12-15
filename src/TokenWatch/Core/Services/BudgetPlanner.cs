using System;
using System.Collections.Generic;
using System.Linq;

namespace TokenWatch.Core;

public static class BudgetPlanner
{
    // Both endpoints are local wall-clock times. A half-load day still has a full working window.
    public static WorkSchedule Schedule(AppSettings settings, DateTime now, DateTime reset)
    {
        // Quantize only the schedule. The original instant still identifies and expires the cycle.
        reset = reset.AddTicks(-(reset.Ticks % TimeSpan.TicksPerMinute));
        var days = new List<WorkDay>();
        double left = 0, weighted = 0;
        DateTime? last = null;
        int full = settings.WorkEndMinutes - settings.WorkStartMinutes;
        var finalDate = reset.Date < now.Date ? now.Date : reset.Date;
        for (var date = now.Date; date <= finalDate; date = date.AddDays(1))
        {
            var start = date.AddMinutes(settings.WorkStartMinutes);
            var end = date.AddMinutes(settings.WorkEndMinutes);
            if (end > reset) end = reset;
            if (end < start) end = start;
            var minutes = (end - start).TotalMinutes;
            var load = settings.DayWeights[((int)date.DayOfWeek + 6) % 7];
            var weight = load * Math.Clamp(minutes / full, 0, 1);
            days.Add(new(date, start, end, minutes, weight));
            if (weight <= 0) continue;
            last = end;
            var remaining = Math.Max(0, (end - (start > now ? start : now)).TotalMinutes);
            left += remaining;
            weighted += load * remaining / full;
        }
        return new(days, left / 60, weighted, last);
    }

    public static BudgetPlan Plan(AppSettings settings, DateTime now, DateTime reset,
                                  double startUsed, double currentUsed)
    {
        var work = Schedule(settings, now, reset);
        var sum = work.Days.Sum(day => day.Weight);
        var pool = Math.Max(0, 100 - startUsed);
        var used = Math.Max(0, currentUsed - startUsed);
        var today = work.Days[0];
        today = today with { Budget = sum > 0 ? pool * today.Weight / sum : pool };
        work.Days[0] = today;
        var remaining = Math.Max(0, 100 - currentUsed);
        var available = Math.Min(remaining, Math.Max(0, today.Budget - used));
        var effective = now >= today.End || today.Weight <= 0 ? 0 : available;
        var future = Math.Max(0, remaining - effective);
        var weightLeft = work.Days.Skip(1).Sum(day => day.Weight);
        // The last eligible workday receives the exact residual.
        int last = work.Days.FindLastIndex(day => day.Weight > 0);
        for (int i = 1; i <= last; i++)
        {
            var day = work.Days[i];
            if (day.Weight <= 0) continue;
            double budget = i == last ? future : Math.Min(future, future * day.Weight / weightLeft);
            work.Days[i] = day with { Budget = budget };
            future -= budget;
            weightLeft -= day.Weight;
        }
        double elapsed = today.Minutes > 0 ? Math.Clamp((now - today.Start).TotalMinutes / today.Minutes, 0, 1) : 0;
        double ideal = today.Budget * elapsed;
        double tolerance = Math.Max(.5, today.Budget * .1);
        var pace = used > ideal + tolerance ? Pace.Fast : used < ideal - tolerance ? Pace.Plenty : Pace.Normal;
        var minutes = Math.Max(0, (now - today.Start).TotalMinutes);
        // Forecast the final balance using today's measured pace.
        var forecast = Math.Max(0, remaining - (minutes > 0 ? used * work.HoursLeft * 60 / minutes : 0));
        bool due = work.LastEnd == today.End && now >= today.Start && now < today.End &&
                   (today.End - now).TotalMinutes <= settings.SurplusAlertBeforeWorkEndMinutes &&
                   forecast >= settings.SurplusAlertThresholdPercent && remaining > 0;
        return new(work, remaining, used, available, ideal, pace, due, forecast)
        { EffectiveTodayRemaining = effective, Unallocated = future };
    }
}
