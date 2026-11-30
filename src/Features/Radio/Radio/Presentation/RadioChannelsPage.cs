using System;
using BoscaliSummer.Core.Chatter;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Radio.Presentation
{
    // RAD MFD CHANNELS tab: per-channel receive, volume and activity, read through IRadioChannels (Chatter module).
    internal sealed class RadioChannelsPage
    {
        private const int Rows = (int)ChatterChannel.Enemy + 1;
        private const float ActivitySeconds = 3f, VolumeStep = .1f;
        private static readonly string[] DensityNames = { "MINIMAL", "STANDARD", "FULL" };
        private readonly AvAlert offAlert;
        private readonly RadioStripPart[] rows = new RadioStripPart[Rows];
        private readonly AvSegmented density;
        private readonly AvConsole console;

        public RadioChannelsPage(AvConsole owner, int tab)
        {
            console = owner;
            AvFlow p = owner.Page(tab);
            offAlert = p.Add(new AvAlert(p.Content));
            for (int i = 0; i < Rows; i++)
            {
                int channel = i;
                RadioStripPart row = rows[i] = p.Add(new RadioStripPart(p.Content,
                    new RadioStripItem(string.Empty, () => Toggle(channel), AvButtonStyle.Toggle, AvIcon.None, 4f),
                    new RadioStripItem("VOL −", () => Nudge(channel, -VolumeStep), AvButtonStyle.Quiet, AvIcon.None),
                    new RadioStripItem("VOL +", () => Nudge(channel, VolumeStep), AvButtonStyle.Quiet, AvIcon.None),
                    new RadioStripItem("RX", null, AvButtonStyle.Toggle, AvIcon.None, .8f)));
                row[0].Help = "Receive this channel. Off silences it completely.";
                row[1].Help = "Lower this channel's volume."; row[2].Help = "Raise this channel's volume.";
                row[3].Help = "Lit while this channel transmitted in the last 3 seconds.";
                row[3].Interactable = false;
            }
            density = p.Add(new AvSegmented(p.Content, "TRAFFIC DENSITY", DensityNames,
                () => ModuleServices.TryGet(out IRadioChannels c) ? (int)c.Density : -1,
                choice => { if (ModuleServices.TryGet(out IRadioChannels c)) c.Density = (ChatterDensity)choice; }));
            density.Options[0].Help = "No ambient chatter and long gaps between status calls. Combat calls are not thinned.";
            density.Options[1].Help = "Routine calls with breathing room between them.";
            density.Options[2].Help = "All traffic, short gaps.";
            p.Ticker.Add(tab, AvTickRate.Slow, Refresh);
        }

        public void Refresh()
        {
            bool live = ModuleServices.TryGet(out IRadioChannels channels);
            if (live) offAlert.Hide();
            else if (!offAlert.Shown)
                offAlert.Show(AvIcon.Antenna, "COMMS MODULE OFF", "Military radio chatter is not loaded for this mission.", AvState.Caution);
            int receiving = 0;
            for (int i = 0; i < Rows; i++)
            {
                RadioStripPart row = rows[i];
                bool shown = live && i < channels.Count;
                row.SetShown(shown);
                if (!shown) continue;
                bool on = channels.Enabled(i);
                if (on) receiving++;
                row[0].Label = on ? channels.Label(i) + " · " + AvNum.Percent(channels.Volume(i)) : channels.Label(i) + " OFF";
                row[0].Latched = on;
                row[1].Interactable = on; row[2].Interactable = on;
                row[3].Latched = on && channels.SecondsSinceAired(i) < ActivitySeconds;
            }
            density.SetShown(live);
            if (live) density.Refresh();
            console.Footer.Set(live ? AvNum.Fixed(receiving, 0) + " / " + AvNum.Fixed(channels.Count, 0) + " CHANNELS ON" : string.Empty, AvState.Inert);
        }

        private void Toggle(int channel)
        {
            if (ModuleServices.TryGet(out IRadioChannels channels)) channels.SetEnabled(channel, !channels.Enabled(channel));
            Refresh();
        }

        private void Nudge(int channel, float delta)
        {
            if (ModuleServices.TryGet(out IRadioChannels channels)) channels.SetVolume(channel, channels.Volume(channel) + delta);
            Refresh();
        }
    }
}
