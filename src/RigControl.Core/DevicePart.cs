namespace RigControl.Core;

/// <summary>Which part of a device its settings belong to.</summary>
public static class DevicePart
{
    /// <summary>The part of the device that a section of its settings is about.</summary>
    public static string Of(string section) => section.Split(' ', '·')[0].ToLowerInvariant() switch
    {
        "polling" => "cable", "performance" => "cpu", "fans" => "fans", "left" or "right" when section.Contains("trigger") => section.ToLowerInvariant(), "directions" => "dpad", "vibration" => "motor", "indicator" => "dial",
        "dpi" => "dpi", "mouse" or "sensor" => "sensor", "buttons" => "side", "scroll" or "wheel" => "wheel", "haptics" => "motor", "power" => "power", "sound" => "sound", "microphone" or "mic" => "mic",
        "keys" or "modes" or "rapid" or "drawing" => "keys", "screen" or "picture" or "lens" or "exposure" => "screen", "sticks" => "sticks", "lights" or "lighting" or "receiver" => "light", _ => "",
    };
}
