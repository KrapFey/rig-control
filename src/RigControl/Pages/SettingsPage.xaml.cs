using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using RigControl.Core;

namespace RigControl.Pages;

public sealed partial class SettingsPage : Page, IKeepsPlace
{
    static readonly double[] Intervals = [0.5, 1, 2];
    bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var g in Groups.Children.OfType<StackPanel>())
        {
            var row = new RadioButton { Style = (Style)Application.Current.Resources["ListRow"], GroupName = "settings", Padding = new(14, 9, 10, 9), Content = new TextBlock { Text = (string)g.Tag, FontSize = 15 }, Tag = g.Tag };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, (string)g.Tag);
            row.Checked += (_, _) => { if (Query.Text.Length > 0) Query.Text = ""; Show(); };
            List.Children.Add(row);
        }
        Loaded += (_, _) =>
        {
            _ = ShowAutoStartAsync();
            var i = Array.IndexOf(Intervals, App.Instance!.Config.IntervalSeconds);
            Interval.SelectedIndex = i < 0 ? 1 : i;
            var path = FanControlImport.DefaultPath;
            ImportButton.IsEnabled = File.Exists(path);
            ImportHint.Text = File.Exists(path)
                ? $"Reads {path}. Replaces your current curves and fan settings."
                : "FanControl's config wasn't found on this PC.";
            FolderText.Text = AppConfig.Folder;
            AboutTitle.Text = $"RigControl {typeof(App).Assembly.GetName().Version?.ToString(3)}";
            PcText.Text = Yours();
            BuildDrivers();
            AutoUpdate.IsOn = App.Instance.Config.CheckForUpdates;
            TrayShowsBox.SelectedIndex = (int)App.Instance.Config.TrayShows;
            LowBox.SelectedIndex = (int)App.Instance.Config.LowMode;
            ShowLow(); Scene.Motion.Changed += ShowLow;
            DarkLocked.IsOn = App.Instance.Config.Lighting.OffWhenLocked;
            BatteryAlert.Value = App.Instance.Config.LowBatteryAlert;
            HotAlert.Value = App.Instance.Config.HotAlert;
            BuildRules();
            _ = ShowGamesAsync();
            ShowUpdate();
            App.Instance.UpdateFound += ShowUpdate;
            _loading = false;
        };
        Unloaded += (_, _) =>
        {
            App.Instance!.UpdateFound -= ShowUpdate; Scene.Motion.Changed -= ShowLow;
        };
    }

    void TrayShows_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TrayShowsBox.SelectedIndex < 0) return;
        App.Instance!.Config.TrayShows = (TrayShow)TrayShowsBox.SelectedIndex;
        App.Instance.ConfigChanged();
        App.Instance.RefreshTray();
    }

    void Low_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LowBox.SelectedIndex < 0) return;
        App.Instance!.Config.LowMode = (LowMode)LowBox.SelectedIndex;
        App.Instance.ConfigChanged();
        App.Instance.CheckLowMode(); ShowLow();
    }
    void ShowLow()
    {
        LowNow.Visibility = App.Instance!.Config.LowMode == LowMode.Automatic ? Visibility.Visible : Visibility.Collapsed;
        LowNow.Text = App.Instance.LowNow;
    }

    void DarkLocked_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Instance!.Config.Lighting.OffWhenLocked = DarkLocked.IsOn;
        App.Instance.ConfigChanged();
    }

    void Alert_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading) return;
        if (double.IsNaN(args.NewValue)) { sender.Value = 0; return; } // emptied: off
        var cfg = App.Instance!.Config;
        if (sender == BatteryAlert) cfg.LowBatteryAlert = (int)args.NewValue; else cfg.HotAlert = (int)args.NewValue;
        App.Instance.ConfigChanged();
    }

    // ---- profiles that follow apps (AppConfig.AppRules; App.CheckAppRulesAsync acts on them)

    static readonly GridLength[] RuleColumns = [new(1.1, GridUnitType.Star), new(1, GridUnitType.Star), new(1.1, GridUnitType.Star), new(1.1, GridUnitType.Star), new(36)];

    static Grid RuleRow(params FrameworkElement[] cells)
    {
        var row = new Grid { ColumnSpacing = 8 };
        for (int i = 0; i < RuleColumns.Length; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = RuleColumns[i] });
            if (i >= cells.Length) continue;
            Grid.SetColumn(cells[i], i);
            row.Children.Add(cells[i]);
        }
        return row;
    }

    void BuildRules()
    {
        var app = App.Instance!;
        var cfg = app.Config;
        const string Keep = "No change";
        RulesList.Children.Clear();
        TextBlock Head(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["Caption"] };
        RulesList.Children.Add(RuleRow(Head("While this runs"), Head("Mode"), Head("Cooling profile"), Head("Lighting profile")));
        ComboBox Pick(string what, List<string> names, string? now, Action<string?> set, bool on = true)
        {
            var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = names.Prepend(Keep).ToList(), IsEnabled = on };
            box.SelectedItem = now is not null && names.Contains(now) ? now : Keep;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, what);
            box.SelectionChanged += (_, _) =>
            {
                set(box.SelectedItem is string s && s != Keep ? s : null);
                app.ConfigChanged();
            };
            return box;
        }
        List<string> modes = [.. cfg.Modes.Select(m => m.Name)];
        // A mode has both profiles in it, so with one picked the other two boxes don't apply.
        ComboBox PickMode(string what, string? now, Action<string?> set) => Pick(what, modes, now, v => { set(v); DispatcherQueue.TryEnqueue(BuildRules); }, modes.Count > 0);
        List<string> cooling = cfg.CoolingProfileNames(), lighting = [.. cfg.Lighting.Profiles.Select(p => p.Name)];
        var anyGame = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        anyGame.Children.Add(new FontIcon { Glyph = "\uE7FC", FontSize = 16 });
        anyGame.Children.Add(new TextBlock { Text = "Any game", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        RulesList.Children.Add(RuleRow(anyGame,
            PickMode("Mode for games", cfg.GameMode, v => cfg.GameMode = v),
            Pick("Cooling profile for games", cooling, cfg.GameCooling, v => cfg.GameCooling = v, cfg.GameMode is null),
            Pick("Lighting profile for games", lighting, cfg.GameLighting, v => cfg.GameLighting = v, cfg.GameMode is null)));
        foreach (var rule in cfg.AppRules)
        {
            var name = new TextBox { Text = rule.Process, PlaceholderText = "game.exe" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(name, "Program file name");
            ToolTipService.SetToolTip(name, "The file name as Task Manager shows it (Details tab), e.g. game.exe");
            name.LostFocus += (_, _) =>
            {
                if (name.Text.Trim() == rule.Process) return;
                rule.Process = name.Text.Trim();
                app.ConfigChanged();
            };
            var remove = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 11 }, Padding = new Thickness(8, 6, 8, 6) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "Remove this program");
            ToolTipService.SetToolTip(remove, "Remove");
            remove.Click += (_, _) => { cfg.AppRules.Remove(rule); app.ConfigChanged(); BuildRules(); };
            RulesList.Children.Add(RuleRow(name,
                PickMode("Mode", rule.Mode, v => rule.Mode = v),
                Pick("Cooling profile", cooling, rule.Cooling, v => rule.Cooling = v, rule.Mode is null),
                Pick("Lighting profile", lighting, rule.Lighting, v => rule.Lighting = v, rule.Mode is null),
                remove));
        }
    }

    /// <summary>What game detection has to go on here, and the game it sees now.</summary>
    async Task ShowGamesAsync()
    {
        var (exes, folders) = await Task.Run(GameDetector.Find);
        GamesText.Text = $"On this PC: {exes.Count} games Windows has seen and {folders.Count} game folders (Steam, Epic, GOG, Ubisoft, Xbox)."
            + (App.Instance!.RunningGame is { } game ? $" Running now: {game}." : "");
        GamesList.Text = $"Games Windows has seen ({exes.Count}):\n{string.Join("\n", exes.Order())}\n\n"
            + $"Game folders ({folders.Count}), anything inside counts:\n{string.Join("\n", folders)}";
    }

    void AddRule_Click(object sender, RoutedEventArgs e)
    {
        App.Instance!.Config.AppRules.Add(new AppRule());
        App.Instance.ConfigChanged();
        BuildRules();
    }

    void AutoUpdate_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Instance!.Config.CheckForUpdates = AutoUpdate.IsOn;
        App.Instance.ConfigChanged();
    }

    async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNow.IsEnabled = false;
        UpdateStatus.Text = "Checking…";
        UpdateStatus.Text = await App.Instance!.CheckForUpdateAsync();
        CheckNow.IsEnabled = true;
        ShowUpdate();
    }

    void ShowUpdate()
    {
        if (App.Instance!.Update is not { } u) return;
        UpdateStatus.Text = $"RigControl {u.Version} is available (you have {Updates.Current}).";
        InstallUpdate.Content = u.SetupUrl is null ? "Open release page" : $"Update to {u.Version}";
        InstallUpdate.Visibility = Visibility.Visible;
        ReleaseNotes.NavigateUri = new Uri(u.PageUrl);
        ReleaseNotes.Visibility = Visibility.Visible;
    }

    void InstallUpdate_Click(object sender, RoutedEventArgs e) => _ = InstallUpdateAsync(XamlRoot);

    /// <summary>Downloads, verifies and runs the new setup, with progress; RigControl exits once setup starts.</summary>
    public static async Task InstallUpdateAsync(XamlRoot root)
    {
        if (App.Instance!.Update is not { } u) return;
        if (u.SetupUrl is null)
        {
            Process.Start(new ProcessStartInfo(u.PageUrl) { UseShellExecute = true });
            return;
        }
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 320 };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = $"Updating to RigControl {u.Version}",
            Content = new StackPanel { Spacing = 10, Children = { new TextBlock { Text = "Downloading the installer from GitHub…" }, bar } },
        };
        _ = dialog.ShowAsync();
        string? error;
        try { error = await Updates.InstallAsync(u, new Progress<double>(v => bar.Value = v)); }
        catch (Exception ex) { error = ex.Message; }
        dialog.Hide();
        if (error is not null)
            await new ContentDialog { XamlRoot = root, Title = "Couldn't update", Content = error, CloseButtonText = "OK" }.ShowAsync();
    }

    // Start with Windows is a scheduled task, read and written by running schtasks. Never wait for that on the UI
    // thread: the wait lets other window messages run in the middle of a layout pass, and WinUI fails fast on it
    // (opening Settings crashed with 0xC000027B).
    bool _autoStartBusy;

    async Task ShowAutoStartAsync()
    {
        var on = await Task.Run(Startup.IsEnabled);
        _autoStartBusy = true;
        AutoStart.IsOn = on;
        _autoStartBusy = false;
    }

    async void AutoStart_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _autoStartBusy) return;
        bool on = AutoStart.IsOn;
        AutoStart.IsEnabled = false;
        try
        {
            await Task.Run(() => { if (on) Startup.Enable(); else Startup.Disable(); });
        }
        catch (Exception ex)
        {
            await ShowAutoStartAsync();
            _ = new ContentDialog { XamlRoot = XamlRoot, Title = "Couldn't change startup", Content = ex.Message, CloseButtonText = "OK" }.ShowAsync();
        }
        finally { AutoStart.IsEnabled = true; }
    }

    void BuildDrivers()
    {
        var choices = App.Instance!.Hub.DriverChoices;
        DriversList.Children.Clear();
        foreach (var choice in choices)
        {
            var row = new Grid { ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = choice.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var box = new ComboBox { Width = 160, IsEnabled = choice.LiquidctlAvailable, Items = { "Built-in", "liquidctl" } };
            box.SelectedIndex = choice.Current == DriverChoice.Liquidctl ? 1 : 0;
            if (!choice.LiquidctlAvailable) ToolTipService.SetToolTip(box, "This build doesn't include liquidctl.");
            box.SelectionChanged += async (_, _) =>
            {
                var want = box.SelectedIndex == 1 ? DriverChoice.Liquidctl : DriverChoice.Native;
                if (want == choice.Current) return;
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = $"Switch {choice.Label} to {(want == DriverChoice.Liquidctl ? "liquidctl" : "the built-in driver")}?",
                    Content = "RigControl restarts to apply it. Fans hold their speed for the few seconds that takes.",
                    PrimaryButtonText = "Switch and restart",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                {
                    box.SelectedIndex = choice.Current == DriverChoice.Liquidctl ? 1 : 0;
                    return;
                }
                var app = App.Instance!;
                App.Log($"driver switch: {choice.Key} -> {want}");
                if (want == DriverChoice.Liquidctl) app.Config.Drivers[choice.Key] = want; else app.Config.Drivers.Remove(choice.Key);
                app.Config.MoveHue2Settings(choice.Key[(choice.Key.IndexOf('/') + 1)..], want == DriverChoice.Liquidctl);
                app.Config.Save();
                app.Restart();
            };
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            DriversList.Children.Add(row);
        }
        Show();
    }

    void Interval_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Interval.SelectedIndex < 0) return;
        App.Instance!.Config.IntervalSeconds = Intervals[Interval.SelectedIndex];
        App.Instance.ConfigChanged();
    }

    async void Import_Click(object sender, RoutedEventArgs e) => await ImportFanControl(XamlRoot);

    /// <summary>The searchable list of supported devices, opened from About (Back returns here).</summary>
    void Supported_Click(object sender, RoutedEventArgs e) =>
        Frame.Navigate(typeof(SupportedPage), null, new Microsoft.UI.Xaml.Media.Animation.DrillInNavigationTransitionInfo());

    // ---- the groups: one at a time, or every setting that has the words typed

    /// <summary>The group that's open, for when the page is built again.</summary>
    public string? Place => _open;
    static string _open = "General";
    static string Words(Border line) => string.Join(' ', Texts(line).Select(t => t.Text)) is var all && Search.Settings.FirstOrDefault(x => all.Contains(x.Title)) is { Title: not null } more ? $"{all} {more.Words}" : all;

    void Show()
    {
        if (List.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true) is { } on) _open = (string)on.Tag;
        var typed = Query.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries); bool any = false;
        foreach (var g in Groups.Children.OfType<StackPanel>())
        {
            bool shown = false;
            foreach (var line in g.Children.OfType<Border>())
            {
                bool fits = typed.Length > 0 && Words(line) is var words && typed.All(t => words.Contains(t, StringComparison.CurrentCultureIgnoreCase)) || typed.Length == 0 && (string)g.Tag == _open;
                if (line == DriversCard && DriversList.Children.Count == 0) fits = false; // nothing to choose on this PC
                line.Visibility = fits ? Visibility.Visible : Visibility.Collapsed; shown |= fits;
            }
            g.Visibility = shown ? Visibility.Visible : Visibility.Collapsed; any |= shown;
        }
        NoMatch.Visibility = any ? Visibility.Collapsed : Visibility.Visible; Scroll.ChangeView(null, 0, null, true);
    }
    void Query_TextChanged(object sender, TextChangedEventArgs e) => Show();

    /// <summary>Opens a group, or the one with a setting's title (from the search box) and scrolls to that.</summary>
    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        var find = e.Parameter as string; TextBlock? at = null;
        var group = Groups.Children.OfType<StackPanel>().FirstOrDefault(g => (string)g.Tag == find || find is not null && (at = Texts(g).FirstOrDefault(t => t.Text == find)) is not null);
        var name = (string?)group?.Tag ?? _open;
        List.Children.OfType<RadioButton>().First(r => (string)r.Tag == name).IsChecked = true;
        if (at is not null) Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => at.StartBringIntoView(new() { VerticalAlignmentRatio = 0.2 }));
    }

    /// <summary>Every text in a setting. From the elements themselves: a group that isn't open has nothing drawn to look through.</summary>
    static IEnumerable<TextBlock> Texts(object? from) => from switch
    {
        TextBlock t => [t],
        Panel p => p.Children.SelectMany(Texts),
        Border b => Texts(b.Child),
        ContentControl c => Texts(c.Content),
        _ => [],
    };

    void YourPc_Click(object sender, RoutedEventArgs e) => App.Instance!.OpenPage("Setup", null);
    static string Yours()
    {
        var fans = App.Instance!.Config.Pc is { } pc ? pc.Fans.Count(f => f.Value.Count > 0) : 0;
        return "The 3D PC is drawn from this: the case, how the processor is cooled, and where each fan sits and which way it blows. " + (fans > 0 ? $"{fans} fan{(fans == 1 ? "" : "s")} placed by you." : "The places are suggested from the fans' names until you set them.");
    }

    void Backups_Opening(object sender, object e)
    {
        var menu = (MenuFlyout)sender;
        menu.Items.Clear();
        foreach (var (path, made) in AppConfig.Backups())
        {
            var item = new MenuFlyoutItem { Text = made.ToString("ddd d MMM, HH:mm:ss") };
            item.Click += async (_, _) =>
            {
                AppConfig old;
                try { old = AppConfig.Load(path); }
                catch (Exception x)
                {
                    await new ContentDialog { XamlRoot = XamlRoot, Title = "This backup can't be read", Content = x.Message, CloseButtonText = "OK" }.ShowAsync();
                    return;
                }
                var ask = new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = $"Restore the settings from {made:ddd d MMM, HH:mm}?",
                    Content = new TextBlock { Text = $"{old.Curves.Count} curves, {old.Fans.Count} fans, {old.Lighting.Profiles.Count} lighting profile{(old.Lighting.Profiles.Count == 1 ? "" : "s")} and the settings of {old.Peripherals.Count} device{(old.Peripherals.Count == 1 ? "" : "s")} replace what you have now.", TextWrapping = TextWrapping.Wrap },
                    PrimaryButtonText = "Restore", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
                };
                if (await ask.ShowAsync() == ContentDialogResult.Primary) App.Instance!.RestoreConfig(old);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = "No backups yet", IsEnabled = false });
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppConfig.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", AppConfig.Folder) { UseShellExecute = true });
    }

    /// <summary>Shows what will be imported, then applies it. Returns true when imported.</summary>
    public static async Task<bool> ImportFanControl(XamlRoot root)
    {
        var app = App.Instance!;
        ImportResult result;
        try { result = FanControlImport.Import(await File.ReadAllTextAsync(FanControlImport.DefaultPath), HardwareCatalog.From(app.Hub)); }
        catch (Exception ex)
        {
            await new ContentDialog { XamlRoot = root, Title = "Import failed", Content = ex.Message, CloseButtonText = "OK" }.ShowAsync();
            return false;
        }

        var cfg = result.Config;
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = $"{cfg.Curves.Count} curves and {cfg.Fans.Count} fans ({cfg.Fans.Values.Count(f => f.Enabled)} on curves) will replace your current setup.",
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var n in result.Notes)
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = n });
        if (Process.GetProcessesByName("FanControl").Length > 0)
            body.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Message = "FanControl is still running. RigControl stays hands-off until you exit it." });

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Import FanControl setup",
            Content = new ScrollViewer { Content = body, MaxHeight = 420 },
            PrimaryButtonText = "Import",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;

        // Only what FanControl has: lighting, devices and the rest stay.
        app.Config.BackUp();
        (app.Config.Curves, app.Config.Fans) = (cfg.Curves, cfg.Fans);
        app.ConfigChanged();
        return true;
    }
}
