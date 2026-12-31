using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

/// <summary>
/// The Server side of the SET page: session and version check, modules the host switches for every player, and gameplay
/// rules; clients see all of it read-only.
/// </summary>
internal sealed partial class SettingsMfdPanel
{
    private static readonly string[] ServerSectionOrder =
    {
        "WORLD EVENTS", "TRENCHES", "URBAN COMBAT", "THEATER OPS",
        "SUPPORT CALL-INS", "SQUAD AND ACES", "PROGRESSION", "COMMS",
        "COMBAT", "FIRE AND DESTRUCTION", "WEATHER"
    };

    private static AvIcon ServerSectionIcon(string section)
    {
        switch ((section ?? "").ToUpperInvariant())
        {
            case "WORLD EVENTS": return AvIcon.Flag;
            case "TRENCHES": return AvIcon.Ruler2;
            case "URBAN COMBAT": return AvIcon.Shield;
            case "THEATER OPS": return AvIcon.ChartArrows;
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

    private void BuildSessionPage(AvFlow flow, int page)
    {
        flow.Section(AvIcon.UsersGroup, MfdStrings.SettingsUi.TabSession, MfdStrings.SettingsUi.ModVersionCaption(Plugin.PluginVersion));
        AvStatRow stats = flow.Add(new AvStatRow(flow.Content,
            MfdStrings.SettingsUi.StatRole, MfdStrings.SettingsUi.StatPeers,
            MfdStrings.SettingsUi.StatVersion, MfdStrings.SettingsUi.StatShared));
        AvNote status = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        AvEmpty alone = flow.Add(new AvEmpty(flow.Content, AvIcon.UsersGroup, MfdPlate.Radio,
            MfdStrings.SettingsUi.NoPlayersYet, MfdStrings.SettingsUi.NoPlayersHint));

        bool init = false, lastServer = false, lastOnline = false, lastSilent = false;
        int lastPeers = -1, lastOdd = -1, lastShared = -1, lastSysCount = -1;
        string lastDisabled = null, lastHostVer = null;

        void Refresh()
        {
            bool server = GameAccess.IsServer();
            bool online = GameManager.gameState == GameState.Multiplayer;
            string disabled = MissionProfile.DisabledList ?? "";
            int sysCount = Systems != null ? Systems.Length : 0;
            int peers = server && online ? SessionState.Peers : -1;
            int odd = server && online ? SessionState.PeersOnOtherVersion : -1;
            int shared = server ? (registry != null ? registry.HostEntries.Count : 0) : SessionState.HostValues;
            bool silent = !server && SessionState.HostSilent;
            string hostVersion = !server ? (SessionState.HostVersion ?? "") : "";
            if (init && server == lastServer && online == lastOnline && disabled == lastDisabled &&
                sysCount == lastSysCount && peers == lastPeers && odd == lastOdd && shared == lastShared &&
                silent == lastSilent && hostVersion == lastHostVer)
                return;
            init = true;
            lastServer = server; lastOnline = online; lastDisabled = disabled;
            lastSysCount = sysCount; lastPeers = peers; lastOdd = odd;
            lastShared = shared; lastSilent = silent; lastHostVer = hostVersion;

            alone.SetShown(!online);
            string off = SystemsOffText();
            stats.Set(0, !online ? (server ? MfdStrings.SettingsUi.RoleSolo : MfdStrings.SettingsUi.RoleOffline) : server ? MfdStrings.SettingsUi.RoleHost : MfdStrings.SettingsUi.RoleClient);
            if (server)
            {
                stats.SetKey(1, MfdStrings.SettingsUi.StatPeers); stats.Set(1, online ? peers.ToString(CultureInfo.InvariantCulture) : MfdStrings.SettingsUi.NoDataDash);
                stats.SetKey(2, MfdStrings.SettingsUi.StatMismatch); stats.Set(2, online ? odd.ToString(CultureInfo.InvariantCulture) : MfdStrings.SettingsUi.NoDataDash, null, odd > 0 ? AvState.Caution : AvState.Ready);
                stats.SetKey(3, MfdStrings.SettingsUi.StatShared); stats.Set(3, shared.ToString(CultureInfo.InvariantCulture), MfdStrings.SettingsUi.UnitRules);
                status.Set(online && odd > 0 ? MfdStrings.SettingsUi.PeersMismatchNote(odd, off) : off,
                    odd > 0 ? AvState.Caution : AvState.Inert);
                return;
            }
            stats.SetKey(1, MfdStrings.SettingsUi.StatHost); stats.Set(1, !online ? MfdStrings.SettingsUi.NoDataDash : silent ? MfdStrings.SettingsUi.HostNoMod : hostVersion.Length > 0 ? hostVersion : MfdStrings.SettingsUi.PendingEllipsis,
                null, silent ? AvState.Caution : AvState.Ready);
            stats.SetKey(2, MfdStrings.SettingsUi.StatMatch); stats.Set(2, !online || silent || hostVersion.Length == 0 ? MfdStrings.SettingsUi.NoDataDash : hostVersion == Plugin.PluginVersion ? MfdStrings.SettingsUi.MatchYes : MfdStrings.SettingsUi.MatchNo,
                null, online && hostVersion.Length > 0 && hostVersion != Plugin.PluginVersion ? AvState.Caution : AvState.Ready);
            stats.SetKey(3, MfdStrings.SettingsUi.StatShared); stats.Set(3, shared.ToString(CultureInfo.InvariantCulture), MfdStrings.SettingsUi.UnitRules);
            status.Set(online && silent ? MfdStrings.SettingsUi.HostSilentNote : off,
                silent ? AvState.Caution : AvState.Inert);
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private string SystemsOffText()
    {
        var names = new List<string>();
        ModuleMetadata[] systems = Systems;
        if (systems != null)
            for (int i = 0; i < systems.Length; i++)
                if (MissionProfile.IsBattlefield(systems[i].Id) && !MissionProfile.AllowsModule(systems[i].Id)) names.Add(systems[i].DisplayName);
        return names.Count == 0 ? "" : MfdStrings.SettingsUi.SystemsOffSummary(string.Join(", ", names));
    }

    /// <summary>The host-owned battlefield modules (the mask every client follows), staged and applied in one go.</summary>
    private void BuildSystemsPage(AvFlow flow, int page)
    {
        var shown = new List<ModuleMetadata>();
        ModuleMetadata[] systems = Systems;
        if (systems != null)
            for (int i = 0; i < systems.Length; i++)
                if (systems[i] != null && MissionProfile.IsBattlefield(systems[i].Id)) shown.Add(systems[i]);

        flow.Section(AvIcon.AdjustmentsHorizontal, MfdStrings.SettingsUi.ModulesHeading, MfdStrings.SettingsUi.ModulesCaption);
        if (shown.Count == 0)
        {
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set(MfdStrings.Settings.NoSettingsArePublishedHereTheFeatures);
            return;
        }

        // Staged until APPLY: applying reloads the modules, which closes and rebuilds this panel.
        var stagedOff = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < shown.Count; i++)
            if (!MissionProfile.AllowsModule(shown[i].Id)) stagedOff.Add(shown[i].Id);
        bool Dirty()
        {
            for (int i = 0; i < shown.Count; i++)
                if (stagedOff.Contains(shown[i].Id) == MissionProfile.AllowsModule(shown[i].Id)) return true;
            return false;
        }

        var grid = flow.Add(new SetToggleGrid(flow.Content));
        var cells = new SetToggleBar[shown.Count];
        var shortLabels = new string[shown.Count];
        int stagedVersion = 0;
        for (int i = 0; i < shown.Count; i++)
        {
            ModuleMetadata system = shown[i];
            string label = shortLabels[i] = SystemLabel(system);
            cells[i] = grid.Add(new SetToggleBar(grid.Rect, label, () => !stagedOff.Contains(system.Id), _ =>
            {
                if (!HostAuthority() || MissionProfile.RequiredOff(system.Id)) return;
                if (!stagedOff.Remove(system.Id)) stagedOff.Add(system.Id);
                stagedVersion++;
                Echo(MfdStrings.SettingsUi.EchoPair(label, stagedOff.Contains(system.Id) ? MfdStrings.SettingsUi.Off : MfdStrings.SettingsUi.On));
            }));
        }

        AvNote note = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { CollapseEmpty = true });
        AvButtons row = flow.Buttons(
            new AvControl.Spec(MfdStrings.SettingsUi.BtnApply, () => ApplySystems(shown, stagedOff), AvButtonStyle.Default, AvIcon.Check),
            new AvControl.Spec(MfdStrings.SettingsUi.BtnRevert, () =>
            {
                stagedOff.Clear();
                for (int i = 0; i < shown.Count; i++)
                    if (!MissionProfile.AllowsModule(shown[i].Id)) stagedOff.Add(shown[i].Id);
                stagedVersion++;
            }, AvButtonStyle.Quiet, AvIcon.X));
        AvTip.Set(row.Controls[1].Rect, MfdStrings.Tips.Revert);
        AvTip.Set(row.Controls[0].Rect, BoscaliMission.OwnRules
            ? MfdStrings.SettingsUi.TipApplyModulesOwnRules
            : MfdStrings.SettingsUi.TipApplyModulesDefault);

        bool sysInit = false, lastHost = false;
        string lastDisabledList = null;
        int lastStagedVersion = -1;
        ulong lastRequiredMask = 0UL;

        void Refresh()
        {
            bool host = HostAuthority();
            string disabledList = MissionProfile.DisabledList ?? "";
            ulong requiredMask = 0UL;
            for (int i = 0; i < shown.Count && i < 64; i++)
                if (MissionProfile.RequiredOff(shown[i].Id)) requiredMask |= 1UL << i;
            if (sysInit && host == lastHost && disabledList == lastDisabledList &&
                stagedVersion == lastStagedVersion && requiredMask == lastRequiredMask)
                return;
            sysInit = true;
            lastHost = host;
            lastDisabledList = disabledList;
            lastStagedVersion = stagedVersion;
            lastRequiredMask = requiredMask;

            if (!host)
            {
                stagedOff.Clear();
                for (int i = 0; i < shown.Count; i++)
                    if (!MissionProfile.AllowsModule(shown[i].Id)) stagedOff.Add(shown[i].Id);
            }
            for (int i = 0; i < cells.Length; i++)
            {
                ModuleMetadata system = shown[i];
                string id = system.Id;
                bool required = i < 64 ? (requiredMask & (1UL << i)) != 0UL : MissionProfile.RequiredOff(id);
                cells[i].Interactable = host && !required;
                string stateTip = required ? MfdStrings.SettingsUi.ModuleRequiredOffTip
                    : !host ? MfdStrings.Settings.Locked(MfdStrings.SettingsUi.ModuleHostOnlyTip)
                    : MissionProfile.AllowsModule(id) ? MfdStrings.SettingsUi.ModuleRunningTip : MfdStrings.SettingsUi.ModuleOffTip;
                string shortName = shortLabels[i];
                string fullTip = shortName != system.DisplayName ? system.DisplayName + ". " + stateTip : stateTip;
                AvTip.Set(cells[i].Rect, fullTip);
                cells[i].Refresh();
            }
            bool dirty = host && Dirty();
            row.Controls[0].Interactable = dirty;
            row.Controls[1].Interactable = dirty;
            row.SetShown(host);
            note.Set(!host ? MfdStrings.SettingsUi.ModulesNoteHostOnly : dirty ? MfdStrings.SettingsUi.ModulesNoteStaged : "", dirty ? AvState.Info : AvState.Inert);
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private static string SystemLabel(ModuleMetadata system)
    {
        if (system == null) return "";
        string name = system.DisplayName ?? system.Id ?? "";
        int colon = name.IndexOf(':');
        return colon > 0 ? name.Substring(0, colon) : name;
    }

    private void ApplySystems(List<ModuleMetadata> shown, HashSet<string> stagedOff)
    {
        if (!HostAuthority()) return;
        var off = new HashSet<string>(MissionProfile.Parse(MissionProfile.DisabledList), StringComparer.Ordinal);
        for (int i = 0; i < shown.Count; i++)
        {
            if (stagedOff.Contains(shown[i].Id)) off.Add(shown[i].Id);
            else off.Remove(shown[i].Id);
        }
        if (registry != null)
        {
            registry.Core.MissionDisabledModules.Value = BoscaliMission.DefaultAfter(off, registry.Core.MissionDisabledModules.Value);
            if (registry.File.SaveOnConfigSet) registry.File.Save();
        }
        MissionProfile.SetDisabled(off);
    }

    private void BuildServerPage(AvFlow flow, int page)
    {
        var tables = new List<HostSettingsTable>();
        if (hostBoard != null)
            for (int i = 0; i < hostBoard.Tables.Count; i++) tables.Add(hostBoard.Tables[i]);

        if (tables.Count == 0)
        {
            flow.Section(AvIcon.Flag, MfdStrings.Settings.WorldRules, MfdStrings.Settings.NotInstalled);
            flow.Add(new AvNote(flow.Content) { MinHeight = 18f }).Set(MfdStrings.Settings.NoSettingsArePublishedHereTheFeatures);
            return;
        }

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

        string previousCaption = null;
        for (int t = 0; t < tables.Count; t++)
        {
            HostSettingsTable table = tables[t];
            string caption = MfdStrings.SectionCaption(table.Section);
            // Separate host tables can publish consecutive groups under the same heading.
            if (t == 0 || !string.Equals(caption, previousCaption, StringComparison.OrdinalIgnoreCase))
            {
                previousCaption = caption;
                flow.Section(ServerSectionIcon(table.Section), caption);
            }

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
            Echo(MfdStrings.SettingsUi.EchoPair(row.Label, row.ValueText));
            Changed();
            stepper?.Refresh();
        }
        stepper = flow.Add(new AvStepper(flow.Content, row.Label, () => row.ValueText, () => Step(-1), () => Step(1)));
        bool init = false, lastAvail = false, lastDec = false, lastInc = false;
        string lastText = null;
        void Refresh()
        {
            bool avail = RowInteractive(row);
            bool dec = avail && row.CanDecrease;
            bool inc = avail && row.CanIncrease;
            string text = row.ValueText;
            if (init && avail == lastAvail && dec == lastDec && inc == lastInc && text == lastText)
                return;
            init = true; lastAvail = avail; lastDec = dec; lastInc = inc; lastText = text;
            stepper.Minus.Interactable = dec;
            stepper.Plus.Interactable = inc;
            AvTip.Set(stepper.Rect, avail ? row.Help : RowReason(row));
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
            Echo(MfdStrings.SettingsUi.EchoPair(row.Label, row.Value ? MfdStrings.SettingsUi.On : MfdStrings.SettingsUi.Off));
            Changed();
        });
        grid.Add(cell);
        bool init = false, lastAvail = false;
        string lastTip = null;
        void Refresh()
        {
            bool avail = RowInteractive(row);
            cell.Interactable = avail;
            if (!init || avail != lastAvail || !avail)
            {
                string tip = avail ? row.Help : RowReason(row);
                if (!init || tip != lastTip)
                {
                    lastTip = tip;
                    AvTip.Set(cell.Rect, tip);
                }
                init = true;
                lastAvail = avail;
            }
            cell.Refresh();
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void ServerLevelRing(AvFlow flow, SetRingRow dials, int page, HostSettingsTable table, HostSettingView row)
    {
        Ring(flow, dials, page, row.Label, () => row.ValueText,
            () => row.Level01 >= 0f ? Mathf.Clamp01(row.Level01) : TryPercent(row.ValueText, out float v) ? Mathf.Clamp01(v) : 0f,
            norm => { table.SetNormalized(row.Id, norm); table.Refresh(); },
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
            ? MfdStrings.Settings.Locked(row.Help)
            : row.Reason ?? row.Help;
}
