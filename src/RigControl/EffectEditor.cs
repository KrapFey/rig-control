using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using RigControl.Core;
using Windows.UI;

namespace RigControl;

/// <summary>What the effects are called, and how a colour is chosen.</summary>
static class EffectEditor
{
    public static readonly (EffectKind Kind, string Label, string Says)[] Effects =
    [
        (EffectKind.Rainbow, "Rainbow wave", "All the hues, moving along the lights"),
        (EffectKind.ColorCycle, "Colour cycle", "All lights together through the hues"),
        (EffectKind.Breathing, "Breathing", "Fades in and out, one colour after another"),
        (EffectKind.Static, "Static", "One colour, or a gradient of several"),
        (EffectKind.Temperature, "Temperature", "The colour follows a temperature"),
        (EffectKind.AudioLevel, "Audio level", "Lit as far as the sound is loud"),
        (EffectKind.AudioSpectrum, "Spectrum", "Bass at one end, treble at the other"),
        (EffectKind.AudioPulse, "Beat pulse", "Flashes on each beat"),
        (EffectKind.Off, "Off", "Dark"),
    ];

    /// <summary>The effect's name as the page shows it.</summary>
    public static string LabelOf(EffectKind kind) => Effects.FirstOrDefault(e => e.Kind == kind).Label ?? kind.ToString();

    /// <summary>Another effect with the same settings; some start from colours that suit them.</summary>
    public static void Become(this EffectSettings s, EffectKind kind)
    {
        s.Kind = kind;
        if (kind == EffectKind.Temperature && s.Colors.Count < 2) s.Colors = ["#00D4FF", "#7C5CFF", "#FF963C", "#FF2846"];
        bool defaults = s.Colors.SequenceEqual(["#7C5CFF", "#00D4FF"], StringComparer.OrdinalIgnoreCase); // purple to cyan
        if (kind == EffectKind.AudioLevel && defaults) s.Colors = ["#00DC78", "#FFD200", "#FF283C"];
        if (kind == EffectKind.AudioSpectrum && defaults) s.Colors = ["#7C5CFF"];
    }

    public static T Copy<T>(T of) => System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(of))!;

    /// <summary>Colour picker in a flyout; calls back on every change so lights follow live.</summary>
    public static void ShowColorPicker(FrameworkElement anchor, Rgb start, Action<Rgb> changed)
    {
        var picker = new ColorPicker
        {
            Color = Color.FromArgb(255, start.R, start.G, start.B),
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
            ColorSpectrumShape = ColorSpectrumShape.Ring,
        };
        picker.ColorChanged += (_, e) => changed(new Rgb(e.NewColor.R, e.NewColor.G, e.NewColor.B));
        new Flyout { Content = picker, Placement = FlyoutPlacementMode.TopEdgeAlignedLeft }.ShowAt(anchor);
    }
}
