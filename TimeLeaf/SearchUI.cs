using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace TimeLeaf;

public partial class MainWindow
{
    void ClearAppSearch(object sender, RoutedEventArgs e)
    {
        Search.Clear();
        Search.Focus();
        e.Handled = true;
    }

    void SearchKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && Search.Text.Length > 0)
            ClearAppSearch(sender, e);
    }

    static DoubleAnimation FilterMotion(double target, int milliseconds) => new()
    {
        To = target,
        Duration = TimeSpan.FromMilliseconds(milliseconds),
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
    };

    void FilterEnter(object sender, MouseEventArgs e) => WashFilter(sender, 1);
    void FilterLeave(object sender, MouseEventArgs e) => WashFilter(sender, 0);

    static void WashFilter(object sender, double opacity)
    {
        if (sender is not FrameworkElement { TemplatedParent: Control owner } ||
            owner.Template?.FindName("Wash", owner) is not Border wash) return;
        if (SystemParameters.ClientAreaAnimation)
            wash.BeginAnimation(OpacityProperty, FilterMotion(opacity, 150));
        else
        {
            wash.BeginAnimation(OpacityProperty, null);
            wash.Opacity = opacity;
        }
    }

    void FilterPress(object sender, MouseButtonEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation || sender is not FrameworkElement face) return;
        // Animate the surface only. The popup anchor and mouse capture remain stationary.
        var scale = new ScaleTransform();
        face.RenderTransform = scale;
        var press = FilterMotion(.955, 90);
        press.AutoReverse = true;
        press.FillBehavior = FillBehavior.Stop;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, press);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, press);
    }

    void OrderPopupOpened(object? sender, EventArgs e)
    {
        // A WPF Popup lives in its own presentation source. Use the same cached blur
        // as the main glass panels without attempting a cross-window TranslatePoint.
        if (Order.Template?.FindName("FrostedMenu", Order) is not Border glass) return;
        glass.Background = frost && blur != null
            ? new ImageBrush(blur) { Stretch = Stretch.UniformToFill, Opacity = (255 - tint) / 330d }
            : null;
        if (glass.Parent is not Grid panel || !SystemParameters.ClientAreaAnimation) return;
        var slide = new TranslateTransform();
        panel.RenderTransform = slide;
        var enter = FilterMotion(0, 180);
        enter.From = -5;
        enter.FillBehavior = FillBehavior.Stop;
        slide.BeginAnimation(TranslateTransform.YProperty, enter);
        var fade = FilterMotion(1, 150);
        fade.From = .25;
        fade.FillBehavior = FillBehavior.Stop;
        panel.BeginAnimation(OpacityProperty, fade);
    }
}
