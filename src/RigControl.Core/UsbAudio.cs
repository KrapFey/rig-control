using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace RigControl.Core;

/// <summary>
/// The sound controls Windows has for a USB microphone or headset: levels, how loud it plays your own voice back, and the
/// sample rate. The declarations are our own because NAudio's IAudioMute has get and set the wrong way round: reading it mutes.
/// </summary>
static class UsbAudio
{
    /// <summary>The device's active playback or recording side, by its USB ids, or null when there's none or more than one.</summary>
    static MMDevice? Endpoint(int vid, int pid, DataFlow flow)
    {
        using var all = new MMDeviceEnumerator();
        // Looking through them all takes long, and this is asked for every setting: try the one found last time.
        if (Known.TryGetValue((vid, pid, flow), out var id))
            try { if (all.GetDevice(id) is { State: DeviceState.Active } same) return same; }
            catch (COMException) { }
        MMDevice? found = null;
        foreach (var d in all.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            bool match = false;
            try { match = DevicePath(d.ID).Contains($"vid_{vid:x4}&pid_{pid:x4}", StringComparison.OrdinalIgnoreCase); } catch { }
            if (match && found is not null) { d.Dispose(); found.Dispose(); return null; }
            if (match) found = d; else d.Dispose();
        }
        if (found is not null) Known[(vid, pid, flow)] = found.ID;
        return found;
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int, DataFlow), string> Known = new();

    /// <summary>Opens the microphone and tells how loud it is right now.</summary>
    public static InputMeter? Meter(int vid, int pid) => With(vid, pid, DataFlow.Capture, d => new InputMeter(d.ID));

    static T? With<T>(int vid, int pid, DataFlow flow, Func<MMDevice, T?> use)
    {
        try { using var d = Endpoint(vid, pid, flow); return d is null ? default : use(d); }
        catch (Exception e) when (e is COMException or InvalidCastException or IOException or UnauthorizedAccessException) { return default; } // unplugged meanwhile
    }

