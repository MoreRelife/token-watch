using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TokenWatch.Core;
using static TokenWatch.Core.Display;

namespace TokenWatch;

public enum ScheduleTab { Dual, Gpt, Gemini }

internal sealed class ScheduleSection(StackPanel rows, Button dualTab, Button gptTab, Button gemTab,
    UIElement gptColHeader, UIElement gemColHeader, ColumnDefinition colDate, ColumnDefinition colHours,
    ColumnDefinition colGpt, ColumnDefinition colGem, TextBlock replanHint, TextBlock resetHint)
{
    static readonly double[] DualColumns = [196, 122, 0, 68, 68];
    static readonly double[] SingleColumns = [170, 120, 0, 72];

    public ScheduleTab SelectedTab { get; private set; }

    public void Render(WatchView v, ScheduleTab tab)
    {
        SelectedTab = v.IsDual ? tab : ScheduleTab.Gpt;
        bool dual = SelectedTab == ScheduleTab.Dual;
        bool blue = SelectedTab == ScheduleTab.Gemini;
        var columns = dual ? DualColumns : SingleColumns;
        colDate.Width = new GridLength(columns[0]);
        colHours.Width = new GridLength(columns[1]);
        colGpt.Width = new GridLength(columns[3]);
        colGem.Width = dual ? new GridLength(columns[4]) : new GridLength(0);
        var gpt = v.Plan;
        var gem = v.GeminiWeeklyPlan;
        var selected = blue ? gem : gpt;

        void Highlight(Button control, ScheduleTab item)
        {
            bool active = SelectedTab == item;
            control.Background = active ? Brushes.White : Brushes.Transparent;
            control.Foreground = Theme.Paint(active ? "Ink" : "Text");
            control.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
            control.Effect = active ? (System.Windows.Media.Effects.Effect)Application.Current.FindResource("Float") : null;
        }
        Highlight(dualTab, ScheduleTab.Dual);
        Highlight(gptTab, ScheduleTab.Gpt);
        Highlight(gemTab, ScheduleTab.Gemini);

        gptColHeader.Visibility = gemColHeader.Visibility = dual ? Visibility.Visible : Visibility.Collapsed;
        replanHint.Visibility = dual ? Visibility.Collapsed : Visibility.Visible;
        rows.Children.Clear();
        var first = DisplayDays(dual ? gpt : selected);
        var second = DisplayDays(dual ? gem : null);
        var max = first.Concat(second).Select(d => d.Exact).DefaultIfEmpty().Max();

        for (int i = 0; i < Math.Max(first.Length, second.Length); i++)
            AddDay(v, first.ElementAtOrDefault(i), second.ElementAtOrDefault(i), i == 0,
                i == Math.Max(first.Length, second.Length) - 1, max, dual, blue);

        var gptAt = v.Week?.Reset.LocalDateTime;
        var gemAt = gem != null ? v.Gemini.WeeklyResetAt?.LocalDateTime : null;
        if (dual)
        {
            var left = gptAt?.ToString("MM/dd HH:mm") ?? "待同步";
            var right = gemAt?.ToString("MM/dd HH:mm") ?? "待同步";
            resetHint.Text = $"GPT {left}  ·  Gemini {right} · 重置后开启新周期";
            resetHint.ToolTip = "按各自重置时间截断工作窗，共用同一比例尺。破折号表示该侧已超出当前周期或暂时没有排班。";
        }
        else
        {
            var at = blue ? gemAt : gptAt;
            string engine = blue ? "Gemini" : "GPT";
            resetHint.Text = at.HasValue ? $"{engine} {at:MM/dd HH:mm} 重置后开启新周期" : $"等待 {engine} 提供有效的周重置时间";
            resetHint.ToolTip = null;
            replanHint.Text = selected == null ? "收到重置时间后自动排班" :
                (selected.Work.LastEnd is { } end ? $"排班至 {end:MM/dd HH:mm} · 剩 {selected.RemainingEffectiveHours:0.#}h" :
                    "重置前无有效工时");
        }
        if ((v.AfterWork || v.RestDay) && (first.Length > 0 || second.Length > 0))
            resetHint.Text = "今日已收工 · " + resetHint.Text;

        void Reserve(string name, BudgetPlan? plan)
        {
            if (plan?.Unallocated > 0) resetHint.Text += $"\n{name} 无后续工时 · 未分配 {Compact(plan.Unallocated)}";
        }
        if (dual || !blue) Reserve("GPT", gpt);
        if (dual || blue) Reserve("Gemini", gem);
    }

    // Round cumulative amounts to 1 decimal so rows stay clean while still conserving weekly balance.
    sealed record Allocation(WorkDay Day, double Exact);

    static Allocation[] DisplayDays(BudgetPlan? plan)
    {
        if (plan == null) return [];
        var days = new Allocation[plan.DailyAllocations.Count];
        double total = 0;
        double shown = 0;
        for (int i = 0; i < days.Length; i++)
        {
            var day = plan.DailyAllocations[i];
            var exact = i == 0 ? plan.EffectiveTodayRemaining : day.Budget;
            total += exact;
            double cumulative = Math.Round(total, 1, MidpointRounding.AwayFromZero);
            days[i] = new Allocation(day with { Budget = Math.Round(cumulative - shown, 1) }, exact);
            shown = cumulative;
        }
        return days;
    }

    void AddDay(WatchView view, Allocation? primary, Allocation? secondary, bool today, bool last, double max, bool dual, bool blue)
    {
        var first = primary?.Day;
        var second = secondary?.Day;
        var cfg = view.Settings;
        var d = (first ?? second)!;
        var row = new Grid { Height = 36, Margin = new Thickness(10, 0, 10, 0) };
        var columns = dual ? DualColumns : SingleColumns;
        foreach (var size in columns) row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = size > 0 ? new(size) : new(1, GridUnitType.Star)
        });
        void Add(int col, FrameworkElement el) { Grid.SetColumn(el, col); row.Children.Add(el); }

        TextBlock Label(string text, string color, FontWeight weight, double size = 12.5) => new()
        {
            Text = text,
            Foreground = Theme.Paint(color),
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = weight
        };

        var date = new StackPanel { Orientation = Orientation.Horizontal };
        date.Children.Add(Label($"{d.Date:MM/dd}  {Day(d.Date.DayOfWeek)}",
            today ? "Ink" : "InkSoft", today ? FontWeights.SemiBold : FontWeights.Normal, 12.5));

        void Chip(string text, string bg, string fg, string? tooltip = null)
        {
            date.Children.Add(new Border
            {
                Background = Theme.Paint(bg),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 2, 6, 2),
                ToolTip = tooltip,
                Child = Label(text, fg, FontWeights.SemiBold, 10)
            });
        }

        if (today) Chip("今日", "PillBg", "Ink");
        var gptAt = view.Week?.Reset.LocalDateTime;
        var gemAt = view.GeminiWeeklyPlan != null ? view.Gemini.WeeklyResetAt?.LocalDateTime : null;
        bool resetGpt = !blue && d.Date == gptAt?.Date;
        bool resetGem = (blue || dual) && d.Date == gemAt?.Date;
        if (resetGpt && resetGem)
            Chip("双核重置", "Ice", "Blue", $"GPT {gptAt:MM/dd HH:mm} 重置\nGEM {gemAt:MM/dd HH:mm} 重置");
        else if (resetGpt || resetGem)
            Chip(!dual ? "重置" : resetGem ? "GEM 重置" : "GPT 重置",
                dual && resetGem ? "Ice" : "Pale",
                dual && resetGem ? "Blue" : "Sea",
                $"{(resetGem ? gemAt : gptAt):MM/dd HH:mm} 重置");
        Add(0, date);

        var load = cfg.DayWeights[((int)d.Date.DayOfWeek + 6) % 7];
        bool partial = d.Minutes < cfg.WorkEndMinutes - cfg.WorkStartMinutes;
        static string Hours(WorkDay? x) => x == null ? "—" : $"{x.Minutes / 60:0.#}h";
        bool split = dual && (first?.Minutes != second?.Minutes || partial);
        string info = load == 0 ? "休息" : today && view.AfterWork ? "已收工" :
            split ? $"{Hours(first)} / {Hours(second)}" :
            d.Minutes <= 0 ? "无工时" : partial ? $"至 {d.End:HH:mm} · {Hours(d)}" :
            $"{d.Minutes / 60:0.#}h" + (load == 1 ? "" : $" · {load:0.##}×");
        var detail = Label(info, "Muted", FontWeights.Normal, 11.5);
        string Details(WorkDay? x) => x == null ? "—" :
            $"{x.Start:HH:mm}–{x.End:HH:mm} · {x.Minutes:0} 分钟 × {load:0.##} · 预算 {Compact(x.Budget)}";
        row.ToolTip = dual ? $"GPT  {Details(first)}\nGemini  {Details(second)}" : Details(first);
        Add(1, detail);

        var bars = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 22, 0) };
        Add(2, bars);

        void Lane(Allocation? allocation, int column, bool gemini)
        {
            var day = allocation?.Day;
            if (dual && gemini) bars.Children.Add(new Border { Height = 4 });
            var meter = new Meter
            {
                Height = dual ? 4 : 5,
                Value = max > 0 ? (allocation?.Exact ?? 0) / max : 0,
                Fill = Theme.Paint(gemini ? "Gem" : "Gpt"),
                Track = Theme.Paint("Track"),
                Opacity = day == null ? 0 : today ? 1 : .82
            };
            bars.Children.Add(meter);
            // Keep numbers in calm neutral ink so color belongs strictly to the data bars and legend dots.
            var value = Label(day == null ? "—" : Compact(day.Budget),
                day == null ? "Dim" : today ? "Ink" : "InkSoft",
                today ? FontWeights.SemiBold : FontWeights.Medium, 12.5);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            Add(column, value);
        }
        Lane(primary, 3, blue);
        if (dual) Lane(secondary, 4, true);

        rows.Children.Add(new Border
        {
            Background = today ? Theme.Paint("TodayTint") : Brushes.Transparent,
            CornerRadius = today ? new CornerRadius(9) : new CornerRadius(0),
            Margin = today ? new Thickness(0, 1, 0, 3) : new Thickness(0),
            BorderThickness = new Thickness(0, 0, 0, last || today ? 0 : 1),
            BorderBrush = Theme.Paint("Hairline"),
            Child = row
        });
    }
}
