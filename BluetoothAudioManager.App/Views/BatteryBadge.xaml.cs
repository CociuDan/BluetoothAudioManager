using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BluetoothAudioManager.Core.Enums;
using BluetoothAudioManager.Core.Helpers;
using BluetoothAudioManager.Core.Models;

namespace BluetoothAudioManager.App.Views;

public partial class BatteryBadge : UserControl
{
    private static readonly Brush GoodBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
    private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(0xEA, 0xB3, 0x08));
    private static readonly Brush LowBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));
    private static readonly Brush LightText = Brushes.White;
    private static readonly Brush DarkText = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));

    public BatteryBadge()
    {
        InitializeComponent();
    }

    /// <summary>Text shown before the level, for when one picture covers several batteries.</summary>
    public string? Label { get; set; }

    /// <summary>Whether the badge stays, plain and with only its label, while the level isn't known. Otherwise it's hidden.</summary>
    public bool AlwaysShowsLabel { get; set; }

    /// <summary>How wide the badge is. It's 72 unless set, which fits a letter and 100%.</summary>
    public double BadgeWidth
    {
        set => Badge.Width = value;
    }

    public void Show(TrackedBattery battery, DateTimeOffset now)
    {
        if (battery.PercentAt(now) is not { } percent)
        {
            Clear();
            return;
        }

        var band = BatteryBands.FromPercent(percent);
        var text = band == BatteryBand.Warning ? DarkText : LightText;

        Badge.Background = band switch
        {
            BatteryBand.Good => GoodBrush,
            BatteryBand.Warning => WarningBrush,
            _ => LowBrush,
        };
        Badge.BorderThickness = new Thickness(0);
        PercentText.Foreground = text;
        PercentText.Text = Label is null ? $"{percent}%" : $"{Label} {percent}%";
        ChargingIcon.Visibility = battery.IsChargingAt(now) ? Visibility.Visible : Visibility.Collapsed;
        BadgeArea.Visibility = Visibility.Visible;
    }

    /// <summary>Takes the level away, once it's not known or too old to trust.</summary>
    public void Clear()
    {
        ChargingIcon.Visibility = Visibility.Collapsed;
        BadgeArea.Visibility = AlwaysShowsLabel ? Visibility.Visible : Visibility.Collapsed;
        if (!AlwaysShowsLabel)
            return;

        // By resource, so the plain badge follows the theme.
        Badge.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        Badge.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        Badge.BorderThickness = new Thickness(1);
        PercentText.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        PercentText.Text = Label;
    }
}
