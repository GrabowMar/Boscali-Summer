using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

internal sealed partial class SettingsMfdPanel
{
    private static readonly string[] ServerSectionOrder =
    {
        "DYNAMIC OPERATIONS", "WORLD EVENTS", "TRENCHES", "URBAN COMBAT", "THEATER OPS",
        "NATION", "HIGH COMMAND", "SUPPORT CALL-INS", "SQUAD AND ACES", "PROGRESSION", "COMMS",
        "COMBAT", "FIRE AND DESTRUCTION", "WEATHER"
    };

    private static AvIcon ServerSectionIcon(string section)
    {
        switch ((section ?? "").ToUpperInvariant())
        {
            case "DYNAMIC OPERATIONS": return AvIcon.Target;
            case "WORLD EVENTS": return AvIcon.Flag;
            case "TRENCHES": return AvIcon.Ruler2;
            case "URBAN COMBAT": return AvIcon.Shield;
            case "THEATER OPS": return AvIcon.ChartArrows;
            case "HIGH COMMAND":
            case "NATION": return AvIcon.Crown;
            case "SUPPORT CALL-INS": return AvIcon.Radio;
            case "SQUAD AND ACES": return AvIcon.UsersGroup;
            case "PROGRESSION": return AvIcon.Star;
            case "COMMS": return AvIcon.Antenna;
            case "COMBAT": return AvIcon.Crosshair;
            case "FIRE AND DESTRUCTION": return AvIcon.Flame;
            case "WEATHER": return AvIcon.CloudRain;
            default: return AvIcon.Settings;
        }
    }

    private static int ServerSectionRank(string section)
    {
        int i = Array.IndexOf(ServerSectionOrder, (section ?? "").ToUpperInvariant());
        return i < 0 ? int.MaxValue : i;
    }

