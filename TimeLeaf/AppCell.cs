using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace TimeLeaf;
public partial class MainWindow
{
    void AppCell(Grid row, string name)
    {
        var label = catalog.Label(name);
        var panel = new DockPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        FrameworkElement badge;
        if (catalog.Icon(name) is ImageSource icon)
        {
            badge = new Image { Source = icon, Width = 26, Height = 26, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(badge, BitmapScalingMode.HighQuality);
        }
        else badge = new Border { Width = 26, Height = 26, Background = Mint, CornerRadius = new CornerRadius(7), Child = new TextBlock { Text = System.Globalization.StringInfo.GetNextTextElement(label), FontWeight = FontWeights.DemiBold, Foreground = Green, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        badge.Margin = new Thickness(0, 0, 12, 0); panel.Children.Add(badge);
        panel.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }); row.Children.Add(panel);
        row.MouseEnter += (_, _) => row.Background = ColorOf("#10116955"); row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            ShowMenu(() => { Header(catalog.Label(name)); Item("\uE70F", "修改显示名称…", () => RenameApp(name)); Item("\uE777", "恢复默认名称", () => catalog.Rename(name, "")); });
        };
    }
    void RenameApp(string name)
    {
        var box = new TextBox { Text = catalog.Label(name), MaxLength = 64, Margin = new Thickness(0, 12, 0, 16) };
        var layout = new StackPanel { Margin = new Thickness(24) }; layout.Children.Add(new TextBlock { Text = name + ".exe", Foreground = Muted }); layout.Children.Add(box);
        var save = new Button { Content = "保存名称", Background = Green, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true }; layout.Children.Add(save);
        var dialog = new Window { Title = "修改显示名称", Content = layout, Width = 380, SizeToContent = SizeToContent.Height, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, Background = ColorOf("#F1F8F5"), FontFamily = FontFamily, FontSize = 14 };
        save.Style = (Style)FindResource(typeof(Button)); dialog.Resources["Motion"] = Resources["Motion"]; save.Click += (_, _) => dialog.DialogResult = true; dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        if (dialog.ShowDialog() == true) catalog.Rename(name, box.Text);
    }
}