using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TokenWatch;

public static class Theme
{
    public static Brush Paint(string token) => (Brush)Application.Current.FindResource(token);
    public static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    public static (string Ink, string Tint) Accent(Core.Tone tone) => tone switch
    {
        Core.Tone.Blue => ("Blue", "Ice"),
        Core.Tone.Amber => ("Amber", "Honey"),
        Core.Tone.Red => ("Rose", "Blush"),
        Core.Tone.Neutral => ("Text", "Paper"),
        _ => ("Sea", "Pale")
    };

    public static void DragHeader(this Window window, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && e.ClickCount == 1)
            window.DragMove();
    }

    public static void Smooth(this ScrollViewer viewer)
    {
        var proxy = new ScrollPosition(viewer);
        double target = 0;
        bool running = false;
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (!running) target = viewer.VerticalOffset;
            target = Math.Clamp(target - e.Delta * .75, 0, viewer.ScrollableHeight);
            var animation = new DoubleAnimation(viewer.VerticalOffset, target, TimeSpan.FromMilliseconds(145))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            running = true;
            animation.Completed += (_, _) => running = false;
            proxy.BeginAnimation(ScrollPosition.Position, animation);
            e.Handled = true;
        };
    }

    sealed class ScrollPosition(ScrollViewer viewer) : Animatable
    {
        public static readonly DependencyProperty Position = DependencyProperty.Register("Position", typeof(double),
            typeof(ScrollPosition), new PropertyMetadata(0d, (d, e) => ((ScrollPosition)d).Scroll((double)e.NewValue)));
        void Scroll(double offset) => viewer.ScrollToVerticalOffset(offset);
        protected override Freezable CreateInstanceCore() => new ScrollPosition(viewer);
    }
}
