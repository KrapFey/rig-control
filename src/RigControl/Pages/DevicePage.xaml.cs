using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using RigControl.Core;

namespace RigControl.Pages;

/// <summary>All settings of one device, shown beside the list on the Devices page.</summary>
public sealed partial class DevicePage : Page
{
    string? _key;
    PeripheralCard? _card;

    internal PeripheralCard? Card => _card;
    /// <summary>What a section of the settings is about came into use: the device turns to it.</summary>
    internal event Action<string>? About;
    /// <summary>Another tab, or a value on the card.</summary>
    internal event Action? Moved;

    public DevicePage()
    {
        InitializeComponent();
        GotFocus += (_, e) =>
        {
            for (var at = e.OriginalSource as DependencyObject; at is not null && at != this; at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
                if (at is FrameworkElement { Tag: string tag } && tag.StartsWith("at:")) { About?.Invoke(tag[3..]); return; }
            if (_card?.OnLighting == true) About?.Invoke("lights");
        };
    }

    /// <summary>The settings can be seen; until then the microphone isn't listened to.</summary>
    internal bool Shown { get; set { if (field == value) return; field = value; if (!value) { _metering?.Cancel(); _metering = null; } else if (_card is not null) StartMeter(); } }

    CancellationTokenSource? _metering;
    /// <summary>Shows the microphone's level while the page is open. Opening it can take a moment, so not on the UI thread.</summary>
    async void StartMeter()
    {
        if (_card?.InputMeter is not { } device) return;
        _metering = new();
        var stop = _metering.Token;
        InputMeter? meter = null;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try { meter = await Task.Run(() => InputMeter.Open(device)); } catch { } // not there yet, or in exclusive use
                for (int i = 0; !stop.IsCancellationRequested; i++)
                {
                    await Task.Delay(50);
                    if (_card is { } card) card.Level = meter?.Decibels ?? InputMeter.Floor;
                    if ((meter is null && i > 40) || meter?.Stopped == true) break; // a replug or a new sample rate ends it: open it again
                }
                meter?.Dispose();
                meter = null;
            }
        }
        finally { meter?.Dispose(); }
    }

    // Not by Loaded: that comes only once the settings show, and the labels beside the device need its card before.
    bool _on;
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _key = e.Parameter as string; _on = true;
        App.Instance!.Peripherals.Changed += OnChanged; App.Instance.Peripherals.Watch(true); Build();
    }
    protected override void OnNavigatedFrom(NavigationEventArgs e) => End();
    /// <summary>The page is left.</summary>
    internal void End()
    {
        if (!_on) return; _on = false; Shown = false;
        App.Instance!.Peripherals.Changed -= OnChanged; App.Instance.Peripherals.Watch(false);
    }

    void Build()
    {
        var hub = App.Instance!.Peripherals;
        var device = hub.Devices.FirstOrDefault(d => d.Key == _key);
        if (device is null) { Gone.Visibility = Visibility.Visible; CardHost.Content = null; _card = null; Moved?.Invoke(); return; }
        Gone.Visibility = Visibility.Collapsed;
        _card = new PeripheralCard(device, hub.States.GetValueOrDefault(device.Key));
        _card.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PeripheralCard.Tabs)) ShowTabs(); if (e.PropertyName is null or "" or nameof(PeripheralCard.GeneralTab) or nameof(PeripheralCard.Dpi)) Moved?.Invoke(); };
        CardHost.Content = _card;
        ShowTabs();
        Moved?.Invoke();
    }

    SelectorBar? _tabs;
    void Tabs_Loaded(object sender, RoutedEventArgs e)
    {
        _tabs = (SelectorBar)sender;
        ShowTabs();
    }

    /// <summary>Shows a section: its tab, scrolled to where it starts.</summary>
    internal void Open(string tab, string section)
    {
        if (_card is null) return;
        if (_card.Tabs.Contains(tab)) { _card.Tab = tab; ShowTabs(); }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Find(CardHost, "at:" + section)?.StartBringIntoView(new() { VerticalAlignmentRatio = 0, VerticalOffset = 16, AnimationDesired = Scene.Motion.On })); // once the panel has its size
        static FrameworkElement? Find(DependencyObject at, string tag)
        {
            if (at is FrameworkElement { Visibility: Visibility.Visible } e && (string?)(e.Tag as string) == tag) return e;
            if (at is UIElement { Visibility: Visibility.Collapsed }) return null;
            for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(at); i++) if (Find(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(at, i), tag) is { } found) return found;
            return null;
        }
    }

    void ShowTabs()
    {
        if (_tabs is null || _card is null) return;
        if (!_tabs.Items.Select(i => i.Text).SequenceEqual(_card.Tabs))
        {
            _tabs.Items.Clear();
            foreach (var t in _card.Tabs) _tabs.Items.Add(new SelectorBarItem { Text = t, Margin = new(-1.5, 0, -1.5, 0) } /* five tabs fit the smallest window */);
        }
        _tabs.SelectedItem = _tabs.Items.FirstOrDefault(i => i.Text == _card.Tab);
        ShowLighting();
    }

    void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_card is null || sender.SelectedItem is not { } item) return;
        _card.Tab = item.Text; item.StartBringIntoView();
        ShowLighting();
    }

    void ShowLighting()
    {
        bool on = _card is { OnLighting: true, LightingKey: not null };
        LightHost.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) LightHost.Content = null; // it follows every frame while it's there
        else if (LightHost.Content is null) LightHost.Navigate(typeof(LightingPage), LightingPage.Only + _card!.LightingKey);
    }

    void OnChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        var hub = App.Instance!.Peripherals;
        if (_card is not null && hub.Devices.Any(d => d.Key == _key)) _card.Update(hub.States.GetValueOrDefault(_key!));
        else Build(); // unplugged, or plugged back in
    });

    // Device settings are only written for changes the user makes. While a card is being set up, a slider can
    // get its value before its range (5000 DPI clamped to the default maximum of 100), and that must never
    // reach the mouse: so ignore value changes unless the control has focus (being dragged, clicked, typed in).
    void Slider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (sender is not Slider { FocusState: not FocusState.Unfocused, DataContext: PeripheralCard card } s) return;
        switch (s.Tag as string)
        {
            case "dpi": card.Dpi = e.NewValue; break;
            case "sleep": card.SleepMinutes = e.NewValue; break;
            case "lowbat": card.LowBattery = e.NewValue; break;
            case "sidetone" or "micvolume" or "inactive" or "actuation" or "lbright" or "lspeed" or "lhue" or "lsat" or "backlight" or "fanrpm": card.Set((string)s.Tag, e.NewValue); break;
        }
    }

    // A NumberBox keeps focus on the text box inside it, so its own FocusState reads Unfocused even while you type.
    // Instead: once you've focused a box (clicked or tabbed into it), its committed values (Enter or clicking away) count.
    readonly HashSet<NumberBox> _touched = [];
    void Number_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is NumberBox box) _touched.Add(box);
    }

    void Dpi_NumberChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_touched.Contains(sender) || sender.DataContext is not PeripheralCard card || double.IsNaN(args.NewValue)) return;
        card.Dpi = args.NewValue;
    }

    void Stage_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_touched.Contains(sender) || sender.DataContext is not StageVm stage || double.IsNaN(args.NewValue)) return;
        stage.Value = args.NewValue;
    }

    // A choice clicked in an open list arrives while the list has focus, not the box: an open list counts as the user's.
    static bool Picked(ComboBox box) => box.FocusState != FocusState.Unfocused || box.IsDropDownOpen;

    void HeadsetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: PeripheralCard card, SelectedIndex: >= 0 } box && Picked(box))
            card.Set((string)box.Tag, box.SelectedIndex);
    }

    void HeadsetToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch { FocusState: not FocusState.Unfocused, DataContext: PeripheralCard card } t)
            card.Set((string)t.Tag, t.IsOn ? 1 : 0);
    }

    void Poll_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: PeripheralCard card } box && Picked(box)) card.PollIndex = box.SelectedIndex;
    }

    async void ScreenPicture_Click(object sender, RoutedEventArgs e)
    {
        if (_card is not { } card) return;
        try
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { CommitButtonText = "Use this" };
            foreach (var type in new[] { ".gif", ".png", ".jpg", ".jpeg", ".bmp" }) picker.FileTypeFilter.Add(type);
            if (await picker.PickSingleFileAsync() is not { Path: var path }) return;
            await Task.Run(() => KeyboardScreen.SetPicture(path));
            card.PictureNote = $"{System.IO.Path.GetFileName(path)} is on the keyboard's screen.";
        }
        catch (Exception x)
        {
            AppConfig.Log?.Invoke($"keyboard screen: {x.Message}");
            card.PictureNote = "That file couldn't be used. Choose a GIF, PNG, JPEG or BMP picture.";
        }
    }

    void ResetKeys_Click(object sender, RoutedEventArgs e) => _card?.ResetKeys();

    async void Extra_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { DataContext: ExtraVm x, SelectedIndex: >= 0 and var picked } box || !Picked(box)) return;
        if (x.Confirm is { } text)
        {
            box.SelectedIndex = -1; // it's done once, not a setting that stays
            var ask = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = $"{x.Label} {x.Choices[picked]}?", Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close,
            };
            if (await ask.ShowAsync() != ContentDialogResult.Primary) return;
        }
        x.Pick(picked);
    }

    void Extra_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch { FocusState: not FocusState.Unfocused, DataContext: ExtraVm x } t) x.Pick(t.IsOn ? 1 : 0);
    }

    void Extra_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (sender is Slider { FocusState: not FocusState.Unfocused, DataContext: ExtraVm x }) x.Pick((int)Math.Round(e.NewValue));
    }

    void Stage_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { FocusState: not FocusState.Unfocused, DataContext: StageVm stage }) stage.Active = true;
    }

}