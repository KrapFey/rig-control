using System.Diagnostics;

namespace RigControl.Core;

public static class CurveMath
{
    /// <summary>Piecewise linear; flat beyond the first and last point.</summary>
    public static double Interpolate(IReadOnlyList<CurvePoint> pts, double t)
    {
        if (pts.Count == 0) return 100;
        if (t <= pts[0].Temp) return pts[0].Percent;
        for (int i = 1; i < pts.Count; i++)
        {
            var (a, b) = (pts[i - 1], pts[i]);
            if (t <= b.Temp)
                return b.Temp == a.Temp ? b.Percent : a.Percent + (b.Percent - a.Percent) * (t - a.Temp) / (b.Temp - a.Temp);
        }
        return pts[^1].Percent;
    }

    /// <summary>
    /// One fan step: min clamp, stop threshold, step limits, then a start kick when spinning up from 0.
    /// </summary>
    public static double NextDuty(double target, double? last, FanSettings s)
    {
        target = Math.Clamp(Math.Max(target, s.MinPercent), 0, 100);
        if (s.StopPercent > 0 && target < s.StopPercent) target = 0;
        if (last is double l)
        {
            if (s.StepUp > 0) target = Math.Min(target, l + s.StepUp);
            if (s.StepDown > 0) target = Math.Max(target, l - s.StepDown);
            if (l <= 0 && target > 0) target = Math.Max(target, s.StartPercent);
        }
        return Math.Round(target, 1);
    }
}

/// <summary>Deadband + response time on a curve's input temperature.</summary>
public sealed class Hysteresis
{
    double? _used;
    double? _pendingSince;

    /// <param name="hot">At or above this the new temperature is used at once (top of the curve).</param>
    public double Apply(double t, double now, double deadband, double response, double hot)
    {
        if (_used is not double used || t >= hot || Math.Abs(t - used) >= Math.Max(deadband, 0.0001))
        {
            if (_used is null || t >= hot || now - (_pendingSince ??= now) >= response)
            {
                _used = t;
                _pendingSince = null;
            }
        }
        else _pendingSince = null;
        return _used!.Value;
    }
}

/// <summary>
/// Spots a driven fan that has stopped: it reads 0 rpm for <see cref="Seconds"/> while asked for at least
/// <see cref="MinDuty"/>%. Only fans seen spinning before count, so an empty header or a fan without a speed signal
/// never raises it.
/// </summary>
public sealed class StallWatch
{
    public const double MinDuty = 30, Seconds = 10;
    bool _spun;
    double? _since;

    public bool Update(float? rpm, double duty, double now)
    {
        if (rpm > 0) _spun = true;
        if (_spun && rpm == 0 && duty >= MinDuty) _since ??= now; else _since = null;
        return _since is double s && now - s >= Seconds;
    }

    public void Reset() => _since = null;
}

public sealed class FanStatus
{
    public required FanChannel Channel { get; init; }
    public double? Target { get; set; }
    public string? Error { get; set; }
    /// <summary>Driven but not spinning (see <see cref="StallWatch"/>): stopped, unplugged, or a failed pump.</summary>
    public bool Stalled { get; set; }
    internal StallWatch Watch { get; } = new();
}

/// <summary>
/// Runs the control loop on its own thread. Swap the config with <see cref="Apply"/>; read results from
/// <see cref="CurveOutputs"/> / <see cref="Status"/> after <see cref="Updated"/> fires.
/// </summary>
public sealed class FanEngine : IDisposable
{
    readonly HardwareHub _hub;
    volatile AppConfig _config;
    readonly Dictionary<string, Hysteresis> _hyst = [];
    readonly Dictionary<string, double> _last = [];
    readonly HashSet<string> _driven = [];
    readonly Dictionary<string, TempSensor> _sensors; // the hub's sensors never change: a rescan makes a new engine
    (AppConfig Config, Dictionary<string, CurveDef> ByName) _curves; // rebuilt only when the config is swapped
    readonly Thread _thread;
    readonly ManualResetEventSlim _wake = new(false, 0); // sleeps at once, without spinning first
    readonly Stopwatch _clock = Stopwatch.StartNew();
    volatile bool _stop;
    volatile string? _identify;
    double _identifyUntil;
    double? _identifyDuty; // calibration: this duty instead of a stop

