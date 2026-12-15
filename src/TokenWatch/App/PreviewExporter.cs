using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TokenWatch.Core;

namespace TokenWatch;

internal static class PreviewExporter
{
    public static int Run(string[] args)
    {
        try
        {
            if (args is ["--preview-v30" or "--preview-v31" or "--preview-v32", var target, var samples])
            {
                ExportGallery(target, samples, args[0] != "--preview-v30");
                return 0;
            }
            string? output = null, sample = null, limits = null, usage = null;
            bool calibrated = false;
            for (int i = 0; i < args.Length; i += 2)
            {
                if (i + 1 == args.Length) return 2;
                if (args[i] == "--mock-agy-json" && sample == null) sample = args[i + 1];
                else if (args[i] == "--mock-codex-json" && limits == null) limits = args[i + 1];
                else if (args[i] == "--mock-usage-json" && usage == null) usage = args[i + 1];
                else if (args[i] is "--capture-preview" or "--capture-preview-calibrated" && output == null)
                {
                    calibrated = args[i] == "--capture-preview-calibrated";
                    output = args[i + 1];
                }
                else return 2;
            }
            if (output == null) return 2;
            Export(output, calibrated, sample, limits, usage);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    static void ExportGallery(string folder, string samples, bool eightDays)
    {
        Directory.CreateDirectory(folder);
        string Sample(string name) => File.ReadAllText(Path.Combine(samples, name + ".json"));
        var now = new DateTimeOffset(2026, 12, 14, 16, 30, 0, TimeSpan.FromHours(8));
        var usage = WorkdayWeightLearner.Decode(Sample("codex-usage-real"));
        var settings = new AppSettings();
        var sync = new GeminiSyncService();
        var dashboard = new DashboardWindow();
        var badge = new BadgeWindow();

        void Scenario(string name, string fixture, bool dual = false)
        {
            var result = CodexAppServerReader.Decode(Sample(fixture));
            var limits = result.Data ?? throw new InvalidDataException(result.Error);
            if (dual && eightDays)
            {
                limits = limits with { Week = limits.Week with { Reset = now.AddDays(7).AddHours(-4) } };
                result = result with { Data = limits };
            }
            var codex = new CodexSyncService();
            var start = limits with { Week = limits.Week with { Used = 21 } };
            codex.Accept(new(start), CodexSnapshot.Empty, now.AddHours(-5));
            codex.Accept(result, CodexSnapshot.Empty with { Tokens = 1284560, Files = 6 }, now);
            if (dual)
            {
                var gem = AgyUsageReader.Decode(Sample("agy-usage-real"));
                if (gem.Data == null) throw new InvalidDataException(gem.Error);
                sync.Accept(gem, now.AddHours(-5));
                var latest = AgyUsageReader.Decode(Sample("agy-usage-real"));
                latest.Data!.WeeklyRemainingPercent = 84.5;
                sync.Accept(latest, now);
            }
            var view = new WatchView(now, settings, codex.Snapshot, sync.State, 8, now, sync.Baseline(now), sync.Status);
            dashboard.Render(view, true);
            Capture(folder, dashboard, dual && eightDays ? "dual_8day_dashboard" : name + "_dashboard");
            if (name != "gpt_pro5h")
            {
                badge.Render(view);
                Capture(folder, badge, name + "_badge");
            }
        }

        Scenario("gpt_only", "codex-ratelimits-real");
        Scenario("gpt_pro5h", "codex-pro");
        Scenario("dual", "codex-ratelimits-real", true);
        var suggested = WorkdayWeightLearner.Suggest(usage, DateOnly.FromDateTime(now.LocalDateTime));
        Capture(folder, new SettingsWindow(settings, false, suggested), "settings");
    }

    public static void Export(string folder, bool calibrated, string? mockFile, string? limitsFile, string? usageFile)
    {
        Directory.CreateDirectory(folder);
        var now = DateTimeOffset.Now;
        var codexSync = new CodexSyncService();
        var usage = usageFile == null ? null : WorkdayWeightLearner.Decode(File.ReadAllText(usageFile))
            ?? throw new InvalidDataException("用量样本无效");
        // Reproducible after-hours preview anchored to the last day in the supplied history.
        if (usage is { Length: > 0 }) now = new DateTimeOffset(usage[0].Date.ToDateTime(new TimeOnly(20, 30), DateTimeKind.Local));
        bool mocked = limitsFile != null || usageFile != null || mockFile != null;
        var codex = mocked ? CodexSnapshot.Empty : new CodexLogReader(CodexLogReader.Home).Scan(now.LocalDateTime);
        if (limitsFile != null)
        {
            var result = CodexAppServerReader.Decode(File.ReadAllText(limitsFile));
            if (result.Data == null) throw new InvalidDataException(result.Error);
            codexSync.Accept(result with { Usage = usage }, codex, now);
            codex = codexSync.Snapshot;
        }
        var settings = new AppSettings { DisplayMode = DisplayMode.Dual };
        var gem = calibrated ? new GeminiQuotaState
        {
            IsConfigured = true,
            WaveRemainingPercent = 80,
            WaveResetAt = now.AddMinutes(138),
            WeeklyRemainingPercent = 65,
            WeeklyResetAt = now.AddDays(5).Date.AddHours(16),
            LastCalibratedAt = now
        } : new GeminiQuotaState();
        var sync = new GeminiSyncService();
        if (mockFile != null)
        {
            var parsed = AgyUsageReader.Decode(File.ReadAllText(mockFile));
            if (parsed.Data == null) throw new InvalidDataException(parsed.Error);
            sync.Accept(parsed, now);
        }
        else if (calibrated) sync.UseManual(gem);
        else sync.Accept(new(null, "离线预览未提供样本"), now);
        var view = new WatchView(now, settings, codex, sync.State, mocked ? null : GeminiTracker.ActiveToday(now.LocalDateTime),
            mocked ? codex.Sample : now, sync.Baseline(now), sync.Status, sync.Detail);
        var dashboard = new DashboardWindow();
        dashboard.Render(view, true);
        var badge = new BadgeWindow();
        badge.Render(view);
        Capture(folder, dashboard, "dashboard");
        dashboard.ShowTab(ScheduleTab.Gpt);
        Capture(folder, dashboard, "dashboard_gpt");
        dashboard.ShowTab(ScheduleTab.Gemini);
        Capture(folder, dashboard, "dashboard_gemini");
        Capture(folder, badge, "badge");
        Capture(folder, new SettingsWindow(settings, false, WorkdayWeightLearner.Suggest(usage, DateOnly.FromDateTime(now.LocalDateTime))), "settings");

    }

    // Lay out off-screen. No HWND, activation, startup entry, tray or file-backed user state.
    static void Capture(string folder, Window window, string name)
    {
        var root = (FrameworkElement)window.Content;
        var size = new Size(window.Width, window.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var target = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
        target.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        png.Save(file);
    }
}
