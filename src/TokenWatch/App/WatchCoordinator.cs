using System;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using TokenWatch.Core;

namespace TokenWatch;

internal sealed class WatchCoordinator : IDisposable
{
    const string MutexKey = @"Local\CodexTokenWatch_v1";
    const string OpenKey = @"Local\CodexTokenWatch_open_v1";
    Mutex? mutex;
    EventWaitHandle? signal;
    RegisteredWaitHandle? listener;
    StorageService store = null!;
    AppSettings settings = null!;
    GeminiSyncService gemini = null!;
    GeminiQuotaState gem => gemini.State;
    readonly AgyUsageReader agy = new();
    readonly CancellationTokenSource stopping = new();
    bool agyBusy;
    long lastAgyRefresh;
    PinState pin = null!;
    AlertState alerts = null!;
    DashboardWindow dashboard = null!;
    BadgeWindow badge = null!;
    TrayController tray = null!;
    CodexSyncService codex = null!;
    WindowTimes? previous;
    bool retryCodex, retryGemini;
    bool busy, quitting;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    long lastRefresh;

    bool installed;
    bool Dual => settings.UseDual(gem.IsConfigured, installed);
    CancellationTokenSource? geminiRequest;

    public void Start()
    {
        mutex = new Mutex(true, MutexKey, out bool first);
        if (!first)
        {
            if (EventWaitHandle.TryOpenExisting(OpenKey, out var target)) { using (target) target.Set(); }
            mutex.Dispose();
            mutex = null;
            Application.Current.Shutdown();
            return;
        }
        signal = new EventWaitHandle(false, EventResetMode.AutoReset, OpenKey);
        listener = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Application.Current.Dispatcher.InvokeAsync(ShowPanel), null, -1, false);
        store = StorageService.Local;
        settings = store.Load<AppSettings>("settings.json");
        settings.Normalize();
        installed = settings.DisplayMode == DisplayMode.Auto && AgyUsageReader.IsInstalled();
        gemini = new GeminiSyncService(store);
        codex = new CodexSyncService(store);
        pin = store.Load<PinState>("pin.json");
        alerts = store.Load<AlertState>("alerts.json");
        dashboard = new DashboardWindow();
        Application.Current.MainWindow = dashboard;
        badge = new BadgeWindow();
        tray = new TrayController(ShowPanel, TogglePin, ChangeSaturday, SetLogin, Refresh, Test, ExitWatch);
        dashboard.ToggleRequested += TogglePin;
        dashboard.SettingsRequested += EditSettings;
        dashboard.RefreshRequested += Refresh;
        dashboard.TestRequested += Test;
        dashboard.SaturdayRequested += ChangeSaturday;
        dashboard.Calibrated += state => { gemini.UseManual(state); Update(); };
        badge.HideRequested += TogglePin;
        badge.OpenRequested += edit => { ShowPanel(); if (edit) dashboard.OpenCalibration(); };
        badge.Moved += SavePosition;
        clock.Tick += (_, _) =>
        {
            var now = DateTimeOffset.Now;
            if (previous?.NeedsUpdate(now) == true) Update();
            if (Environment.TickCount64 - lastRefresh >= 90000) RefreshCodex();
            if (Dual && Environment.TickCount64 - lastAgyRefresh >= 90000) RefreshGemini();
        };
        Update();
        dashboard.Show();
        if (pin.Visible) badge.ShowPinned(pin);
        Refresh();
        clock.Start();
    }

    void Save<T>(string file, T value)
    {
        if (!store.Save(file, value)) tray.Tell("本地保存失败", $"{file} 未能保存，请检查目录写入权限。");
    }

    void ShowPanel()
    {
        if (quitting) return;
        dashboard.Show();
        if (dashboard.WindowState == WindowState.Minimized) dashboard.WindowState = WindowState.Normal;
        dashboard.Activate();
    }

    void Update()
    {
        var now = DateTimeOffset.Now;
        var snapshot = codex.Snapshot;
        var change = Dual ? GeminiTracker.Tick(gem, now) : default;
        if (change.Wave || change.Week) Save("gemini-state.json", gem);
        var view = new WatchView(now, settings, snapshot, gem, Dual ? codex.ActiveToday : null, snapshot.Sample, gemini.Baseline(now), gemini.Status,
            gemini.SaveFailed ? "本地缓存写入失败" : gemini.Detail, installed);
        var notes = alerts.Check(view, previous);
        bool boundary = previous != null && (now.LocalDateTime.Date != previous.At.LocalDateTime.Date || previous.Crossed(now));
        previous = WindowTimes.From(view);
        if (notes.Count > 0)
        {
            tray.Tell(view.Title + " · 额度提醒", string.Join("\n", notes));
            Save("alerts.json", alerts);
        }
        if (boundary || notes.Count > 0)
        {
            retryCodex = busy;
            retryGemini = agyBusy;
            Refresh();
        }
        dashboard.Render(view, pin.Visible);
        badge.Render(view);
        if (pin.Visible) badge.Constrain();
        tray.Update(view, pin.Visible);
    }

    void Refresh()
    {
        RefreshCodex();
        if (Dual) RefreshGemini();
    }

    async void RefreshGemini()
    {
        if (!Dual || agyBusy || quitting) return;
        lastAgyRefresh = Environment.TickCount64;
        agyBusy = true;
        dashboard.SetBusy(true);
        try
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
            geminiRequest = request;
            var response = await agy.ReadAsync(request.Token);
            geminiRequest = null;
            if (quitting || !Dual || request.IsCancellationRequested) return;
            gemini.Accept(response, DateTimeOffset.Now);
            Update();
        }
        finally
        {
            agyBusy = false;
            if (!quitting) dashboard.SetBusy(busy);
            if (retryGemini) { retryGemini = false; RefreshGemini(); }
        }
    }

    async void RefreshCodex()
    {
        if (busy || quitting) return;
        lastRefresh = Environment.TickCount64;
        busy = true;
        dashboard.SetBusy(true);
        try
        {
            await codex.RefreshAsync(Dual, stopping.Token, Update);
        }
        finally
        {
            busy = false;
            if (!quitting) dashboard.SetBusy(agyBusy);
            if (retryCodex) { retryCodex = false; RefreshCodex(); }
        }
    }

    void ChangeSaturday(SaturdayMode mode)
    {
        settings.SaturdayOverrideMode = mode;
        Save("settings.json", settings);
        Update();
    }

    void TogglePin()
    {
        pin.Visible = !pin.Visible;
        if (pin.Visible) badge.ShowPinned(pin); else badge.Hide();
        SavePosition();
        Update();
    }

    void SavePosition()
    {
        pin.X = badge.Left;
        pin.Y = badge.Top;
        Save("pin.json", pin);
    }

    void EditSettings()
    {
        var editor = new SettingsWindow(settings, LoginShortcut.Enabled, codex.Suggest(DateTimeOffset.Now), Test) { Owner = dashboard };
        if (editor.ShowDialog() != true) return;
        bool wasDual = Dual;
        settings = editor.Result;
        installed = settings.DisplayMode == DisplayMode.Auto && AgyUsageReader.IsInstalled();
        if (!Dual) geminiRequest?.Cancel();
        Save("settings.json", settings);
        if (editor.StartAtLogin != LoginShortcut.Enabled) SetLogin(editor.StartAtLogin);
        Update();
        if (!wasDual && Dual)
        {
            retryGemini = agyBusy;
            RefreshGemini();
        }
    }

    void SetLogin(bool enabled)
    {
        if (!LoginShortcut.Set(enabled)) tray.Tell("无法修改登录启动项", "请检查启动目录权限和 WScript.Shell 可用性。");
    }

    void Test() => tray.Tell(dashboard.Title + " · 测试提醒", "通知已接通。富余提醒会在最后一个工作日临近下班时检查。");
    void ExitWatch()
    {
        quitting = dashboard.Exiting = badge.Exiting = true;
        Application.Current.Shutdown();
    }

    public void Dispose()
    {
        quitting = true;
        clock.Stop();
        stopping.Cancel();
        listener?.Unregister(null);
        signal?.Dispose();
        tray?.Dispose();
        mutex?.ReleaseMutex();
        mutex?.Dispose();
        stopping.Dispose();
    }
}
