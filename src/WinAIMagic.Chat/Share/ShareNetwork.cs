using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WinAIMagic.Chat.Share;

/// <summary>The addresses this PC can be reached on, and which of them are the owner's own network or Tailscale.</summary>
public static class ShareNetwork
{
    /// <summary>One address of this PC. Routed: its network leads further, so it is the office's or home's, not a cable to one other PC
    /// or a network Hyper-V made for itself.</summary>
    public readonly record struct Own(string Address, bool Routed);

    private static byte[]? Bytes(string address, out bool six)
    {
        six = false;
        if (!IPAddress.TryParse(address, out var a)) return null;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        six = a.AddressFamily == AddressFamily.InterNetworkV6;
        return a.GetAddressBytes();
    }

    /// <summary>Tailscale's addresses: 100.64.0.0/10 and fd7a:115c:a1e0::/48. The PC itself (loopback) counts too.</summary>
    public static bool IsTailscaleOrLocal(string address)
    {
        if (Bytes(address, out var six) is not { } b) return false;
        if (six) return IPAddress.IsLoopback(new IPAddress(b)) || b is [0xFD, 0x7A, 0x11, 0x5C, 0xA1, 0xE0, ..];
        return b is [127, 0, 0, 1] || (b[0] == 100 && (b[1] & 0xC0) == 64);
    }

    /// <summary>The request came from one of the owner's devices over Tailscale (or from this PC): both the sender and the PC's address
    /// it reached are Tailscale's (or loopback). Over the local network a phone is refused, even with its key.</summary>
    public static bool ViaTailscale(string remote, string? local) => IsTailscaleOrLocal(remote) && local != null && IsTailscaleOrLocal(local);

    /// <summary>An address on a local network: 10/8, 172.16/12, 192.168/16, link-local (169.254/16, fe80::/10) and IPv6's own private
    /// range (fc00::/7). Not the internet, and not Tailscale's.</summary>
    public static bool IsLocalNetwork(string address)
    {
        if (Bytes(address, out var six) is not { } b) return false;
        if (six) return ((b[0] == 0xFE && (b[1] & 0xC0) == 0x80) || (b[0] & 0xFE) == 0xFC) && !IsTailscaleOrLocal(address);
        return b[0] == 10 || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>Whether a phone's request may be answered: over Tailscale (or from this PC) always; over the local network only when the
    /// owner turned that on, and then only from the same kind of network the PC was reached on.</summary>
    public static bool OwnerAllowed(string remote, string? local, bool lan) =>
        ViaTailscale(remote, local) || (lan && IsLocalNetwork(remote) && local != null && IsLocalNetwork(local));

    /// <summary>This PC's IPv4 addresses on the adapters that are up.</summary>
    public static IReadOnlyList<Own> OwnAddresses()
    {
        var o = new List<Own>();
        NetworkInterface[] adapters;
        try { adapters = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return o; }
        foreach (var adapter in adapters)
        {
            if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try
            {
                var ip = adapter.GetIPProperties();
                bool routed = ip.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var a in ip.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork) o.Add(new Own(a.Address.ToString(), routed));
            }
            catch (NetworkInformationException) { }   // an adapter that just went away
        }
        return o;
    }

    /// <summary>The addresses colleagues can type: by number first, because not every PC or phone finds this PC's .local name, and only
    /// those on a network that leads further when there is one.</summary>
    public static IReadOnlyList<string> Addresses(int port, IReadOnlyList<Own>? own = null, string? name = null)
    {
        var all = (own ?? OwnAddresses()).Where(a => !a.Address.StartsWith("169.254.", StringComparison.Ordinal) && !IsTailscaleOrLocal(a.Address)).ToList();
        if (all.Exists(a => a.Routed)) all.RemoveAll(a => !a.Routed);
        var o = all.Select(a => $"http://{a.Address}:{port}").Distinct().ToList();
        if (o.Count > 0) o.Add($"http://{(name ?? Environment.MachineName).ToLowerInvariant()}.local:{port}");
        return o;
    }

    /// <summary>This PC's Tailscale address, when Tailscale is on. Read from the adapters: nothing of Tailscale is started for it.</summary>
    public static string? TailscaleAddress(IReadOnlyList<Own>? own = null) =>
        (own ?? OwnAddresses()).Select(a => a.Address).FirstOrDefault(a => IsTailscaleOrLocal(a) && a != "127.0.0.1");

    /// <summary>The addresses a phone can open: Tailscale's first (it works at home and away), then the ones on the network when that is
    /// on.</summary>
    public static IReadOnlyList<string> PhoneAddresses(int port, bool lan, IReadOnlyList<Own>? own = null, string? name = null)
    {
        own ??= OwnAddresses();
        var o = new List<string>();
        if (TailscaleAddress(own) is { } t) o.Add($"http://{t}:{port}");
        if (lan) o.AddRange(Addresses(port, own, name));
        return o;
    }
}
