namespace ArtVault.Desktop.Storage;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using ArtVault.Domain;

public sealed class UnavailableDataRootWindow : Window
{
    public enum ActionKind { Retry, ChooseLocation, RestoreBackup, Close }

    public ActionKind Selected { get; private set; } = ActionKind.Close;

    public UnavailableDataRootWindow(string missingPath, string? details, AppKind kind)
    {
        _ = kind;
                var accent = Color.FromRgb(0xC8, 0xA9, 0x6E);
        var bg = Color.FromRgb(0x09, 0x0A, 0x0C);
        var surface = Color.FromRgb(0x12, 0x13, 0x18);
        var surfaceLift = Color.FromRgb(0x17, 0x18, 0x1D);
        var border = Color.FromRgb(0x29, 0x2B, 0x33);
        var ivory = Color.FromRgb(0xE6, 0xE0, 0xD4);
        var muted = Color.FromRgb(0x8A, 0x8A, 0x96);
        var textBody = Color.FromRgb(0xC4, 0xC4, 0xCC);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MinHeight = 360;
        MaxHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Title = "ArtVault";
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); }
        catch { /* optional */ }

        var outer = new Border
        {
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xB8, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(12),
            Effect = new DropShadowEffect
            {
                BlurRadius = 32,
                ShadowDepth = 0,
                Opacity = 0.55,
                Color = Colors.Black
            }
        };

        var root = new DockPanel();

        var titleBar = new Border
        {
            Height = 46,
            Background = new SolidColorBrush(surface),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(12, 12, 0, 0)
        };
        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleGrid.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 1 && e.OriginalSource is not Button) DragMove();
        };

        var brand = new TextBlock
        {
            Text = "ARTVAULT",
            FontFamily = UiFonts.DisplayLight,
            FontSize = 14,
            Foreground = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 0, 0)
        };
        Grid.SetColumn(brand, 0);
        titleGrid.Children.Add(brand);

        var closePath = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M3 3l6 6M9 3L3 9"),
            Stroke = new SolidColorBrush(Color.FromRgb(0x73, 0x78, 0x89)),
            StrokeThickness = 1.25,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 11,
            Height = 11,
            Stretch = Stretch.Uniform
        };
        var close = new Button
        {
            Content = closePath,
            Width = 40,
            Height = 32,
            Margin = new Thickness(0, 0, 6, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand
        };
        close.Click += (_, _) => { Selected = ActionKind.Close; DialogResult = true; Close(); };
        close.MouseEnter += (_, _) =>
        {
            close.Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x78, 0x24, 0x2A));
            closePath.Stroke = Brushes.WhiteSmoke;
        };
        close.MouseLeave += (_, _) =>
        {
            close.Background = Brushes.Transparent;
            closePath.Stroke = new SolidColorBrush(Color.FromRgb(0x73, 0x78, 0x89));
        };
        Grid.SetColumn(close, 1);
        titleGrid.Children.Add(close);
        titleBar.Child = titleGrid;
        DockPanel.SetDock(titleBar, Dock.Top);
        root.Children.Add(titleBar);

        var body = new StackPanel { Margin = new Thickness(30, 22, 30, 24) };
        body.Children.Add(new TextBlock
        {
            Text = "Каталог данных недоступен",
            FontFamily = UiFonts.DisplayLight,
            FontSize = 30,
            Foreground = new SolidColorBrush(ivory),
            Margin = new Thickness(0, 0, 0, 10)
        });
        body.Children.Add(new TextBlock
        {
            Text = details ??
                   "Подключите диск и нажмите «Повторить», либо выберите другое расположение. Пустые коллекции на системном диске не создаются автоматически.",
            FontFamily = UiFonts.Ui,
            FontSize = 13.5,
            LineHeight = 20,
            Foreground = new SolidColorBrush(textBody),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 18)
        });

        var card = new Border
        {
            Background = new SolidColorBrush(surfaceLift),
            BorderBrush = new SolidColorBrush(border),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(16, 14, 16, 14),
            Margin = new Thickness(0, 0, 0, 18)
        };
        var cardStack = new StackPanel();
        cardStack.Children.Add(new TextBlock
        {
            Text = "Ожидаемый путь",
            FontFamily = UiFonts.UiSemiBold,
            FontSize = 12,
            Foreground = new SolidColorBrush(muted),
            Margin = new Thickness(0, 0, 0, 6)
        });
        cardStack.Children.Add(new TextBlock
        {
            Text = missingPath,
            FontFamily = UiFonts.Ui,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(textBody),
            TextWrapping = TextWrapping.Wrap,
            ToolTip = missingPath
        });
        card.Child = cardStack;
        body.Children.Add(card);

        void AddPrimary(string label, ActionKind k)
        {
            var b = new Button
            {
                Content = label,
                Height = 44,
                Margin = new Thickness(0, 0, 0, 10),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(accent),
                Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x14, 0x08)),
                FontFamily = UiFonts.UiSemiBold,
                FontSize = 13.5,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            b.Click += (_, _) => { Selected = k; DialogResult = true; Close(); };
            body.Children.Add(b);
        }

        void AddOutline(string label, ActionKind k)
        {
            var b = new Button
            {
                Content = label,
                Height = 44,
                Margin = new Thickness(0, 0, 0, 10),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Foreground = new SolidColorBrush(ivory),
                FontFamily = UiFonts.UiSemiBold,
                FontSize = 13.5,
                BorderBrush = new SolidColorBrush(border),
                BorderThickness = new Thickness(1)
            };
            b.Click += (_, _) => { Selected = k; DialogResult = true; Close(); };
            body.Children.Add(b);
        }

        AddPrimary("Повторить", ActionKind.Retry);
        AddOutline("Выбрать расположение…", ActionKind.ChooseLocation);
        AddOutline("Восстановить из резервной копии…", ActionKind.RestoreBackup);

        var closeApp = new Button
        {
            Content = "Закрыть приложение",
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontFamily = UiFonts.Ui,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(muted),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
            Padding = new Thickness(8, 4, 8, 4)
        };
        closeApp.Click += (_, _) => { Selected = ActionKind.Close; DialogResult = true; Close(); };
        body.Children.Add(closeApp);

        root.Children.Add(body);
        outer.Child = root;
        Content = outer;
    }
}
