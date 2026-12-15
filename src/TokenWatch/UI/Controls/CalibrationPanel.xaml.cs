using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using TokenWatch.Core;

namespace TokenWatch;

public partial class CalibrationPanel : UserControl
{
    public event Action<GeminiQuotaState>? Saved;
    public event Action? Canceled;
    bool opened;
    DateTimeOffset? unchangedWave;
    public CalibrationPanel()
    {
        InitializeComponent();
        WeekDay.ItemsSource = Enum.GetValues<DayOfWeek>().Select(Display.Day).ToList();
        WeekTime.TextChanged += (_, _) => UpdateDates();
        WeekDay.SelectionChanged += (_, _) => UpdateDates();
        WaveTime.TextChanged += (_, _) => { unchangedWave = null; UpdateDates(); };
        Wave.ValueChanged += (_, _) =>
        {
            if (opened && Wave.Value < 100 && string.IsNullOrWhiteSpace(WaveTime.Text) &&
                int.TryParse(WindowMinutes.Text, out int m) && m is >= 1 and <= 1440) SetWave(DateTimeOffset.Now.AddMinutes(m));
        };
    }

    public void Open(GeminiQuotaState g, Action reveal)
    {
        opened = false;
        Error.Text = "";
        WaveEnabled.IsChecked = g.WaveEnabled;
        WeeklyEnabled.IsChecked = g.WeeklyEnabled;
        WindowMinutes.Text = g.WaveWindowMinutes.ToString();
        Wave.Value = g.WaveRemainingPercent;
        Week.Value = g.WeeklyRemainingPercent;
        SetWave(g.WaveResetAt);
        var week = (g.WeeklyResetAt ?? DateTimeOffset.Now.AddDays(7)).LocalDateTime;
        WeekDay.SelectedIndex = (int)week.DayOfWeek;
        WeekTime.Text = week.ToString("HH:mm", CultureInfo.InvariantCulture);
        UpdateDates();
        opened = true;
        Visibility = Visibility.Visible;
        var slide = new DoubleAnimation(0, 405, TimeSpan.FromMilliseconds(185))
        { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        slide.Completed += (_, _) => { if (Visibility == Visibility.Visible) reveal(); };
        BeginAnimation(MaxHeightProperty, slide);
    }

    static int? Minutes(string text) => TimeOnly.TryParseExact(text.Trim(), "HH:mm", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var t) ? t.Hour * 60 + t.Minute : null;
    void SetWave(DateTimeOffset? target)
    {
        WaveTime.Text = target?.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        unchangedWave = target;
        UpdateDates();
    }

    void UpdateDates()
    {
        var now = DateTimeOffset.Now;
        WaveDay.Text = Minutes(WaveTime.Text) is int m ?
            ((unchangedWave ?? GeminiTracker.Next(now, m)).LocalDateTime.Date == now.LocalDateTime.Date ? "今天" : "明天") : "HH:mm";
        WeekDate.Text = Minutes(WeekTime.Text) is int w && WeekDay.SelectedIndex >= 0 ?
            GeminiTracker.Next(now, w, (DayOfWeek)WeekDay.SelectedIndex).LocalDateTime.ToString("MM/dd HH:mm") : "HH:mm";
    }

    void Preset(object sender, RoutedEventArgs e)
    {
        Wave.Value = int.Parse((string)((Button)sender).Tag);
        if (Wave.Value == 100) SetWave(null);
    }

    void Delay(object sender, RoutedEventArgs e) => SetWave(DateTimeOffset.Now.AddMinutes(int.Parse((string)((Button)sender).Tag)));
    void Cancel(object sender, RoutedEventArgs e) => Canceled?.Invoke();
    void Done(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.Now;
        var m = Minutes(WaveTime.Text);
        var w = Minutes(WeekTime.Text);
        if (!int.TryParse(WindowMinutes.Text, out var window) || window is < 1 or > 1440)
        { Error.Text = "波次窗口请输入 1–1440 分钟"; return; }
        if (WaveEnabled.IsChecked == true && !m.HasValue && (Wave.Value < 100 || WaveTime.Text.Length > 0) ||
            WeeklyEnabled.IsChecked == true && (w == null || WeekDay.SelectedIndex < 0))
        { Error.Text = "请按 HH:mm 填写恢复和重置时间"; return; }
        Saved?.Invoke(new()
        {
            IsConfigured = true,
            LastCalibratedAt = now,
            WaveEnabled = WaveEnabled.IsChecked == true,
            WeeklyEnabled = WeeklyEnabled.IsChecked == true,
            WaveWindowMinutes = window,
            WaveRemainingPercent = Wave.Value,
            WeeklyRemainingPercent = Week.Value,
            WaveResetAt = unchangedWave ?? (m.HasValue ? GeminiTracker.Next(now, m.Value) : null),
            WeeklyResetAt = w.HasValue ? GeminiTracker.Next(now, w.Value, (DayOfWeek)WeekDay.SelectedIndex) : null
        });
    }
}
