using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Islet.Controls;
using Islet.Services;

namespace Islet.Views;

/// <summary>Everything that pops up for a moment: levels, charging, devices, tracks, notifications.</summary>
internal sealed class AlertView : IslandView
{
    private readonly LevelBar _bar = new() { Height = 6 };
    private readonly Icon _icon = new() { Size = 18 };
    private readonly TextBlock _value = Ui.Digits("", 13, Ui.White);
    private readonly Action _dismiss;

    public Alert Alert { get; private set; }

    public AlertView(Model model, Alert alert, Action dismiss) : base(model)
    {
        Alert = alert;
        _dismiss = dismiss;
        Height = model.Settings.Height;
        Width = Base;
        switch (alert.Kind)
        {
            case AlertKind.Volume or AlertKind.Brightness: BuildLevel(); break;
            case AlertKind.Charging or AlertKind.Unplugged or AlertKind.LowBattery: BuildBattery(); break;
            case AlertKind.CapsLock or AlertKind.NumLock: BuildLock(); break;
            case AlertKind.Device: BuildDevice(); break;
            case AlertKind.Track: BuildTrack(); break;
            case AlertKind.TimerDone: BuildTimer(); break;
            default: BuildNotification(); break;
        }
    }

    private double Base => CompactView.WidthFor(Model.Settings);
    private double IconInset => Height / 2 - 6;

    public override double? Radius => Alert.Kind is AlertKind.Notification or AlertKind.TimerDone ? 30 : null;
    public override Placement? Art => Alert.Kind == AlertKind.Track ? new(8, 6.5, Height - 13, (Height - 13) * 0.27) : null;
    public override Placement? Equalizer => Alert.Kind == AlertKind.Track ? new(13, Height / 2 - 8, 18) : null;

    /// <summary>Takes over from the previous alert without a transition when only the number changed.</summary>
    public bool TryUpdate(Alert next)
    {
        if (next.Kind != Alert.Kind || next.Kind is not (AlertKind.Volume or AlertKind.Brightness)) return false;
        Alert = next;
        ShowLevel(animate: true);
        return true;
    }

    private void BuildLevel()
    {
        Width = Math.Max(Base, 236);
        Middle(_icon, IconInset);
        _bar.Width = Width - IconInset - 18 - 12 - 54;
        Middle(_bar, IconInset + 30);
        _value.Width = 38;
        _value.TextAlignment = TextAlignment.Right;
        Middle(_value, right: 15);
        ShowLevel(animate: false);
    }

    private void ShowLevel(bool animate)
    {
        bool off = Alert.Kind == AlertKind.Volume && Alert.On;
        _icon.Data = Alert.Kind == AlertKind.Brightness ? Icons.Sun
            : off || Alert.Level <= 0 ? Icons.VolumeOff
            : Alert.Level < 0.4 ? Icons.VolumeLow : Icons.VolumeHigh;
        _icon.Fill = off ? Ui.Of(Ui.Red) : Ui.White;
        _bar.Opacity = off ? 0.45 : 1;
        _bar.Set(Alert.Level, animate);
        _value.Text = $"{Math.Round(Alert.Level * 100)}";
    }

