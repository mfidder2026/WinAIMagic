using System.Windows;

namespace WinAIMagic.Studio.Meetings;

/// <summary>The picture's own icons, drawn here: the symbols of Windows are for the screens of apps, not for pictures people pass on.</summary>
public enum MeetingIcon { Calendar, Money, People, Building, Transport, Tools, Chart, Idea, Chat, Warning, Document, Goal, Check, List, Question, Dot }

internal static class MeetingIcons
{
    /// <summary>On a field of 24 by 24, for a line with round ends.</summary>
    public static IReadOnlyList<IReadOnlyList<Point>> Lines(this MeetingIcon icon)
    {
        var o = new List<IReadOnlyList<Point>>();
        void Line(params double[] xy) => o.Add([.. Enumerable.Range(0, xy.Length / 2).Select(i => new Point(xy[2 * i], xy[2 * i + 1]))]);
        static List<Point> Bow(double x, double y, double r, double from, double to)
        {
            int steps = Math.Max((int)Math.Ceiling((to - from) / 6), 2);
            return [.. Enumerable.Range(0, steps + 1).Select(i => (from + (to - from) * i / steps) * Math.PI / 180).Select(a => new Point(x + r * Math.Cos(a), y + r * Math.Sin(a)))];
        }
        void Arc(double x, double y, double r, double from, double to) => o.Add(Bow(x, y, r, from, to));
        void Circle(double x, double y, double r) => Arc(x, y, r, 0, 360);
        void Box(double x, double y, double w, double h, double r = 2)
        {
            List<Point> all = [.. Bow(x + w - r, y + r, r, 270, 360), .. Bow(x + w - r, y + h - r, r, 0, 90), .. Bow(x + r, y + h - r, r, 90, 180), .. Bow(x + r, y + r, r, 180, 270)];
            o.Add([.. all, all[0]]);
        }
        switch (icon)
        {
            case MeetingIcon.Calendar: Box(3, 5, 18, 16, 3); Line(3, 10, 21, 10); Line(8, 3, 8, 7); Line(16, 3, 16, 7); Line(8, 14.5, 10, 14.5); Line(14, 14.5, 16, 14.5); break;
            case MeetingIcon.Money: Circle(12, 12, 9); Arc(13.5, 12, 4, 50, 310); Line(7.5, 10.8, 13, 10.8); Line(7.5, 13.2, 13, 13.2); break;
            case MeetingIcon.People: Circle(9, 8, 3.5); Arc(9, 20, 6, 180, 360); Arc(16.5, 8, 3, 250, 470); Arc(16, 20, 5.5, 290, 360); break;
            case MeetingIcon.Building: Box(4, 3, 11, 18, 1.5); Line(15, 10, 20, 10, 20, 21, 15, 21); Line(8, 7.5, 11, 7.5); Line(8, 11.5, 11, 11.5); Line(9.5, 21, 9.5, 16.5); break;
            case MeetingIcon.Transport: Line(2, 17, 2, 6, 14, 6, 14, 17); Line(14, 10, 18.5, 10, 22, 13.5, 22, 17); Circle(7, 18, 2); Circle(18, 18, 2); Line(9.5, 17.5, 15.5, 17.5); break;
            case MeetingIcon.Tools:
                Circle(12, 12, 3.2); Circle(12, 12, 7);
                for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; Line(12 + 7 * Math.Cos(a), 12 + 7 * Math.Sin(a), 12 + 9.5 * Math.Cos(a), 12 + 9.5 * Math.Sin(a)); }
                break;
            case MeetingIcon.Chart: Line(3, 3, 3, 21, 21, 21); Line(8, 17, 8, 13); Line(13, 17, 13, 8); Line(18, 17, 18, 5); break;
            case MeetingIcon.Idea: Arc(12, 9.5, 6.2, 125, 415); Line(8.4, 14.6, 9.3, 17.5, 14.7, 17.5, 15.6, 14.6); Line(10, 21, 14, 21); break;
            case MeetingIcon.Chat: Box(3, 4, 18, 13, 4); Line(8, 17, 8, 21, 12.5, 17); Line(8, 9, 16, 9); Line(8, 12.5, 13, 12.5); break;
            case MeetingIcon.Warning: Line(12, 3.5, 22, 20.5, 2, 20.5, 12, 3.5); Line(12, 10, 12, 14.5); Line(12, 17.4, 12, 17.5); break;
            case MeetingIcon.Document: Line(14, 3, 5, 3, 5, 21, 19, 21, 19, 8, 14, 3, 14, 8, 19, 8); Line(9, 13, 15, 13); Line(9, 17, 13, 17); break;
            case MeetingIcon.Goal: Circle(12, 12, 9); Circle(12, 12, 5); Circle(12, 12, 1); break;
            case MeetingIcon.Check: Circle(12, 12, 9); Line(8, 12.3, 11, 15.3, 16.3, 9); break;
            case MeetingIcon.List: Line(3, 6, 4.5, 7.5, 7, 4.5); Line(3, 13, 4.5, 14.5, 7, 11.5); Line(11, 6, 21, 6); Line(11, 13, 21, 13); Line(11, 20, 21, 20); Line(3.5, 20, 6, 20); break;
            case MeetingIcon.Question: Circle(12, 12, 9); Arc(12, 9.8, 2.7, 180, 400); Line(14, 11.6, 12, 13, 12, 14.2); Line(12, 17, 12, 17.1); break;
            default: Circle(12, 12, 8); Circle(12, 12, 2.5); break;
        }
        return o;
    }
}
