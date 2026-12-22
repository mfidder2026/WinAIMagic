namespace WinAIMagic.Chat;

/// <summary>Colours for code in the chat and the files panel, also while it is being written. Only the colour of a piece differs, never
/// its font or weight, so nothing moves when a word turns into a keyword. Line by line, from top to bottom, with what is open (a comment,
/// a long string) carried along: a line that is finished is never looked at again.</summary>
public static class CodeColors
{
    public enum Kind : byte { Plain, Keyword, Type, String, Escape, Number, Comment, Directive, Label, Added, Removed }

    public readonly record struct Run(int Start, int Length, Kind Kind)
    {
        public int End => Start + Length;
    }

    /// <summary>What the line before left open: the text that ends it.</summary>
    public sealed record Open(string End, Kind Kind);

    // MARK: - languages

    public enum Family { Words, Basic, Asm, Markup, Diff }

    public sealed record Language
    {
        public Family Family { get; init; } = Family.Words;
        public HashSet<string> Keywords { get; init; } = [];
        public HashSet<string> Types { get; init; } = [];
        public string[] Line { get; init; } = [];
        public (string From, string To)? Block { get; init; }
        public string Quotes { get; init; } = "\"'";
        /// <summary>The sign that makes the next one ordinary inside a string: ` in PowerShell, none in a batch file (C:\).</summary>
        public char Escape { get; init; } = '\\';
        /// <summary>Strings over more than one line.</summary>
        public string[] Long { get; init; } = [];
        /// <summary>@attribute, #include, $variable: these signs with the word after them.</summary>
        public string Signs { get; init; } = "";
        /// <summary>A capital starts a type.</summary>
        public bool Capitals { get; init; }
        /// <summary>The word before a colon or an equals sign at the start of a line is a name (yaml, json, toml).</summary>
        public bool Keys { get; init; }
        /// <summary>Get-ChildItem is one word (PowerShell).</summary>
        public bool Cmdlets { get; init; }
        /// <summary>False: ; stands between instructions and starts no comment (Kick Assembler).</summary>
        public bool Semicolon { get; init; } = true;
    }

