using System.Diagnostics;
using WinAIMagic.Chat;
using Xunit;
using Xunit.Abstractions;

namespace WinAIMagic.Chat.Tests;

public class CodeColorsTests(ITestOutputHelper output)
{
    /// <summary>"k:LDA n:#$01": the coloured pieces with the first letter of their kind.</summary>
    private static string Show(string code, string tag)
    {
        var l = CodeColors.Find(tag)!;
        CodeColors.Open? open = null;
        return string.Join("|", code.Split('\n').Select(line =>
            string.Join(" ", CodeColors.Runs(line, l, ref open).Select(r => $"{char.ToLowerInvariant(r.Kind.ToString()[0])}:{line.Substring(r.Start, r.Length)}"))));
    }

    [Fact]
    public void CommodoreBasic()
    {
        Assert.Equal("l:10 k:PRINT s:\" e:{clr} s:HALLO\" k:GOTO n:10", Show("10 PRINT\"{clr}HALLO\":GOTO 10", "basic"));
        // without spaces, as listings are typed; TOTAL is TO and TAL to the machine
        Assert.Equal("l:20 k:for n:1 k:to n:10 k:poke n:53280 k:next", Show("20 fori=1to10:poke53280,i:next", "c64basic"));
        Assert.Equal("l:30 k:IF n:1 k:THENPRINTCHR$ n:147 t:TI$", Show("30 IFA=1THENPRINTCHR$(147);TI$", "bas"));
        Assert.Equal("l:40 c:REM PRINT \"X\"", Show("40 REM PRINT \"X\"", "basic"));
        Assert.Equal("l:50 k:DATA n:169 n:1 n:$FF s:HALLO k:READ", Show("50 DATA 169,1,$FF,HALLO:READ A", "basic"));
        Assert.Equal("l:60 k:GRAPHIC n:1 n:1 k:SCNCLR", Show("60 GRAPHIC 1,1:SCNCLR", "basic"));
        Assert.Equal("k:Dim k:As c:' som", Show("Dim total As Integer ' som", "vb"));   // whole words without a line number
    }

    [Fact]
    public void Assembler()
    {
        Assert.Equal("l:start: k:lda n:#$01 c:; rand|k:sta n:$d020 t:x", Show("start:  lda #$01 ; rand\n        sta $d020,x", "6502"));
        Assert.Equal("l:loop k:dex|k:bne|l:border n:$d020", Show("loop dex\n     bne loop\nborder = $d020", "acme"));
        Assert.Equal("d:!byte n:$00 n:%0101|d:* n:$0801", Show("!byte $00, %0101\n* = $0801", "asm"));
        Assert.Equal("d:.const n:5|l:!loop: k:inc.z n:$fb k:jmp l:!loop|k:lda c:// laag|d:.text s:\"HOI\"",
            Show(".const KLEUR = 5\n!loop: inc.z $fb; jmp !loop-\nlda #<tekst // laag\n.text \"HOI\"", "kickass"));
        Assert.Equal("c:/* een|c: twee */ k:rts", Show("/* een\n twee */ rts", "asm"));
        Assert.Equal("k:mov n:0x1f", Show("    mov eax, 0x1f", "nasm"));
        // the start of a word in the middle of writing never crashes
        foreach (var t in new[] { "", "!", "#", "#<", "$", "%", ".", "'", "'a", "\"", "*", "@", "lda #", "/*", "a:", "${", "&", "<", "<!--", "-", "a-", "@\"", "\"\\", "E", "1E", "1E+" })
            foreach (var tag in new[] { "6502", "basic", "swift", "html", "yaml", "cs", "powershell", "bat", "json", "diff", "css" })
            {
                Show(t, tag);
                Show("10 " + t, tag);
            }
    }

    [Fact]
    public void OtherLanguages()
    {
        Assert.Equal("k:let t:Int n:0x1F c:// tel|c:/* a|c:b */ k:func", Show("let x: Int = 0x1F // tel\n/* a\nb */ func f()", "swift"));
        Assert.Equal("s:\"\"\"een|s:twee\"\"\" c:# op", Show("s = \"\"\"een\ntwee\"\"\" # op", "python"));
        Assert.Equal("s:\"a e:\\n s:{x}\"", Show("print(f\"a\\n{x}\")", "py"));
        Assert.Equal("k:echo d:$HOME d:${X} n:1 s:'a' c:# b", Show("echo $HOME ${X}#1 'a' # b", "bash"));
        Assert.Equal("l:\"a\" s:\"b\" l:\"n\" n:12 l:\"t\" k:true", Show("{\"a\": \"b\", \"n\": 12, \"t\": true}", "json"));
        Assert.Equal("l:naam c:# c", Show("- naam: https://x.nl # c", "yaml"));
        Assert.Equal("k:<a l:href s:\"x\" k:> e:&amp; k:</a> c:<!-- d", Show("<a href=\"x\">b &amp; c</a><!-- d", "html"));
        Assert.Equal("a:+ja|r:-nee|d:@@ 1 @@|", Show("+ja\n-nee\n@@ 1 @@\n x", "diff"));
        Assert.Equal("k:Select k:from", Show("Select a from t", "sql"));
        Assert.Null(CodeColors.Find(""));
        Assert.Null(CodeColors.Find("text"));
        Assert.NotNull(CodeColors.Find("Swift {1,3}"));
    }