    private void BuildBattery()
    {
        bool low = Alert.Kind == AlertKind.LowBattery, charging = Alert.Kind == AlertKind.Charging;
        var color = low ? Ui.Red : charging ? Ui.Green : Alert.Level <= Model.Settings.LowBatteryPercent / 100d ? Ui.Red : Palette.Neutral;
        var glyph = new BatteryGlyph();
        glyph.Set(Alert.Level, color);
        var percent = Ui.Digits($"{Math.Round(Alert.Level * 100)}%", 13.5, Ui.Of(color));
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { percent, glyph } };
        glyph.Margin = new Thickness(6, 0, 0, 0);
        var title = Ui.Text(Alert.Title, 13.5, weight: FontWeights.SemiBold);
        Width = Math.Clamp(WidthOf(title) + WidthOf(right) + 96, Math.Max(Base, 250), MaxPill);
        Middle(title, 16);
        Middle(right, right: 14);
    }

    private void BuildLock()
    {
        _icon.Data = Alert.Kind == AlertKind.CapsLock ? Icons.Caps : Icons.Num;
        _icon.Fill = Alert.On ? Ui.Of(Ui.Green) : Ui.Secondary;
        _icon.Size = 17;
        Pill(_icon, Ui.Text(Alert.Title, 13.5, weight: FontWeights.SemiBold), Ui.Text(Alert.On ? "On" : "Off", 13.5, Alert.On ? Ui.Of(Ui.Green) : Ui.Secondary, FontWeights.SemiBold));
    }

    private void BuildDevice()
    {
        _icon.Data = Alert.On ? Icons.Headphones : Icons.Speaker;
        Pill(_icon, Ui.Text(Alert.Title, 13.5, weight: FontWeights.SemiBold), Ui.Text(Alert.Detail, 13, Ui.Of(Ui.Green), FontWeights.SemiBold));
    }

    private void Pill(FrameworkElement icon, TextBlock title, FrameworkElement trailing)
    {
        double fixedWidth = IconInset + 28 + 28 + WidthOf(trailing) + 16;
        title.MaxWidth = MaxPill - fixedWidth;
        Width = Math.Clamp(fixedWidth + WidthOf(title), Base, MaxPill);
        Middle(icon, IconInset);
        Middle(title, IconInset + 28);
        Middle(trailing, right: 16);
    }

    private void BuildTrack() => AddSong(Alert.Title, Alert.Detail, Base);

    private void BuildNotification()
    {
        var toast = Alert.Payload as Toast;
        (Width, Height) = (376, 74);
        FrameworkElement icon = toast?.Icon is { } image
            ? new Image { Source = image, Width = 40, Height = 40, Stretch = Stretch.Uniform }
            : new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(11), Background = Ui.Fill, Child = new Icon { Data = Icons.Bell, Size = 21 } };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        Middle(icon, 18);

        var title = Ui.Text(Alert.Title, 14, weight: FontWeights.SemiBold);
        var body = Ui.Text(Alert.Detail, 13, Ui.Secondary);
        var app = Ui.Text(toast?.App ?? "", 11.5, Ui.Secondary);
        app.MaxWidth = 90;
        double textWidth = Width - 72 - 20;
        title.MaxWidth = Math.Max(80, textWidth - WidthOf(app) - 8);
        body.MaxWidth = textWidth;
        body.Margin = new Thickness(0, 1, 0, 0);
        var text = new StackPanel { Children = { title } };
        if (Alert.Detail.Length > 0) text.Children.Add(body);
        Middle(text, 72);
        Children.Add(app.AtRight(20, 18));
    }

    private void BuildTimer()
    {
        (Width, Height) = (336, 76);
        var badge = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(21), Background = Ui.Of(Ui.Orange, 0.22), Child = new Icon { Data = Icons.Bell, Size = 22, Fill = Ui.Of(Ui.Orange) } };
        Middle(badge, 17);
        Middle(new StackPanel
        {
            Children =
            {
                Ui.Text("Time's up", 15, weight: FontWeights.SemiBold),
                Ui.Digits($"{Alert.Detail} timer", 13, Ui.Of(Ui.Orange), FontWeights.Medium),
            },
        }, 71);
        Middle(Ui.Button(Icons.Repeat, 42, 19, "Repeat timer", () => { _dismiss(); Model.StartTimer(Model.Timer.Duration); }, Ui.Of(Ui.Orange), Ui.Of(Ui.Orange, 0.22)), right: 67);
        Middle(Ui.Button(Icons.Close, 42, 17, "Dismiss", _dismiss, background: Ui.Fill), right: 17);
    }

    public override bool OnClick()
    {
        switch (Alert.Kind)
        {
            case AlertKind.TimerDone:
                _dismiss();
                return true;
            case AlertKind.Notification:
                if (Alert.Payload is Toast { AppId.Length: > 0 } toast) AppLauncher.Activate(toast.AppId);
                _dismiss();
                return true;
            case AlertKind.Track:
                return false;
            default:
                _dismiss();
                return true;
        }
    }
}
