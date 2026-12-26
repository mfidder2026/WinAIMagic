namespace WinAIMagic.Core.Support;

/// <summary>A file of the app that could not be read is put aside, never written over: it may be repaired by hand.</summary>
public static class KeptFile
{
    /// <summary>Moves it to name.bad, or name.2.bad and on when an earlier one is still there. Null when it cannot be moved: then the
    /// app must not write to it either.</summary>
    public static string? PutAside(string file)
    {
        for (int n = 1; n < 1000; n++)
        {
            var bad = file + (n == 1 ? ".bad" : $".{n}.bad");
            if (File.Exists(bad)) continue;
            try { File.Move(file, bad); return bad; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(bad)) continue;   // another one took the name just now
                AppLog.Error("bestand", $"{Path.GetFileName(file)}: {e.Message}");
                return null;
            }
        }
        return null;
    }
}
