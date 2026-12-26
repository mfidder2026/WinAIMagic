using System.Text;

namespace WinAIMagic.Studio.Meetings;

/// <summary>"Vrijdag" in a conversation of a Tuesday is a date. The app works it out from the day of the recording and shows it beside the
/// words that were said; what is no single day ("volgende week") stays words.</summary>
public static class MeetingDates
{
    private static Dictionary<string, int> Table(int first, params string[] lists)
    {
        var o = new Dictionary<string, int>();
        foreach (var l in lists)
        {
            var names = l.Split(' ');
            for (int i = 0; i < names.Length; i++) o[names[i]] = i + first;
        }
        return o;
    }

    // Sunday is 0, as in DayOfWeek
    private static readonly Dictionary<string, int> Days = Table(0,
        "zondag maandag dinsdag woensdag donderdag vrijdag zaterdag", "sunday monday tuesday wednesday thursday friday saturday",
        "sonntag montag dienstag mittwoch donnerstag freitag samstag", "dimanche lundi mardi mercredi jeudi vendredi samedi");
    private static readonly Dictionary<string, int> Months = Table(1,
        "januari februari maart april mei juni juli augustus september oktober november december",
        "january february march april may june july august september october november december",
        "januar februar märz april mai juni juli august september oktober november dezember",
        "janvier février mars avril mai juin juillet août septembre octobre novembre décembre");
    private static readonly Dictionary<string, int> Numbers = new()
    {
        ["een"] = 1, ["één"] = 1, ["twee"] = 2, ["drie"] = 3, ["vier"] = 4, ["vijf"] = 5, ["zes"] = 6, ["zeven"] = 7, ["acht"] = 8, ["negen"] = 9, ["tien"] = 10,
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["ein"] = 1, ["eine"] = 1, ["einem"] = 1, ["einer"] = 1, ["zwei"] = 2,
        ["drei"] = 3, ["fünf"] = 5, ["un"] = 1, ["une"] = 1, ["deux"] = 2, ["trois"] = 3, ["quatre"] = 4, ["cinq"] = 5,
    };
    private static readonly HashSet<string> Next = ["volgende", "next", "nächste", "nächsten", "nächster", "prochaine", "prochain"];
    private static readonly HashSet<string> Week = ["week", "woche", "semaine"];
    /// <summary>"Over twee weken" is a day. "Binnen twee weken" is too: the last one it may be.</summary>
    private static readonly HashSet<string> Ahead = ["over", "in", "binnen", "within", "innerhalb", "dans"];

    public static DateTime? Day(string said, DateTime from)
    {
        var w = MeetingText.Words(said.Normalize(NormalizationForm.FormC).ToLowerInvariant());
        if (w.Count == 0) return null;
        var start = from.Date;
        var text = " " + string.Join(" ", w) + " ";
        bool Has(params string[] any) => any.Any(a => text.Contains(" " + a + " ", StringComparison.Ordinal));

        // 12 maart, maart 12, 12 maart 2027
        for (int i = 0; i < w.Count; i++)
        {
            if (!Months.TryGetValue(w[i], out int month)) continue;
            int day = new[] { i - 1, i + 1 }.Where(j => j >= 0 && j < w.Count).Select(j => w[j])
                .Select(n => n.Length <= 4 && int.TryParse(string.Concat(n.Where(char.IsAsciiDigit)), out int d) && d is >= 1 and <= 31 ? d : 0).FirstOrDefault(d => d > 0);
            if (day == 0) continue;
            int year = w.Select(n => n.Length == 4 && int.TryParse(n, out int y) && y is >= 2000 and <= 2200 ? y : 0).FirstOrDefault(y => y > 0);
            int at = year > 0 ? year : start.Year;
            if (day > DateTime.DaysInMonth(at, month)) return null;
            var found = new DateTime(at, month, day, 0, 0, 0, DateTimeKind.Local);
            // without a year: the first such day that is not long past ("vorige week, 3 maart" stays this year)
            return year == 0 && found < start.AddDays(-60) ? found.AddYears(1) : found;
        }
        if (Has("overmorgen", "day after tomorrow", "übermorgen", "après demain")) return start.AddDays(2);
        if (Has("vandaag", "today", "heute", "vanmiddag", "vanavond", "tonight", "aujourd hui", "ce soir")) return start;
        for (int i = 0; i + 2 < w.Count; i++)
        {
            if (!Ahead.Contains(w[i])) continue;
            if (!int.TryParse(w[i + 1], out int n) && !Numbers.TryGetValue(w[i + 1], out n)) continue;
            if (n is < 0 or >= 400) continue;
            switch (w[i + 2])
            {
                case "dag" or "dagen" or "day" or "days" or "tag" or "tage" or "tagen" or "jour" or "jours": return start.AddDays(n);
                case "week" or "weken" or "weeks" or "woche" or "wochen" or "semaine" or "semaines": return start.AddDays(7 * n);
                case "maand" or "maanden" or "month" or "months" or "monat" or "monate" or "monaten" or "mois": return start.AddMonths(n);
            }
        }
        for (int i = 0; i < w.Count; i++)
        {
            if (!Days.TryGetValue(w[i], out int day)) continue;
            int to = (day - (int)start.DayOfWeek + 7) % 7;
            // "volgende week vrijdag", "vrijdag volgende week": the Friday of the week after this one, weeks beginning on Monday
            var around = w.Skip(Math.Max(0, i - 2)).Take(Math.Min(w.Count, i + 3) - Math.Max(0, i - 2)).ToList();
            if (around.Exists(Week.Contains) && around.Exists(Next.Contains))
                return start.AddDays(7 - ((int)start.DayOfWeek + 6) % 7 + (day + 6) % 7);
            // "vrijdag" said on a Friday is the next one
            return start.AddDays(to == 0 ? 7 : to);
        }
        // German "morgen" is also tomorrow; "maandagmorgen" is one word and "vrijdag morgen" was a weekday above
        if (Has("morgen", "tomorrow", "demain", "morgenochtend", "morgenmiddag", "morgenavond")) return start.AddDays(1);
        if (Has("eind van de maand", "einde van de maand", "end of the month", "ende des monats", "fin du mois"))
            return new DateTime(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month), 0, 0, 0, DateTimeKind.Local);
        return null;
    }
}
