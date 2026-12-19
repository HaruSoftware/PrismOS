using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismOS.Views.Controls;

public partial class ColorWheelPicker : UserControl
{
    private const int WheelSize = 220;

    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor),
        typeof(Color),
        typeof(ColorWheelPicker),
        new FrameworkPropertyMetadata(
            Colors.White,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedColorChanged));

    private double _hue;
    private double _saturation;
    private double _value = 1;
    private bool _updatingVisuals;
    private bool _updatingSelection;

    public ColorWheelPicker()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshPicker();
    }

    public Color SelectedColor
    {
        get => (Color)GetValue(SelectedColorProperty);
        set => SetValue(SelectedColorProperty, value);
    }

    private static void OnSelectedColorChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        var picker = (ColorWheelPicker)dependencyObject;
        if (!picker._updatingSelection)
        {
            picker.UpdateFromColor((Color)e.NewValue);
        }
    }

    private void UpdateFromColor(Color color)
    {
        (_hue, _saturation, _value) = RgbToHsv(color);
        RefreshPicker();
    }

    private void RefreshPicker()
    {
        if (!IsInitialized)
        {
            return;
        }

        _updatingVisuals = true;
        try
        {
            BrightnessSlider.Value = _value * 100;
            BrightnessLabel.Text = $"{Math.Round(_value * 100):0}%";
        }
        finally
        {
            _updatingVisuals = false;
        }

        RenderWheel();
        PositionMarker();
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVisuals)
        {
            return;
        }

        _value = BrightnessSlider.Value / 100;
        BrightnessLabel.Text = $"{Math.Round(_value * 100):0}%";
        RenderWheel();
        UpdateSelectedColor();
    }

    private void WheelImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        WheelImage.CaptureMouse();
        UpdateFromPointer(e.GetPosition(WheelImage));
        e.Handled = true;
    }

    private void WheelImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (WheelImage.IsMouseCaptured)
        {
            WheelImage.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void WheelImage_MouseMove(object sender, MouseEventArgs e)
    {
        if (WheelImage.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateFromPointer(e.GetPosition(WheelImage));
        }
    }

    private void WheelImage_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderWheel();
        PositionMarker();
    }

    private void UpdateFromPointer(Point point)
    {
        var width = WheelImage.ActualWidth;
        var height = WheelImage.ActualHeight;
        var radius = Math.Min(width, height) / 2;
        if (radius <= 0)
        {
            return;
        }

        var deltaX = point.X - width / 2;
        var deltaY = height / 2 - point.Y;
        var distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        _saturation = Math.Clamp(distance / radius, 0, 1);
        if (distance > 0.001)
        {
            _hue = PositiveModulo(Math.Atan2(deltaY, deltaX) / Math.Tau, 1);
        }

        PositionMarker();
        UpdateSelectedColor();
    }

    private void UpdateSelectedColor()
    {
        _updatingSelection = true;
        try
        {
            SetCurrentValue(SelectedColorProperty, HsvToRgb(_hue, _saturation, _value));
        }
        finally
        {
            _updatingSelection = false;
        }
    }

    private void RenderWheel()
    {
        var width = WheelSize;
        var height = WheelSize;

        var centerX = (width - 1) / 2d;
        var centerY = (height - 1) / 2d;
        var radius = Math.Min(width, height) / 2d - 1;
        var pixels = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            var deltaY = centerY - y;
            for (var x = 0; x < width; x++)
            {
                var deltaX = x - centerX;
                var distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
                var edgeCoverage = Math.Clamp(radius - distance + 0.5, 0, 1);
                if (edgeCoverage <= 0)
                {
                    continue;
                }

                var hue = PositiveModulo(Math.Atan2(deltaY, deltaX) / Math.Tau, 1);
                var saturation = Math.Clamp(distance / radius, 0, 1);
                var color = HsvToRgb(hue, saturation, _value);
                var offset = (y * width + x) * 4;
                pixels[offset] = color.B;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.R;
                pixels[offset + 3] = (byte)Math.Round(edgeCoverage * 255);
            }
        }

        var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        WheelImage.Source = bitmap;
    }

    private void PositionMarker()
    {
        var width = WheelSize;
        var height = WheelSize;
        var radius = Math.Min(width, height) / 2 - SelectionMarker.Width / 2;
        if (radius <= 0)
        {
            return;
        }

        var angle = _hue * Math.Tau;
        var centerX = width / 2 + Math.Cos(angle) * _saturation * radius;
        var centerY = height / 2 - Math.Sin(angle) * _saturation * radius;
        Canvas.SetLeft(SelectionMarker, centerX - SelectionMarker.Width / 2);
        Canvas.SetTop(SelectionMarker, centerY - SelectionMarker.Height / 2);
    }

    private static (double Hue, double Saturation, double Value) RgbToHsv(Color color)
    {
        var red = color.R / 255d;
        var green = color.G / 255d;
        var blue = color.B / 255d;
        var maximum = Math.Max(red, Math.Max(green, blue));
        var minimum = Math.Min(red, Math.Min(green, blue));
        var delta = maximum - minimum;

        var hue = delta == 0
            ? 0
            : maximum == red
                ? (green - blue) / delta
                : maximum == green
                    ? (blue - red) / delta + 2
                    : (red - green) / delta + 4;
        hue = PositiveModulo(hue / 6, 1);
        var saturation = maximum == 0 ? 0 : delta / maximum;
        return (hue, saturation, maximum);
    }

    private static Color HsvToRgb(double hue, double saturation, double value)
    {
        var sector = PositiveModulo(hue, 1) * 6;
        var index = (int)Math.Floor(sector);
        var fraction = sector - index;
        var p = value * (1 - saturation);
        var q = value * (1 - fraction * saturation);
        var t = value * (1 - (1 - fraction) * saturation);

        var (red, green, blue) = index switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q)
        };
        return Color.FromRgb(ToByte(red), ToByte(green), ToByte(blue));
    }

    private static double PositiveModulo(double value, double divisor) =>
        ((value % divisor) + divisor) % divisor;

    private static byte ToByte(double value) =>
        (byte)Math.Clamp(Math.Round(value * 255), 0, 255);
}