    /// <summary>What a Windows PC has beside them: a backslash is part of a path there, not an escape.</summary>
    [Fact]
    public void WindowsLanguages()
    {
        Assert.Equal("d:$pad s:\"C:\\Temp\\\" c:# de map|t:Get-ChildItem d:$pad", Show("$pad = \"C:\\Temp\\\" # de map\nGet-ChildItem $pad -Recurse", "powershell"));
        Assert.Equal("k:If d:$x n:1 k:foreach s:\" e:`\" s:\"", Show("If ($x -eq 1) { foreach { \"`\"\" } }", "ps1"));
        Assert.Equal("k:echo k:off|c:rem kopie|k:copy s:\"C:\\a\\\" d:%TEMP%|c::: klaar", Show("@echo off\nrem kopie\ncopy \"C:\\a\\\" %TEMP%\n:: klaar", "bat"));
        Assert.Equal("k:var s:\"C:\\\" t:Path t:B n:1", Show("var a = @\"C:\\\" + Path.B(1);", "csharp"));
        Assert.Equal("k:<Button l:Content s:\"Ja\" k:/>", Show("<Button Content=\"Ja\"/>", CodeColors.TagFor(@"C:\x\Main.XAML")));
        Assert.Equal("dockerfile", CodeColors.TagFor("Dockerfile"));
    }

    private const string Sample = "/* kop\n é🎉 */\nlet a = \"één\" // x\nfunc f() { return 1.5 }\n\n    if a == nil { print(\"\"\"\n lang\n\"\"\") }";

    private static List<List<CodeColors.Run>> Copy(IReadOnlyList<IReadOnlyList<CodeColors.Run>> lines) => [.. lines.Select(l => l.ToList())];

    /// <summary>Written letter by letter, it ends up the same as in one go, and only new lines are read.</summary>
    [Fact]
    public void WhileWriting()
    {
        var p = new CodePainter();
        for (int n = 1; n <= Sample.Length; n++)
        {
            var lines = p.Paint(Sample[..n], "swift");
            Assert.Equal(Sample[..n].Count(c => c == '\n') + 1, lines.Count);
        }
        Assert.Equal(Copy(new CodePainter().Paint(Sample, "swift")), Copy(p.Paint(Sample, "swift")));
        Assert.True(p.Looked <= Sample.Length + Sample.Count(c => c == '\n'));
        Assert.Equal(Copy(new CodePainter().Paint("iets \"anders\"", "swift")), Copy(p.Paint("iets \"anders\"", "swift")));
        Assert.Equal(CodeColors.Kind.Comment, p.Paint("10 REM", "basic")[0][^1].Kind);
        Assert.Empty(p.Paint("10 REM", "onbekend"));
    }

    /// <summary>Colours are ranges over the text, which itself stays as it is: each lies inside its line, after the one before it, so a
    /// line is as wide and as high with colours as without.</summary>
    [Fact]
    public void TheSameSizeAsWithoutColours()
    {
        foreach (var (tag, code) in new[] { ("swift", Sample), ("6502", "start: lda #$01 ; é\n sta $d020\n rts"), ("basic", "10 PRINT\"{clr}HOI\"\n20 GOTO10") })
            for (int n = 1; n <= code.Length; n++)
            {
                var lines = code[..n].Split('\n');
                var painted = new CodePainter().Paint(code[..n], tag);
                for (int i = 0; i < painted.Count; i++)
                {
                    int at = 0;
                    foreach (var r in painted[i])
                    {
                        Assert.True(r.Start >= at && r.Length > 0 && r.End <= lines[i].Length, $"{tag} {n} line {i}: {r}");
                        at = r.End;
                    }
                }
            }
    }

    [Fact]
    public void Speed()
    {
        var code = string.Concat(Enumerable.Repeat("    let waarde = berekening(\"tekst\", 12) // uitleg\n", 1000));
        new CodePainter().Paint(Sample, "swift");   // compiled first
        var p = new CodePainter();
        var clock = Stopwatch.StartNew();
        p.Paint(code, "swift");
        var whole = clock.Elapsed;
        clock.Restart();
        var more = code;
        for (int i = 0; i < 50; i++) p.Paint(more += "let x", "swift");
        var each = clock.Elapsed / 50;
        output.WriteLine($"COLOURS 1,000 lines {whole.TotalMilliseconds:F1} ms at once, {each.TotalMilliseconds:F3} ms for each new piece");
        Assert.True(each.TotalMilliseconds < 50);
    }
}
