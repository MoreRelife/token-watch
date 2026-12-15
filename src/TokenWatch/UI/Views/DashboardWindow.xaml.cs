using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TokenWatch.Core;
using static TokenWatch.Core.Display;

namespace TokenWatch;

public partial class DashboardWindow : Window
{
    public event Action? ToggleRequested, SettingsRequested, RefreshRequested, TestRequested;
    public event Action<SaturdayMode>? SaturdayRequested;
    public event Action<GeminiQuotaState>? Calibrated;
    WatchView? view;
    readonly ScheduleSection schedule;
    public ScheduleTab SelectedTab => schedule.SelectedTab;

    public void ShowTab(ScheduleTab tab)
    {
        if (view == null) return;
        schedule.Render(view, tab);
        FitContent();
    }

    void SelectTab(object sender, RoutedEventArgs e) =>
        ShowTab(sender == GptTab ? ScheduleTab.Gpt : sender == GemTab ? ScheduleTab.Gemini : ScheduleTab.Dual);

    public bool Exiting;
    string syncPill = "● 同步中";

    public DashboardWindow()
    {
        InitializeComponent();
        schedule = new ScheduleSection(Rows, DualTab, GptTab, GemTab, GptColHeader, GemColHeader, ColDate, ColHours, ColGpt, ColGem, ReplanHint, ResetHint);
        SourceInitialized += (_, _) => FitContent();
        Scroll.Smooth();
        Calibration.Saved += g => { Calibrated?.Invoke(g); CloseCalibration(); };
        Calibration.Canceled += CloseCalibration;
    }

    void FitContent()
    {
        if (view == null) return;
        if (Calibration.Visibility == Visibility.Visible) return;
        void InvalidateUp(FrameworkElement? start)
        {
            for (FrameworkElement? element = start; element != null; element = element.Parent as FrameworkElement)
            {
                element.InvalidateMeasure();
                if (element == Body) break;
            }
        }
        InvalidateUp(GptDaily);
        InvalidateUp(GptMetrics);
        InvalidateUp(GemStats);
        InvalidateUp(Rows);
        var edge = Frame.BorderThickness;
        Body.Measure(new Size(Width - edge.Left - edge.Right, double.PositiveInfinity));
        var area = SystemParameters.WorkArea;
        double contentHeight = Math.Ceiling(edge.Top + HeaderRow.Height.Value + Body.DesiredSize.Height + edge.Bottom);
        Height = Math.Min(contentHeight, Math.Max(1, area.Height - 40));
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        if (Top >= area.Top && Top < area.Bottom) Top = Math.Min(Top, area.Bottom - Height);
        if (Left >= area.Left && Left < area.Right) Left = Math.Min(Left, area.Right - Width);
    }

    void Minimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void ClosingPanel(object? sender, CancelEventArgs e)
    {
        if (Exiting) return;
        e.Cancel = true;
        Hide();
    }

    void HeaderDown(object s, MouseButtonEventArgs e) => this.DragHeader(e);
    void TogglePin(object s, RoutedEventArgs e) => ToggleRequested?.Invoke();
    void Settings(object s, RoutedEventArgs e) => SettingsRequested?.Invoke();
    void ToTray(object s, RoutedEventArgs e) => Hide();
    void RefreshNow(object s, RoutedEventArgs e) => RefreshRequested?.Invoke();
    internal void TriggerTestAlert() => TestRequested?.Invoke();

    void Calibrate(object s, RoutedEventArgs e)
    {
        if (Calibration.Visibility == Visibility.Visible) CloseCalibration();
        else OpenCalibration();
    }

    public void OpenCalibration()
    {
        if (view?.IsDual != true || Calibration.Visibility == Visibility.Visible) return;
        GemSource.Text = "收起微调";
        GemSyncDot.Visibility = Visibility.Collapsed;
        Calibration.Open(view.Gemini, () => Calibration.BringIntoView());
    }

    void CloseCalibration()
    {
        GemSource.Text = syncPill;
        GemSyncDot.Visibility = Theme.Show(syncPill is "自动同步" or "更新中" or "同步中");
        Calibration.Visibility = Visibility.Collapsed;
        Scroll.ScrollToTop();
        FitContent();
    }

