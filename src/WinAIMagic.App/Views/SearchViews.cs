using Microsoft.Data.Sqlite;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using WinAIMagic.App.Views;
using WinAIMagic.Chat;
using WinAIMagic.Core.Support;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App
{
    public sealed partial class AppState
    {
        /// <summary>The message a click in the search results asks for; the chat page goes there and takes it away.</summary>
        internal (Guid Conversation, Guid Message)? GoTo { get; set; }
        /// <summary>Ctrl+Shift+F: the search field gets the keyboard.</summary>
        public event Action? SearchAsked;

        public void AskSearch() => SearchAsked?.Invoke();

        public void OpenMessage(Guid conversation, Guid message)
        {
            GoTo = (conversation, message);
            Pane = new Pane(PaneKind.Chat, conversation);
            Notify();   // the conversation may be open already
        }
    }
}

namespace WinAIMagic.App.Views
{
    /// <summary>The search field above the conversations of the sidebar, and what was found: it stands in the place of the conversations
    /// while there is something in the field. A click opens the conversation at that message.</summary>
    public sealed class SidebarSearch
    {
        private const int PerConversation = 4;
        private readonly AppState app;
        private readonly FrameworkElement conversations;
        private readonly TextBox box;
        private readonly StackPanel found = Ui.V(10);
        private readonly ScrollViewer results;
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer wait;
        private int serial;

        public FrameworkElement Field => box;
        public FrameworkElement Results => results;

        public SidebarSearch(AppState app, FrameworkElement conversations)
        {
            this.app = app;
            this.conversations = conversations;
            box = new TextBox
            {
                PlaceholderText = L("Zoek in alle gesprekken"), FontSize = 13, FontFamily = Theme.Text, MinHeight = 30, Padding = new Thickness(10, 5, 6, 5),
                CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Margin = new Thickness(10, 2, 10, 2),
            };
            box.Tip(L("Zoek in alle gesprekken (Ctrl+Shift+F)"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, L("Zoek in alle gesprekken"));
            found.Margin = new Thickness(18, 4, 12, 8);
            results = new ScrollViewer { Content = found, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed };
            // a short wait after each letter; an older search that is still busy is dropped
            wait = app.Ui.CreateTimer();
            wait.IsRepeating = false;
            wait.Interval = TimeSpan.FromMilliseconds(200);
            wait.Tick += (_, _) => _ = Search();
            box.TextChanged += (_, _) =>
            {
                bool on = box.Text.Trim().Length > 0;
                results.Show(on);
                conversations.Show(!on);
                serial++;
                wait.Stop();
                if (on) wait.Start();
                else found.Children.Clear();
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Escape || box.Text.Length == 0) return;
                box.Text = "";
                e.Handled = true;
            };
            void Focus()
            {
                box.Focus(FocusState.Keyboard);
                box.SelectAll();
            }
            box.Loaded += (_, _) => app.SearchAsked += Focus;
            box.Unloaded += (_, _) => app.SearchAsked -= Focus;
        }

        public void Type(string text) => box.Text = text;

        private async Task Search()
        {
            int mine = serial;
            var typed = box.Text;
            IReadOnlyList<ConversationSearch.Hit> hits = [];
            string? problem = null;
            try
            {
                hits = await Task.Run(() =>
                {
                    app.Store.Search.Update(app.Store.SearchSources());
                    return app.Store.Search.Find(typed);
                });
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
            {
                problem = L("Zoeken lukt nu niet.");
                AppLog.Error("Zoeken", e.Message);
                await Task.Run(app.Store.Search.Discard);
            }
            if (mine == serial) Fill(hits, problem);
        }

        private void Fill(IReadOnlyList<ConversationSearch.Hit> hits, string? problem)
        {
            found.Children.Clear();
            results.ChangeView(null, 0, null, true);
            if (problem != null) found.Children.Add(Ui.Caption(problem, Theme.Solid(Theme.Amber), 13));
            else if (hits.Count == 0) found.Children.Add(Ui.Caption(L("Niets gevonden"), Theme.Secondary, 13));
            // per conversation, the one with the best hit first
            foreach (var group in hits.GroupBy(h => h.Conversation))
            {
                if (app.Store.Find(group.Key) is not { } c) continue;
                var title = Ui.Bold(c.DisplayTitle, 13);
                var date = Ui.Label(c.Updated.LocalDateTime.ToString("d MMM yy", AppLanguages.Current.Culture()), 11, Theme.Tertiary);
                var part = Ui.V(1, c.Web != null ? Ui.Row("auto,*,auto", 5, Ui.Icon(Glyph.Globe, 11, Theme.Secondary), title, date) : Ui.Row("*,auto", 5, title, date));
                foreach (var hit in group.Take(PerConversation)) part.Children.Add(Row(hit));
                int more = group.Count() - PerConversation;
                if (more > 0) part.Children.Add(Ui.Label(L($"en nog {more}"), 11, Theme.Tertiary));
                found.Children.Add(part);
            }
        }

        /// <summary>Whose message it is, and the piece with the words found, those bold.</summary>
        private Button Row(ConversationSearch.Hit hit)
        {
            var text = new TextBlock { FontSize = 12, FontFamily = Theme.Text, Foreground = Theme.Secondary, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 3 };
            foreach (var (piece, marked) in ConversationSearch.Marked(hit.Snippet))
                text.Inlines.Add(marked ? new Run { Text = piece, FontWeight = FontWeights.SemiBold, Foreground = Theme.Primary } : new Run { Text = piece });
            var who = Ui.Icon(hit.Mine ? Glyph.Person : Glyph.Spark, 11, Theme.Tertiary);
            who.VerticalAlignment = VerticalAlignment.Top;
            who.Margin = new Thickness(0, 3, 0, 0);
            var row = new Button
            {
                Content = Ui.Row("12,*", 6, who, text), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(6, 4, 6, 5), Margin = new Thickness(-6, 0, -4, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(0), Background = new SolidColorBrush(Colors.Transparent),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, text.Text);
            row.Click += (_, _) => app.OpenMessage(hit.Conversation, hit.Message);
            return row;
        }

#if DEBUG
        /// <summary>For the UI check: types, and opens hit number n.</summary>
        internal async Task Try(string typed, int open)
        {
            box.Text = typed;
            await Task.Delay(1500);
            if (open >= 0 && app.Store.Search.Find(typed).ElementAtOrDefault(open) is { } hit) app.OpenMessage(hit.Conversation, hit.Message);
        }
#endif
    }
}
