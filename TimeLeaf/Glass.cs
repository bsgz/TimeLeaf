using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using Microsoft.Win32;
namespace TimeLeaf;

// Sample one shared, pre-blurred wallpaper. Text and icons stay sharp.
public sealed class Glass : Border
{
    public bool Dark { get; set; }
    Point origin;
    public Glass()
    {
        CornerRadius = new CornerRadius(16);
        LayoutUpdated += (_, _) =>
        {
            if (!IsVisible || Window.GetWindow(this) is not MainWindow w) return;
            var p = TranslatePoint(default, w.Scenery);
            if (origin != p) { origin = p; InvalidateVisual(); }
        };
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (Window.GetWindow(this) is not MainWindow w || ActualWidth < 2 || ActualHeight < 2) return;
        var rect = new Rect(.5, .5, ActualWidth - 1, ActualHeight - 1); double r = CornerRadius.TopLeft;
        if (w.frost && w.blur != null)
        {
            var img = w.blur; double scale = Math.Max(w.Scenery.ActualWidth / img.PixelWidth, w.Scenery.ActualHeight / img.PixelHeight);
            if (scale > 0)
            {
                var area = new Rect((origin.X - w.Scenery.ActualWidth / 2) / scale + img.PixelWidth / 2, (origin.Y - w.Scenery.ActualHeight / 2) / scale + img.PixelHeight / 2, ActualWidth / scale, ActualHeight / scale);
                var brush = new ImageBrush(img) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area, Stretch = Stretch.Fill };
                dc.DrawRoundedRectangle(brush, null, rect, r, r);
            }
        }
        var tint = Dark ? Color.FromArgb(222, 11, 89, 75) : Color.FromArgb(w.frost ? w.tint : (byte)245, 255, 255, 255);
        dc.DrawRoundedRectangle(new SolidColorBrush(tint), new Pen(new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), 1), rect, r, r);
    }
}
public partial class MainWindow
{
    internal BitmapSource? blur;
    internal bool frost = true;
    internal byte tint = 190;

    string Wallpaper => storage.Latest("wallpaper.jpg");
    string SettingsPath => storage.Latest("appearance.txt");
    void LoadLook()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var s = File.ReadAllLines(SettingsPath); frost = s[0] != "off";
                if (s.Length > 1 && byte.TryParse(s[1], out byte a)) tint = Math.Clamp(a, (byte)148, (byte)235);
            }
            if (File.Exists(Wallpaper) && new FileInfo(Wallpaper).Length > 0) { SetPhoto(Photo(Wallpaper)); return; }
        }
        catch (Exception) { }
        DefaultPhoto();
    }
    void DefaultPhoto() => SetPhoto(new BitmapImage(new Uri("pack://application:,,,/Hills.jpg")));
    static BitmapImage Photo(string path)
    {
        using var file = File.OpenRead(path);
        var img = new BitmapImage(); img.BeginInit(); img.StreamSource = file; img.CacheOption = BitmapCacheOption.OnLoad; img.DecodePixelWidth = 1920; img.EndInit(); img.Freeze(); return img;
    }
    void SetPhoto(BitmapSource source)
    {
        Scenery.Background = new ImageBrush(source) { Stretch = Stretch.UniformToFill };
        double fit = Math.Min(720d / source.PixelWidth, 720d / source.PixelHeight);
        int w = Math.Max(1, (int)(source.PixelWidth * fit)), h = Math.Max(1, (int)(source.PixelHeight * fit));
        var picture = new DrawingVisual(); using (var pen = picture.RenderOpen()) pen.DrawImage(source, new Rect(-8, -8, w + 16, h + 16));
        var surface = new DrawingVisual(); using (var pen = surface.RenderOpen()) pen.DrawRectangle(new VisualBrush(picture), null, new Rect(-8, -8, w + 16, h + 16));
        var layer = new Border { Width = w + 32, Height = h + 32, Background = new VisualBrush(surface), Effect = new BlurEffect { Radius = 16, RenderingBias = RenderingBias.Performance } };
        layer.Measure(new Size(w + 32, h + 32)); layer.Arrange(new Rect(-16, -16, w + 32, h + 32)); layer.UpdateLayout();
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); result.Render(layer); result.Freeze(); blur = result;
        Redraw(Scenery);
    }
    static void Redraw(DependencyObject visual)
    {
        if (visual is Glass g) g.InvalidateVisual();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++) Redraw(VisualTreeHelper.GetChild(visual, i));
    }
    async void ChoosePhoto()
    {
        var picker = new OpenFileDialog { Filter = "背景图片|*.jpg;*.jpeg;*.png;*.bmp", Title = "选择时叶背景" }; if (picker.ShowDialog(this) != true) return;
        try
        {
            var path = picker.FileName;
            var photo = await System.Threading.Tasks.Task.Run(() => Photo(path));
            SetPhoto(photo); Enter(Body, 0); SaveWallpaper(photo); RenderStatus();
        }
        catch (Exception ex) { Problem(ex.Message); }
    }
    static void Enter(FrameworkElement el, double distance)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var move = new TranslateTransform(); el.RenderTransform = move;
        var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(360)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(280)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }
}