    private static HashSet<string> Words(string s, bool anyCase = false) =>
        new(s.Split(' '), anyCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private const string CTypes = "int char long short unsigned signed float double void bool size_t uint8_t uint16_t uint32_t uint64_t int8_t int16_t int32_t int64_t";
    private const string CWords = "if else for while do switch case default break continue return goto sizeof struct union enum typedef static const extern volatile register inline true false NULL";

    private static readonly Dictionary<string, Language> Languages = Make();

    private static Dictionary<string, Language> Make()
    {
        var all = new Dictionary<string, Language>();
        string[] slashes = ["//"], hash = ["#"];
        var stars = ("/*", "*/");
        void Put(string names, Language x) { foreach (var n in names.Split(' ')) all[n] = x; }
        Put("swift", new Language
        {
            Keywords = Words("actor any as associatedtype async await break case catch class continue default defer deinit do else enum extension fallthrough false fileprivate final for func get guard if import in indirect init inout internal is isolated lazy let mutating nil nonisolated open operator override private protocol public repeat rethrows return self set some static struct subscript super switch throw throws true try typealias unowned var weak where while"),
            Line = slashes, Block = stars, Quotes = "\"", Long = ["\"\"\""], Signs = "@#", Capitals = true,
        });
        Put("c h", new Language { Keywords = Words(CWords), Types = Words(CTypes), Line = slashes, Block = stars, Signs = "#" });
        Put("cpp c++ cc hpp cxx arduino ino objc objective-c objectivec metal hlsl", new Language
        {
            Keywords = Words(CWords + " auto class public private protected virtual override final template typename namespace using new delete this nullptr try catch throw constexpr noexcept operator friend explicit mutable static_cast dynamic_cast reinterpret_cast const_cast co_await co_return concept requires self nil YES NO kernel device thread threadgroup"),
            Types = Words(CTypes + " string vector map id"), Line = slashes, Block = stars, Signs = "#@",
        });
        Put("cs csharp c#", new Language
        {
            Keywords = Words("abstract as async await base break case catch class const continue default delegate do else enum event explicit extern false finally fixed for foreach get if implicit in init interface internal is lock namespace new null operator out override params partial private protected public readonly record ref return sealed set sizeof static struct switch this throw true try typeof using var virtual volatile when where while with yield"),
            Types = Words("bool byte char decimal double dynamic float int long nint object sbyte short string uint ulong ushort void"),
            Line = slashes, Block = stars, Long = ["\"\"\""], Signs = "#", Capitals = true,
        });
        Put("java kotlin kt scala groovy dart", new Language
        {
            Keywords = Words("abstract as assert async await break by case catch class companion const constructor continue data def default do else enum extends final finally for fun get if implements import in init inline instanceof interface internal is it late lateinit native new null object open operator out override package private protected public required return sealed set static super suspend switch synchronized this throw throws trait transient true false try typealias val var vararg void volatile when where while with yield"),
            Types = Words("boolean byte char double float int long short num bool"), Line = slashes, Block = stars, Long = ["\"\"\""], Signs = "@", Capitals = true,
        });
        Put("js javascript jsx mjs ts typescript tsx", new Language
        {
            Keywords = Words("abstract as async await break case catch class const continue debugger declare default delete do else enum export extends false finally for from function get if implements import in instanceof interface keyof let namespace new null of private protected public readonly return satisfies set static super switch this throw true try type typeof undefined var void while with yield"),
            Types = Words("any bigint boolean never number object string symbol unknown"), Line = slashes, Block = stars, Long = ["`"], Signs = "@", Capitals = true,
        });
        Put("go golang", new Language
        {
            Keywords = Words("break case chan const continue default defer else fallthrough false for func go goto if import interface iota map nil package range return select struct switch true type var"),
            Types = Words("any bool byte complex128 complex64 error float32 float64 int int16 int32 int64 int8 rune string uint uint16 uint32 uint64 uint8 uintptr"), Line = slashes, Block = stars, Long = ["`"],
        });
        // no ' as a quote: 'a is a lifetime
        Put("rust rs zig", new Language
        {
            Keywords = Words("as async await break const continue crate defer dyn else enum errdefer extern false fn for if impl in let loop match mod move mut null orelse pub ref return self Self static struct super trait true try type unsafe use var where while comptime"),
            Types = Words("bool char f32 f64 i128 i16 i32 i64 i8 isize str u128 u16 u32 u64 u8 usize void"), Line = slashes, Block = stars, Quotes = "\"", Signs = "#@", Capitals = true,
        });
        Put("php", new Language
        {
            Keywords = Words("abstract and array as break callable case catch class clone const continue default do echo else elseif enum extends false final finally fn for foreach function global if implements include include_once instanceof interface isset list match namespace new null or private protected public readonly require require_once return static switch throw trait true try unset use var while yield"),
            Types = Words("bool float int iterable mixed object string void"), Line = ["//", "#"], Block = stars, Signs = "$", Capitals = true,
        });
        Put("py python python3", new Language
        {
            Keywords = Words("and as assert async await break case class continue def del elif else except False finally for from global if import in is lambda match None nonlocal not or pass raise return True try while with yield self"),
            Types = Words("bool bytes dict float int list object set str tuple"), Line = hash, Long = ["\"\"\"", "'''"], Signs = "@",
        });
        Put("rb ruby", new Language
        {
            Keywords = Words("alias and begin break case class def defined? do else elsif end ensure false for if in module next nil not or redo rescue retry return self super then true undef unless until when while yield require attr_accessor puts"),
            Line = hash, Signs = "@$", Capitals = true,
        });
        Put("sh bash zsh shell console terminal fish", new Language
        {
            Keywords = Words("case do done elif else esac export fi for function if in local read return select set shift source then unset until while exit eval exec trap cd echo sudo"),
            Line = hash, Signs = "$",
        });
        Put("powershell ps1 pwsh ps psm1", new Language
        {
            Keywords = Words("begin break catch class continue do else elseif end enum exit filter finally for foreach function if in param process return switch throw trap try until using while", true),
            Line = hash, Block = ("<#", "#>"), Signs = "$", Escape = '`', Cmdlets = true,
        });
        Put("bat cmd batch dosbatch", new Language
        {
            Keywords = Words("call cd choice cls copy del do echo else endlocal equ exist exit for geq goto gtr if in leq lss md mkdir move neq not nul off on pause popd pushd rd ren rmdir set setlocal shift start timeout type", true),
            Line = ["::", "rem ", "REM ", "Rem "], Quotes = "\"", Escape = '\0', Signs = "%",
        });
        Put("lua", new Language { Keywords = Words("and break do else elseif end false for function goto if in local nil not or repeat return then true until while"), Line = ["--"], Block = ("--[[", "]]") });
        Put("sql sqlite postgres postgresql mysql tsql", new Language
        {
            Keywords = Words("add all alter and any as asc begin between by case check column commit constraint create cross database default delete desc distinct drop else end exists foreign from full group having if in index inner insert into is join key left like limit not null offset on or order outer primary references replace returning right rollback select set table then trigger union unique update using values view virtual when where with", true),
            Types = Words("bigint blob boolean char date decimal float int integer json numeric real serial text timestamp uuid varchar", true), Line = ["--"], Block = stars,
        });
        Put("json jsonc json5", new Language { Keywords = Words("true false null"), Line = slashes, Block = stars, Quotes = "\"", Keys = true });
        Put("yaml yml toml ini conf", new Language { Keywords = Words("true false null yes no on off"), Line = hash, Keys = true });
        Put("dockerfile docker", new Language { Keywords = Words("ADD ARG AS CMD COPY ENTRYPOINT ENV EXPOSE FROM HEALTHCHECK LABEL RUN SHELL USER VOLUME WORKDIR"), Line = hash, Signs = "$" });
        Put("make makefile cmake", new Language { Keywords = Words("define else endef endif export ifdef ifeq ifndef ifneq include override if elseif endif foreach endforeach function endfunction set add_executable target_link_libraries"), Line = hash, Signs = "$" });
        Put("css scss less", new Language { Keywords = Words("important auto none inherit initial flex grid block inline absolute relative fixed sticky"), Block = stars, Signs = "@#.", Keys = true });
        Put("html htm xml svg xhtml plist vue svelte xaml csproj props targets", new Language { Family = Family.Markup });
        Put("diff patch", new Language { Family = Family.Diff });
        Put("basic bas cbm cbmbasic c64basic c64-basic commodore commodore-basic basicv2 petcat vb vbnet vba qbasic freebasic", new Language { Family = Family.Basic });
        Put("asm assembly assembler 6502 6510 65c02 6502asm asm6502 acme ca65 dasm tass 64tass c64 c64asm nasm masm x86 x86asm arm armasm z80 gas s", new Language { Family = Family.Asm });
        Put("kickass kickassembler kick kickasm", new Language { Family = Family.Asm, Semicolon = false });
        return all;
    }

    /// <summary>The first word after the ```: "swift", "6502 asm", "js {1,3}", "language-python". Null: no colours for it.</summary>
    public static Language? Find(string tag)
    {
        var word = tag.ToLowerInvariant().Split([' ', ',', '{', ':'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (word.StartsWith("language-", StringComparison.Ordinal)) word = word[9..];
        return Languages.GetValueOrDefault(word);
    }

    /// <summary>The tag for a file, from its name.</summary>
    public static string TagFor(string file)
    {
        var name = Path.GetFileName(file).ToLowerInvariant();
        return Path.GetExtension(name) is { Length: > 1 } e ? e[1..] : name;
    }

    // MARK: - one line

    /// <summary>The pieces of a line that have a colour, in order. `open` is what is still open, before and after.</summary>
    public static List<Run> Runs(string line, Language language, ref Open? open)
    {
        var scan = new Scan(line, language, open);
        scan.Read();
        open = scan.Open;
        return scan.Out;
    }

    /// <summary>The words of BASIC V2 (C64, VIC-20), the longest first. The machine finds them anywhere, also without spaces:
    /// FORI=1TO10:PRINTI.</summary>
    private static readonly string[] V2 = [.. "PRINT# INPUT# RESTORE RETURN RIGHT$ VERIFY PRINT INPUT GOSUB CLOSE LEFT$ READ DATA NEXT GOTO THEN STEP STOP LOAD SAVE POKE CONT LIST OPEN GET# CHR$ STR$ MID$ TAB( SPC( PEEK WAIT END FOR DIM LET RUN DEF CMD SYS CLR NEW NOT AND SGN INT ABS USR FRE POS SQR RND LOG EXP COS SIN TAN ATN LEN VAL ASC GET REM GO IF ON OR TO FN"
        .Split(' ').OrderByDescending(w => w.Length)];
    /// <summary>V3.5 and V7 (Plus/4, C128), and the BASICs of other machines: only as a word of its own.</summary>
    private static readonly HashSet<string> Later = Words("AUTO BANK BEGIN BEND BOX CHAR CIRCLE COLLECT COLLISION COLOR COPY DCLEAR DCLOSE DELETE DIRECTORY DLOAD DO DOPEN DRAW DSAVE ELSE ENVELOPE EXIT FAST FILTER GRAPHIC HEADER HELP INSTR JOY KEY LOCATE LOOP MONITOR MOVSPR PAINT PLAY RENAME RENUMBER RESUME SCALE SCNCLR SCRATCH SLEEP SLOW SOUND SPRITE SPRCOLOR SPRDEF SPRSAV SSHAPE GSHAPE SWAP TEMPO TRAP TROFF TRON UNTIL USING VOL WHILE WIDTH WINDOW XOR SUB FUNCTION CALL SELECT CASE WEND ELSEIF ENDIF AS CONST CLS BYVAL BYREF PRIVATE PUBLIC MOD TRUE FALSE NOTHING");

    /// <summary>The 6502 with the undocumented instructions of the C64 and those of the 65C02.</summary>
    private static readonly HashSet<string> Mos = Words("adc and asl bcc bcs beq bit bmi bne bpl brk bvc bvs clc cld cli clv cmp cpx cpy dec dex dey eor inc inx iny jmp jsr lda ldx ldy lsr nop ora pha php pla plp rol ror rti rts sbc sec sed sei sta stx sty tax tay tsx txa txs tya slo rla sre rra sax lax dcp isc isb anc alr asr arr xaa ane axs sbx ahx sha shy shx tas shs las lxa bra phx phy plx ply stz trb tsb wai stp", true);

    private static bool Digit(char c) => c is >= '0' and <= '9';
    private static bool Letter(char c) => c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' or >= (char)128;
    private static bool Word(char c) => Letter(c) || Digit(c);
    private static bool Hex(char c) => char.IsAsciiHexDigit(c);
    private static bool Space(char c) => c <= ' ';

    private sealed class Scan(string s, Language l, Open? open)
    {
        public Open? Open { get; private set; } = open;
        public List<Run> Out { get; } = [];

        private void Put(int from, int to, Kind kind)
        {
            if (to <= from || kind == Kind.Plain) return;
            if (Out.Count > 0 && Out[^1] is var last && last.Kind == kind && last.End == from) Out[^1] = last with { Length = to - last.Start };
            else Out.Add(new Run(from, to - from, kind));
        }

        private bool At(int i, string x) => i <= s.Length && string.CompareOrdinal(s, i, x, 0, x.Length) == 0;

        /// <summary>The place after `x`, looking from `from`; -1 when it is not in this line.</summary>
        private int After(string x, int from, bool escapes = false)
        {
            if (!escapes) return from <= s.Length && s.IndexOf(x, from, StringComparison.Ordinal) is >= 0 and var at ? at + x.Length : -1;
            for (int i = from; i < s.Length; i++)
            {
                if (s[i] == l.Escape) i++;
                else if (At(i, x)) return i + x.Length;
            }
            return -1;
        }

        private int While(int i, Func<char, bool> ok)
        {
            while (i < s.Length && ok(s[i])) i++;
            return i;
        }

        /// <summary>From here to the end, and on in the next line.</summary>
        private void LeaveOpen(int from, string end, Kind kind)
        {
            Put(from, s.Length, kind);
            Open = new Open(end, kind);
        }

        public void Read()
        {
            int i = 0;
            if (Open is { } o)
            {
                int e = After(o.End, 0, o.Kind == Kind.String);
                if (e < 0) { Put(0, s.Length, o.Kind); return; }
                Put(0, e, o.Kind);
                i = e;
                Open = null;
            }
            switch (l.Family)
            {
                case Family.Diff:
                    if (s.Length == 0) return;
                    bool head = At(0, "+++") || At(0, "---") || At(0, "diff ") || At(0, "index ");
                    Put(0, s.Length, head ? Kind.Comment : s[0] switch { '+' => Kind.Added, '-' => Kind.Removed, '@' => Kind.Directive, _ => Kind.Plain });
                    break;
                case Family.Markup: Markup(i); break;
                case Family.Basic: Basic(); break;
                case Family.Asm: Asm(i); break;
                default: Plain(i); break;
            }
        }

        /// <summary>A string on one line with its escapes; the place after it.</summary>
        private int String(int i, bool verbatim = false)
        {
            char q = s[i];
            int j = i + 1, from = i;
            while (j < s.Length)
            {
                if (!verbatim && s[j] == l.Escape && j + 1 < s.Length)
                {
                    Put(from, j, Kind.String);
                    Put(j, j + 2, Kind.Escape);
                    from = j += 2;
                }
                else if (s[j++] == q) { Put(from, j, Kind.String); return j; }
            }
            Put(from, s.Length, Kind.String);
            return s.Length;
        }

        private void Plain(int i)
        {
            var keywords = l.Keywords.GetAlternateLookup<ReadOnlySpan<char>>();
            var types = l.Types.GetAlternateLookup<ReadOnlySpan<char>>();
            while (i < s.Length)
            {
                char c = s[i];
                if (l.Block is { } b && At(i, b.From))
                {
                    int e = After(b.To, i + b.From.Length);
                    if (e < 0) { LeaveOpen(i, b.To, Kind.Comment); return; }
                    Put(i, e, Kind.Comment);
                    i = e;
                    continue;
                }
                // a # inside a word or a $# is no comment (sh), nor "rem" at the end of one; // after a colon is an address
                if (l.Line.Any(x => At(i, x) && (x[0] is not ('#' or 'r' or 'R') || i == 0 || Space(s[i - 1])) && !(i > 0 && s[i - 1] == ':' && l.Keys)))
                {
                    Put(i, s.Length, Kind.Comment);
                    return;
                }
                if (l.Long.FirstOrDefault(x => At(i, x)) is { } fence)
                {
                    int e = After(fence, i + fence.Length, true);
                    if (e < 0) { LeaveOpen(i, fence, Kind.String); return; }
                    Put(i, e, Kind.String);
                    i = e;
                    continue;
                }
                if (l.Quotes.Contains(c))
                {
                    int before = Out.Count, e = String(i, verbatim: l.Capitals && i > 0 && s[i - 1] == '@');
                    int after = While(e, Space);
                    if (l.Keys && after < s.Length && s[after] == ':')
                    {
                        Out.RemoveRange(before, Out.Count - before);
                        Put(i, e, Kind.Label);
                    }
                    i = e;
                    continue;
                }
                if (Digit(c))
                {
                    int e = While(i, x => Word(x) || x == '.');
                    Put(i, e, Kind.Number);
                    i = e;
                    continue;
                }
                if (l.Signs.Contains(c) && i + 1 < s.Length && (Letter(s[i + 1]) || (s[i + 1] == '{' && c == '$')))
                {
                    int e = s[i + 1] == '{' ? After("}", i) : While(i + 1, Word);
                    if (e < 0) e = s.Length;
                    if (c == '%' && e < s.Length && s[e] == '%') e++;   // %PATH%
                    Put(i, e, Kind.Directive);
                    i = e;
                    continue;
                }
                if (Letter(c))
                {
                    int e = While(i, l.Keys ? x => Word(x) || x is '-' or '.' : Word);
                    bool cmdlet = l.Cmdlets && e + 1 < s.Length && s[e] == '-' && Letter(s[e + 1]) && (i == 0 || s[i - 1] != '-');
                    if (cmdlet) e = While(e + 1, x => Word(x) || x == '-');
                    var w = s.AsSpan(i, e - i);
                    int after = While(e, Space);
                    if (l.Keys && after < s.Length && s[after] is ':' or '=' && While(0, x => Space(x) || x == '-') == i) Put(i, e, Kind.Label);
                    else if (keywords.Contains(w)) Put(i, e, Kind.Keyword);
                    else if (cmdlet || types.Contains(w) || (l.Capitals && char.IsAsciiLetterUpper(c))) Put(i, e, Kind.Type);
                    i = e;
                    continue;
                }
                i++;
            }
        }

        private void Markup(int i)
        {
            static bool Name(char c) => Word(c) || c is '-' or ':';
            bool tag = false;
            while (i < s.Length)
            {
                char c = s[i];
                if (At(i, "<!--"))
                {
                    int e = After("-->", i + 4);
                    if (e < 0) { LeaveOpen(i, "-->", Kind.Comment); return; }
                    Put(i, e, Kind.Comment);
                    i = e;
                }
                else if (c == '<' && i + 1 < s.Length && (Letter(s[i + 1]) || s[i + 1] is '/' or '!' or '?'))
                {
                    int e = While(i + 2, Name);
                    Put(i, e, Kind.Keyword);
                    i = e;
                    tag = true;
                }
                else if (c == '>' || (c == '/' && tag))
                {
                    if (tag) Put(i, i + 1, Kind.Keyword);
                    if (c == '>') tag = false;
                    i++;
                }
                else if (c is '"' or '\'')
                {
                    if (!tag && !(i > 0 && s[i - 1] == '=')) { i++; continue; }
                    int e = After(c.ToString(), i + 1);
                    if (e < 0) e = s.Length;
                    Put(i, e, Kind.String);
                    i = e;
                }
                else if (c == '&' && After(";", i) is > 0 and var end && end - i < 10)
                {
                    Put(i, end, Kind.Escape);
                    i = end;
                }
                else if (Letter(c))
                {
                    int e = While(i, Name);
                    // an attribute, also on a line of its own
                    if (e < s.Length && s[e] == '=') Put(i, e, Kind.Label);
                    i = e;
                }
                else i++;
            }
        }

        // MARK: - Commodore BASIC

        private void Basic()
        {
            var u = s.ToUpperInvariant();
            if (u.Length != s.Length) u = s;
            bool In(int i, string x) => string.CompareOrdinal(u, i, x, 0, x.Length) == 0;
            int i = While(0, Space), n = While(i, Digit);
            // with a line number, words are found as the C64 does; without one (Visual Basic, QBasic) only whole ones
            bool numbered = n > i, data = false;
            Put(i, n, Kind.Label);
            i = n;
            while (i < u.Length)
            {
                char c = u[i];
                if (c == '"')
                {
                    // {clr}, {down 3}: the way listings write the control characters in a string
                    int j = i + 1, from = i;
                    while (j < u.Length && u[j] != '"')
                    {
                        if (u[j] == '{' && After("}", j) is > 0 and var close)
                        {
                            Put(from, j, Kind.String);
                            Put(j, close, Kind.Escape);
                            from = j = close;
                        }
                        else j++;
                    }
                    i = Math.Min(u.Length, j + 1);
                    Put(from, i, Kind.String);
                    continue;
                }
                if (c == ':') { data = false; i++; continue; }
                if (data && c > ' ' && c != ',')
                {
                    int e = While(i, x => x is not (',' or ':' or '"'));
                    Put(i, e, s.AsSpan(i, e - i).IndexOfAnyExcept(DataNumber) < 0 ? Kind.Number : Kind.String);
                    i = Math.Max(e, i + 1);
                    continue;
                }
                if (!numbered && c == '\'') { Put(i, u.Length, Kind.Comment); return; }
                if (c == '?') { Put(i, i + 1, Kind.Keyword); i++; continue; }
                if (Digit(c) || (c == '.' && i + 1 < u.Length && Digit(u[i + 1])))
                {
                    int e = While(i, x => Digit(x) || x == '.');
                    // 1E3, but not 1END
                    if (e < u.Length && u[e] == 'E' && While(e + 1, x => x is '+' or '-') is var x1 && x1 < u.Length && Digit(u[x1])) e = While(x1, Digit);
                    Put(i, e, Kind.Number);
                    i = e;
                    continue;
                }
                // $D020 in the BASICs that know it, {…} outside a string
                if (c == '$' && i + 1 < u.Length && Hex(u[i + 1])) { int e = While(i + 1, Hex); Put(i, e, Kind.Number); i = e; continue; }
                if (!Letter(c)) { i++; continue; }
                int whole = While(i, Word);
                var w = u[i..whole];
                if (Later.Contains(w)) { Put(i, whole, Kind.Keyword); i = whole; continue; }
                if (V2.FirstOrDefault(k => In(i, k) && (numbered || !Word(k[^1]) || i + k.Length == whole)) is { } name)
                {
                    if (name == "REM") { Put(i, u.Length, Kind.Comment); return; }
                    data = name == "DATA";
                    Put(i, i + name.Length, Kind.Keyword);
                    i += name.Length;
                    continue;
                }
                // TI, TI$ and ST are the machine's own
                if (numbered && w is "TI" or "ST") { Put(i, whole < u.Length && u[whole] == '$' ? whole + 1 : whole, Kind.Type); i = whole; continue; }
                // the name of a variable ends where a word begins (IFA=1THEN, XANDY)
                int next = i + 1;
                if (numbered) while (next < whole && !Array.Exists(V2, k => In(next, k))) next++;
                else next = whole;
                i = next;
            }
        }

        private static readonly System.Buffers.SearchValues<char> DataNumber = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF .+-$");

        // MARK: - assembler

        private void Asm(int i)
        {
            // the first word of an instruction, until it is seen: a name before it is a label
            bool expect = true, indented = s.Length == 0 || Space(s[0]);
            while (i < s.Length)
            {
                char c = s[i];
                if ((c == ';' && l.Semicolon) || At(i, "//")) { Put(i, s.Length, Kind.Comment); return; }
                if (c is ';' or '{' or '}') { expect = true; i++; continue; }
                if (At(i, "/*"))
                {
                    int close = After("*/", i + 2);
                    if (close < 0) { LeaveOpen(i, "*/", Kind.Comment); return; }
                    Put(i, close, Kind.Comment);
                    i = close;
                    continue;
                }
                if (c == '"') { i = String(i); continue; }
                if (c == '\'')
                {
                    // 'A' or 'A
                    int close = i + 2 < s.Length && s[i + 2] == '\'' ? i + 3 : Math.Min(s.Length, i + 2);
                    Put(i, close, Kind.String);
                    i = close;
                    continue;
                }
                // #$20, $d020, %0101, #%11, 0x1f, 1fh
                int j = i;
                if (s[j] == '#' && ++j < s.Length && s[j] is '<' or '>') j++;
                if (j < s.Length)
                {
                    int k = j + 1, number = 0;
                    if (s[j] == '$' && k < s.Length && Hex(s[k])) number = While(k, Hex);
                    else if (s[j] == '%' && k < s.Length && s[k] is '0' or '1' or '.') number = While(k, x => x is '0' or '1' or '.' or '#');
                    else if (Digit(s[j])) number = While(j, Word);
                    if (number > 0) { Put(i, number, Kind.Number); i = number; expect = false; continue; }
                }
                if (c == '#') { i = j; continue; }
                // !loop: and !loop+ (Kick Assembler), !byte (ACME), .byte, .const, @label:, .label
                if (c is '!' or '.' or '@' && i + 1 < s.Length && Letter(s[i + 1]))
                {
                    int to = While(i + 1, Word);
                    bool colon = to < s.Length && s[to] == ':';
                    if (colon) to++;
                    Put(i, to, colon || !expect ? Kind.Label : Kind.Directive);
                    if (!colon) expect = false;
                    i = to;
                    continue;
                }
                if (c == '*' && expect) { Put(i, i + 1, Kind.Directive); i++; expect = false; continue; }
                if (!Letter(c)) { if (c > ' ' && c != ':') expect = false; i++; continue; }
                int e = While(i, Word), next = While(e, Space);
                var w = s.AsSpan(i, e - i);
                bool isName = next < s.Length && s[next] == '=';
                if (e < s.Length && s[e] == ':' && expect) { Put(i, e + 1, Kind.Label); i = e + 1; continue; }
                if (expect && !isName && Mos.GetAlternateLookup<ReadOnlySpan<char>>().Contains(w))
                {
                    // lda.z, lda.abs
                    if (e + 1 < s.Length && s[e] == '.' && Letter(s[e + 1])) e = While(e + 1, Word);
                    Put(i, e, Kind.Keyword);
                    expect = false;
                }
                else if (expect && i == 0 && !indented)
                {
                    // a name at the start of the line, before an instruction or an =
                    Put(i, e, Kind.Label);
                    if (isName) expect = false;
                }
                else if (expect)
                {
                    // another processor's instruction, or a macro
                    Put(i, e, isName ? Kind.Label : Kind.Keyword);
                    expect = false;
                }
                else if (e - i == 1 && c is 'x' or 'y' or 'a' or 's' or 'X' or 'Y' or 'A' or 'S' && !Word(s[i - 1])) Put(i, e, Kind.Type);
                i = e;
            }
        }
    }
}

/// <summary>Colours one block of code and keeps what it did: while the model writes, only the last line is looked at again.</summary>
public sealed class CodePainter(int longest = CodePainter.Longest)
{
    /// <summary>Beyond this many characters the rest stays without colours: a long listing would keep the chat busy.</summary>
    public const int Longest = 60_000;

    private static readonly IReadOnlyList<CodeColors.Run> None = [];
    private readonly List<IReadOnlyList<CodeColors.Run>> lines = [];
    private string? tag;
    private CodeColors.Language? language;
    private string code = "";
    /// <summary>The finished lines (they end in a line end) and their characters.</summary>
    private int finished, finishedLength;
    private CodeColors.Open? open;

    /// <summary>Lines looked at, for the tests.</summary>
    public int Looked { get; private set; }

    /// <summary>The coloured pieces of each line; a line past the last one in the list has none.</summary>
    public IReadOnlyList<IReadOnlyList<CodeColors.Run>> Paint(string next, string name)
    {
        if (name != tag)
        {
            tag = name;
            language = CodeColors.Find(name);
            Reset();
        }
        if (language == null || (next == code && lines.Count > 0)) return lines;
        if (!next.AsSpan().StartsWith(code.AsSpan(0, finishedLength))) Reset();
        code = next;
        lines.RemoveRange(finished, lines.Count - finished);
        while (finishedLength < longest && code.IndexOf('\n', finishedLength) is >= 0 and var end)
        {
            lines.Add(Line(finishedLength, end, ref open));
            finished++;
            finishedLength = end + 1;
        }
        var after = open;
        if (finishedLength < longest && code.Length - finishedLength < longest) lines.Add(Line(finishedLength, code.Length, ref after));
        return lines;
    }

    private IReadOnlyList<CodeColors.Run> Line(int from, int to, ref CodeColors.Open? open)
    {
        Looked++;
        return to == from && open == null ? None : CodeColors.Runs(code[from..to], language!, ref open);
    }

    private void Reset()
    {
        lines.Clear();
        (finished, finishedLength, open, code) = (0, 0, null, "");
    }
}
