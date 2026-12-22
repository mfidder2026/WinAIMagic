using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Windows.UI;
using WinAIMagic.Chat;
using Kind = WinAIMagic.Chat.CodeColors.Kind;

namespace WinAIMagic.App.Views;

/// <summary>Puts the colours of CodeColors over the text of a block of code: as highlights, so the text, its selection and its layout
/// stay as they are.</summary>
public sealed class CodeInk(TextBlock view, int longest = CodePainter.Longest)
{
    private static Color? Of(Kind kind) => kind switch
    {
        Kind.Keyword => Theme.Rgb(0xFF, 0x8C, 0xC7),
        Kind.Type => Theme.Rgb(0x73, 0xD9, 0xF2),
        Kind.String => Theme.Rgb(0xFF, 0xC2, 0x7A),
        Kind.Escape => Theme.Rgb(0xF2, 0x99, 0x73),
        Kind.Number => Theme.Rgb(0xCC, 0xB8, 0xFF),
        Kind.Comment => Theme.Rgb(0x8C, 0xA8, 0x9E),
        Kind.Directive => Theme.Rgb(0xF2, 0xD9, 0x80),
        Kind.Label => Theme.Rgb(0x8C, 0xCC, 0xFF),
        Kind.Added => Theme.Rgb(0x80, 0xE6, 0x9E),
        Kind.Removed => Theme.Rgb(0xFF, 0x94, 0x8C),
        _ => null,
    };

    private readonly CodePainter painter = new(longest);
    private readonly TextHighlighter?[] inks = new TextHighlighter?[Enum.GetValues<Kind>().Length];
    private IReadOnlyList<IReadOnlyList<CodeColors.Run>> lines = [];

    /// <summary>The whole block; only what is new since the last time is read.</summary>
    public void Read(string code, string language) => lines = painter.Paint(code, language);

    /// <summary>Colours the lines from..to, which the view shows as its text; a line longer than `longest` is cut off there.</summary>
    public void Show(string[] shown, int from, int to, int longest = int.MaxValue)
    {
        var ranges = new List<TextRange>?[inks.Length];
        for (int i = from, at = 0; i <= to && i < lines.Count; i++)
        {
            foreach (var r in lines[i])
                if (r.Start < longest) (ranges[(int)r.Kind] ??= []).Add(new TextRange(at + r.Start, Math.Min(r.Length, longest - r.Start)));
            at += (shown[i].Length > longest ? longest + 1 : shown[i].Length) + 1;
        }
        for (int k = 0; k < inks.Length; k++)
        {
            if (ranges[k] == null && inks[k] == null) continue;
            if (inks[k] is { } old) view.TextHighlighters.Remove(old);
            inks[k] = null;
            if (ranges[k] is not { } some || Of((Kind)k) is not { } color) continue;
            var ink = new TextHighlighter { Foreground = Theme.Solid(color), Background = Theme.Solid(color, 0) };
            foreach (var r in some) ink.Ranges.Add(r);
            view.TextHighlighters.Add(ink);
            inks[k] = ink;
        }
    }
}