    public HardwareHub Hub => _hub;
    public AppConfig Config => _config;
    public IReadOnlyDictionary<string, double> CurveOutputs { get; private set; } = new Dictionary<string, double>();
    public IReadOnlyDictionary<string, double> CurveInputs { get; private set; } = new Dictionary<string, double>();
    public Dictionary<string, FanStatus> Status { get; }
    public event Action? Updated;
    /// <summary>From this temperature on a graphics card's fan never runs slower than <see cref="CardFloor"/>, whatever its curve says.</summary>
    public const double CardHot = 80;
    public static double CardFloor(double celsius) => celsius < CardHot ? 0 : Math.Min(100, 60 + (celsius - CardHot) * 5);
    /// <summary>A card gets this long to run at the speed it was told (s) before that counts as refused.</summary>
    public const double CardPatience = 20;
    readonly Dictionary<string, (double? Manual, string? Curve, string Why)> _refused = [];
    readonly Dictionary<string, double> _offSince = [], _handedAt = [];
    long _asleepUntil;

    /// <summary>
    /// The PC goes to sleep: the graphics card runs its own fans until <see cref="Woke"/>, or for two minutes at most if
    /// that never comes. Returns once they're handed back, or after 1.5 s.
    /// </summary>
    public void Sleep()
    {
        Interlocked.Exchange(ref _asleepUntil, Environment.TickCount64 + 120_000);
        if (!Running) return;
        var pass = Ticks; _wake.Set();
        SpinWait.SpinUntil(() => Ticks >= pass + 2 || !_driven.Any(FanChannel.OnCard), 1500); // the pass under way may have begun before
    }
    public void Woke() { Interlocked.Exchange(ref _asleepUntil, 0); _wake.Set(); }

    /// <summary>While set (e.g. another fan app is running) curves still compute but no fan is touched.</summary>
    public volatile bool Paused;

    long _ticks;
    /// <summary>Passes of the loop so far: if it stops moving while <see cref="Running"/>, the loop is stuck (a driver call that never returns).</summary>
    public long Ticks => Interlocked.Read(ref _ticks);
    /// <summary>Started and not stopped.</summary>
    public bool Running => _thread.IsAlive && !_stop;

