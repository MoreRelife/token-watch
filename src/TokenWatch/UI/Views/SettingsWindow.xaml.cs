using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TokenWatch.Core;

namespace TokenWatch;

public partial class SettingsWindow : Window
{
    static readonly string[] TierChoices = ["自动 (模型族)", "AI Ultra", "AI Pro", "Pro", "Ultra", "Standard", "Free"];
    readonly AppSettings original;
    readonly Slider[] sliders = new Slider[7];
    readonly Action? onTestAlert;
    public AppSettings Result { get; private set; } = new();
    public bool StartAtLogin => Autostart.IsChecked == true;

    readonly WeightSuggestion? suggestion;
    public SettingsWindow(AppSettings settings, bool login, WeightSuggestion? suggestion = null, Action? testAlert = null)
    {
        InitializeComponent();
        original = settings;
        onTestAlert = testAlert;
        Scroll.Smooth();
        (settings.DisplayMode switch
        {
            DisplayMode.GptOnly => OnlyGpt,
            DisplayMode.Dual => Both,
            _ => Automatic
        }).IsChecked = true;
        var choices = new List<string>(TierChoices);
        if (!string.IsNullOrWhiteSpace(settings.GeminiTier) && !choices.Contains(settings.GeminiTier))
            choices.Insert(1, settings.GeminiTier);
        GeminiTierBox.ItemsSource = choices;
        GeminiTierBox.SelectedItem = string.IsNullOrWhiteSpace(settings.GeminiTier) ? TierChoices[0] : settings.GeminiTier;

        SourceInitialized += (_, _) => Height = Math.Min(Height, SystemParameters.WorkArea.Height - 40);
        this.suggestion = suggestion;
        SmartWeights.IsEnabled = suggestion != null;
        SmartHint.Text = suggestion == null ? "近 28 天需至少 7 天用量记录" :
            $"近 28 天 · {suggestion.SampleDays} 天 GPT 用量，保存后生效";
        if (suggestion != null)
            SmartWeights.ToolTip = string.Join("   ", suggestion.Weights.Select((x, i) => $"{Display.Day((DayOfWeek)((i + 1) % 7))} {x:0.0}"));
        Autostart.IsChecked = login;
        Threshold.Text = settings.SurplusAlertThresholdPercent.ToString();
        Lead.Text = (settings.SurplusAlertBeforeWorkEndMinutes / 60d).ToString("0.###");

        void Populate(ComboBox box, int n, int selected)
        {
            box.ItemsSource = Enumerable.Range(0, n).Select(i => i.ToString("00")).ToList();
            box.SelectedIndex = selected;
        }
        Populate(StartHour, 24, settings.WorkStartMinutes / 60);
        Populate(StartMin, 60, settings.WorkStartMinutes % 60);
        Populate(EndHour, 24, settings.WorkEndMinutes / 60);
        Populate(EndMin, 60, settings.WorkEndMinutes % 60);

        for (int i = 0; i < 7; i++)
        {
            var row = new Grid { Height = 22 };
            row.Children.Add(new TextBlock
            {
                Text = Display.Day((DayOfWeek)((i + 1) % 7)),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Theme.Paint(i < 5 ? "Text" : "Ink")
            });
            var num = new TextBlock
            {
                Text = settings.DayWeights[i].ToString("0.0#"),
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Paint("Ink"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            row.Children.Add(num);
            var slider = sliders[i] = new Slider
            {
                Minimum = 0,
                Maximum = 1.5,
                TickFrequency = .1,
                SmallChange = .1,
                LargeChange = .5,
                Value = settings.DayWeights[i],
                Margin = new Thickness(46, 0, 42, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            slider.ValueChanged += (_, _) => { num.Text = slider.Value.ToString("0.0#"); Highlight(); };
            row.Children.Add(slider);
            Weights.Children.Add(row);
        }
        Highlight();
    }

    void TestAlert(object sender, RoutedEventArgs e) => onTestAlert?.Invoke();

    void OpenDirectory(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = StorageService.Local.DirectoryPath;
            System.IO.Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.IO.IOException or UnauthorizedAccessException)
        {
            Error.Text = "无法打开数据目录";
        }
    }

    void ApplySuggestion(object sender, RoutedEventArgs e)
    {
        if (suggestion == null) return;
        for (int i = 0; i < 7; i++) sliders[i].Value = suggestion.Weights[i];
        SmartHint.Text = "已套用到滑块 · 保存后生效";
    }

    void Highlight()
    {
        foreach (var button in new[] { Five, Half, Full })
        {
            bool active = sliders.Take(5).All(s => s.Value == 1) && sliders[6].Value == 0 &&
                sliders[5].Value == int.Parse((string)button.Tag) / 10d;
            button.Background = Theme.Paint(active ? "Ice" : "Canvas");
            button.Foreground = Theme.Paint(active ? "Blue" : "Text");
        }
    }

    void HeaderDown(object s, MouseButtonEventArgs e) => this.DragHeader(e);
    void Preset(object s, RoutedEventArgs e)
    {
        for (int i = 0; i < 5; i++) sliders[i].Value = 1;
        sliders[5].Value = int.Parse((string)((Button)s).Tag) / 10d;
        sliders[6].Value = 0;
    }

    void Cancel(object s, RoutedEventArgs e) => DialogResult = false;
    void Save(object s, RoutedEventArgs e)
    {
        int start = StartHour.SelectedIndex * 60 + StartMin.SelectedIndex;
        int end = EndHour.SelectedIndex * 60 + EndMin.SelectedIndex;
        if (end <= start) { Error.Text = "结束时间必须晚于开始时间"; return; }
        if (!double.TryParse(Threshold.Text, out var p) || !double.IsFinite(p) || p is < 0 or > 100)
        { Error.Text = "阈值应为 0–100%"; return; }
        if (!double.TryParse(Lead.Text, out var h) || !double.IsFinite(h) || h is < 0 or > 24)
        { Error.Text = "提前时间应为 0–24 小时"; return; }
        string? selectedTier = GeminiTierBox.SelectedItem as string;
        if (selectedTier == TierChoices[0]) selectedTier = null;
        Result = new()
        {
            Extra = original.Extra,
            DisplayMode = Both.IsChecked == true ? DisplayMode.Dual : OnlyGpt.IsChecked == true ? DisplayMode.GptOnly : DisplayMode.Auto,
            GeminiTier = selectedTier,
            WorkStartMinutes = start,
            WorkEndMinutes = end,
            DayWeights = sliders.Select(item => item.Value).ToArray(),
            SurplusAlertThresholdPercent = p,
            SurplusAlertBeforeWorkEndMinutes = (int)Math.Round(h * 60)
        };
        Result.Normalize();
        DialogResult = true;
    }
}
