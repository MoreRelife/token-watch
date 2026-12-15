using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using static TokenWatch.Core.CodexAppServerReader;

namespace TokenWatch.Core;

public static class WorkdayWeightLearner
{
    public static UsageDay[]? Decode(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return Parse(Field(root, "result").ValueKind == JsonValueKind.Object ? root.GetProperty("result") : root);
        }
        catch (JsonException) { return null; }
    }

    internal static UsageDay[]? Parse(JsonElement root)
    {
        if (Field(root, "dailyUsageBuckets") is not { ValueKind: JsonValueKind.Array } buckets) return null;
        var days = new Dictionary<DateOnly, long>();
        foreach (var item in buckets.EnumerateArray())
            if (Field(item, "startDate") is { ValueKind: JsonValueKind.String } date &&
                DateOnly.TryParseExact(date.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) &&
                Field(item, "tokens") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var tokens) && tokens >= 0)
                days[day] = tokens;
        return days.Select(d => new UsageDay(d.Key, d.Value)).OrderByDescending(d => d.Date).Take(29).ToArray();
    }

    public static WeightSuggestion? Suggest(IEnumerable<UsageDay>? buckets, DateOnly today)
    {
        // Use complete days only. Missing weekdays stay neutral; explicit zero usage counts as rest.
        var days = (buckets ?? []).Where(d => d != null && d.Tokens >= 0 && d.Date < today && d.Date >= today.AddDays(-28))
            .DistinctBy(d => d.Date).ToArray();
        if (days.Length < 7) return null;
        var means = days.GroupBy(d => ((int)d.Date.DayOfWeek + 6) % 7).ToDictionary(g => g.Key, g => g.Average(d => (double)d.Tokens));
        double normal = means.Where(p => p.Key < 5).Select(p => p.Value).DefaultIfEmpty().Average();
        if (normal <= 0) normal = means.Values.Average();
        if (normal <= 0) return null;
        return new(Enumerable.Range(0, 7).Select(i => Math.Round(Math.Clamp(means.GetValueOrDefault(i, normal) / normal, 0, 1.5), 1,
            MidpointRounding.AwayFromZero)).ToArray(), days.Length);
    }
}
