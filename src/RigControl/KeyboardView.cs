using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using RigControl.Core;
using RigControl.Pages;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace RigControl.Controls;

/// <summary>
/// A keyboard's keys to pick from: a click picks one, Ctrl or Shift adds more. Each key fills from the bottom as deep as it has
/// to be pressed; a dot marks one that does something besides its own.
/// </summary>
public sealed class KeyboardView : Grid
{
    static readonly Brush Clear = new SolidColorBrush(Colors.Transparent), Face = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
        Depth = new SolidColorBrush(Color.FromArgb(56, 243, 242, 238)), Edge = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
        Picked = new SolidColorBrush(Color.FromArgb(255, 243, 242, 238));

    sealed record Key(KeyCap Cap, ToggleButton Button, Border Fill, TextBlock Mm, FrameworkElement Dot);

    readonly Canvas _canvas = new();
    readonly List<Key> _keys = [];
    PeripheralCard? _card;
    bool _iso;

    public KeyboardView()
    {
        Children.Add(_canvas);
        SizeChanged += (_, _) => Place();
    }

    public PeripheralCard? Card
    {
        get => _card;
        set
        {
            if (_card == value) return;
            if (_card is not null) _card.PropertyChanged -= OnCard;
            _card = value;
            if (_card is null) return;
            _card.PropertyChanged += OnCard;
            Build();
        }
    }

    void OnCard(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_iso != _card!.IsoLayout) Build();
        else Show();
    }

    void Build()
    {
        _canvas.Children.Clear();
        _keys.Clear();
        _iso = _card!.IsoLayout;
        foreach (var cap in _card.KeyCaps.OrderBy(c => c.Y).ThenBy(c => c.X)) // the order Tab goes through them
        {
            var fill = new Border { Background = Depth, VerticalAlignment = VerticalAlignment.Bottom };
            var label = new TextBlock { Text = cap.Label, FontSize = cap.Label.Length > 3 && cap.W <= 1 ? 8 : 10, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.Clip };
            var mm = new TextBlock { FontSize = 9, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center };
            var dot = new Border { Width = 5, Height = 5, CornerRadius = new(2.5), Background = Picked, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 1, 1, 0) };
            var face = new Grid { Background = Face, CornerRadius = new(4), Children = { fill, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, mm } }, dot } };
            var button = new ToggleButton
            {
                Content = face, Padding = new(0), MinWidth = 0, MinHeight = 0, CornerRadius = new(5), BorderThickness = new(1.5), Background = Clear,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            };
            // The picked look is the border; the theme's own would cover the fill.
            foreach (var state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
            {
                button.Resources[$"ToggleButtonBackground{state}"] = Clear;
                button.Resources[$"ToggleButtonForeground{state}"] = new SolidColorBrush(Colors.White);
                button.Resources[$"ToggleButtonBorderBrush{state}"] = Picked;
            }
            foreach (var state in new[] { "", "PointerOver", "Pressed" }) button.Resources[$"ToggleButtonBorderBrush{state}"] = Edge;
            button.Click += (_, _) => Pick(cap.Hid);
            _canvas.Children.Add(button);
            _keys.Add(new(cap, button, fill, mm, dot));
        }
        Place();
        Show();
    }

    static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    void Pick(byte hid)
    {
        var picked = _card!.PickedKeys;
        bool was = picked.Contains(hid);
        if (Down(VirtualKey.Control) || Down(VirtualKey.Shift)) _card.PickKeys(was ? picked.Where(k => k != hid) : picked.Append(hid));
        else _card.PickKeys(was && picked.Count == 1 ? [] : [hid]);
    }

    void Place()
    {
        if (_keys.Count == 0 || ActualWidth <= 0) return;
        double unit = Math.Min(46, ActualWidth / _keys.Max(k => k.Cap.X + k.Cap.W));
        foreach (var (cap, button, fill, mm, _) in _keys)
        {
            Canvas.SetLeft(button, cap.X * unit);
            Canvas.SetTop(button, cap.Y * unit * 1.1);
            button.Width = cap.W * unit - 2;
            button.Height = cap.H * unit * 1.1 - 2;
        }
        Height = _keys.Max(k => k.Cap.Y + k.Cap.H) * unit * 1.1;
        Show();
    }

    void Show()
    {
        if (_card is null) return;
        foreach (var (cap, button, fill, mm, dot) in _keys)
        {
            var depth = _card.KeyDepth(cap.Hid);
            var does = _card.KeyDoes(cap.Hid);
            button.IsChecked = _card.PickedKeys.Contains(cap.Hid);
            fill.Height = depth is double d && button.Height > 0 ? Math.Clamp(d / 4, 0, 1) * (button.Height - 3) : 0;
            mm.Text = depth is double v ? v.ToString("0.0") : "";
            mm.Visibility = depth is null ? Visibility.Collapsed : Visibility.Visible;
            dot.Visibility = does.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var about = string.Join("\n", new[] { cap.Label, depth is double mmDeep ? $"Actuation {mmDeep:0.0} mm" : "" }.Concat(does).Where(t => t != ""));
            if (ToolTipService.GetToolTip(button) as string == about) continue;
            ToolTipService.SetToolTip(button, about);
            AutomationProperties.SetName(button, about.Replace("\n", ", "));
        }
    }
}
