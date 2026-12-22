using HidSharp;

namespace RigControl.Core;

/// <summary>One extra setting with how it's read (null: the device doesn't answer for it; -1: not one of the choices) and written.</summary>
sealed record RazerExtra(ExtraSetting Setting, Func<int?> Read, Action<int> Write)
{
    public static Dictionary<string, int> ReadAll(IEnumerable<RazerExtra> extras)
    {
        var values = new Dictionary<string, int>();
        foreach (var e in extras)
            if (e.Read() is int v) values[e.Setting.Id] = v;
        return values;
    }

    /// <summary>Writes the ones that differ; never one the device didn't answer for, or a value outside the setting.</summary>
    public static void ApplyAll(IEnumerable<RazerExtra> extras, PeripheralSettings want, PeripheralState now)
    {
        if (want.Extras is not { Count: > 0 } wanted || now.Extras is not { } have) return;
        foreach (var e in extras)
        {
            var s = e.Setting;
            int max = s.Choices.Length > 0 ? s.Choices.Length - 1 : s.Max > s.Min ? s.Max : 1;
            if (wanted.TryGetValue(s.Id, out var v) && have.TryGetValue(s.Id, out var current) && v != current && v >= s.Min && v <= max) e.Write(v);
        }
    }

    /// <summary>
    /// Razer's report cut short to fit a numbered HID report, as its headsets and microphones take it: the same fields after
    /// the report id. <paramref name="crcAt"/> is where the checksum goes, <paramref name="crcFrom"/> where it starts.
    /// </summary>
    public static RazerKeyboard.Transport NumberedTransport(Action<byte[]> set, Action<byte[]> get, byte reportId, int length, int crcFrom, int crcAt, int waitMs)
    {
        var gate = new object();
        return (tid, cls, id, size, args) =>
        {
            var req = new byte[length];
            req[0] = reportId;
            req[2] = tid;
            req[6] = size;
            req[7] = cls;
            req[8] = id;
            args.CopyTo(req, 9);
            for (int i = crcFrom; i < crcAt; i++) req[crcAt] ^= req[i];
            lock (gate)
            {
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    set(req);
                    Thread.Sleep(waitMs * (attempt + 1));
                    var resp = new byte[length];
                    resp[0] = reportId;
                    get(resp);
                    // Lighting frames go to the same microphone at the same time: another command's reply is asked again.
                    if (resp[1] is 0 or 1 || resp[7] != cls || resp[8] != id) continue;
                    if (resp[1] != 2) return null;
                    var data = new byte[80];
                    Array.Copy(resp, 9, data, 0, crcAt - 9);
                    data[79] = resp[6]; // how many bytes the reply has: some settings come in two lengths
                    return data;
                }
            }
            return null;
        };
    }

    /// <summary>The first usage page of a HID collection (0 when Windows doesn't say).</summary>
    public static uint UsagePage(HidDevice dev)
    {
        try { return dev.GetReportDescriptor().DeviceItems.SelectMany(i => i.Usages.GetAllValues()).Select(u => u >> 16).FirstOrDefault(); }
        catch { return 0; }
    }
}
