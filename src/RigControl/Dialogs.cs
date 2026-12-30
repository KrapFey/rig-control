using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace RigControl;

/// <summary>Small dialogs shared by pages (naming a lighting or cooling profile).</summary>
static class Dialogs
{
    /// <summary>For a text box in a dialog: there the app's own colour isn't found, and Windows' would be white behind white text.</summary>
    public static SolidColorBrush Selection => (SolidColorBrush)Application.Current.Resources["TextControlSelectionHighlightColor"];

    /// <summary>Asks for a name; null when cancelled or left empty.</summary>
    public static async Task<string?> AskName(XamlRoot root, string title, string initial, string? note = null)
    {
        var box = new TextBox { Text = initial, SelectionStart = 0, SelectionLength = initial.Length, SelectionHighlightColor = Selection };
        AutomationProperties.SetName(box, title);
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = title, Content = note is null ? box : new StackPanel { Spacing = 12, Children = { new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap }, box } },
            PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }

    /// <summary>The name, or "name 2", "name 3"… when it's taken.</summary>
    public static string Unique(string name, IEnumerable<string> taken)
    {
        var set = taken.ToHashSet();
        if (!set.Contains(name)) return name;
        for (int i = 2; ; i++) if (!set.Contains($"{name} {i}")) return $"{name} {i}";
    }
}
