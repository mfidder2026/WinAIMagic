using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Chat.Share;

/// <summary>A phone the owner paired (Instellingen → Delen → Je eigen telefoon). Only the hash of its key is kept here; the key itself
/// stays in the phone's browser.</summary>
public sealed record OwnerDevice(Guid Id, string Name, string Hash, DateTimeOffset Added, DateTimeOffset? LastSeen = null)
{
    public static IReadOnlyList<OwnerDevice> Load(string json)
    {
        try { return json.Length == 0 ? [] : JsonSerializer.Deserialize<List<OwnerDevice>>(json, ChatJson.Options) ?? []; }
        catch (JsonException) { return []; }
    }

    public static string Save(IReadOnlyList<OwnerDevice> list) => list.Count == 0 ? "" : JsonSerializer.Serialize(list, ChatJson.Options);
}

/// <summary>The code this PC shows to pair a phone: valid once, for ten minutes.</summary>
public sealed record PairingOffer(string Code, DateTimeOffset Until);

/// <summary>The owner's own phone: all the owner's conversations, with the same tools and approvals as on the PC, over Tailscale. A key
/// that gives this much must not cross a network where others listen, and the page is plain HTTP: Tailscale encrypts it end to end
/// between the owner's own devices, a Wi-Fi network does not. Over the PC's own network only when the owner turns that on (Ook via
/// Wi-Fi), never from the internet.</summary>
public sealed partial class ShareServer
{
    public static readonly TimeSpan PairingTime = TimeSpan.FromMinutes(10);
    private PairingOffer? pairing;

    // MARK: - the paired phones

    public IReadOnlyList<OwnerDevice> Devices { get; private set; }

    /// <summary>The code that is valid now, or null.</summary>
    public PairingOffer? Pairing { get { lock (sync) return pairing is { } p && p.Until > DateTimeOffset.UtcNow ? p : null; } }

    /// <summary>A new pairing code; an earlier one no longer works.</summary>
    public PairingOffer StartPairing()
    {
        var offer = new PairingOffer(NewCode(), DateTimeOffset.UtcNow + PairingTime);
        lock (sync) pairing = offer;
        Changed?.Invoke();
        return offer;
    }

    public void CancelPairing()
    {
        lock (sync) pairing = null;
        Changed?.Invoke();
    }

    public void Unpair(Guid id)
    {
        if (Devices.FirstOrDefault(d => d.Id == id) is not { } device) return;
        ChangeDevices(list => [.. list.Where(d => d.Id != id)]);
        Activity.Forget(Connections.PhoneId(id));
        AppLog.Info("Delen", $"telefoon ontkoppeld: {device.Name}");
    }