    private void BuildServerPage(AvFlow flow, int page)
    {
        var tables = new List<HostSettingsTable>();
        if (hostBoard != null)
            for (int i = 0; i < hostBoard.Tables.Count; i++) tables.Add(hostBoard.Tables[i]);

        if (tables.Count == 0)
        {
            flow.Section(AvIcon.Flag, "World rules", "not installed");
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set("No settings are published here. The features that own them are not running in this session.");
            return;
        }

        var banner = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall));
        void RefreshBanner()
        {
            bool isHost = HostAuthority();
            banner.Set(isHost
                ? "HOST AUTHORITY · Changes apply live to the session and save automatically."
                : "CLIENT READ-ONLY · Showing live server rules controlled by the host.",
                isHost ? AvState.Ready : AvState.Info);
        }
        RefreshBanner();
        flow.Ticker.Add(page, AvTickRate.Slow, RefreshBanner);

        for (int i = 1; i < tables.Count; i++)
        {
            HostSettingsTable t = tables[i];
            int j = i - 1;
            while (j >= 0 && ServerSectionRank(tables[j].Section) > ServerSectionRank(t.Section)) { tables[j + 1] = tables[j]; j--; }
            tables[j + 1] = t;
        }

        for (int i = 0; i < tables.Count; i++) tables[i].Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, () =>
        {
            for (int i = 0; i < tables.Count; i++) tables[i].Refresh();
        });

        for (int t = 0; t < tables.Count; t++)
        {
            HostSettingsTable table = tables[t];
            AvSection section = flow.Section(ServerSectionIcon(table.Section), table.Section, null);
            bool host = !HostAuthority();
            void Caption()
            {
                if (host == HostAuthority()) return;
                host = HostAuthority();
                section.SetCaption(host ? "live" : "locked · host only");
            }
            Caption();
            flow.Ticker.Add(page, AvTickRate.Slow, Caption);

            SetToggleGrid toggles = null;
            SetRingRow dials = null;
            int dialCount = 0;
            for (int r = 0; r < table.Rows.Count; r++)
            {
                HostSettingView row = table.Rows[r];
                if (row.Kind == HostSettingKind.Toggle)
                {
                    dials = null;
                    if (toggles == null) toggles = flow.Add(new SetToggleGrid(flow.Content));
                    ServerToggleCell(flow, page, table, row, toggles);
                }
                else if (row.Level01 >= 0f && TryPercent(row.ValueText, out _))
                {
                    toggles = null;
                    if (dials == null || dialCount >= 3) { dials = flow.Add(new SetRingRow(flow.Content)); dialCount = 0; }
                    dialCount++;
                    ServerLevelRing(flow, dials, page, table, row);
                }
                else
                {
                    toggles = null;
                    dials = null;
                    ServerStepper(flow, page, table, row);
                }
            }
        }
    }

    private void ServerStepper(AvFlow flow, int page, HostSettingsTable table, HostSettingView row)
    {
        AvStepper stepper = null;
        void Step(int delta)
        {
            if (!RowInteractive(row)) return;
            bool allowed = delta < 0 ? row.CanDecrease : row.CanIncrease;
            if (!allowed) return;
            table.Step(row.Id, delta);
            table.Refresh();
            Echo(row.Label + " — " + row.ValueText);
            Changed();
            stepper?.Refresh();
        }
        stepper = flow.Add(new AvStepper(flow.Content, row.Label, () => row.ValueText, () => Step(-1), () => Step(1)));
        bool init = false, lastAvail = false, lastDec = false, lastInc = false;
        string lastText = null, lastWhy = null;
        void Refresh()
        {
            bool avail = RowInteractive(row);
            bool dec = avail && row.CanDecrease;
            bool inc = avail && row.CanIncrease;
            string text = row.ValueText;
            string why = RowReason(row);
            if (init && avail == lastAvail && dec == lastDec && inc == lastInc && text == lastText && why == lastWhy)
                return;
            init = true; lastAvail = avail; lastDec = dec; lastInc = inc; lastText = text; lastWhy = why;
            stepper.Minus.Interactable = dec;
            stepper.Plus.Interactable = inc;
            stepper.Minus.Help = avail ? row.Help + " Previous / decrease. " + text : why;
            stepper.Plus.Help = avail ? row.Help + " Next / increase. " + text : why;
            stepper.Refresh();
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void ServerToggleCell(AvFlow flow, int page, HostSettingsTable table, HostSettingView row, SetToggleGrid grid)
    {
        SetToggleBar cell = null;
        cell = new SetToggleBar(grid.Rect, row.Label, () => row.Value, _ =>
        {
            if (!RowInteractive(row)) return;
            table.Toggle(row.Id);
            table.Refresh();
            Echo(row.Label + " — " + (row.Value ? "ON" : "OFF"));
            Changed();
        });
        grid.Add(cell);
        void Refresh()
        {
            cell.Interactable = RowInteractive(row);
            cell.Help = RowReason(row);
            cell.Refresh();
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void ServerLevelRing(AvFlow flow, SetRingRow dials, int page, HostSettingsTable table, HostSettingView row)
    {
        Ring(flow, dials, page, row.Label, () => row.ValueText,
            () => row.Level01 >= 0f ? Mathf.Clamp01(row.Level01) : TryPercent(row.ValueText, out float v) ? Mathf.Clamp01(v) : 0f,
            null,
            d => { table.Step(row.Id, d); table.Refresh(); },
            row.Help, () => RowInteractive(row), () => RowReason(row));
    }

    private static bool TryPercent(string text, out float v01)
    {
        v01 = 0f;
        if (string.IsNullOrEmpty(text) || !text.EndsWith("%", StringComparison.Ordinal)) return false;
        if (!float.TryParse(text.Substring(0, text.Length - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float pct)) return false;
        v01 = pct / 100f;
        return true;
    }

    private static bool RowInteractive(HostSettingView row) => HostAuthority() && row.Interactive;

    private static string RowReason(HostSettingView row) =>
        !HostAuthority()
            ? "LOCKED · " + row.Help
            : row.Reason ?? row.Help;
}
