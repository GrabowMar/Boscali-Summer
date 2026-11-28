using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Radio.Domain;
using BoscaliSummer.Features.Radio.Runtime;

namespace BoscaliSummer.Features.Radio.Presentation
{
    internal sealed class RadioHudLine : HudLineWidget
    {
        private const string WidgetOwner = "radio-now-playing";

        private RadioManager manager;

        private string text;
        private string detail;
        private float bar;

        protected override string Owner => WidgetOwner;
        protected override string ChannelKey => "radio";
        protected override float RefreshSeconds => 0.5f;

        internal void Configure(RadioManager source)
        {
            manager = source;
        }

        protected override bool WantsLine()
        {
            text = null;
            if (manager == null) return false;

            bool deck = manager.DeckEngaged;
            bool receiver = !deck && manager.IsEngaged;
            if (!deck && !receiver) return false;

            text = RadioHudCopy.Text(deck ? "MUSIC" : manager.CurrentChannelName);
            detail = deck
                ? RadioHudCopy.Detail(manager.DeckCurrentTitle, manager.DeckPaused)
                : RadioHudCopy.Detail(manager.CurrentTrackTitle, manager.IsPaused);
            bar = RadioHudCopy.Bar(deck ? manager.DeckProgress : manager.Progress);
            return true;
        }

        protected override void Write(IHudLine line) => line.Set(HudTone.Info, text, detail, bar);
    }
}