    public FanEngine(HardwareHub hub, AppConfig config)
    {
        _hub = hub;
        _config = config.Clone(); // the UI keeps editing the caller's copy; this thread must never see it mid-edit
        Status = hub.Fans.ToDictionary(f => f.Id, f => new FanStatus { Channel = f });
        _sensors = hub.Temps.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        // A run that crashed may have left the card at its last speed: these count as driven from the start, so they're handed back unless the first pass takes them over.
        foreach (var f in hub.Fans) if (f.Card && config.CardControl.Contains(f.Id)) _driven.Add(f.Id);
        _thread = new Thread(Loop) { IsBackground = true, Name = "FanEngine", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    /// <summary>Use a new config from the next tick on.</summary>
    public void Apply(AppConfig config)
    {
        _config = config.Clone();
        _wake.Set();
    }

    /// <summary>Stops one fan for a few seconds so you can see which one it is (a stopping fan is easier to spot than a faster one).</summary>
    public void Identify(string fanId)
    {
        _identifyDuty = null;
        _identifyUntil = _clock.Elapsed.TotalSeconds + 8; // big fans coast down slowly; 4 s barely shows
        _identify = fanId;
        _wake.Set();
    }

    /// <summary>
    /// Runs one fan at exactly <paramref name="duty"/>% for <paramref name="seconds"/> (calibration), past its limits
    /// and steps; then its curve takes over again by itself, so a caller that goes away leaves nothing behind.
    /// </summary>
    public void Hold(string fanId, double duty, double seconds)
    {
        _identifyDuty = Math.Clamp(duty, 0, 100);
        _identifyUntil = _clock.Elapsed.TotalSeconds + seconds;
        _identify = fanId;
        _wake.Set();
    }

    void Loop()
    {
        while (!_stop)
        {
            var cfg = _config;
            try { Tick(cfg); } catch (Exception e) { Trace.WriteLine($"FanEngine tick: {e}"); }
            Interlocked.Increment(ref _ticks);
            Updated?.Invoke();
            _wake.Wait(TimeSpan.FromSeconds(Math.Clamp(cfg.IntervalSeconds, 0.25, 5)));
            _wake.Reset();
        }
    }

    void Tick(AppConfig cfg) => Tick(cfg, _clock.Elapsed.TotalSeconds);

    internal void Tick(AppConfig cfg, double now)
    {
        _hub.Update();
        if (!ReferenceEquals(_curves.Config, cfg)) _curves = (cfg, cfg.Curves.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First()));
        var curves = _curves.ByName;
        var outputs = new Dictionary<string, double>();
        var inputs = new Dictionary<string, double>();

        double? Eval(string name, int depth)
        {
            if (outputs.TryGetValue(name, out var done)) return done;
            if (depth > 8 || !curves.TryGetValue(name, out var c)) return null;
            double? r;
            switch (c.Kind)
            {
                case CurveKind.Flat:
                    r = c.Percent;
                    break;
                case CurveKind.Mix:
                    var vals = c.Inputs.Select(i => Eval(i, depth + 1)).ToList();
                    // A missing input counts as unknown -> fail safe to 100 rather than silently ignoring it.
                    r = vals.Count == 0 || vals.Any(v => v is null) ? null : c.Mix switch
                    {
                        MixFunction.Min => vals.Min(),
                        MixFunction.Average => vals.Average(),
                        _ => vals.Max(),
                    };
                    break;
                default:
                    if (c.Source is null || !_sensors.TryGetValue(c.Source, out var sensor) || sensor.Value is not float tv || float.IsNaN(tv)) { r = null; break; }
                    var h = _hyst.TryGetValue(name, out var hh) ? hh : _hyst[name] = new Hysteresis();
                    var hot = c.Points.Count > 0 ? c.Points[^1].Temp : double.MaxValue;
                    var used = h.Apply(tv, now, c.Deadband, c.ResponseSeconds, hot);
                    inputs[name] = used;
                    r = CurveMath.Interpolate(c.Points, used);
                    break;
            }
            if (r is double v) outputs[name] = v;
            return r;
        }

        foreach (var c in cfg.Curves) Eval(c.Name, 0);

        CurveOutputs = outputs;
        CurveInputs = inputs;
        if (_identify is not null && now > _identifyUntil) _identify = null;
        if (Paused)
        {
            ReleaseDriven();
            foreach (var st in Status.Values) { st.Target = null; st.Stalled = false; st.Watch.Reset(); }
            _last.Clear();
            return;
        }

        foreach (var (id, st) in Status)
        {
            var fan = st.Channel;
            cfg.Fans.TryGetValue(id, out var s);
            if (fan.Card) { Card(cfg, st, s, now, c => Eval(c, 0)); continue; }
            bool identify = _identify == id;
            if (!identify && (s is null || !s.Enabled || (s.Manual is null && s.Curve is null)))
            {
                if (_driven.Remove(id)) Safe(st, fan.Release);
                st.Target = null;
                st.Stalled = false;
                st.Watch.Reset();
                _last.Remove(id);
                continue;
            }

            double duty;
            // Identify stops a fan for a moment; a pump is never stopped, not even briefly: it's sped up instead.
            if (identify) duty = _identifyDuty ?? (IsPump(fan, s) ? 100 : 0);
            else
            {
                double target = s!.Manual is double m ? m
                    : (s.Curve is not null ? Eval(s.Curve, 0) : null) ?? 100; // sensor lost -> full speed
                duty = CurveMath.NextDuty(target, _last.TryGetValue(id, out var l) ? l : null, s);
            }
            _last[id] = duty;
            st.Target = duty;
            st.Stalled = st.Watch.Update(fan.Rpm, duty, now);
            _driven.Add(id);
            Safe(st, () => fan.Set((float)duty));
        }
        _hub.CheckCards = _driven.Any(FanChannel.OnCard);
        _hub.Flush();
    }

    /// <summary>
    /// One fan of a graphics card. The card runs it, unless you switched it over; and it gets it back whenever something
    /// isn't as it should be: its temperature can't be read, it refuses a speed, or the PC goes to sleep.
    /// </summary>
    void Card(AppConfig cfg, FanStatus st, FanSettings? s, double now, Func<string, double?> eval)
    {
        var fan = st.Channel; var id = fan.Id;
        string? why = null; double? want = null;
        if (!cfg.Drives(id) || s is not { Manual: not null } and not { Curve: not null } || fan.ReadOnly is not null) _refused.Remove(id);
        else if (_refused.TryGetValue(id, out var no) && (no.Manual, no.Curve) == (s.Manual, s.Curve)) why = no.Why;
        else if (Environment.TickCount64 < Interlocked.Read(ref _asleepUntil)) { }
        else if (CardTemp(id) is not double hot) why = "The graphics card's temperature can't be read, so the card runs this fan until it can.";
        else
        {
            _refused.Remove(id);
            double target = Math.Max(s.Manual ?? eval(s.Curve!) ?? 100, s.MinPercent), floor = CardFloor(hot);
            bool stop = s.LetCardStop && target < fan.Min && floor <= 0;
            if (stop) _handedAt[id] = now;
            // back from the card's own control only after a while, or a curve at the minimum would switch to and fro
            else if (s.Manual is not null || !_handedAt.TryGetValue(id, out var handed) || now - handed >= 10)
            {
                _handedAt.Remove(id);
                double? last = _last.TryGetValue(id, out var l) ? l : null;
                double duty = CurveMath.NextDuty(target, last, new() { StepUp = s.StepUp, StepDown = s.StepDown });
                want = Math.Round(Math.Clamp(Math.Max(duty, floor), fan.Min, fan.Max), 1);
                // Does it do what it was told? The driver doesn't say when it doesn't.
                bool off = last is double told && (fan.Duty is float at && Math.Abs(at - told) > 10 || fan.Rpm == 0 && told > 0);
                if (!off) _offSince.Remove(id);
                else if (now - (_offSince.TryGetValue(id, out var since) ? since : _offSince[id] = now) >= CardPatience)
                {
                    why = fan.Rpm == 0 && !(fan.Duty is float d && Math.Abs(d - last!.Value) > 10) ? $"The card was told {last:0}% but the fan stands still" : $"The card was told {last:0}% but runs at {fan.Duty:0}%";
                    _refused[id] = (s.Manual, s.Curve, why += ". It has its fan back. To try again, switch it to Automatic and back to RigControl.");
                    want = null;
                }
            }
        }
        if (want is double w)
        {
            _driven.Add(id); // before the call: one that fails halfway is handed back too
            try { fan.Set((float)w); (st.Target, st.Error, _last[id]) = (w, null, w); return; }
            catch (Exception e) { _refused[id] = (s!.Manual, s.Curve, why = $"The card refused {w:0}%: {e.Message} It has its fan back."); }
        }
        if (_driven.Contains(id))
            try { fan.Release(); _driven.Remove(id); }
            catch (Exception e) { why = $"The card couldn't be given its fan back: {e.Message} Trying again."; }
        (st.Target, st.Error) = (null, why);
        _last.Remove(id); _offSince.Remove(id);
    }

    /// <summary>The warmest believable temperature of the card a fan is on, its core's if it has one.</summary>
    double? CardTemp(string fan)
    {
        var card = string.Join('/', fan.Split('/').Take(3)) + "/";
        var on = _sensors.Values.Where(t => t.Id.StartsWith(card, StringComparison.OrdinalIgnoreCase)).ToList();
        if (on.FirstOrDefault(t => t.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)) is { } core) on = [core];
        return on.Select(t => t.Value).Where(v => v is > 0 and < 130).Max();
    }

    /// <summary>A channel that runs a pump, by its hardware name or the name you gave it.</summary>
    public static bool IsPump(FanChannel fan, FanSettings? s) =>
        fan.Name.Contains("pump", StringComparison.OrdinalIgnoreCase) || s?.Name?.Contains("pump", StringComparison.OrdinalIgnoreCase) == true;

    static void Safe(FanStatus st, Action a)
    {
        try { a(); st.Error = null; } catch (Exception e) { st.Error = e.Message; }
    }

    /// <summary>Hands every fan this engine drove back to the hardware. Safe to call from a crash handler.</summary>
    public void ReleaseDriven()
    {
        foreach (var id in _driven.ToList())
            if (Status.TryGetValue(id, out var st)) Safe(st, st.Channel.Release);
        _driven.Clear();
        _hub.Flush();
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(3000);
        ReleaseDriven();
    }
}