    private void ChangeDevices(Func<IReadOnlyList<OwnerDevice>, IReadOnlyList<OwnerDevice>> change)
    {
        lock (sync) Devices = change(Devices);
        // the settings belong to the owner's thread; what is written there is the list as it is by then
        void Keep()
        {
            try { Settings.Shared.ShareDevices = OwnerDevice.Save(Devices); }
            // the file is in use for a moment: it goes with the next change
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("Delen", e.Message); }
        }
        if (Owner is { } owner) owner.Post(_ => Keep(), null);
        else Keep();
        Changed?.Invoke();
    }

    /// <summary>A phone that drops off was last there at its last request, not at the minute its "laatst" was kept.</summary>
    private void PhonesGone(IReadOnlyList<Peer> gone)
    {
        var last = gone.Where(p => p.Kind == PeerKind.Phone).ToDictionary(p => p.Id, p => p.Last);
        if (last.Count > 0)
            ChangeDevices(list => [.. list.Select(d => last.TryGetValue(Connections.PhoneId(d.Id), out var t) && !(d.LastSeen >= t) ? d with { LastSeen = t } : d)]);
    }

    /// <summary>32 random bytes, as hex: the phone's key.</summary>
    public static string NewToken() => RandomNumberGenerator.GetHexString(64, lowercase: true);

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>The device whose key this is (compared as hashes, in constant time).</summary>
    public static OwnerDevice? DeviceFor(string? token, IReadOnlyList<OwnerDevice> list)
    {
        if (token is not { Length: 64 }) return null;
        var hash = Encoding.ASCII.GetBytes(Hash(token));
        return list.FirstOrDefault(d => CryptographicOperations.FixedTimeEquals(hash, Encoding.UTF8.GetBytes(d.Hash)));
    }

    /// <summary>The address the phone opens to pair, as a QR code: the code goes along after #, so it never reaches a log.</summary>
    public static string PairingUrl(string address, string code) => address + "/#pair=" + code;

    // MARK: - requests

    private async Task OwnerRequestAsync(ShareConnection c, Options options)
    {
        var r = c.Request;
        if (!options.Phone)
        {
            await c.ErrorAsync(404, L("Je telefoon staat uit op de pc (Instellingen → Delen)."), "phone_off").ConfigureAwait(false);
            return;
        }
        if (!ShareNetwork.OwnerAllowed(c.Client, c.Local, options.PhoneLan))
        {
            AppLog.Error("Delen", $"telefoon geweigerd: {c.Client} kwam niet via Tailscale{(options.PhoneLan ? " of het eigen netwerk" : "")}");
            await c.ErrorAsync(403, options.PhoneLan ? L("Je eigen gesprekken zijn alleen via Tailscale of je eigen Wi-Fi-netwerk te bereiken.")
                : L("Je eigen gesprekken zijn alleen via Tailscale te bereiken, of via Wi-Fi als dat op de pc aanstaat."), "not_tailscale").ConfigureAwait(false);
            return;
        }
        if (r is { Path: "/api/owner/pair", Method: "POST" }) { await PairAsync(c).ConfigureAwait(false); return; }
        // a key cannot be guessed (32 random bytes): a wrong one is an old one (unpaired, or from before), and does not close the door to
        // a phone that pairs again from the same address
        var token = r.Header("x-owner");
        if (DeviceFor(token, Devices) is not { } device)
        {
            await c.ErrorAsync(401, L("Deze telefoon is niet (meer) gekoppeld."), "unpaired").ConfigureAwait(false);
            return;
        }
        c.Admit();
        if (!await ReadBody(c).ConfigureAwait(false)) return;
        // when it was last used, kept at most once a minute
        var time = DateTimeOffset.UtcNow;
        if (!(time - device.LastSeen <= TimeSpan.FromMinutes(1)))
            ChangeDevices(list => [.. list.Select(d => d.Id == device.Id ? d with { LastSeen = time } : d)]);
        Interlocked.Increment(ref requests);
        Activity.Saw(Connections.PhoneId(device.Id), device.Name, PeerKind.Phone);
        if (r.Path == "/api/owner/info")
        {
            var info = await InfoAsync().ConfigureAwait(false);
            info["owner"] = true;
            info["device"] = device.Name;
            await c.JsonAsync(200, info).ConfigureAwait(false);
        }
        else if (r is { Path: "/api/owner/unpair", Method: "POST" })
        {
            Unpair(device.Id);
            await c.JsonAsync(200, new JsonObject { ["ok"] = true }).ConfigureAwait(false);
        }
        else if (IsWebApi(r.Path)) await WebApiAsync(c, OwnerRoots(), owner: true, () => now.Phone && DeviceFor(token, Devices) != null).ConfigureAwait(false);
        else await c.ErrorAsync(404, L($"Onbekend adres: {r.Path}")).ConfigureAwait(false);
    }

    /// <summary>The pairing code becomes the phone's key. A code can be guessed (12 characters), a key cannot: ten wrong codes close the
    /// door for ten minutes. Who asks is still a stranger, so the few bytes come at once.</summary>
    private async Task PairAsync(ShareConnection c)
    {
        if (Blocked(c.Client)) { await c.ErrorAsync(429, L("Te vaak een verkeerde code. Probeer het over 10 minuten opnieuw.")).ConfigureAwait(false); return; }
        if (!await ReadBody(c, 4096, ShareConnection.HeadTime).ConfigureAwait(false)) return;
        var body = c.Request.Json;
        var code = Text(body, "code");
        bool right;
        lock (sync)
        {
            right = pairing is { } offer && offer.Until > DateTimeOffset.UtcNow && CodeMatches(code, offer.Code);
            if (right) pairing = null;   // once, also when two phones come at the same moment
        }
        if (!right)
        {
            Failed(c.Client);
            await c.ErrorAsync(401, L("Deze koppelcode klopt niet of is verlopen. Maak op de pc een nieuwe."), "bad_pairing").ConfigureAwait(false);
            return;
        }
        var token = NewToken();
        var name = string.Concat((Text(body, "name") ?? "").Where(x => !char.IsControl(x))).Trim();
        var device = new OwnerDevice(Guid.NewGuid(), name.Length == 0 ? L("Telefoon") : TextLimit.Prefix(name, 40), Hash(token), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        ChangeDevices(list => [.. list, device]);
        AppLog.Info("Delen", $"telefoon gekoppeld: {device.Name} ({c.Client})");
        await c.JsonAsync(200, new JsonObject { ["token"] = token, ["device"] = device.Name }).ConfigureAwait(false);
    }

    private static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static bool Yes(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    /// <summary>The owner may work in any folder of their own: from the user folder, or from a drive (work is often not in the user
    /// folder on Windows).</summary>
    private static IReadOnlyList<string> OwnerRoots()
    {
        var o = new List<string> { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        try { o.AddRange(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.Name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return o;
    }
}
