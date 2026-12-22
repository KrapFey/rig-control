using System.Diagnostics;

namespace RigControl.Core;

/// <summary>
/// A device whose settings are all <see cref="ExtraSetting"/>s: gamepads, speakers, webcams, monitors and the like. Each
/// family only lists its settings with how they're read and written; the device page draws them as described.
/// </summary>
sealed class ExtrasDevice(string key, string name, string kind, string source, RazerExtra[] extras, IDisposable? owner = null) : IPeripheral
{
    /// <summary>Asked before anything else, on every read and before writing: false when what's behind the receiver is off. (Null: always there.)</summary>
    public Func<bool>? Online { get; init; }
    /// <summary>Opens what a round of reading or writing needs, for devices not kept open; null when it can't be opened (gone, or in use elsewhere).</summary>
    public Func<IDisposable?>? Session { get; init; }
    public Func<int?>? Battery { get; init; }
    public Func<bool?>? Charging { get; init; }
    public (int Vid, int Pid)? InputMeter { get; init; }
    public (int[] Rates, Func<int?> Read, Action<int> Write)? Poll { get; init; }
    /// <summary>Seconds a reading is kept; asking some devices takes long or shows on their screen.</summary>
    public double Fresh { get; init; } = 5;

    PeripheralState _state = new();
    long _readAt;

    public string Key => key;
    public string Name => name;
    public string Kind => kind;
    public string Source => source;
    public PeripheralCaps Caps => field ??= new PeripheralCaps
    {
        Extras = [.. extras.Select(e => e.Setting)], Battery = Battery is not null, Charging = Charging is not null, InputMeter = InputMeter, PollRates = Poll?.Rates ?? [],
    };

    public PeripheralState Read()
    {
        if (_readAt != 0 && Stopwatch.GetElapsedTime(_readAt).TotalSeconds < Fresh) return _state;
        using var session = Session?.Invoke();
        _readAt = Stopwatch.GetTimestamp();
        if (Session is not null && session is null) return _state = new() { Connected = false };
        _state = Online?.Invoke() == false ? new() { Connected = false } : new()
        {
            Connected = Online is null && Session is null ? null : true,
            BatteryPercent = Battery?.Invoke(), Charging = Charging?.Invoke(),
            PollRate = Poll?.Read(), Extras = RazerExtra.ReadAll(extras),
        };
        return _state;
    }

    public void Apply(PeripheralSettings want, PeripheralState now)
    {
        if (now.Connected == false) return;
        using var session = Session?.Invoke();
        if ((Session is not null && session is null) || Online?.Invoke() == false) return; // applied when it's back
        if (Poll is { } poll && want.PollRate is int hz && now.PollRate is int was && hz != was && poll.Rates.Contains(hz)) poll.Write(hz);
        RazerExtra.ApplyAll(extras, want, now);
        _readAt = 0;
    }

    public void Dispose() => owner?.Dispose();
}