    /// <summary>Levels (0–100 %), monitoring and sample rate as settings; those the device hasn't got aren't shown.</summary>
    public static RazerExtra[] Extras(int vid, int pid, int[] rates)
    {
        const string Group = "Sound";
        RazerExtra Mute(string id, string label, DataFlow flow) => new(new() { Id = id, Group = Group, Label = label, Live = true },
            () => With(vid, pid, flow, d => (int?)(d.AudioEndpointVolume.Mute ? 1 : 0)),
            v => With(vid, pid, flow, d => { d.AudioEndpointVolume.Mute = v == 1; return 0; }));
        RazerExtra Level(string id, string label, DataFlow flow) => new(new() { Id = id, Group = Group, Label = label, Max = 100, Unit = " %", Live = true },
            () => With(vid, pid, flow, d => (int?)Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100)),
            v => With(vid, pid, flow, d => { d.AudioEndpointVolume.MasterVolumeLevelScalar = v / 100f; return 0; }));
        return
        [
            Mute("micMute", "Mute the microphone", DataFlow.Capture),
            Level("micLevel", "Microphone level", DataFlow.Capture),
            Level("headphoneLevel", "Headphone level", DataFlow.Render),
            new(new() { Id = "monitor", Group = Group, Label = "Hear yourself in the headphones", Live = true },
                () => With(vid, pid, DataFlow.Render, d => Monitor(d.ID) is { Mute: { } m } ? m.GetMute() == 0 ? 1 : (int?)0 : null),
                v => With(vid, pid, DataFlow.Render, d => { Monitor(d.ID)?.Mute?.SetMute(v == 0 ? 1 : 0, IntPtr.Zero); return 0; })),
            new(new() { Id = "monitorLevel", Group = Group, Label = "Your voice in the headphones", Max = 100, Unit = " %", Live = true },
                () => With(vid, pid, DataFlow.Render, d => Monitor(d.ID) is { } m ? ReadLevel(m.Volume) : null),
                v => With(vid, pid, DataFlow.Render, d => { if (Monitor(d.ID) is { } m) WriteLevel(m.Volume, v); return 0; })),
            new(new() { Id = "sampleRate", Group = Group, Label = "Sample rate", Choices = [.. rates.Select(r => FormattableString.Invariant($"{r / 1000.0:0.#} kHz"))], Live = true },
                () => With(vid, pid, DataFlow.Capture, d => (int?)Array.IndexOf(rates, SampleRate(d.ID))),
                v => With(vid, pid, DataFlow.Capture, d => { SetSampleRate(d.ID, rates[v]); return 0; })),
        ];
    }

    static int? ReadLevel(IAudioVolumeLevel v)
    {
        v.GetLevelRange(0, out float min, out float max, out _);
        v.GetLevel(0, out float db);
        return max > min ? (int)Math.Round(Math.Clamp((db - min) / (max - min), 0, 1) * 100) : null;
    }

    static void WriteLevel(IAudioVolumeLevel v, int percent)
    {
        v.GetLevelRange(0, out float min, out float max, out _);
        v.SetLevelUniform(min + (max - min) * percent / 100, IntPtr.Zero);
    }

    static int SampleRate(string id) => UseFormat(id, (_, format) => Marshal.ReadInt32(format, 4));

    static void SetSampleRate(string id, int hz) => UseFormat(id, (policy, format) =>
    {
        // WAVEFORMATEX: samples a second at 4, bytes a second at 8, bytes per sample of all channels at 12.
        Marshal.WriteInt32(format, 4, hz);
        Marshal.WriteInt32(format, 8, hz * Marshal.ReadInt16(format, 12));
        policy.SetDeviceFormat(id, format, IntPtr.Zero);
        return 0;
    });

    static int UseFormat(string id, Func<IPolicyConfig, IntPtr, int> use)
    {
        var policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new("870af99c-171d-4f9e-af0d-e63df40c2bc9"))!)!;
        policy.GetDeviceFormat(id, 0, out var format);
        try { return use(policy, format); }
        finally { Marshal.FreeCoTaskMem(format); }
    }

    // ---- What's inside the device: jacks, volumes, mutes and mixers, joined up ("device topology") ----

    sealed record MonitorPath(IAudioVolumeLevel Volume, IAudioMute? Mute);

    /// <summary>The adapter's own path, which has the USB ids in it (the endpoint's hasn't).</summary>
    static string DevicePath(string endpointId)
    {
        Jack(endpointId).GetDeviceIdConnectedTo(out var path);
        return path;
    }

    static IConnector Jack(string endpointId)
    {
        var all = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        all.GetDevice(endpointId, out var device);
        var iid = typeof(IDeviceTopology).GUID;
        device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out var topology);
        ((IDeviceTopology)topology).GetConnector(0, out var jack);
        return jack;
    }

    /// <summary>
    /// The volume of the microphone in the headphones: going back from the headphone jack, the one past the mixer.
    /// The one before it is the headphone volume itself.
    /// </summary>
    static MonitorPath? Monitor(string renderId)
    {
        Jack(renderId).GetConnectedTo(out var jack);
        return Search((IPart)jack, false, null, 0);

        static MonitorPath? Search(IPart part, bool mixed, IAudioVolumeLevel? volume, int depth)
        {
            if (depth > 12) return null;
            part.GetSubType(out var type);
            if (type == Sum) mixed = true;
            if (mixed && type == Volume) volume = Get<IAudioVolumeLevel>(part);
            if (volume is not null && type == Mute) return new(volume, Get<IAudioMute>(part));
            IPartsList list;
            try { part.EnumPartsIncoming(out list); }
            catch (COMException) { return volume is null ? null : new(volume, null); } // the far end
            list.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                list.GetPart(i, out var next);
                if (Search(next, mixed, volume, depth + 1) is { } found) return found;
            }
            return null;
        }
    }

    static T? Get<T>(IPart part) where T : class
    {
        var iid = typeof(T).GUID;
        try { part.Activate(23, ref iid, out var o); return o as T; } catch (COMException) { return null; }
    }

    static readonly Guid Sum = new("DA441A60-C556-11D0-8A2B-00A0C9255AC1"), Volume = new("3A5ACC00-C557-11D0-8A2B-00A0C9255AC1"), Mute = new("02B223C0-C557-11D0-8A2B-00A0C9255AC1");

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void _EnumAudioEndpoints();
        void _GetDefaultAudioEndpoint();
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made); }

    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology
    {
        void GetConnectorCount(out uint count);
        void GetConnector(uint index, out IConnector connector);
    }

    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector
    {
        void _GetType();
        void _GetDataFlow();
        void _ConnectTo();
        void _Disconnect();
        void _IsConnected();
        void GetConnectedTo(out IConnector other);
        void _GetConnectorIdConnectedTo();
        void GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string path);
    }

    [ComImport, Guid("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPart
    {
        void _GetName();
        void _GetLocalId();
        void _GetGlobalId();
        void _GetPartType();
        void GetSubType(out Guid type);
        void _GetControlInterfaceCount();
        void _GetControlInterface();
        void EnumPartsIncoming(out IPartsList parts);
        void _EnumPartsOutgoing();
        void _GetTopologyObject();
        void Activate(int context, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    }

    [ComImport, Guid("6DAA848C-5EB0-45CC-AEA5-998A2CDA1FFB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPartsList
    {
        void GetCount(out uint count);
        void GetPart(uint index, out IPart part);
    }

    [ComImport, Guid("DF45AEEA-B74A-4B6B-AFAD-2366B6AA012E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMute
    {
        void SetMute(int muted, IntPtr context);
        int GetMute();
    }

    [ComImport, Guid("7FB7B48F-531D-44A2-BCB3-5AD5A134B3DC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioVolumeLevel
    {
        void GetChannelCount(out uint count);
        void GetLevelRange(uint channel, out float min, out float max, out float step);
        void GetLevel(uint channel, out float db);
        void SetLevel(uint channel, float db, IntPtr context);
        void SetLevelUniform(float db, IntPtr context);
    }

    /// <summary>What Windows' own Sound settings use to change the default format; undocumented, but unchanged since Windows 7.</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void _GetMixFormat();
        void GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, int defaultFormat, out IntPtr format);
        void _ResetDeviceFormat();
        void SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string id, IntPtr endpointFormat, IntPtr mixFormat);
    }
}

/// <summary>
/// How loud a microphone is now. Windows only measures it while something records, so this does; the sound itself is
/// thrown away. Dispose to let go of the microphone.
/// </summary>
public sealed class InputMeter : IDisposable
{
    public const double Floor = -60;
    readonly WasapiRecorder _recorder;
    volatile float _peak;
    volatile bool _stopped;
    /// <summary>The microphone was unplugged or its format changed: open a new one.</summary>
    public bool Stopped => _stopped;

    internal InputMeter(string endpointId)
    {
        using var all = new MMDeviceEnumerator();
        // Raw: what the microphone sends, before Windows' noise suppression turns a quiet room into silence.
        WasapiRecorder Record(bool raw)
        {
            var builder = new WasapiRecorderBuilder().WithDevice(all.GetDevice(endpointId));
            return (raw ? builder.WithRawMode() : builder).Build();
        }
        try { _recorder = Record(true); }
        catch (Exception e) when (e is COMException or InvalidOperationException or NotSupportedException) { _recorder = Record(false); }
        _recorder.RecordingStopped += (_, _) => _stopped = true;
        _recorder.StartRecording();
        var format = _recorder.WaveFormat;
        _recorder.DataAvailable += (buffer, _, _, _) =>
        {
            if (format.BitsPerSample != 32) return; // shared recording is always 32-bit float
            float peak = 0;
            foreach (var s in MemoryMarshal.Cast<byte, float>(buffer)) peak = Math.Max(peak, Math.Abs(s));
            _peak = Math.Max(peak, _peak * 0.9f); // falls gently, so a short sound can be seen
        };
    }

    public static InputMeter? Open((int Vid, int Pid) device) => Demo.On ? null : UsbAudio.Meter(device.Vid, device.Pid);

    /// <summary>The peak in dB below the loudest there is: 0 is clipping, <see cref="Floor"/> or less is silence.</summary>
    public double Decibels => _peak > 0 ? Math.Max(Floor, 20 * Math.Log10(_peak)) : Floor;

    public void Dispose()
    {
        try { _recorder.StopRecording(); _recorder.Dispose(); } catch { } // unplugged meanwhile
    }
}
