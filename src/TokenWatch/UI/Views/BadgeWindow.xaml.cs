using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using TokenWatch.Core;
using Screen = System.Windows.Forms.Screen;
using CursorPosition = System.Windows.Forms.Cursor;
using PointPx = System.Drawing.Point;
using static TokenWatch.Core.Display;

namespace TokenWatch;

public partial class BadgeWindow : Window
{
    public event Action? HideRequested, Moved;
    public event Action<bool>? OpenRequested;
    public bool Exiting;
    bool dragging, calibrationLink;
    PointPx cursorStart, windowStart;
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    public BadgeWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    void OnClosing(object? s, CancelEventArgs args)
    {
        if (Exiting) return;
        args.Cancel = true;
        HideRequested?.Invoke();
    }

    void Unpin(object s, RoutedEventArgs e) => HideRequested?.Invoke();
    void Down(object s, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1) { OpenRequested?.Invoke(false); return; }
        cursorStart = CursorPosition.Position;
        var pos = PointToScreen(new Point());
        windowStart = new((int)pos.X, (int)pos.Y);
        dragging = false;
        CaptureMouse();
    }

    void Move(object sender, MouseEventArgs e)
    {
        if (!IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
        var p = CursorPosition.Position;
        int x = p.X - cursorStart.X, y = p.Y - cursorStart.Y;
        if (!dragging && Math.Abs(x) + Math.Abs(y) < 4) return;
        dragging = true;
        Place(Screen.FromPoint(p), windowStart.X + x, windowStart.Y + y);
    }

    void Up(object s, MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        if (dragging) { Constrain(); Moved?.Invoke(); }
        else if (calibrationLink && e.GetPosition(this).Y >= Height / 2) OpenRequested?.Invoke(true);
        dragging = false;
    }

    void Place(Screen monitor, int x, int y)
    {
        var area = monitor.WorkingArea;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        int right = Math.Max(area.Left, area.Right - (int)Math.Ceiling(Width * dpi.DpiScaleX));
        int bottom = Math.Max(area.Top, area.Bottom - (int)Math.Ceiling(Height * dpi.DpiScaleY));
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, Math.Clamp(x, area.Left, right),
            Math.Clamp(y, area.Top, bottom), 0, 0, 0x0015);
    }

    public void Constrain()
    {
        if (!IsVisible || IsMouseCaptured) return;
        var p = PointToScreen(new Point());
        Place(Screen.FromHandle(new WindowInteropHelper(this).Handle), (int)p.X, (int)p.Y);
    }

    public void ShowPinned(PinState state)
    {
        bool valid = state.X is > -100000 and < 100000 && state.Y is > -100000 and < 100000;
        Left = valid ? state.X!.Value : SystemParameters.WorkArea.Right - Width - 16;
        Top = valid ? state.Y!.Value : SystemParameters.WorkArea.Bottom - Height - 16;
        Show();
        Constrain();
    }

    public void Render(WatchView v)
    {
        var g = v.Gemini;
        Title = v.Title;
        Width = v.IsDual ? 286 : 260;
        Height = v.IsDual ? 74 : 44;
        SecondLane.Height = v.IsDual ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        GemRow.Visibility = Theme.Show(v.IsDual);
        calibrationLink = v.IsDual && !g.IsConfigured;
        GemRow.Cursor = calibrationLink ? Cursors.Hand : Cursors.Arrow;
        var advice = v.Advice;
        string Lead(int? share) => share > 50 ? $"主 {share}% · " : share == 50 ? "均衡 · " : "";
        string next = v.Codex.Short is { } rate && rate.Reset > v.Now && rate.Reset < v.Week?.Reset ?
            $"5h {Compact(100 - rate.Used)} ({Countdown(rate.Reset, v.Now)})" : $"重置 {FriendlyCountdown(v.Week?.Reset, v.Now)}";
        GptLine.Text = v.Plan is { } p ? $"{Lead(advice.GptShare)}周 {Compact(p.WeeklyRemaining)} · {next}" : "等待 Codex 同步";
        GptLine.ToolTip = advice.Title + "\n" + advice.Reason;
        GptBar.Value = (v.Plan?.WeeklyRemaining ?? 0) / 100;
        if (!v.IsDual)
        {
            GemLine.Text = "";
            if (v.Plan is { } daily)
            {
                string budget = v.AfterWork || v.RestDay
                    ? "明日预算 " + (daily.DailyAllocations.ElementAtOrDefault(1) is { } tomorrow ? Compact(tomorrow.Budget) : "—")
                    : "今日剩 " + Compact(daily.EffectiveTodayRemaining);
                GptLine.Text = $"{budget} · 周剩 {Compact(daily.WeeklyRemaining)}";
            }
            return;
        }
        var timer = g.WaveResetAt > v.Now ? $" ({Countdown(g.WaveResetAt, v.Now)})" : "";
        var wave = v.ExpiredWave ? $"{g.WindowLabel} 待更新" : g.WaveEnabled ? $"{g.WindowLabel} {Compact(g.WaveRemainingPercent)}{timer}" : "波次关";
        var week = v.ExpiredWeek ? "—" : g.WeeklyEnabled ? Compact(g.WeeklyRemainingPercent) : "关";
        GemLine.Text = calibrationLink ? (v.SyncStatus == AgyStatus.Pending ? "等待 Agy 同步" : "同步异常 · 点此手动校准") : $"{Lead(advice.GeminiShare)}{wave} · 周 {week}";
        GemLine.ToolTip = v.SyncStatus == AgyStatus.Offline ? "离线缓存 · " + v.SyncNote : null;
        GemLine.FontSize = GemLine.Text.Length > 24 ? 11 : 11.5;
        GemBar.Value = calibrationLink || v.ExpiredWave ? 0 : (g.WaveEnabled ? g.WaveRemainingPercent : g.WeeklyRemainingPercent) / 100;
    }
}
