using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.Studio.Meetings;

/// <summary>Whether the engine may get a conversation: checked before every request to the model. It must run on this PC alone, be
/// reachable from this PC alone, and write nothing of what it reads to the disk.</summary>
public static class MeetingPrivacy
{
    public enum Reason { Elsewhere, Cluster, Network, DiskCache }

    public sealed class Refusal(Reason reason) : Exception(Text(reason))
    {
        public Reason Reason { get; } = reason;

        private static string Text(Reason r) => r switch
        {
            Reason.Elsewhere => L("Het model draait niet op deze pc. Een gesprek gaat daar niet heen."),
            Reason.Cluster => L("Het model is verdeeld over meer computers (Cluster). Een gesprek blijft op deze pc: zet de helpers uit en start het model opnieuw."),
            Reason.Network => L("De engine is bereikbaar vanaf het netwerk. Zet het adres in de instellingen op 127.0.0.1 en start het model opnieuw."),
            _ => L("De engine zou dit gesprek op de schijf bewaren. Stop het model en klik opnieuw op Verwerk."),
        };
    }

    private static readonly string[] Here = ["127.0.0.1", "localhost", "::1", "[::1]"];
    private static bool IsHere(string host) => Here.Contains(host.ToLowerInvariant());

    /// <param name="host">The address the engine listens on.</param>
    /// <param name="helpers">The computers that take part (Cluster).</param>
    /// <param name="arguments">What the engine was started with.</param>
    public static void Check(Uri url, string? host = null, string? helpers = null, IReadOnlyList<string>? arguments = null)
    {
        if (!IsHere(url.Host)) throw new Refusal(Reason.Elsewhere);
        arguments ??= [];
        if (!string.IsNullOrEmpty(helpers) || arguments.Contains("--rpc")) throw new Refusal(Reason.Cluster);
        if (host != null && !IsHere(host)) throw new Refusal(Reason.Network);
        for (int i = 0; i + 1 < arguments.Count; i++)
            if (arguments[i] == "--host" && !IsHere(arguments[i + 1])) throw new Refusal(Reason.Network);
        // the engine's slot is saved per conversation of the chat (SlotKeeper); after YieldTo none owns it, so this text is never saved
        if (SlotKeeper.At(url)?.Current != null) throw new Refusal(Reason.DiskCache);
    }
}