    void OpenSaturday(object s, RoutedEventArgs e) => SaturdayMenu.IsOpen = true;

    void ChangeSaturday(object s, RoutedEventArgs e)
    {
        SaturdayMenu.IsOpen = false;
        SaturdayRequested?.Invoke(Enum.Parse<SaturdayMode>((string)((Button)s).Tag));
    }

    public void SetBusy(bool busy)
    {
        Refresh.IsEnabled = !busy;
        Refresh.ToolTip = busy ? "同步中…" : "立即刷新";
    }

    public void Render(WatchView v, bool pinned)
    {
        bool dual = v.IsDual;
        Width = dual ? 840 : 640;
        if (!dual && Calibration.Visibility == Visibility.Visible) CloseCalibration();
        schedule.Render(v, view?.IsDual == dual ? SelectedTab : ScheduleTab.Dual);
        view = v;
        Title = v.Title;
        Product.Text = dual ? "双核用量" : "Codex 用量助手";
        GemCard.Visibility = Tabs.Visibility = Theme.Show(dual);
        GemColumn.Width = dual ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        MetricsColumn.Width = dual ? new GridLength(0) : new GridLength(1.05, GridUnitType.Star);
        GptCard.Margin = new Thickness(0, 0, dual ? 7 : 0, 0);
        GptDial.Width = GptDial.Height = dual ? 108 : 114;
        SideMetrics.Visibility = Theme.Show(!dual);
        InlineMetrics.Visibility = Theme.Show(dual);
        if (dual && SideMetrics.Child != null)
        {
            SideMetrics.Child = null;
            InlineMetrics.Content = GptMetrics;
        }
        else if (!dual && InlineMetrics.Content != null)
        {
            InlineMetrics.Content = null;
            SideMetrics.Child = GptMetrics;
        }
        RenderHero(v);
        RenderGpt(v);
        if (dual) RenderGemini(v);
        else
        {
            StatusDot.Fill = Theme.Paint(v.Week == null ? "Muted" : v.Codex.Status == CodexStatus.Online ? "Gpt" : "Amber");
            Status.Text = v.Codex.Sample is { } t ? $"{GptSource.Text.TrimStart('●', ' ')} · {t.LocalDateTime:HH:mm}" : "等待本机用量记录";
            Status.ToolTip = null;
        }
        FitContent();
        Pin.ToolTip = pinned ? "已置顶 · 点击取消" : "固定到屏幕";
        Pin.Background = pinned ? Theme.Paint("PillBg") : Brushes.Transparent;
        Pin.Foreground = Theme.Paint(pinned ? "Ink" : "Text");
    }

    static void RenderDay(Meter bar, BudgetPlan? plan)
    {
        bar.Target = plan?.TodayBudget > 0 ? plan.IdealUsed / plan.TodayBudget : null;
        bar.Value = plan?.TodayBudget > 0 ? plan.TodayUsed / plan.TodayBudget : 0;
        bar.ToolTip = plan == null ? null : $"刻线为当前理想用量 {Compact(plan.IdealUsed)}";
    }

