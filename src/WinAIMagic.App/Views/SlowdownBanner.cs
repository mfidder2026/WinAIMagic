using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinAIMagic.App.Views;
using WinAIMagic.Core.Support;
using WinAIMagic.Engine;
using static WinAIMagic.Core.Support.Lang;

namespace WinAIMagic.App
{
    /// <summary>What slows the running model down from outside the app: looked at while a model runs, shown above the input, and said once
    /// in a notification when the app is not in front.</summary>
    public sealed partial class AppState
    {
        private static readonly TimeSpan Look = TimeSpan.FromSeconds(2);
        private readonly HashSet<SlowdownKind> notifiedSlowdowns = [];
        private SlowdownWatch? slowdowns;
        private SlowdownReader? slowdownReader;
        private SlowdownKind? closedSlowdown;
        private DateTime lastLook = DateTime.MinValue;
        private int looking;

        /// <summary>Null when nothing does, or when the user closed this warning.</summary>
        public Slowdown? Slowdown { get; private set; }

        private void WatchSlowdowns() => Host.Metrics.Sampled += LookForSlowdowns;

        /// <summary>The same warning with other numbers stays closed, until another one comes.</summary>
        public void CloseSlowdown()
        {
            closedSlowdown = Slowdown?.Kind;
            Slowdown = null;
            Notify();
        }

        /// <summary>On the metrics' own thread: the look costs a few milliseconds.</summary>
        private void LookForSlowdowns()
        {
            var now = DateTime.UtcNow;
            if (now - lastLook < Look || Interlocked.Exchange(ref looking, 1) != 0) return;
            lastLook = now;
            try
            {
                if (Host.Engine is not { State.IsRunning: true } engine)
                {
                    if (slowdowns == null) return;
                    slowdowns = null;
                    slowdownReader?.Dispose();
                    slowdownReader = null;
                    Ui.TryEnqueue(() => { notifiedSlowdowns.Clear(); closedSlowdown = null; Found(null, isNew: false); });
                    return;
                }
                slowdowns ??= new SlowdownWatch();
                slowdownReader ??= new SlowdownReader();
                var (started, backend) = (engine as EngineBase, Host.Backend);
                bool onProcessor = started?.Plan is { } p && (p.VramTotal == 0 || p.CpuMoELayers > 0 || p.GpuLayers < 999 || p.RamExperts + p.SsdExperts > 0);
                var before = slowdowns.Now?.Kind;
                slowdowns.Update(now, Host.Metrics.EngineBusy, onProcessor,
                    slowdownReader.Read(started?.ProcessId, backend.UnifiedMemory ? 0 : backend.VramTotal, backend.Adapters.FirstOrDefault()?.Luid ?? 0));
                var found = slowdowns.Now;
                Ui.TryEnqueue(() => Found(found, found != null && found.Kind != before));
            }
            catch (Exception e) { App.Log(e); }
            finally { Interlocked.Exchange(ref looking, 0); }
        }

        internal void Found(Slowdown? found, bool isNew)
        {
            if (isNew)
            {
                AppLog.Info("Model", found!.Text);
                if (!WindowActive && notifiedSlowdowns.Add(found.Kind)) Notifier.Post(L("Het model wordt vertraagd"), found.Text, null);
            }
            if (found?.Kind != closedSlowdown) closedSlowdown = null;
            var shown = found?.Kind == closedSlowdown ? null : found;
            if (shown == Slowdown) return;
            Slowdown = shown;
            Notify();
        }
    }
}

namespace WinAIMagic.App.Views
{
    /// <summary>The warning above the input, with a cross to put it away.</summary>
    public sealed partial class SlowdownBanner : Grid
    {
        private readonly AppState app;
        private readonly Border icon = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 0, 0) };
        private readonly TextBlock text = Ui.Label("", 13, Theme.Solid(Theme.Amber), wrap: true, select: true);

        public SlowdownBanner(AppState app)
        {
            this.app = app;
            var close = Ui.IconBtn(Glyph.Close, app.CloseSlowdown, L("Sluiten"));
            close.VerticalAlignment = VerticalAlignment.Top;
            Children.Add(Ui.Row("auto,*,auto", 8, icon, text, close));
            Background = Theme.Solid(Theme.Amber, 0.08);
            Padding = new Thickness(20, 4, 12, 4);
            Visibility = Visibility.Collapsed;
        }

        public void Update()
        {
            var now = app.EngineState.IsRunning ? app.Slowdown : null;
            this.Show(now != null);
            if (now == null || text.Text == now.Text) return;
            text.Text = now.Text;
            icon.Child = Ui.Icon(now.Kind switch
            {
                SlowdownKind.PushedOut or SlowdownKind.ShortOfMemory => Glyph.Memory,
                SlowdownKind.WeakCharger or SlowdownKind.OnBattery or SlowdownKind.SavingPower => Glyph.Battery,
                _ => Glyph.Cpu,
            }, 14, Theme.Solid(Theme.Amber));
        }
    }
}
