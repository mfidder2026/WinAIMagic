using System.Globalization;
using System.Runtime.InteropServices;
using WinAIMagic.Core.Support;

namespace WinAIMagic.App;

/// <summary>The app's own log: when it started, and what the user saw go wrong. Each message once, until it changes.</summary>
public sealed partial class AppState
{
    private string? speechProblem;

    /// <summary>The version and the PC, at the top of a report.</summary>
    public static string About
    {
        get
        {
            var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1e9;
            return string.Create(CultureInfo.InvariantCulture, $"WinAIMagic {Paths.AppVersion}{(Paths.Portable ? " (portable)" : "")}, {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, {Environment.ProcessorCount} threads, {memory:0} GB RAM");
        }
    }

    public void StartLog()
    {
        AppLog.Info("Start", About);
        Changed += LogProblems;
        WatchSlowdowns();
    }

    /// <summary>The engines, the image maker and the downloads write their own failures there.</summary>
    private void LogProblems()
    {
        var now = Speech.Shared.Problem;
        if (now is { Length: > 0 } && now != speechProblem) AppLog.Error("Spraak", now);
        speechProblem = now;
    }
}