    void RenderHero(WatchView v)
    {
        var cfg = v.Settings;
        var a = v.Advice;
        var (ink, _) = Theme.Accent(a.Tone);
        Signal.Fill = Theme.Paint(ink);
        Hero.ToolTip = a.Badge + "\n" + a.Reason;
        Direction.Foreground = Theme.Paint("Muted");
        Direction.Text = a.Forecast == null ? "" : a.Badge + " · " + a.Forecast;
        Headline.Text = a.Title;
        Reason.Text = v.NextEvent.Length > 0 ? "下一次 " + v.NextEvent : a.Reason;
        bool ratio = v.IsDual && a.GeminiShare.HasValue;
        SplitPill.Visibility = Theme.Show(ratio);
        SplitPill.ToolTip = a.Ratio;
        Rhythm.Visibility = Theme.Show(!ratio && v.Plan != null);
        GemShare.Text = $"Gemini {a.GeminiShare}%";
        GptShare.Text = $"GPT {a.GptShare}%";
        RatioBar.Value = (a.GptShare ?? 0) / 100d;
        var pace = v.Plan?.Pace switch { Pace.Fast => "偏快", Pace.Plenty => "充裕", _ => "平稳" };
        Tempo.Text = v.AfterWork || v.RestDay ? "本周剩余 " + Compact(v.Plan?.WeeklyRemaining ?? 0) : "今日节奏 · " + pace;
        RenderDay(TempoBar, v.Plan);
        if (v.AfterWork || v.RestDay)
        {
            TempoBar.Target = null;
            TempoBar.Value = (v.Plan?.WeeklyRemaining ?? 0) / 100;
            TempoBar.ToolTip = null;
        }
        TempoBar.Fill = Theme.Paint(a.Tone is Tone.Amber or Tone.Red ? ink : "Gpt");
        var label = cfg.SaturdayOverrideMode switch
        {
            SaturdayMode.Full => "上班",
            SaturdayMode.Half => "半天",
            SaturdayMode.Off => "休息",
            _ => $"{cfg.DayWeights[5]:0.##} 倍"
        };
        Saturday.Content = $"周六 · {label}  ▾";
        Saturday.ToolTip = "选择周六的工作时长";
        WorkLabel.Text = $"{Time(cfg.WorkStartMinutes)}–{Time(cfg.WorkEndMinutes)} · 周日 {Compact(100 * cfg.DayWeights[6])}";
    }

