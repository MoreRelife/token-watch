using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using TokenWatch.Core;
using Forms = System.Windows.Forms;

namespace TokenWatch;

internal static class LoginShortcut
{
    static string Link => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Codex 每日用量.lnk");
    public static bool Enabled => File.Exists(Link);
    public static bool Set(bool enabled)
    {
        object? shell = null, shortcut = null;
        try
        {
            if (!enabled) { File.Delete(Link); return !Enabled; }
            if (Environment.ProcessPath is not { } exe) return false;
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
            shortcut = ((dynamic)shell).CreateShortcut(Link);
            dynamic target = shortcut;
            target.TargetPath = exe;
            target.WorkingDirectory = Path.GetDirectoryName(exe);
            target.Arguments = "";
            target.Description = "Codex 用量助手";
            target.IconLocation = exe + ",0";
            target.Save();
            return Enabled;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or TypeLoadException or
            Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        { return false; }
        finally
        {
            if (shortcut != null) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null) Marshal.FinalReleaseComObject(shell);
        }
    }
}

internal sealed class TrayController : IDisposable
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    readonly Forms.ContextMenuStrip menu = new();
    readonly Forms.NotifyIcon notify;
    readonly Forms.ToolStripMenuItem pin, login;
    readonly Forms.ToolStripMenuItem[] modes;
    readonly Icon icon;

    public TrayController(Action open, Action toggle, Action<SaturdayMode> saturday, Action<bool> autostart,
                Action refresh, Action test, Action exit)
    {
        icon = MakeIcon();
        Forms.ToolStripMenuItem Item(string title, Action act) => new(title, null, (_, _) => act());
        menu.Items.Add(Item("打开用量助手", open));
        menu.Items.Add(Item("立即同步额度", refresh));
        pin = Item("显示悬浮置顶", toggle);
        menu.Items.Add(pin);
        var sat = new Forms.ToolStripMenuItem("周六模式");
        modes = [Item("上班",()=>saturday(SaturdayMode.Full)),Item("半天",()=>saturday(SaturdayMode.Half)),
                 Item("休息",()=>saturday(SaturdayMode.Off))];
        sat.DropDownItems.AddRange(modes);
        menu.Items.Add(sat);
        menu.Items.Add(new Forms.ToolStripSeparator());
        login = Item("登录时自动启动", () => autostart(!LoginShortcut.Enabled));
        menu.Items.Add(login);
        menu.Opening += (_, _) => login.Checked = LoginShortcut.Enabled;
        menu.Items.Add(Item("测试提醒", test));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Item("退出监测", exit));
        notify = new() { Icon = icon, ContextMenuStrip = menu, Text = "Codex 用量助手", Visible = true };
        notify.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    static Icon MakeIcon()
    {
        using var bitmap = new Bitmap(64, 64);
        using var draw = Graphics.FromImage(bitmap);
        draw.SmoothingMode = SmoothingMode.AntiAlias;
        static Color Token(string name)
        {
            var value = ((System.Windows.Media.SolidColorBrush)Theme.Paint(name)).Color;
            return Color.FromArgb(value.R, value.G, value.B);
        }
        using var back = new SolidBrush(Token("Night"));
        draw.FillEllipse(back, 1, 1, 62, 62);
        using var mint = new Pen(Token("Lime"), 10) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var blue = new Pen(Token("Azure"), 10) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        draw.DrawLine(mint, 16, 41, 28, 19);
        draw.DrawLine(blue, 35, 45, 47, 23);
        IntPtr raw = bitmap.GetHicon();
        try { using var h = Icon.FromHandle(raw); return (Icon)h.Clone(); }
        finally { DestroyIcon(raw); }
    }

    public void Update(WatchView v, bool pinned)
    {
        pin.Text = pinned ? "隐藏悬浮置顶" : "显示悬浮置顶";
        for (int i = 0; i < modes.Length; i++) modes[i].Checked = (int)v.Settings.SaturdayOverrideMode == i;
        string gpt = v.Plan != null ? Display.Pct(v.Plan.WeeklyRemaining) : "—";
        menu.Items[0].Text = "打开" + v.Title;
        if (!v.IsDual)
        {
            notify.Text = $"{v.Title} · GPT 周剩 {gpt}";
            return;
        }
        var g = v.Gemini;
        string gem = !g.IsConfigured || v.ExpiredWave ? "待同步" : !g.WaveEnabled ? "关" : Display.Compact(g.WaveRemainingPercent);
        string week = !g.IsConfigured || v.ExpiredWeek ? "—" : !g.WeeklyEnabled ? "关" : Display.Compact(g.WeeklyRemainingPercent);
        notify.Text = $"GPT 周剩 {gpt} | GEM {g.WindowLabel} {gem} 周 {week}" + (v.SyncStatus == AgyStatus.Offline ? " · 离线" : "");
    }

    public void Tell(string title, string body) => notify.ShowBalloonTip(4500, title, body, Forms.ToolTipIcon.Info);
    public void Dispose() { notify.Visible = false; notify.Dispose(); menu.Dispose(); icon.Dispose(); }
}
