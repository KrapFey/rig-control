using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using RigControl.Core;
using RigControl.Pages;
using RigControl.Scene;
using Windows.Graphics;

namespace RigControl;

/// <summary>A page that can be opened again where it was.</summary>
interface IKeepsPlace
{
    /// <summary>What to give <see cref="MainWindow.Open"/> to come back here.</summary>
    string? Place { get; }
}

public sealed partial class MainWindow : Window
{
    static readonly Dictionary<string, Type> Pages = new()
    {
        ["Overview"] = typeof(OverviewPage),
        ["Cooling"] = typeof(CoolingPage),
        ["Lighting"] = typeof(LightingPage),
        ["Devices"] = typeof(DevicesPage),
        ["Settings"] = typeof(SettingsPage),
        ["Setup"] = typeof(SetupPage), // no tab of its own: it opens from the Overview
    };
    /// <summary>The pages laid over the 3D PC; the others have a plain background.</summary>
    static readonly HashSet<Type> OnStage = [typeof(OverviewPage), typeof(CoolingPage), typeof(SetupPage), typeof(LightingPage), typeof(DevicesPage)];

    /// <summary>The 3D view behind the pages.</summary>
    public Scene.Stage Stage => View;
    readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "RigControl.ico"));
        var bar = AppWindow.TitleBar;
        bar.PreferredHeightOption = TitleBarHeightOption.Tall;
        bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        bar.ButtonForegroundColor = bar.ButtonInactiveForegroundColor = ((Microsoft.UI.Xaml.Media.SolidColorBrush)Application.Current.Resources["Ink"]).Color;
        PlaceWindow();

        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();
        // Nothing is drawn while the window can't be seen: minimized, hidden, or under other windows (Stage looks).
        View.Watch(this);
        Root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) => View.PointerAt(e.GetCurrentPoint(Root).Position)), true);
        Root.PointerExited += (_, _) => View.PointerAt(null);
        Closed += (_, _) =>
        {
            View.Stop();
            Frames.Visible = false;
            _statusTimer.Stop();
            RememberPlacement();
        };
        App.Instance!.UndoChanged += ShowUndo;
        Closed += (_, _) => App.Instance!.UndoChanged -= ShowUndo;
        ShowUndo();
        Motion.Changed += ApplyMotion;
        Closed += (_, _) => Motion.Changed -= ApplyMotion;
        ApplyMotion();
        Open("Overview", null);
        Tabs.Loaded += (_, _) => (Tabs.Children[0] as Control)?.Focus(FocusState.Pointer); // not the first thing on the page
        UpdateStatus();
    }

    void ApplyMotion()
    {
        Cover.OpacityTransition = Motion.On ? new ScalarTransition { Duration = TimeSpan.FromSeconds(0.2) } : null;
        ReloadPage(); // its colours, when high contrast changed
    }

    void ShowUndo() => UndoButton.IsEnabled = App.Instance!.CanUndo;
    void Undo_Click(object sender, RoutedEventArgs e) => App.Instance!.Undo();

    /// <summary>Ctrl+Z, unless you're typing (a text box undoes its own text).</summary>
    void Undo_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox) return;
        args.Handled = true;
        App.Instance!.Undo();
    }

    void Search_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
    }

    void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) sender.ItemsSource = Search.Find(sender.Text);
    }

    void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if ((args.ChosenSuggestion as Found ?? Search.Find(args.QueryText).FirstOrDefault()) is not { } found) return;
        sender.Text = "";
        sender.ItemsSource = null;
        Open(found.Page, found.Parameter);
    }

    RectInt32 _restored; // the window's bounds when last neither maximized nor minimized

    /// <summary>Where the window was last time, if that spot is still on a connected screen; otherwise 1280×820.</summary>
    /// <summary>Smallest the window gets (DIPs): Cooling's curves, editor and fan panel side by side still fit.</summary>
    const int MinWidth = 1000, MinHeight = 640;

    void PlaceWindow()
    {
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int minW = (int)(MinWidth * scale), minH = (int)(MinHeight * scale);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = minW;
            presenter.PreferredMinimumHeight = minH;
        }
        var saved = App.Instance!.Config.Window;
        var rect = saved is { Width: >= 400, Height: >= 300 }
            ? new RectInt32(saved.X, saved.Y, Math.Max(saved.Width, minW), Math.Max(saved.Height, minH)) // saved smaller, before there was a minimum
            : default;
        if (rect.Width > 0 && DisplayArea.GetFromRect(rect, DisplayAreaFallback.None) is not null) AppWindow.MoveAndResize(rect);
        else AppWindow.Resize(new((int)(1280 * scale), (int)(820 * scale)));
        _restored = new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        AppWindow.Changed += (_, e) =>
        {
            if ((e.DidPositionChange || e.DidSizeChange) && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
                _restored = new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        };
        if (saved is { Maximized: true } && AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
    }

    void RememberPlacement()
    {
        var max = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        var app = App.Instance!;
        var now = new WindowPlacement(_restored.X, _restored.Y, _restored.Width, _restored.Height, max);
        if (now == app.Config.Window) return;
        app.Config.Window = now;
        app.ConfigChanged();
    }

    void UpdateStatus()
    {
        var app = App.Instance!;
        StatusPill.Visibility = app.Engine.Paused ? Visibility.Visible : Visibility.Collapsed;
        AppName.Opacity = app.Engine.Paused ? 0 : 1; // the pill sits on it
    }

    /// <summary>
    /// A tab was chosen, or clicked again: that goes to its page too, e.g. from a lighting device's page back to Lighting.
    /// </summary>
    void Tab_Checked(object sender, RoutedEventArgs e) => Navigate((string)((FrameworkElement)sender).Tag);

    object? _parameter; // for the next navigation (see Open)

    /// <summary>Goes to a page with something to open there, e.g. Cooling with one fan's settings.</summary>
    public void Open(string tag, object? parameter)
    {
        if (!Pages.ContainsKey(tag)) return;
        _parameter = parameter;
        var tab = Tabs.Children.OfType<RadioButton>().FirstOrDefault(t => (string)t.Tag == tag);
        if (tab is null || tab.IsChecked == true) Navigate(tag, force: true);
        else tab.IsChecked = true; // navigates through Checked
    }

    void Navigate(string tag, bool force = false)
    {
        var page = Pages[tag];
        if (!force && ContentFrame.CurrentSourcePageType == page) return; // already there (Checked and Click both ask)
        bool stage = OnStage.Contains(page);
        var parameter = _parameter;
        _parameter = null;
        // The PC's own pages move with the camera (Motion.Enter); the others slide in over the plain background.
        ContentFrame.Navigate(page, parameter, stage || !Motion.On ? new SuppressNavigationTransitionInfo() : new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromBottom });
        ContentFrame.BackStack.Clear(); // the tabs are the way back
    }

    /// <summary>Every way to a page comes through here, Back and links inside pages too: only the PC's own pages show the 3D scene.</summary>
    void ContentFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        bool stage = OnStage.Contains(e.SourcePageType);
        ContentFrame.Padding = stage ? default : new Thickness(44, 68, 44, 20);
        Cover.Opacity = stage ? 0 : 1;
        View.Uncovered = stage;
    }

    /// <summary>Builds the open page again (after a rescan or Undo replaced what it shows), with the same thing open on it.</summary>
    public void ReloadPage()
    {
        var page = ContentFrame.CurrentSourcePageType;
        if (page is null) return;
        ContentFrame.Navigate(page, (ContentFrame.Content as IKeepsPlace)?.Place, new SuppressNavigationTransitionInfo());
        if (ContentFrame.BackStackDepth > 0) ContentFrame.BackStack.RemoveAt(ContentFrame.BackStackDepth - 1); // not a step to go back to
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hWnd);
}