    void RenderGpt(WatchView v)
    {
        var c = v.Codex;
        bool live = c.Status == CodexStatus.Online && v.Week != null && !v.ExpiredShort;
        GptSource.Text = c.Status switch
        {
            CodexStatus.Online when live => "实时同步",
            CodexStatus.Local => "本地日志",
            CodexStatus.Cached => "离线缓存",
            CodexStatus.Unavailable => "等待数据",
            _ => "同步中"
        };
        GptSyncDot.Visibility = Theme.Show(c.Status is CodexStatus.Online or CodexStatus.Pending);
        GptSyncDot.Fill = Theme.Paint(live ? "Gpt" : "Amber");
        GptSource.Foreground = Theme.Paint(live ? "Text" : "Muted");
        GptPill.Background = Theme.Paint("Canvas");
        GptPill.ToolTip = (c.Sample is { } at ? $"采样 {at.LocalDateTime:MM/dd HH:mm:ss}" : "等待 Codex 同步") +
            (c.Week is { } quota ? $"\n周重置 {quota.Reset.LocalDateTime:yyyy/MM/dd HH:mm:ss zzz}" : "") +
            (c.Short is { } limit ? $"\n5h 回满 {limit.Reset.LocalDateTime:MM/dd HH:mm:ss}" : "") +
            (c.PlanType is { } type ? $"\n档位 {type}" : "") +
            (c.ResetCredits > 0 ? $"\n免费重置券 {c.ResetCredits} 张" : "") +
            (c.Detail != null ? "\n" + c.Detail : "");

        // Always show the model tier prominently next to GPT.
        var planLabel = PlanLabel(c.PlanType);
        GptHeading.Text = "GPT";
        GptTierText.Text = planLabel.Length > 0 ? planLabel : "Codex";
        GptTierBadge.Visibility = Theme.Show(v.Week != null || planLabel.Length > 0);

        bool hasTokens = !(c.Files == 0 && (c.Tokens == 0 || c.Errors > 0));
        Tokens.Text = hasTokens ? Tokens(c.Tokens) : "—";
        Tokens.ToolTip = hasTokens
            ? $"{c.Tokens:N0} tokens" + (c.Sample is { } sample ? $"\n采样于 {sample.LocalDateTime:MM/dd HH:mm:ss}" : "")
            : null;

        RenderDay(DayBar, v.Plan);
        DayBar.Fill = Theme.Paint(v.Plan?.TodayUsed > v.Plan?.TodayBudget ? "Rose" : "Gpt");
        PlanName.Text = v.Week == null ? "等待本机记录" : c.ResetCredits > 0 ? $"重置券 {c.ResetCredits} 张" : "7 天周期";

        if (v.Plan is { } plan && v.Week is { } week)
        {
            WeekValue.Text = Compact(plan.WeeklyRemaining);
            bool first = c.BaselineAt != null && c.BaselineAt == c.Sample || c.Sample?.LocalDateTime.Date < v.Now.LocalDateTime.Date;
            TodayValue.Text = first ? $"今日预算 {Compact(plan.TodayBudget)}" :
                $"已用 {Compact(plan.TodayUsed)} / 预算 {Compact(plan.TodayBudget)}";
            TodayValue.ToolTip = c.BaselineAt is { } start ? $"从今日首次观测 {start.LocalDateTime:HH:mm:ss} 起计算消耗" : null;
            TodayValue.Foreground = Theme.Paint(plan.TodayUsed > plan.TodayBudget ? "Rose" : "Text");

            if (v.RestDay || v.AfterWork)
            {
                PaceLabel.Text = "今日状态";
                PaceValue.FontSize = 16;
                PaceValue.Text = v.RestDay ? "休息日 · 不排班" : "已收工 · 已重算后续";
            }
            else
            {
                PaceLabel.Text = "今日可用预算";
                PaceValue.FontSize = 24;
                PaceValue.Text = Compact(plan.EffectiveTodayRemaining);
            }
            PaceValue.ToolTip = $"截至此刻理想已用 {Compact(plan.IdealUsed)}";
            Reset.Text = $"重置 {Stamp(week.Reset)} · {FriendlyCountdown(week.Reset, v.Now)}";
        }
        else
        {
            WeekValue.Text = "—";
            TodayValue.ToolTip = PaceValue.ToolTip = null;
            TodayValue.Foreground = Theme.Paint("Text");
            TodayValue.Text = c.Week != null ? "上一周期已结束" : "尚无周额度记录";
            PaceLabel.Text = "今日状态";
            PaceValue.FontSize = 15;
            PaceValue.Text = "等待更新";
            Reset.Text = "重置 —";
        }

        // Single-ring for weekly-only plans (e.g. ProLite); dual-ring ONLY when a real 5h short window exists.
        double? shortRemaining = null;
        string ringDesc = $"周剩余 {WeekValue.Text}";
        Brush? warning = null;
        if (c.Short is { } rate && rate.Reset > v.Now)
        {
            QuickLimit.Visibility = ShortInfo.Visibility = Visibility.Visible;
            TokenTile.Visibility = Visibility.Collapsed;
            shortRemaining = ShortBar.Value = (100 - rate.Used) / 100;
            ringDesc += $" · 5h 剩余 {Compact(100 - rate.Used)}";
            ShortBar.Fill = Theme.Paint(rate.Used >= 100 ? "Rose" : rate.Used >= 80 ? "Amber" : "GptSoft");
            if (rate.Used >= 80) warning = ShortBar.Fill;
            ShortInfo.Text = $"{Compact(100 - rate.Used)} · {FriendlyCountdown(rate.Reset, v.Now)}";
        }
        else
        {
            QuickLimit.Visibility = ShortInfo.Visibility = Visibility.Collapsed;
            TokenTile.Visibility = Visibility.Visible;
            if (v.ExpiredShort) ringDesc += " · 5h 等待更新";
        }
        GptRing.Update(v.Plan?.WeeklyRemaining / 100, shortRemaining, ringDesc, warning);
        WeekValue.FontSize = GptRing.ShowInner
            ? (WeekValue.Text.Length >= 4 ? 19 : 22)
            : (WeekValue.Text.Length >= 4 ? 21 : 24);
    }

