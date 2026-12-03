using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal sealed partial class SettingsMfdPanel
    {
        private static readonly (string Section, int Tab, AvIcon Icon)[] ClientSections =
        {
            ("SCREENS", CPanels, AvIcon.Stack2),
            ("FLIGHT AIDS", CHud, AvIcon.Plane),
            ("COMMS", CHud, AvIcon.Antenna),
            ("CONTROLLER", CHud, AvIcon.AdjustmentsHorizontal),
            ("IMMERSION", CVisuals, AvIcon.WaveSine),
            ("COCKPIT MOTION", CVisuals, AvIcon.Activity),
            ("COCKPIT VISUALS", CVisuals, AvIcon.Eye),
            ("COCKPIT AUDIO", CVisuals, AvIcon.Volume),
            ("RADIO COMMS", CVisuals, AvIcon.Radio),
            ("SKY", CVisuals, AvIcon.Cloud),
            ("RAIN", CVisuals, AvIcon.CloudRain),
            ("GROUND", CVisuals, AvIcon.Map2),
            ("SEA", CVisuals, AvIcon.Wind),
            ("WORLD FX", CVisuals, AvIcon.Flame),
            ("COLOUR GRADE", CVisuals, AvIcon.Filter),
            ("MISSIONS", CVisuals, AvIcon.Flag),
            ("EXPANSION 2082", CCompat, AvIcon.Bolt),
            ("WEATHER QUALITY", CPerf, AvIcon.Cloud),
            ("CLOUD DETAIL", CPerf, AvIcon.Cloud),
            ("FRAME BUDGET", CPerf, AvIcon.Gauge),
            ("BASE GAME", CPerf, AvIcon.Settings),
            ("FAR UNITS", CPerf, AvIcon.Radar2),
            ("NOATMOFX", CCompat, AvIcon.Cloud),
            ("KELLY'S FX", CCompat, AvIcon.Bolt),
            ("UIPLUS", CCompat, AvIcon.Gauge),
            ("KEY CLASHES", CCompat, AvIcon.AdjustmentsHorizontal),
        };

        private static int ClientSectionIndex(string section)
        {
            for (int i = 0; i < ClientSections.Length; i++)
                if (ClientSections[i].Section == section) return i;
            return -1;
        }

        private static int ClientTabOf(string section)
        {
            int i = ClientSectionIndex(section);
            return i < 0 ? CPerf : ClientSections[i].Tab;
        }

        private void BuildBoardRows(AvFlow flow, int page, int tab, System.Predicate<string> include = null)
        {
            IReadOnlyList<ClientSetting> rows = clientSettings?.Rows;
            if (rows == null) return;
            var sections = new List<string>();
            foreach (var entry in ClientSections) if (entry.Tab == tab) sections.Add(entry.Section);
            if (tab == CPerf)
                foreach (ClientSetting row in rows)
                    if (ClientSectionIndex(row.Section) < 0 && !sections.Contains(row.Section)) sections.Add(row.Section);

            foreach (string section in sections)
            {
                if (include != null && !include(section)) continue;
                bool any = false;
                foreach (ClientSetting row in rows) any |= row.Section == section && (tab != CCompat || row.Gate != null && row.Gate() == null);
                if (!any) continue;
                int index = ClientSectionIndex(section);
                flow.Section(index < 0 ? AvIcon.Settings : ClientSections[index].Icon, section, null);

                foreach (ClientSetting row in rows)
                    if (row.Section == section && row is ClientSettingToggle t)
                        ToggleCell(flow, page, t.Label, t.Help, () => t.Value, t.Set,
                            () => t.Available, () => t.Reason);
                SetRingRow dials = null;
                foreach (ClientSetting row in rows)
                    if (row.Section == section && row is ClientSettingLevel l)
                        Ring(flow, dials = dials ?? flow.Add(new SetRingRow(flow.Content)), page, l.Label, () => l.Text,
                            () => l.Level01, l.Nudge, () => l.CanStep(-1), () => l.CanStep(1), l.Help,
                            () => l.Available, () => l.Reason);
                foreach (ClientSetting row in rows)
                    if (row.Section == section && row is ClientSettingChoice c)
                    {
                        var briefs = new string[c.Names.Length];
                        for (int i = 0; i < briefs.Length; i++) briefs[i] = c.Help;
                        BoardStrip(flow, page, c.Label, c.Names, briefs, () => c.Index, c.Select, () => c.Available, () => c.Reason);
                    }
            }
        }

        private void BoardResetButton(AvFlow flow, int tab, string what)
        {
            if (clientSettings == null || clientSettings.Rows.Count == 0) return;
            AvControl reset = flow.Buttons(new AvControl.Spec("RESET " + what, () =>
            {
                BatchSave(() =>
                {
                    foreach (ClientSetting row in clientSettings.Rows)
                        if (ClientTabOf(row.Section) == tab) row.Reset();
                });
                Echo(what + " reset to defaults.");
                Changed();
                flow.Ticker.TickNow();
            }, AvButtonStyle.Default, AvIcon.Refresh)).Controls[0];
            reset.Help = "Put every " + what + " setting on this page back to its default. Nothing else changes.";
        }
    }
}
