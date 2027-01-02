using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Taliesin.App;

/// <summary>Any colour, mixed from red, green and blue or typed as six hex digits.</summary>
public sealed class ColourPicker : StackPanel
{
    private const int Digits = 6;
    private readonly Border _sample = new() { Height = 32, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray };
    private readonly Slider[] _parts = new Slider[3];
    private bool _updating;

    /// <summary>The box for hex digits, with or without "#".</summary>
    public TextBox HexBox { get; } = new() { MaxLength = Digits + 1 };

    /// <summary>Enter was pressed on a valid colour.</summary>
    public event EventHandler? Submitted;

    public ColourPicker(string colour)
    {
        Spacing = 8;
        Children.Add(_sample);
        var names = new[] { "Red", "Green", "Blue" };
        for (var at = 0; at < names.Length; at++)
        {
            var slider = new Slider { Minimum = 0, Maximum = byte.MaxValue, SmallChange = 1, LargeChange = 16, TickFrequency = 1, IsSnapToTickEnabled = true };
            AutomationProperties.SetName(slider, names[at]);
            slider.PropertyChanged += (_, e) =>
            {
                if (e.Property == Slider.ValueProperty) Show(Mixed(), fromHex: false);
            };
            _parts[at] = slider;
            var label = new TextBlock { Text = names[at], Width = 48, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(label, Dock.Left);
            Children.Add(new DockPanel { Children = { label, slider } });
        }
        AutomationProperties.SetName(HexBox, "Hex colour");
        HexBox.TextChanged += (_, _) =>
        {
            if (TryRead(HexBox.Text, out var typed)) Show(typed, fromHex: true);
        };
        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (TryRead(HexBox.Text, out var _)) Submitted?.Invoke(this, EventArgs.Empty);
        };
        HexBox.GotFocus += (_, _) => Dispatcher.UIThread.Post(HexBox.SelectAll);
        Children.Add(HexBox);
        Show(TryRead(colour, out var start) ? start : Colors.Black, fromHex: false);
    }

    /// <summary>The colour as six hex digits in capitals, as a document stores it.</summary>
    public string Hex => $"{(byte)_parts[0].Value:X2}{(byte)_parts[1].Value:X2}{(byte)_parts[2].Value:X2}";

    private Color Mixed() => Color.FromRgb((byte)_parts[0].Value, (byte)_parts[1].Value, (byte)_parts[2].Value);

    private static bool TryRead(string? text, out Color colour)
    {
        var digits = text?.Trim().TrimStart('#') ?? string.Empty;
        var valid = uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) && digits.Length == Digits;
        colour = valid ? Color.FromUInt32(0xFF000000 | value) : default;
        return valid;
    }

    private void Show(Color colour, bool fromHex)
    {
        // Setting the sliders raises their own change, which would write over what is being typed.
        if (_updating) return;
        _updating = true;
        _parts[0].Value = colour.R;
        _parts[1].Value = colour.G;
        _parts[2].Value = colour.B;
        if (!fromHex) HexBox.Text = $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
        _sample.Background = new SolidColorBrush(colour);
        _updating = false;
    }
}