    void RenderGemini(WatchView v)
    {
        var c = v.Codex;
        var g = v.Gemini;
        bool live = c.Status == CodexStatus.Online && v.Week != null && !v.ExpiredShort;
        RenderDay(GemDayBar, v.GeminiWeeklyPlan);

        // Display user-configured Gemini tier (e.g. AI Ultra / AI Pro) or auto-detected model family (e.g. Gemini 4).
        string gemTier = !string.IsNullOrWhiteSpace(v.Settings.GeminiTier) ? v.Settings.GeminiTier!
            : !string.IsNullOrWhiteSpace(g.ModelGroupLabel) ? g.ModelGroupLabel!
            : "Antigravity";
        GemTierText.Text = gemTier;
        GemTierBadge.ToolTip = string.IsNullOrWhiteSpace(v.Settings.GeminiTier)
            ? "自动识别模型族，可在设置中指定你的 Gemini 档位（如 AI Ultra / AI Pro）"
            : $"已配置档位：{v.Settings.GeminiTier}";

        if (v.GeminiWeeklyPlan is { } daily)
        {
            if (v.RestDay || v.AfterWork)
            {
                GemPaceLabel.Text = "今日状态";
                GemPace.FontSize = 16;
                GemPace.Text = v.RestDay ? "休息日 · 不排班" : "已收工 · 已重算后续";
            }
            else
            {
                GemPaceLabel.Text = "今日可用预算";
                GemPace.FontSize = 24;
                GemPace.Text = Compact(daily.EffectiveTodayRemaining);
            }
        }
        else
        {
            GemPaceLabel.Text = "今日状态";
            GemPace.FontSize = 15;
            GemPace.Text = "等待周额度";
        }

        bool offline = v.SyncStatus == AgyStatus.Offline;
        bool manual = g.IsConfigured && g.Source == GeminiSourceMode.Manual;
        bool auto = v.SyncStatus == AgyStatus.Online && !v.ExpiredWeek && !v.ExpiredWave;
        string last = g.LastSyncedAt is { } time ? time.LocalDateTime.ToString("HH:mm") : "—";
        syncPill = auto ? "自动同步" : offline ? g.IsConfigured && !manual ? "离线缓存" : "同步异常 / 手动" :
            manual ? "手动 · 微调" : g.IsConfigured ? "更新中" : "同步中";
        bool expanded = Calibration.Visibility == Visibility.Visible;
        GemSource.Text = expanded ? "收起微调" : syncPill;
        GemSyncDot.Visibility = Theme.Show(!expanded && (auto || syncPill is "更新中" or "同步中"));
        GemSyncDot.Fill = Theme.Paint(auto ? "Gem" : "Amber");
        GemSource.Foreground = Theme.Paint(offline ? "Amber" : "Text");
        EditGem.Background = Theme.Paint(offline ? "Honey" : "Canvas");
        var updated = g.LastSyncedAt is { } ts ? $"上次 Agy 同步 {ts.LocalDateTime:MM/dd HH:mm:ss}" :
            g.LastCalibratedAt is { } cal ? $"手动微调于 {cal.LocalDateTime:MM/dd HH:mm}" : "等待 Agy 返回用量";
        EditGem.ToolTip = updated + (v.SyncNote != null ? "\n" + v.SyncNote : "") +
            "\n点击展开手动微调，下一次同步成功后自动更新。\n点击顶栏「立即刷新」可重试。";

        Active.Text = "会话 " + (v.Active?.ToString("N0") ?? "—");
        Active.ToolTip = "今日活跃会话数（按本机 brain 一级目录最后修改日期统计）";
        ThirdParty.Text = "3P " + (g.ThirdPartyWeeklyPercent is { } p ? Compact(p) : "—");
        ThirdParty.ToolTip = "Claude 与第三方共享周余量" +
            (g.ThirdPartyWavePercent is { } third ? $" · 5h {Compact(third)}" : "") +
            (g.ThirdPartyWeeklyResetAt is { } thirdAt ? $" · {Stamp(thirdAt)} 重置" : "");

        GemStats.Visibility = g.IsConfigured ? Visibility.Visible : Visibility.Collapsed;
        GemEmpty.Visibility = g.IsConfigured ? Visibility.Collapsed : Visibility.Visible;
        EmptyTitle.Text = offline ? "Gemini 暂时离线" : "正在同步 Gemini";
        EmptyHint.Text = offline ? "90 秒后自动重试，也可点击右上角手动微调" : "正在读取 5h 波次与周额度";

        GemValue.Text = !g.IsConfigured || v.ExpiredWeek ? "—" : !g.WeeklyEnabled ? "关闭" : Compact(g.WeeklyRemainingPercent);
        WaveValue.Text = $"{g.WindowLabel} 波次 " + (!g.WaveEnabled ? "关闭" : v.ExpiredWave ? "—" : Compact(g.WaveRemainingPercent));

        double? waveLeft = g.IsConfigured && g.WaveEnabled && !v.ExpiredWave ? g.WaveRemainingPercent / 100 : null;
        Brush? waveWarn = waveLeft <= .2 ? Theme.Paint(waveLeft <= 0 ? "Rose" : "Amber") : null;
        WaveDot.Fill = waveWarn ?? Theme.Paint("GemSoft");
        GemRing.Update(g.IsConfigured && g.WeeklyEnabled && !v.ExpiredWeek ? g.WeeklyRemainingPercent / 100 : null,
            waveLeft, $"周剩余 {GemValue.Text}" + (waveLeft.HasValue ? $" · {WaveValue.Text}" : ""), waveWarn);
        GemValue.FontSize = GemRing.ShowInner
            ? (GemValue.Text.Length >= 4 ? 19 : 22)
            : (GemValue.Text.Length >= 4 ? 21 : 24);

        GemDayBar.Fill = Theme.Paint(v.GeminiWeeklyPlan?.TodayUsed > v.GeminiWeeklyPlan?.TodayBudget ? "Rose" : "Gem");
        WaveHint.Text = !g.WaveEnabled ? "已关闭" : v.ExpiredWave ? "待更新" :
            g.WaveResetAt is { } wave ? $"{wave.LocalDateTime:HH:mm} 回满 · {FriendlyCountdown(wave, v.Now)}" :
            g.WaveStandby ? "已满" : "—";
        GemHint.Text = !g.WeeklyEnabled ? "周额度已关闭" : v.ExpiredWeek ? "已重置 · 等待新周期" :
            g.WeeklyResetAt is { } r ? $"重置 {Stamp(r)} · {FriendlyCountdown(r, v.Now)}" : "尚无周重置时间";
        GemHint.ToolTip = g.WeeklyEnabled && g.WeeklyAdvanced ? "已自动顺延重置，可按需微调" : null;

        if (v.GeminiWeeklyPlan is { } gemPlan)
        {
            string pace = gemPlan.Pace switch { Pace.Fast => "偏快", Pace.Plenty => "充裕", _ => "正常" };
            bool tracked = v.GeminiStart != null && v.GeminiStart.FirstObservedAt < g.LastSyncedAt;
            GemToday.Text = tracked ? $"已用 {Compact(gemPlan.TodayUsed)} / 预算 {Compact(gemPlan.TodayBudget)}" :
                $"今日预算 {Compact(gemPlan.TodayBudget)}";
            GemToday.Foreground = Theme.Paint(gemPlan.TodayUsed > gemPlan.TodayBudget ? "Rose" : "Text");
            GemToday.ToolTip = (v.GeminiStart is { } baseline ? $"今日首次观测 {baseline.FirstObservedAt.LocalDateTime:HH:mm} · " : "") +
                (v.AfterWork || v.RestDay ? "非工作时段" : $"节奏{pace}，今日还可用 {Compact(gemPlan.EffectiveTodayRemaining)}，理想已用 {Compact(gemPlan.IdealUsed)}");
        }
        else
        {
            GemToday.Foreground = Theme.Paint("Text");
            GemToday.Text = "今日预算 —";
            GemToday.ToolTip = null;
        }

        bool connected = auto && live;
        StatusDot.Fill = Theme.Paint(connected ? "Gpt" : "Amber");
        string codexTime = c.Sample?.LocalDateTime.ToString("HH:mm") ?? "—";
        string state = connected ? "双核自动同步" : offline ? g.IsConfigured && !manual ? "Agy 离线缓存" : "Agy 同步异常" :
            manual ? "Gemini 手动" : !live ? "GPT " + GptSource.Text : "双核同步中";
        Status.Text = connected && codexTime == last ? $"{state} · {codexTime}" : $"{state} · Codex {codexTime} · Agy {last}";
        Status.ToolTip = $"Codex 与 Agy 每 90 秒同步\n{updated}" + (v.SyncNote == null ? "" : "\n" + v.SyncNote);
    }
}
