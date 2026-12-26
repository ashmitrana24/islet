using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Islet.Controls;

/// <summary>Colours (iOS dark-mode system palette) and small builders shared by every view.</summary>
internal static class Ui
{
    public static readonly Rgb Green = new(0x30, 0xD1, 0x58), Orange = new(0xFF, 0x9F, 0x0A), Red = new(0xFF, 0x45, 0x3A), Yellow = new(0xFF, 0xD6, 0x0A);
    public static readonly Brush White = Frozen(Colors.White);
    public static readonly Brush Secondary = Frozen(Color.FromRgb(0x9A, 0x9A, 0xA1));
    public static readonly Brush Track = Frozen(Color.FromArgb(0x38, 255, 255, 255));
    public static readonly Brush Fill = Frozen(Color.FromArgb(0x24, 255, 255, 255));

    public static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    public static Brush Of(Rgb c, double alpha = 1) => Frozen(Color.FromArgb((byte)Math.Round(alpha * 255), c.R, c.G, c.B));
    public static Color ToColor(this Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    public static TextBlock Text(string text, double size, Brush? brush = null, FontWeight? weight = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush ?? White,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Digits that keep their width as they change, so timers don't jitter.</summary>
    public static TextBlock Digits(string text, double size, Brush? brush = null, FontWeight? weight = null)
    {
        var t = Text(text, size, brush, weight ?? FontWeights.SemiBold);
        t.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
        t.TextTrimming = TextTrimming.None;
        return t;
    }

    public static Button Button(Geometry icon, double box, double iconSize, string name, Action click, Brush? brush = null, Brush? background = null)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.FindResource("IslandButton"),
            Width = box,
            Height = box,
            Content = new Icon { Data = icon, Size = iconSize, Fill = brush ?? White },
            Background = background ?? Brushes.Transparent,
            Tag = box / 2,
        };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    public static T At<T>(this T e, double left, double top) where T : UIElement
    {
        Canvas.SetLeft(e, left);
        Canvas.SetTop(e, top);
        return e;
    }

    public static T AtRight<T>(this T e, double right, double top) where T : UIElement
    {
        Canvas.SetRight(e, right);
        Canvas.SetTop(e, top);
        return e;
    }
}

/// <summary>Draws one of <see cref="Icons"/> at a given size.</summary>
internal sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Icon),
        new FrameworkPropertyMetadata(Ui.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Size { get => Width; set => Width = Height = value; }

    public Icon()
    {
        Size = 16;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Data is null || ActualWidth <= 0) return;
        dc.PushTransform(new ScaleTransform(ActualWidth / 256, ActualHeight / 256));
        dc.DrawGeometry(Fill, null, Data);
        dc.Pop();
    }
}
