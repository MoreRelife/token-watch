using System;
using System.IO;
using System.Linq;

namespace TokenWatch.Core;

public static class GeminiTracker
{
    public static (bool Wave, bool Week) Tick(GeminiQuotaState state, DateTimeOffset now)
    {
        // Keep the official snapshot intact during outages. Only manual estimates roll forward locally.
        if (!state.IsConfigured || state.Source == GeminiSourceMode.AutoAgy) return default;
        bool wave = state.WaveEnabled && state.WaveResetAt <= now;
        bool week = state.WeeklyEnabled && state.WeeklyResetAt <= now;
        if (wave)
        {
            state.WaveResetAt = null;
            state.WaveRemainingPercent = 100;
        }
        if (week)
        {
            var old = state.WeeklyResetAt!.Value;
            state.WeeklyResetAt = old.AddDays(7 * (Math.Floor((now - old).TotalDays / 7) + 1));
            state.WeeklyRemainingPercent = 100;
            state.WeeklyAdvanced = true;
        }
        return (wave, week);
    }

    public static DateTimeOffset Next(DateTimeOffset now, int minutes, DayOfWeek? day = null)
    {
        var time = now.LocalDateTime.Date.AddMinutes(minutes);
        if (day.HasValue) time = time.AddDays(((int)day - (int)time.DayOfWeek + 7) % 7);
        if (time <= now.LocalDateTime) time = time.AddDays(day.HasValue ? 7 : 1);
        return new DateTimeOffset(time);
    }

    public static int? ActiveToday(DateTime today)
    {
        try
        {
            var dir = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".gemini", "antigravity", "brain"));
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            return dir.EnumerateDirectories("*", new EnumerationOptions
            {
                RecurseSubdirectories = false,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = true
            })
                .Count(d => d.LastWriteTime.Date == today.Date);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
