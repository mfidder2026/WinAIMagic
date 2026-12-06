using System.Text;
using System.Text.RegularExpressions;
using WinAIMagic.Core.Support;
using Xunit;

namespace WinAIMagic.Engine.Tests;

/// <summary>Brief §4: settings.json atomically written, API keys encrypted, and each setting there once.</summary>
public class SettingsFileTests : EngineTest
{
    [Fact]
    public void TheUnencryptedCopyOfTheFirstVersionGoes()
    {
        File.WriteAllText(Paths.SettingsFile, "{ \"Shared\": { \"ApiKey\": \"oude-sleutel-789\" }, \"Port\": 8081 }");
        var loaded = Settings.Load();
        Assert.Equal(8081, loaded.Port);
        var text = File.ReadAllText(Paths.SettingsFile);
        Assert.DoesNotContain("oude-sleutel-789", text);
        Assert.DoesNotContain("\"Shared\"", text);
    }

    [Fact]
    public void KeysAreEncryptedAndNothingIsStoredTwice()
    {
        Settings.Shared.ApiKey = "geheime-sleutel-123";
        Settings.Shared.BraveKey = "brave-sleutel-456";
        var text = File.ReadAllText(Paths.SettingsFile);
        Assert.DoesNotContain("geheime-sleutel-123", text);
        Assert.DoesNotContain("brave-sleutel-456", text);
        Assert.DoesNotContain("\"Shared\"", text);
        Assert.Equal(1, Regex.Matches(text, "\"Port\"").Count);
        var again = Settings.Load();
        Assert.Equal("geheime-sleutel-123", again.ApiKey);
        Assert.Equal("brave-sleutel-456", again.BraveKey);
    }
}

/// <summary>Every text in the code has its translation in every language, with the same values (brief §10).</summary>
public class TranslationTests : EngineTest
{
    private static readonly Regex Start = new(@"\bL\((\$?)""");

    /// <summary>Each L("...") and L($"..."). A hole may hold a string of its own, as in
    /// L($"Ontbreekt: {string.Join(", ", missing)}."), so the text ends at the first quote outside the holes.</summary>
    private static IEnumerable<(bool Interpolated, string Body)> Literals(string src)
    {
        foreach (Match m in Start.Matches(src))
        {
            bool interp = m.Groups[1].Value == "$";
            int i = m.Index + m.Length, depth = 0;
            while (i < src.Length)
            {
                char c = src[i];
                if (c == '\\' && depth == 0) { i += 2; continue; }
                if (interp && depth == 0 && i + 1 < src.Length && (c == '{' || c == '}') && src[i + 1] == c) { i += 2; continue; }
                if (interp && c == '{') depth++;
                else if (interp && c == '}' && depth > 0) depth--;
                else if (c == '"' && depth == 0) break;
                else if (c == '"' || (c == '\'' && depth > 0))
                {
                    // a string or a char inside a hole
                    for (i++; i < src.Length && src[i] != c; i++)
                        if (src[i] == '\\') i++;
                }
                i++;
            }
            yield return (interp, src[(m.Index + m.Length)..Math.Min(i, src.Length)]);
        }
    }

    private static string KeyOf(bool interpolated, string body)
    {
        var text = body.Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\\", "\\");
        if (!interpolated) return text;
        var o = new StringBuilder();
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '{' && i + 1 < text.Length && text[i + 1] == '{') { o.Append('{'); i++; }
            else if (c == '}' && i + 1 < text.Length && text[i + 1] == '}') { o.Append('}'); i++; }
            else if (c == '{') { if (depth++ == 0) o.Append("%@"); }
            else if (c == '}') depth--;
            else if (depth == 0) o.Append(c == '%' ? "%%" : c.ToString());
        }
        return o.ToString();
    }

    private static HashSet<string> KeysInCode()
    {
        var keys = new HashSet<string>();
        char sep = Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}bin{sep}") || file.Contains($"{sep}obj{sep}")) continue;
            foreach (var (interpolated, body) in Literals(File.ReadAllText(file)))
                keys.Add(KeyOf(interpolated, body));
        }
        return keys;
    }

    /// <summary>A string inside a hole does not end the text: the translations of these were looked up under a cut-off key.</summary>
    [Fact]
    public void AStringInsideAHoleDoesNotEndTheText()
    {
        var code = "L($\"Ontbreekt: {string.Join(\", \", missing)}. Installeer opnieuw.\"); L($\"{x ?? L(\"model\")} {y:0.0} van {z.Split(',')[0]}\");";
        var keys = Literals(code).Select(l => KeyOf(l.Interpolated, l.Body)).ToList();
        Assert.Equal(["Ontbreekt: %@. Installeer opnieuw.", "%@ %@ van %@", "model"], keys);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    public void EveryLanguageHasEveryKey(string code)
    {
        var table = Lang.TableFor(code);
        var missing = KeysInCode().Where(k => !table.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    public void TranslationsKeepTheirValues(string code)
    {
        static int Values(string s) => Regex.Matches(s, @"%(\d\$)?@").Count;
        var wrong = Lang.TableFor(code).Where(p => Values(p.Key) != Values(p.Value)).Select(p => p.Key).ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
