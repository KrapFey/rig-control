using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace RigControl.Core;

/// <summary>
/// Pairs with a Philips Hue bridge. OpenRGB drives the lamps itself, but only learns of a bridge from its settings file,
/// so this gets the key (the user presses the bridge's button) and writes it there.
/// </summary>
public static class HueBridge
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    static string FileIn(string openRgbFolder) => Path.Combine(openRgbFolder, "OpenRGB.json");

    /// <summary>The paired bridge's address, or null.</summary>
    public static string? Paired(string openRgbFolder)
    {
        try { return (string?)Load(openRgbFolder)["PhilipsHueDevices"]?["bridges"]?[0]?["ip"]; }
        catch { return null; }
    }

    /// <summary>Asks Philips which bridge is on this network (it answers by the home's internet address), or null.</summary>
    public static async Task<string?> FindAsync()
    {
        try { return (string?)JsonNode.Parse(await Http.GetStringAsync("https://discovery.meethue.com"))?[0]?["internalipaddress"]; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>An address inside a home network: nothing is ever asked of, or sent to, one outside it.</summary>
    public static bool IsHome(string address) => IPAddress.TryParse(address, out var ip) && ip.GetAddressBytes() is [var a, var b, _, _]
        && ip.ToString() == address && (a == 10 || (a == 172 && b is >= 16 and <= 31) || (a == 192 && b == 168) || (a == 169 && b == 254));

    /// <summary>
    /// Asks the bridge for a key: works within half a minute of its button being pressed. Gives what to <see cref="Save"/>,
    /// or what went wrong.
    /// </summary>
    public static async Task<(JsonObject? bridge, string? problem)> PairAsync(string address)
    {
        if (!IsHome(address)) return (null, "That isn't an address in a home network, like 192.168.1.20.");
        return await PairAsync($"http://{address}", address);
    }

    internal static async Task<(JsonObject? bridge, string? problem)> PairAsync(string url, string address)
    {
        try
        {
            var about = JsonNode.Parse(await Http.GetStringAsync($"{url}/api/0/config"));
            if ((string?)about?["mac"] is not { Length: > 0 } mac) return (null, "There's no Hue bridge at that address.");
            using var ask = new StringContent("""{"devicetype":"RigControl#pc","generateclientkey":true}""", Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync($"{url}/api", ask);
            var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync())?[0];
            if ((int?)answer?["error"]?["type"] == 101) return (null, "The button on the bridge wasn't pressed. Press it, then choose Pair within 30 seconds.");
            if ((string?)answer?["success"]?["username"] is not { Length: > 0 } user) return (null, $"The bridge said no: {(string?)answer?["error"]?["description"] ?? "no reason given"}.");
            return (new JsonObject
            {
                ["ip"] = address, ["mac"] = mac, ["username"] = user, ["clientkey"] = (string?)answer["success"]!["clientkey"] ?? "", ["autoconnect"] = false, ["entertainment"] = false,
            }, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (null, "No answer from that address. Is the bridge on, and on the same network?"); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return (null, "What's at that address isn't a Hue bridge."); }
    }

    /// <summary>
    /// Keeps a paired bridge, or forgets it (null; the key stays on the bridge until it's removed in the Hue app). Only
    /// while the lighting engine is stopped: the file is its, and it reads it as it starts.
    /// </summary>
    public static void Save(string openRgbFolder, JsonObject? bridge)
    {
        var settings = Load(openRgbFolder);
        settings.Remove("PhilipsHueDevices");
        if (bridge is not null) settings["PhilipsHueDevices"] = new JsonObject { ["bridges"] = new JsonArray(bridge) };
        Write(openRgbFolder, settings);
    }

    static JsonObject Load(string folder) => File.Exists(FileIn(folder)) ? JsonNode.Parse(File.ReadAllText(FileIn(folder)))?.AsObject() ?? [] : [];

    static void Write(string folder, JsonObject settings)
    {
        Directory.CreateDirectory(folder);
        string file = FileIn(folder), draft = file + ".tmp";
        File.WriteAllText(draft, settings.ToJsonString(new() { WriteIndented = true }));
        File.Move(draft, file, true); // whole or not at all: the other settings in it are OpenRGB's
    }
}
