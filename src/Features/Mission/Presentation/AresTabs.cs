using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Builds the Spawn, Powers and Cheats tabs of ARES on the MISC screen, for the host only: unit catalogue with search,
/// strikes, fire and OPS call-ins, time of day and speed, cheat switches.
/// </summary>
internal sealed partial class AresTabs : IMiscTab
{
    private const int Spawn = 0, Powers = 1, Cheats = 2;

    private static readonly string[] Labels = { MfdStrings.Ares.TabSpawn, MfdStrings.Ares.TabPowers, MfdStrings.Ares.TabCheats };
    private static readonly string[] Titles = { MfdStrings.Ares.TabTitleSpawn, MfdStrings.Ares.TabTitlePowers, MfdStrings.Ares.TabTitleCheats };
    private static readonly AvIcon[] Icons = { AvIcon.MapPin, AvIcon.Bolt, AvIcon.Star };
    private static readonly string[] Helps =
    {
        MfdStrings.Ares.HelpSpawn,
        MfdStrings.Ares.HelpPowers,
        MfdStrings.Ares.HelpCheats
    };

    private static readonly string[] OpsBrief = { MfdStrings.Tips.OpsRod, MfdStrings.Tips.OpsBarrage, MfdStrings.Tips.OpsPrecision, MfdStrings.Tips.OpsEmp };
    private static readonly string[] Sa74ModeBrief = { MfdStrings.Tips.Sa74Arc, MfdStrings.Tips.Sa74Terminal, MfdStrings.Tips.Sa74Instant };
    private static readonly string[] Sa74BurstBrief = { MfdStrings.Tips.Sa74High, MfdStrings.Tips.Sa74Low, MfdStrings.Tips.Sa74Ground };

    private static readonly string[] PatternBrief =
    {
        MfdStrings.Ares.PatternSingle,
        MfdStrings.Ares.PatternStrafe,
        MfdStrings.Ares.PatternCluster,
        MfdStrings.Ares.PatternCarpet
    };

    private readonly AresHost host;
    private readonly SettingsRegistry settings;
    private readonly ConditionalWeakTable<AvConsole, PickGroup> pickGroups = new ConditionalWeakTable<AvConsole, PickGroup>();

    private sealed class PickGroup
    {
        public readonly List<(int Page, AvControl Control, string Pick, string Idle, AvButtonStyle IdleStyle)> Entries =
            new List<(int, AvControl, string, string, AvButtonStyle)>(8);
        public bool Registered;
        private bool initialized;
        private bool wasArmed, wasInWorld;
        private string wasPick;
        private int lastPage = -1;

        public void Tick(AresHost host, AvConsole console)
        {
            int page = console.CurrentPage;
            bool armed = host.Armed, inWorld = host.InWorld;
            string pick = armed ? host.PickLabel : null;
            if (initialized && page == lastPage && armed == wasArmed && inWorld == wasInWorld && pick == wasPick) return;
            initialized = true;
            lastPage = page;
            wasArmed = armed;
            wasInWorld = inWorld;
            wasPick = pick;
            Color caution = AvInk.State(AvState.Caution);
            for (int i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                if (entry.Page != page || entry.Control == null) continue;
                bool on = armed && pick == entry.Pick;
                entry.Control.Armed = on;
                entry.Control.Accent = on ? caution : (Color?)null;
                entry.Control.SetStyle(on && entry.IdleStyle == AvButtonStyle.Danger ? AvButtonStyle.Default : entry.IdleStyle);
                entry.Control.Label = !on ? entry.Idle : inWorld ? MfdStrings.Ares.ArmedClickSpot : MfdStrings.Ares.ArmedRightClickMap;
            }
        }
    }

    public AresTabs(AresHost host, SettingsRegistry settings)
    {
        this.host = host;
        this.settings = settings;
    }

    public int Count => host != null && host.CanUse ? Labels.Length : 0;
    public AvIcon Icon(int tab) => Icons[tab];
    public string Label(int tab) => Labels[tab];
    public string Title(int tab) => Titles[tab];
    public string Help(int tab) => Helps[tab];

    public void Build(int tab, int page, AvFlow flow, AvConsole console)
    {
        if (tab < 0 || tab >= Count) return;
        switch (tab)
        {
            case Spawn:
                BuildStatus(page, flow, console);
                BuildSpawn(page, flow, console);
                break;
            case Powers: BuildPowers(page, flow, console); break;
            case Cheats: BuildCheats(page, flow, console); break;
        }
    }

    // Both consoles may still have callbacks queued when their provider is removed.
    private Action AsHost(Action action) => () => { if (host != null && host.CanUse) action(); };
    private Action<T> AsHost<T>(Action<T> action) => value => { if (host != null && host.CanUse) action(value); };

    private AvControl.Spec Button(string label, Action press, AvIcon icon, AvButtonStyle style = AvButtonStyle.Default) =>
        new AvControl.Spec(label, AsHost(press), style, icon);

    private static void TipEach(AvSegmented strip, string[] tips)
    {
        for (int i = 0; i < tips.Length; i++) AvTip.Set(strip.Options[i].Rect, tips[i]);
    }

    private void PickButton(AvConsole console, AvFlow flow, int page, AvControl control, string pick, AvButtonStyle idleStyle = AvButtonStyle.Default)
    {
        AvTip.Set(control.Rect, Helps[1]);
        PickGroup group = pickGroups.GetOrCreateValue(console);
        group.Entries.Add((page, control, pick, control.Label, idleStyle));
        if (!group.Registered)
        {
            group.Registered = true;
            flow.Ticker.Add(-1, AvTickRate.Fast, () => group.Tick(host, console));
        }
    }

    private Action Pick(string pick, Func<string> arm) => () =>
    {
        if (host.Armed && host.PickLabel == pick) host.CancelPick();
        else arm();
    };

    private void BuildSpawn(int page, AvFlow flow, AvConsole console)
    {
        Action<bool> refresh = null;
        string searchQuery = "";

        AvButtons live = flow.Buttons(Button(MfdStrings.Ares.OpenLiveEditor, () => AresEditor.Active.OpenEditor(), AvIcon.Camera, AvButtonStyle.Primary));
        AvTip.Set(live.Controls[0].Rect, MfdStrings.Ares.OpenLiveEditorTip);

        AvSegmented side = flow.Add(new AvSegmented(flow.Content, MfdStrings.Extras.Side, AresHost.SideLabels, () => host.Side,
            AsHost<int>(v => { if (v != host.Side) host.CancelPick(); host.Side = v; refresh?.Invoke(false); })));
        AvTip.Set(side.Rect, MfdStrings.Ares.SideTip);

        string[] categories = { MfdStrings.Ares.All, MfdStrings.Extras.Air, MfdStrings.Extras.Ground, MfdStrings.Extras.Naval, MfdStrings.Extras.Struct, MfdStrings.Extras.Kits };
        AvSegmented kind = flow.Add(AvSegmented.Strip(flow.Content, categories,
            () => host.AllKinds ? 0 : (int)host.Kind + 1,
            AsHost<int>(v =>
            {
                bool nextAll = v == 0;
                AresKind nextKind = nextAll ? host.Kind : (AresKind)(v - 1);
                if (host.AllKinds == nextAll && (nextAll || host.Kind == nextKind)) return;
                if (host.Placing) host.CancelPick();
                host.AllKinds = nextAll;
                if (!nextAll) host.Kind = nextKind;
                host.Item = 0;
                refresh?.Invoke(true);
            })));
        AvTip.Set(kind.Rect, MfdStrings.Ares.KindTip);

        AresSearchBar searchBar = flow.Add(new AresSearchBar(flow.Content, MfdStrings.Ares.FilterUnits, q =>
        {
            if (searchQuery == q) return;
            searchQuery = q;
            refresh?.Invoke(true);
        }));
        AvTip.Set(searchBar.Rect, MfdStrings.Ares.SearchTip);

        AvSection recentHead = flow.Section(AvIcon.History, MfdStrings.Ares.Recent);
        AvButtonGrid recentGrid = flow.Add(new AvButtonGrid(flow.Content, 2, 24f, AvGridTokens.Gap));
        var recentBtns = new AvControl[4];
        for (int i = 0; i < recentBtns.Length; i++)
        {
            int slot = i;
            AvControl btn = recentGrid.Add(Button("", () =>
            {
                host.ArmRecent(slot);
                refresh?.Invoke(true);
            }, AvIcon.History, AvButtonStyle.Default));
            btn.SingleLine();
            btn.Rect.sizeDelta = Vector2.zero;
            btn.gameObject.SetActive(false);
            recentBtns[i] = btn;
        }
        recentHead.SetShown(false);
        recentGrid.SetShown(false);

        AvSection listSection = flow.Section(AvIcon.ListDetails, MfdStrings.Ares.Catalog);
        AresScrollCatalog catalog = flow.Add(new AresScrollCatalog(flow.Content, 8, AsHost<int>(idx =>
        {
            host.Item = idx;
            host.EnsureArmedPlace();
            refresh?.Invoke(false);
        })));

        var count = new AvStepper(flow.Content, MfdStrings.Extras.Count, () => host.SelectedKind == AresKind.Kit ? MfdStrings.Ares.OneKit : host.Count.ToString(),
            AsHost(() => host.Count--), AsHost(() => host.Count++)) { ValueMax = 66f };
        var altitude = new AvStepper(flow.Content, MfdStrings.Extras.AltAir, () =>
            host.SelectedKind != AresKind.Air ? "—" : host.SpawnParked ? MfdStrings.Ares.Parked : Mathf.RoundToInt(host.Altitude) + " m",
            AsHost(() => host.Altitude -= host.Altitude > 3000f ? 1000f : 300f),
            AsHost(() => host.Altitude += host.Altitude >= 3000f ? 1000f : 300f)) { ValueMax = 72f };
        flow.Row(count, altitude);
        AvTip.Set(count.Rect, MfdStrings.Ares.CountTip);
        AvTip.Set(altitude.Rect, MfdStrings.Ares.AltitudeTip);

        AvSegmented formation = flow.Add(new AvSegmented(flow.Content, MfdStrings.Ares.Formation, AresHost.FormationLabels,
            () => (int)host.Formation, AsHost<int>(v => host.Formation = (AresFormation)v)));
        AvTip.Set(formation.Rect, MfdStrings.Ares.Formation);

        AvSegmented spacing = flow.Add(new AvSegmented(flow.Content, MfdStrings.Ares.Spacing, AresHost.SpacingLabels,
            () => host.SpacingPreset, AsHost<int>(v => host.SpacingPreset = v)));
        AvTip.Set(spacing.Rect, MfdStrings.Ares.Spacing);

        AvStepper spawnSkill = flow.Add(new AvStepper(flow.Content, MfdStrings.Ares.SpawnSkill,
            () => Mathf.RoundToInt(Mathf.Clamp(host.SpawnSkill, 0.25f, 1f) * 100f) + "%",
            AsHost(() => host.SpawnSkill = Mathf.Clamp(Mathf.Round(host.SpawnSkill * 4f - 1f) * 0.25f, 0.25f, 1f)),
            AsHost(() => host.SpawnSkill = Mathf.Clamp(Mathf.Round(host.SpawnSkill * 4f + 1f) * 0.25f, 0.25f, 1f))));
        AvTip.Set(spawnSkill.Rect, MfdStrings.Ares.SpawnSkill);

        AvCellGrid spawnOpts = flow.Grid(2);
        AvCell airModeCell = spawnOpts.Toggle(MfdStrings.Ares.Parked, MfdStrings.Ares.AirMode,
            () => host.SpawnParked, AsHost<bool>(v => host.SpawnParked = v));
        AvTip.Set(airModeCell.Rect, MfdStrings.Ares.Airborne + " / " + MfdStrings.Ares.Parked);
        AvCell spawnInvulnCell = spawnOpts.Toggle(MfdStrings.Ares.SpawnInvuln, "",
            () => host.SpawnInvulnerable, AsHost<bool>(v => host.SpawnInvulnerable = v));
        AvTip.Set(spawnInvulnCell.Rect, MfdStrings.Ares.RepairInvulnerable);

        AvButtons actions = flow.Buttons(
            Button(MfdStrings.Extras.PlaceOnMap, () => host.TogglePlace(), AvIcon.MapPin, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.Undo, () => host.Undo(), AvIcon.ArrowBackUp, AvButtonStyle.Default),
            Button(MfdStrings.Extras.ClearAll, () => host.RequestClear(), AvIcon.Trash, AvButtonStyle.Danger));
        actions.MinHeight = 34f;
        AvTip.Set(actions.Controls[0].Rect, Helps[0]);
        AvTip.Set(actions.Controls[1].Rect, MfdStrings.Ares.UndoTip);
        AvTip.Set(actions.Controls[2].Rect, MfdStrings.Ares.ClearAllTip);
        AvNote tally = flow.Add(new AvNote(flow.Content) { CollapseEmpty = true });

        int shownCategory = -1, shownSpawned = -1, shownSide = -1, shownItem = -1, shownFiltered = -1, shownRecentCount = -1;
        bool shownReady = false, shownPlacing = false;
        string shownQuery = null;
        string[] shownRecentNames = new string[4];
        AresKind[] shownRecentKinds = new AresKind[4];

        void Refresh(bool resetScroll)
        {
            if (host == null || !host.CanUse) return;
            live.SetShown(!host.EditorOpen);
            side.Refresh();
            kind.Refresh();
            for (int i = 0; i < AresHost.SideLabels.Length; i++)
                side.Options[i].Interactable = AresHost.SideHq(i) != null;

            int recentCount = Mathf.Min(recentBtns.Length, host.RecentCount);
            bool recentChanged = recentCount != shownRecentCount;
            if (!recentChanged)
            {
                for (int i = 0; i < recentCount; i++)
                {
                    AresHost.RecentPick pick = host.RecentAt(i);
                    if (pick.Name != shownRecentNames[i] || pick.Kind != shownRecentKinds[i])
                    {
                        recentChanged = true;
                        break;
                    }
                }
            }
            if (recentChanged)
            {
                shownRecentCount = recentCount;
                bool showRecent = recentCount > 0;
                recentHead.SetShown(showRecent);
                recentGrid.SetShown(showRecent);
                for (int i = 0; i < recentBtns.Length; i++)
                {
                    bool active = i < recentCount;
                    AvControl btn = recentBtns[i];
                    btn.gameObject.SetActive(active);
                    if (!active)
                    {
                        shownRecentNames[i] = null;
                        continue;
                    }
                    AresHost.RecentPick pick = host.RecentAt(i);
                    shownRecentNames[i] = pick.Name;
                    shownRecentKinds[i] = pick.Kind;
                    btn.SetIcon(KindIcon(pick.Kind));
                    btn.Label = pick.Name;
                    AvTip.Set(btn.Rect, pick.Name + "\n" + MfdStrings.Ares.RecentTip);
                }
                // Height stays equal for 1 vs 2 (or 3 vs 4) active buttons, so MarkChanged alone skips Place().
                recentGrid.Changed();
                if (flow.Width > 0f) flow.Relayout();
                else flow.RequestRelayout();
            }

            int category = host.AllKinds ? 0 : (int)host.Kind + 1;
            bool placing = host.Placing;
            bool catChanged = shownCategory != category;
            bool queryChanged = shownQuery != searchQuery;
            if (catChanged || queryChanged || shownItem != host.Item || shownPlacing != placing)
            {
                shownCategory = category;
                shownQuery = searchQuery;
                catalog.Bind(host.ItemCount, i => i == host.Item, searchQuery, host.ItemKind, host.ItemName, host.ItemDetail, placing, resetScroll);
                int total = host.ItemCount;
                int shown = catalog.FilteredCount;
                listSection.SetCaption(string.IsNullOrWhiteSpace(searchQuery)
                    ? MfdStrings.Extras.Types(total)
                    : MfdStrings.Ares.MatchCount(shown, total));
            }

            AresKind activeKind = host.SelectedKind;
            count.Refresh();
            altitude.Refresh();
            formation.Refresh();
            spacing.Refresh();
            spawnSkill.Refresh();
            airModeCell.Refresh();
            spawnInvulnCell.Refresh();

            bool isAir = activeKind == AresKind.Air;
            bool isKit = activeKind == AresKind.Kit;
            count.Minus.Interactable = !isKit && host.Count > 1;
            count.Plus.Interactable = !isKit && host.Count < 12;
            altitude.Minus.Interactable = isAir && !host.SpawnParked && host.Altitude > 300f;
            altitude.Plus.Interactable = isAir && !host.SpawnParked && host.Altitude < 12000f;
            spawnSkill.Minus.Interactable = host.SpawnSkill > 0.251f;
            spawnSkill.Plus.Interactable = host.SpawnSkill < 0.999f;
            airModeCell.Interactable = isAir;
            for (int i = 0; i < formation.Options.Length; i++) formation.Options[i].Interactable = !isKit;
            for (int i = 0; i < spacing.Options.Length; i++) spacing.Options[i].Interactable = !isKit;

            bool ready = side.Options[host.Side].Interactable && host.Item >= 0 && host.Item < host.ItemCount;
            int spawned = host.Spawned;
            actions.Controls[0].Interactable = placing || ready;
            actions.Controls[0].Latched = placing;
            actions.Controls[0].Armed = placing;
            actions.Controls[0].Accent = placing ? AvInk.State(AvState.Caution) : (Color?)null;
            actions.Controls[0].Label = placing ? MfdStrings.Extras.StopPlacing : MfdStrings.Extras.PlaceOnMap;
            actions.Controls[1].Interactable = host.CanUndo;
            actions.Controls[2].Interactable = spawned > 0;
            actions.Controls[2].Armed = host.ConfirmingClear;
            actions.Controls[2].Label = host.ConfirmingClear ? MfdStrings.Ares.ConfirmClear : MfdStrings.Extras.ClearAll;

            if (catChanged || queryChanged || shownSpawned != spawned || shownSide != host.Side ||
                shownItem != host.Item || shownReady != ready || shownPlacing != placing || shownFiltered != catalog.FilteredCount)
            {
                shownSpawned = spawned;
                shownSide = host.Side;
                shownItem = host.Item;
                shownReady = ready;
                shownPlacing = placing;
                shownFiltered = catalog.FilteredCount;
                string selection = !ready
                    ? (host.ItemCount == 0 ? MfdStrings.Ares.NoEntries : MfdStrings.Ares.SelectAvailableSide)
                    : catalog.FilteredCount == 0
                        ? MfdStrings.Ares.NoMatchingUnits(searchQuery.Trim())
                        : (spawned > 0 ? MfdStrings.Ares.PlacedCount(spawned) : "");
                tally.Set(selection, ready && catalog.FilteredCount > 0 ? AvState.Inert : AvState.Caution);
            }
        }

        refresh = Refresh;
        Refresh(true);
        flow.Ticker.Add(page, AvTickRate.Slow, () => Refresh(false));
    }

    private void BuildPowers(int page, AvFlow flow, AvConsole console)
    {
        AvSection strikeHead = flow.Section(AvIcon.Bolt, MfdStrings.Extras.Strike, MfdStrings.Extras.ForTheSpawnSide);
        var strikeCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner));
        strikeCard.SetHighlight(Color.clear);
        AvFlow sf = strikeCard.Flow;

        AresMunitionGrid munitionGrid = null;
        Action syncStrike = () =>
        {
            if (munitionGrid == null) return;
            bool armed = host.Armed && host.PickLabel == AresHost.PickStrike;
            munitionGrid.Bind(host.MunitionCount, host.Munition, host.MunitionNameAt, host.MunitionKeyAt, armed);
        };

        munitionGrid = sf.Add(new AresMunitionGrid(sf.Content, 152f, AsHost<int>(idx =>
        {
            host.Munition = idx;
            if (host.Armed && host.PickLabel == AresHost.PickStrike) host.ArmStrike();
            syncStrike();
        })));

        AvSegmented pattern = sf.Add(AvSegmented.Strip(sf.Content, AresHost.Patterns, () => host.Pattern,
            AsHost<int>(v =>
            {
                host.Pattern = v;
                if (host.Armed && host.PickLabel == AresHost.PickStrike) host.ArmStrike();
            })));
        for (int i = 0; i < pattern.Options.Length && i < PatternBrief.Length; i++)
            AvTip.Set(pattern.Options[i].Rect, PatternBrief[i]);

        AvButtons strike = sf.Buttons(Button(MfdStrings.Ares.Strike, Pick(AresHost.PickStrike, host.ArmStrike), AvIcon.Target, AvButtonStyle.Primary));
        strike.MinHeight = 36f;
        PickButton(console, flow, page, strike.Controls[0], AresHost.PickStrike, AvButtonStyle.Primary);

        bool prevArmed = false;
        flow.Ticker.Add(page, AvTickRate.Fast, () =>
        {
            bool armed = host.Armed && host.PickLabel == AresHost.PickStrike;
            if (armed == prevArmed) return;
            prevArmed = armed;
            strikeHead.SetCaption(armed ? MfdStrings.Extras.ArmedEscCancels : MfdStrings.Extras.ForTheSpawnSide);
            Color c = AvInk.State(AvState.Caution);
            strikeCard.SetHighlight(Color.clear, armed ? c : (Color?)null);
            syncStrike();
        });

        flow.Section(AvIcon.Modules, MfdStrings.Ares.Modules, MfdStrings.Extras.AtAClick);
        AvButtonGrid modules = flow.Add(new AvButtonGrid(flow.Content, 2, 34f, AvGridTokens.Gap));
        AvControl modFire = modules.Add(Button(MfdStrings.Ares.IgniteFire, Pick(AresHost.PickFire, host.ArmFire), AvIcon.Flame));
        AvControl modLevel = modules.Add(Button(MfdStrings.Ares.LevelRadius, Pick(AresHost.PickLevel, host.ArmLevel), AvIcon.Building, AvButtonStyle.Danger));
        AvControl modRepair = modules.Add(Button(MfdStrings.Ares.RepairArea, Pick(AresHost.PickRepairArea, host.ArmRepairArea), AvIcon.Wrench));
        AvControl modRearm = modules.Add(Button(MfdStrings.Ares.RearmArea, Pick(AresHost.PickRearmArea, host.ArmRearmArea), AvIcon.Bolt));
        AvControl modDestroy = modules.Add(Button(MfdStrings.Ares.DestroyArea, Pick(AresHost.PickDestroyArea, host.ArmDestroyArea), AvIcon.Skull, AvButtonStyle.Danger));
        AvControl modDelete = modules.Add(Button(MfdStrings.Ares.DeleteArea, Pick(AresHost.PickDeleteArea, host.ArmDeleteArea), AvIcon.Trash, AvButtonStyle.Danger));
        PickButton(console, flow, page, modFire, AresHost.PickFire, AvButtonStyle.Default);
        PickButton(console, flow, page, modLevel, AresHost.PickLevel, AvButtonStyle.Danger);
        PickButton(console, flow, page, modRepair, AresHost.PickRepairArea, AvButtonStyle.Default);
        PickButton(console, flow, page, modRearm, AresHost.PickRearmArea, AvButtonStyle.Default);
        PickButton(console, flow, page, modDestroy, AresHost.PickDestroyArea, AvButtonStyle.Danger);
        PickButton(console, flow, page, modDelete, AresHost.PickDeleteArea, AvButtonStyle.Danger);

        AvSection opsHead = flow.Section(AvIcon.CallDown, MfdStrings.Extras.Ops);
        AvSegmented ops = flow.Add(AvSegmented.Strip(flow.Content, AresHost.OpsNames, () => host.OpsAction,
            AsHost<int>(v =>
            {
                host.OpsAction = v;
                if (host.Armed && host.PickLabel == AresHost.PickCast) host.ArmCast();
            })));
        TipEach(ops, OpsBrief);
        AvButtons cast = flow.Buttons(Button(MfdStrings.Ares.CastOps, Pick(AresHost.PickCast, host.ArmCast), AvIcon.CallDown, AvButtonStyle.Primary));
        cast.MinHeight = 36f;
        PickButton(console, flow, page, cast.Controls[0], AresHost.PickCast, AvButtonStyle.Primary);

        flow.Section(AvIcon.Cloud, MfdStrings.Ares.Environment, MfdStrings.Extras.Host);
        AvStepper hour = null;
        string[] timeLabels = { MfdStrings.Ares.TimeDawn, MfdStrings.Ares.TimeNoon, MfdStrings.Ares.TimeDusk, MfdStrings.Ares.TimeNight };
        AvSegmented timePresets = flow.Add(AvSegmented.Strip(flow.Content, timeLabels,
            () => AresMath.NearestPreset(host.Hour, AresMath.TimePresets),
            AsHost<int>(v => { host.SetHour(AresMath.TimePresets[v]); hour?.Refresh(); })));
        AvTip.Set(timePresets.Rect, MfdStrings.Tips.Hour);

        hour = new AvStepper(flow.Content, MfdStrings.Extras.Hour, () => AresMath.Hour(host.Hour),
            AsHost(() => { host.SetHour(host.Hour - 1f); timePresets.Refresh(); }),
            AsHost(() => { host.SetHour(host.Hour + 1f); timePresets.Refresh(); })) { ValueMax = 66f };
        var speed = new AvStepper(flow.Content, MfdStrings.Extras.SpeedSp,
            () => GameManager.gameState != GameState.SinglePlayer ? MfdStrings.Extras.SoloOnlyLabel :
                AresCheats.BulletTime ? "x0.35" : "x" + AresHost.Speeds[host.SpeedIndex].ToString("0.##"),
            AsHost(() => host.SetSpeed(host.SpeedIndex - 1)), AsHost(() => host.SetSpeed(host.SpeedIndex + 1))) { ValueMax = 66f };
        AvTip.Set(hour.Rect, MfdStrings.Tips.Hour);
        AvTip.Set(speed.Rect, MfdStrings.Tips.GameSpeed);
        flow.Row(hour, speed);

        string[] weatherLabels = { MfdStrings.Ares.WeatherClear, MfdStrings.Ares.WeatherScattered, MfdStrings.Ares.WeatherOvercast, MfdStrings.Ares.WeatherStorm };
        AvSegmented weatherPresets = flow.Add(AvSegmented.Strip(flow.Content, weatherLabels,
            () => AresMath.NearestPreset(host.Weather01, AresMath.WeatherPresets),
            AsHost<int>(v => host.SetWeather(AresMath.WeatherPresets[v]))));
        AvTip.Set(weatherPresets.Rect, MfdStrings.Ares.Weather);

        var wind = new AvStepper(flow.Content, MfdStrings.Ares.Wind, () => Mathf.RoundToInt(host.WindSpeedMps) + " m/s",
            AsHost(() => host.SetWindSpeed(host.WindSpeedMps - 5f)),
            AsHost(() => host.SetWindSpeed(host.WindSpeedMps + 5f))) { ValueMax = 62f };
        var clouds = new AvStepper(flow.Content, MfdStrings.Ares.CloudCeiling, () => Mathf.RoundToInt(host.CloudHeightM) + " m",
            AsHost(() => host.SetCloudHeight(host.CloudHeightM - 400f)),
            AsHost(() => host.SetCloudHeight(host.CloudHeightM + 400f))) { ValueMax = 66f };
        AvTip.Set(wind.Rect, MfdStrings.Overlays.WeatherWindTip);
        AvTip.Set(clouds.Rect, MfdStrings.Overlays.WeatherCategoryTip);
        flow.Row(wind, clouds);

        void Refresh()
        {
            bool solo = GameManager.gameState == GameState.SinglePlayer;
            syncStrike();
            pattern.Refresh();
            timePresets.Refresh();
            hour.Refresh();
            speed.Refresh();
            speed.Minus.Interactable = solo && host.SpeedIndex > 0;
            speed.Plus.Interactable = solo && host.SpeedIndex < AresHost.Speeds.Length - 1;
            weatherPresets.Refresh();
            wind.Refresh();
            clouds.Refresh();
            wind.Minus.Interactable = host.WindSpeedMps > 0.1f;
            wind.Plus.Interactable = host.WindSpeedMps < 34.9f;
            clouds.Minus.Interactable = host.CloudHeightM > 601f;
            clouds.Plus.Interactable = host.CloudHeightM < 6499f;
            ops.Refresh();
            bool available = SupportFrontState.CastHandler != null;
            opsHead.SetCaption(available ? MfdStrings.Extras.ForTheSpawnSide : MfdStrings.Extras.ModuleOffline);
            foreach (AvControl option in ops.Options) option.Interactable = available;
            cast.Controls[0].Interactable = available;
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void BuildCheats(int page, AvFlow flow, AvConsole console)
    {
        flow.Section(AvIcon.Star, MfdStrings.Ares.Presets, MfdStrings.Extras.TestingAids);
        AvButtons presets = flow.Buttons(
            Button(MfdStrings.Ares.PilotPack, () => host.EnablePilotPack(), AvIcon.Shield, AvButtonStyle.Primary),
            Button(MfdStrings.Ares.ClearCheats, () => host.DisableAllCheats(), AvIcon.Eraser, AvButtonStyle.Danger));
        presets.MinHeight = 32f;
        AvTip.Set(presets.Controls[0].Rect, MfdStrings.Ares.PilotAndAircraft);
        AvTip.Set(presets.Controls[1].Rect, MfdStrings.Ares.ClearCheats);

        flow.Section(AvIcon.Pilot, MfdStrings.Ares.PilotAndAircraft, MfdStrings.Extras.YourAircraft);
        AvCellGrid pilot = flow.Grid(2);
        Toggle(flow, pilot, page, MfdStrings.Extras.GodMode, MfdStrings.Ares.RepairInvulnerable, () => AresCheats.God, v => host.SetGodMode(v));
        Toggle(flow, pilot, page, MfdStrings.Extras.InfiniteFuel, MfdStrings.Ares.NoFuelBurn, () => AresCheats.Fuel, v => AresCheats.Fuel = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.InfiniteAmmo, MfdStrings.Ares.RefillHalfSec, () => AresCheats.Ammo, v => AresCheats.Ammo = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.InfiniteFlares, MfdStrings.Ares.IncludesChaff, () => AresCheats.Flares, v => AresCheats.Flares = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.NoBlackout, MfdStrings.Ares.PreventGloc, () => AresCheats.NoBlackout, v => AresCheats.NoBlackout = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.OneHitKills, MfdStrings.Ares.Damage50x, () => AresCheats.OneHit, v => AresCheats.OneHit = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.BoostX2, MfdStrings.Ares.DoubleThrust, () => AresCheats.Boost, v => AresCheats.Boost = v);

        flow.Section(AvIcon.World, MfdStrings.Ares.TheaterAndWorld, MfdStrings.Ares.WorldAndCommand);
        AvCellGrid world = flow.Grid(2);
        Toggle(flow, world, page, MfdStrings.Ares.OpsWithoutFob, MfdStrings.Ares.OpsWithoutFobSub, () => AresCheats.OpsWithoutFob, v => host.SetOpsWithoutFob(v));
        ConfigToggle(flow, world, page, MfdStrings.Extras.BypassReqs, settings.Diagnostics.BypassRequirements,
            MfdStrings.Ares.BypassReqsTip);
        ConfigToggle(flow, world, page, MfdStrings.Extras.NoOpsCooldown, settings.Diagnostics.DisableOpsCooldowns,
            MfdStrings.Ares.NoOpsCooldownTip);
        Toggle(flow, world, page, MfdStrings.Extras.RevealAll, MfdStrings.Ares.ShareWithSide, () => AresCheats.Reveal, v => AresCheats.Reveal = v);
        Toggle(flow, world, page, MfdStrings.Extras.LowGravity, MfdStrings.Ares.LowGravitySub, () => AresCheats.LowGravity, v => host.SetLowGravity(v));
        Toggle(flow, world, page, MfdStrings.Extras.TimeStop, MfdStrings.Ares.FreezeOtherUnits, () => AresCheats.TimeStop, v => host.SetTimeStop(v));
        AvCell bulletTime = Toggle(flow, world, page, MfdStrings.Extras.BulletTime, MfdStrings.Ares.Speed35Pct,
            () => AresCheats.BulletTime, v => { if (GameManager.gameState == GameState.SinglePlayer) host.SetBulletTime(v); });
        Toggle(flow, world, page, MfdStrings.Ares.FriendlyGod, MfdStrings.Ares.FriendlyGodSub, () => AresCheats.FriendlyGod, v => host.SetFriendlyGod(v));
        void RefreshBulletTime()
        {
            bool solo = GameManager.gameState == GameState.SinglePlayer;
            bulletTime.Interactable = solo;
            AvTip.Set(bulletTime.Rect, solo ? MfdStrings.Ares.Speed35Pct : MfdStrings.Extras.SoloOnlyLabel);
        }
        RefreshBulletTime();
        flow.Ticker.Add(page, AvTickRate.Slow, RefreshBulletTime);

        flow.Section(AvIcon.Star, MfdStrings.Ares.UtilityActions, MfdStrings.Extras.TestingAids);
        AvButtonGrid quick = flow.Add(new AvButtonGrid(flow.Content, 2, 34f, AvGridTokens.Gap));
        AvTip.Set(quick.Add(Button(MfdStrings.Ares.RepairAndRearm, () => host.FixMe(), AvIcon.Refresh, AvButtonStyle.Primary)).Rect, MfdStrings.Tips.FixMe);
        AvTip.Set(quick.Add(Button(MfdStrings.Ares.AddCredit1000, () => host.AddCredit(), AvIcon.Coins)).Rect, MfdStrings.Tips.Credit);
        AvTip.Set(quick.Add(Button(MfdStrings.Ares.AddCredit10k, () => host.AddCreditAmount(10000f), AvIcon.Coins)).Rect, MfdStrings.Tips.Credit);
        AvControl teleport = quick.Add(Button(MfdStrings.Ares.TeleportMe, Pick(AresHost.PickTeleport, host.ArmTeleportMe), AvIcon.ArrowUpRight));
        PickButton(console, flow, page, teleport, AresHost.PickTeleport, AvButtonStyle.Default);
        AvTip.Set(quick.Add(Button(MfdStrings.Ares.ClearMissiles, () => host.ClearHostileMissiles(), AvIcon.Missile)).Rect, MfdStrings.Ares.ClearMissiles);
        AvTip.Set(quick.Add(Button(MfdStrings.Ares.HealFriendly, () => host.HealAllFriendly(), AvIcon.Heart)).Rect, MfdStrings.Ares.HealFriendly);
        AvTip.Set(quick.Add(Button(MfdStrings.Ares.BecomeGigachad, () => host.PlayAsGigachad(), AvIcon.Plane), span: 2).Rect, MfdStrings.Tips.Gigachad);

        BuildHuntingWing(page, flow);
        BuildSa74Section(page, flow, console);
    }

    private void BuildHuntingWing(int page, AvFlow flow)
    {
        flow.Section(AvIcon.Skull, MfdStrings.Extras.HuntingWing, MfdStrings.Extras.HostOnly);
        if (!settings.TryGet("Debug", "HuntingWingTier", out ConfigEntry<int> tier) || tier == null)
        {
            AvNote off = flow.Add(new AvNote(flow.Content));
            off.Set(MfdStrings.Extras.EnableWingSquadAndRestartToInstall, AvState.Caution);
            return;
        }
        var tierRow = new AvRow(flow.Content);
        AvControl minus = tierRow.AddTrailing(Button("", () => tier.Value = Mathf.Max(1, tier.Value - 1), AvIcon.Minus, AvButtonStyle.Default));
        AvControl plus = tierRow.AddTrailing(Button("", () => tier.Value = Mathf.Min(5, tier.Value + 1), AvIcon.Plus, AvButtonStyle.Default));
        AvTip.Set(minus.Rect, MfdStrings.Tips.WingLower);
        AvTip.Set(plus.Rect, MfdStrings.Tips.WingRaise);
        flow.Add(tierRow);
        var result = new AvNote(flow.Content, "");
        AvButtons actions = flow.Buttons(
            Button(MfdStrings.Extras.SpawnWing, () => result.Set(WingRosterState.SpawnDebugWing?.Invoke(tier.Value) ?? "", AvState.Info), AvIcon.Skull),
            Button(MfdStrings.Extras.ClearMine, () => result.Set(WingRosterState.ClearDebugWings?.Invoke() ?? "", AvState.Info), AvIcon.Trash, AvButtonStyle.Danger));
        AvTip.Set(actions.Controls[0].Rect, MfdStrings.Tips.WingSpawn);
        AvTip.Set(actions.Controls[1].Rect, MfdStrings.Tips.WingClear);
        flow.Add(result);
        void Refresh()
        {
            tierRow.Set(MfdStrings.Extras.Tier, tier.Value <= 2 ? MfdStrings.Extras.TwoAircraft : tier.Value <= 4 ? MfdStrings.Extras.ThreeAircraft : MfdStrings.Extras.FourAircraft, tier.Value + "/5", AvState.Info);
            minus.Interactable = tier.Value > 1;
            plus.Interactable = tier.Value < 5;
            bool installed = WingRosterState.SpawnDebugWing != null;
            actions.Controls[0].Interactable = installed;
            actions.Controls[1].Interactable = WingRosterState.ClearDebugWings != null;
            if (!installed) result.Set(MfdStrings.Extras.EnableWingSquadAndRestartToInstallLabel, AvState.Caution);
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void BuildSa74Section(int page, AvFlow flow, AvConsole console)
    {
        flow.Section(AvIcon.Rocket, MfdStrings.Extras.Sa74nFlashbackIcbm, MfdStrings.Extras.HostOnly);
        AvSegmented mode = flow.Add(AvSegmented.Strip(flow.Content, AresHost.Sa74ModeNames, () => host.Sa74ModeIndex, AsHost<int>(v => host.Sa74ModeIndex = v)));
        AvSegmented burst = flow.Add(AvSegmented.Strip(flow.Content, AresHost.Sa74BurstNames, () => host.Sa74BurstIndex, AsHost<int>(v => host.Sa74BurstIndex = v)));
        AvSegmented yield = flow.Add(AvSegmented.Strip(flow.Content, AresHost.Sa74YieldNames, () => host.Sa74YieldIndex, AsHost<int>(v => host.Sa74YieldIndex = v)));
        AvButtons actions = flow.Buttons(
            Button(MfdStrings.Extras.LaunchIcbm, Pick(AresHost.PickSa74, host.ArmSa74Launch), AvIcon.Target, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.Abort, () => host.AbortSa74(), AvIcon.X, AvButtonStyle.Danger),
            Button(MfdStrings.Extras.ClearFallout, () => host.ClearSa74(), AvIcon.Trash, AvButtonStyle.Quiet));
        PickButton(console, flow, page, actions.Controls[0], AresHost.PickSa74, AvButtonStyle.Primary);
        TipEach(mode, Sa74ModeBrief);
        TipEach(burst, Sa74BurstBrief);
        AvTip.Set(yield.Rect, MfdStrings.Tips.Sa74Yield);
        AvTip.Set(actions.Controls[1].Rect, MfdStrings.Tips.Sa74Abort);
        AvTip.Set(actions.Controls[2].Rect, MfdStrings.Tips.Sa74Clear);
        AvNote status = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { MinHeight = 14f });

        void Refresh()
        {
            mode.Refresh();
            burst.Refresh();
            yield.Refresh();
            bool available = Sa74ControlState.Available;
            actions.Controls[0].Interactable = available;
            actions.Controls[1].Interactable = available && Sa74ControlState.ActiveLaunchCount > 0;
            actions.Controls[2].Interactable = available && (Sa74ControlState.SiteCount > 0 || Sa74ControlState.ActiveLaunchCount > 0);
            status.Set(available ? Sa74ControlState.StatusSummary : MfdStrings.Extras.EnableVanguardToArmSa74nFlashback,
                available ? (Sa74ControlState.ActiveLaunchCount > 0 ? AvState.Caution : AvState.Info) : AvState.Inert);
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private AvCell Toggle(AvFlow flow, AvCellGrid grid, int page, string title, string help, Func<bool> get, Action<bool> set)
    {
        AvCell cell = grid.Toggle(title, "", get, AsHost(set));
        AvTip.Set(cell.Rect, help);
        flow.Ticker.Add(page, AvTickRate.Slow, cell.Refresh);
        return cell;
    }

    private void ConfigToggle(AvFlow flow, AvCellGrid grid, int page, string title, ConfigEntry<bool> entry, string help = null)
    {
        Toggle(flow, grid, page, title, help ?? entry.Description.Description, () => entry.Value, v => entry.Value = v);
    }

    private static AvIcon KindIcon(AresKind kind) => kind switch
    {
        AresKind.Air => AvIcon.Plane,
        AresKind.Ground => AvIcon.Tank,
        AresKind.Naval => AvIcon.Ship,
        AresKind.Structure => AvIcon.Building,
        _ => AvIcon.Stack2,
    };

    internal sealed class AresSearchBar : AvPart
    {
        private const float BarH = 32f, ClearW = 32f, Gap = 4f;
        private readonly AvField field;
        private readonly AvControl clearBtn;

        public AresSearchBar(RectTransform parent, string placeholder, Action<string> onChanged)
        {
            Rect = AvLay.Child(parent, "SearchBar");
            field = new AvField(Rect, placeholder, 48, null);
            clearBtn = AvControl.Make(Rect, new AvControl.Spec("", () =>
            {
                field.Text = "";
                AvInput.Deselect();
            }, AvButtonStyle.Quiet, AvIcon.X));
            clearBtn.Interactable = false;
            AvTip.Set(clearBtn.Rect, MfdStrings.Ares.ClearSearchTip);

            TMP_InputField input = field.Rect.GetComponent<TMP_InputField>();
            if (input != null)
            {
                AvInput.StripNavigation(input);
                input.richText = false;
                input.restoreOriginalTextOnEscape = true;
                input.onValueChanged.AddListener(val =>
                {
                    string next = val ?? "";
                    clearBtn.Interactable = next.Length > 0;
                    onChanged?.Invoke(next);
                });
                input.onEndEdit.AddListener(_ => MapTool.TypingUntilFrame = Time.frameCount + 1);
                input.onDeselect.AddListener(_ => MapTool.TypingUntilFrame = Time.frameCount + 1);
            }
            Restyle();
        }

        public override float Measure(float width) => BarH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            field.Place(new AvSlot(0f, 0f, Mathf.Max(1f, s.W - ClearW - Gap), s.H));
            AvLay.Place(clearBtn.Rect, s.W - ClearW, 0f, ClearW, s.H);
        }

        public override void Restyle()
        {
            field.Restyle();
            clearBtn.Restyle();
        }
    }

    private sealed class AresWheelPager : MonoBehaviour, IScrollHandler
    {
        public Func<bool> CanPage;
        public Action<int> Step;

        public void OnScroll(PointerEventData eventData)
        {
            if (eventData == null) return;
            if (CanPage != null && CanPage())
            {
                float dy = eventData.scrollDelta.y;
                if (Mathf.Abs(dy) >= 0.01f)
                {
                    Step?.Invoke(dy < 0f ? 1 : -1);
                    return;
                }
            }
            Transform parent = transform.parent;
            if (parent != null)
                ExecuteEvents.ExecuteHierarchy(parent.gameObject, eventData, ExecuteEvents.scrollHandler);
        }
    }

    internal sealed class AresScrollCatalog : AvPart
    {
        private const float RowH = 28f, PagerH = 28f, PagerGap = 4f, PagerBtnW = 68f;
        private readonly AvFrame box;
        private readonly TMP_Text emptyText, pageLabel;
        private readonly AvControl prevBtn, nextBtn;
        private readonly CatalogRow[] rows;
        private readonly List<int> filtered = new List<int>(64);
        private Func<int, bool> lastSelectedFn;
        private Func<int, AresKind> lastKindFn;
        private Func<int, string> lastNameFn, lastDetailFn;
        private int pageIndex;
        private bool lastPlacing;
        private float lastWidth = -1f;

        public int FilteredCount => filtered.Count;

        private int PageSize => rows.Length;

        public AresScrollCatalog(RectTransform parent, int pageSize, Action<int> onPick, Action<int> onRightPick = null)
        {
            Rect = AvLay.Child(parent, "ScrollCatalog");
            box = AvFrame.Add(Rect, "Box", default);
            box.Radius = 0f;
            box.Bracket = 0f;
            box.Stroke = 1f;
            box.Recessed = true;

            rows = new CatalogRow[pageSize];
            for (int i = 0; i < pageSize; i++)
                rows[i] = new CatalogRow(Rect, onPick, onRightPick);

            AresWheelPager wheel = Rect.gameObject.AddComponent<AresWheelPager>();
            wheel.CanPage = () => filtered.Count > PageSize;
            wheel.Step = delta => SetPage(pageIndex + delta);

            emptyText = AvText.Make(Rect, "Empty", AvTextRole.ProseSmall, "", TextAlignmentOptions.Center, true);
            emptyText.raycastTarget = false;
            emptyText.enabled = false;

            prevBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Ares.Prev, () => SetPage(pageIndex - 1), AvButtonStyle.Default, AvIcon.ChevronLeft));
            prevBtn.SingleLine();
            nextBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Ares.Next, () => SetPage(pageIndex + 1), AvButtonStyle.Default, AvIcon.ChevronRight, iconRight: true));
            nextBtn.SingleLine();
            AvTip.Set(prevBtn.Rect, MfdStrings.Tips.PrevPage);
            AvTip.Set(nextBtn.Rect, MfdStrings.Tips.NextPage);
            pageLabel = AvText.Make(Rect, "PageLabel", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            pageLabel.raycastTarget = false;
            AvText.Fit(pageLabel, false);

            Restyle();
        }

        private int PageCount => filtered.Count <= 0 ? 1 : (filtered.Count + PageSize - 1) / PageSize;

        private int VisibleRows
        {
            get
            {
                if (filtered.Count == 0) return 0;
                int start = pageIndex * PageSize;
                return Mathf.Clamp(filtered.Count - start, 0, PageSize);
            }
        }

        private void SetPage(int next)
        {
            int clamped = Mathf.Clamp(next, 0, PageCount - 1);
            if (clamped == pageIndex) return;
            pageIndex = clamped;
            RenderPage();
            if (lastWidth > 0f) LayoutContent(lastWidth);
            Changed();
        }

        public void Bind(int totalCount, Func<int, bool> selectedFn, string query, Func<int, AresKind> kindFn,
            Func<int, string> nameFn, Func<int, string> detailFn, bool placing, bool resetScroll)
        {
            lastKindFn = kindFn;
            lastNameFn = nameFn;
            lastDetailFn = detailFn;
            lastSelectedFn = selectedFn;
            lastPlacing = placing;

            filtered.Clear();
            string[] tokens = SplitTokens(query);
            for (int i = 0; i < totalCount; i++)
            {
                if (tokens.Length == 0 || MatchesAll(nameFn(i), detailFn(i), tokens))
                    filtered.Add(i);
            }

            if (resetScroll) pageIndex = 0;
            else pageIndex = Mathf.Clamp(pageIndex, 0, PageCount - 1);

            bool empty = filtered.Count == 0;
            emptyText.enabled = empty;
            if (empty)
                AvText.Set(emptyText, string.IsNullOrWhiteSpace(query)
                    ? MfdStrings.Ares.NoEntriesDot
                    : MfdStrings.Ares.NoUnitsMatch(query.Trim()));

            RenderPage();
            if (lastWidth > 0f) LayoutContent(lastWidth);
            Changed();
        }

        private void RenderPage()
        {
            int start = pageIndex * PageSize;
            int visible = VisibleRows;
            for (int i = 0; i < PageSize; i++)
            {
                bool active = i < visible;
                AvBind.Active(rows[i].Rect, active);
                if (!active) continue;
                int itemIdx = filtered[start + i];
                AresKind kind = lastKindFn != null ? lastKindFn(itemIdx) : AresKind.Ground;
                string name = lastNameFn != null ? lastNameFn(itemIdx) : "";
                string detail = lastDetailFn != null ? lastDetailFn(itemIdx) : "";
                bool isSel = lastSelectedFn(itemIdx);
                rows[i].Bind(itemIdx, KindIcon(kind), name, detail, kind == AresKind.Kit ? detail : MfdStrings.Ares.HelpSpawn, isSel, isSel && lastPlacing, i < visible - 1);
            }

            bool showPager = filtered.Count > PageSize;
            AvBind.Active(prevBtn.Rect, showPager);
            AvBind.Active(nextBtn.Rect, showPager);
            pageLabel.enabled = showPager;
            if (showPager)
            {
                prevBtn.Interactable = pageIndex > 0;
                nextBtn.Interactable = pageIndex < PageCount - 1;
                int end = Mathf.Min(filtered.Count, start + visible);
                AvText.Set(pageLabel, (start + 1) + "–" + end + " of " + filtered.Count + "  (" + (pageIndex + 1) + "/" + PageCount + ")");
            }
        }

        private static string[] SplitTokens(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return Array.Empty<string>();
            return query.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        private static bool MatchesAll(string name, string detail, string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i];
                bool inName = !string.IsNullOrEmpty(name) && name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0;
                bool inDetail = !string.IsNullOrEmpty(detail) && detail.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!inName && !inDetail) return false;
            }
            return true;
        }

        private float RowsHeight() => filtered.Count == 0 ? 56f : VisibleRows * RowH + 2f;

        private void LayoutContent(float width)
        {
            float boxH = RowsHeight();
            AvLay.Place(box.rectTransform, 0f, 0f, width, boxH);
            float rowW = Mathf.Max(1f, width - 2f);
            int visible = VisibleRows;
            for (int i = 0; i < visible; i++)
                rows[i].Place(new AvSlot(1f, 1f + i * RowH, rowW, RowH));
            AvLay.Place(emptyText.rectTransform, 16f, 8f, Mathf.Max(1f, width - 32f), Mathf.Max(1f, boxH - 16f));

            if (filtered.Count > PageSize)
            {
                float py = boxH + PagerGap;
                AvLay.Place(prevBtn.Rect, 0f, py, PagerBtnW, PagerH);
                AvLay.Place(nextBtn.Rect, Mathf.Max(0f, width - PagerBtnW), py, PagerBtnW, PagerH);
                AvLay.Place(pageLabel.rectTransform, PagerBtnW + 4f, py, Mathf.Max(1f, width - 2f * PagerBtnW - 8f), PagerH);
            }
        }

        public override float Measure(float width) =>
            RowsHeight() + (filtered.Count > PageSize ? PagerGap + PagerH : 0f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastWidth = s.W;
            LayoutContent(s.W);
        }

        public override void Restyle()
        {
            box.Paint(Color.clear, Color.clear);
            AvBind.Color(emptyText, AvInk.Dim);
            AvBind.Color(pageLabel, AvInk.Dim);
            prevBtn.Restyle();
            nextBtn.Restyle();
            for (int i = 0; i < rows.Length; i++)
                rows[i].Restyle();
        }

        private sealed class CatalogRow : AvPart
        {
            private const float Pad = 8f, IconSize = 14f, TagW = 104f;
            private readonly AvFrame back;
            private readonly Image divider;
            private readonly TMP_Text unitIcon, nameText, tagText, checkIcon;
            private int itemIndex = -1;
            private bool selected, armedPlacing, hover, hasDivider = true;
            private int styledGen = -1;
            private bool styledSelected, styledArmed, styledHover;

            public CatalogRow(RectTransform parent, Action<int> onPick, Action<int> onRightPick)
            {
                Rect = AvLay.Child(parent, "UnitRow");
                back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
                back.Radius = 0f;
                AvLay.Fill(back.rectTransform);

                unitIcon = AvIcons.Make(Rect, AvIcon.Plane, IconSize, Color.white);
                nameText = AvText.Make(Rect, "Name", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(nameText, false);
                tagText = AvText.Make(Rect, "Tag", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(tagText, false);
                checkIcon = AvIcons.Make(Rect, AvIcon.Check, IconSize, Color.white);
                divider = AvLay.Solid(Rect, "Divider", Color.clear);

                AvHit hit = AvHit.On(back);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = e =>
                {
                    if (itemIndex < 0) return;
                    if (e.button == PointerEventData.InputButton.Left) onPick?.Invoke(itemIndex);
                    else if (e.button == PointerEventData.InputButton.Right && onRightPick != null) onRightPick(itemIndex);
                };
                Restyle();
            }

            public void Bind(int index, AvIcon icon, string name, string detail, string help, bool isSelected, bool isArmedPlacing, bool showDivider)
            {
                itemIndex = index;
                AvIcons.Set(unitIcon, icon, IconSize);
                AvBind.Text(nameText, name);
                string tag = isArmedPlacing ? MfdStrings.Ares.Armed : (detail == name ? "" : detail);
                AvBind.Text(tagText, tag);
                AvTip.Set(Rect, help);
                selected = isSelected;
                armedPlacing = isArmedPlacing;
                hasDivider = showDivider;
                if (isSelected)
                    AvIcons.Set(checkIcon, isArmedPlacing ? AvIcon.MapPin : AvIcon.Check, IconSize);
                checkIcon.enabled = isSelected;
                divider.enabled = showDivider;
                Restyle();
            }

            public override float Measure(float width) => RowH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float y = (s.H - IconSize) * .5f;
                float nameX = Pad + IconSize + 7f;
                float checkX = s.W - Pad - IconSize;
                float tagW = Mathf.Min(TagW, Mathf.Max(40f, s.W * 0.28f));
                float tagX = checkX - tagW - 6f;
                float nameW = Mathf.Max(1f, tagX - nameX - 6f);
                AvBind.Place(unitIcon.rectTransform, Pad, y, IconSize, IconSize);
                AvBind.Place(nameText.rectTransform, nameX, 0f, nameW, s.H);
                AvBind.Place(tagText.rectTransform, tagX, 0f, tagW, s.H);
                AvBind.Place(checkIcon.rectTransform, checkX, y, IconSize, IconSize);
                AvBind.Place(divider.rectTransform, nameX, s.H - 1f, Mathf.Max(1f, s.W - nameX - Pad), 1f);
            }

            public override void Restyle()
            {
                int gen = AvStyleHost.FuiGeneration;
                if (gen == styledGen && selected == styledSelected && armedPlacing == styledArmed && hover == styledHover)
                {
                    divider.enabled = hasDivider;
                    return;
                }
                styledGen = gen;
                styledSelected = selected;
                styledArmed = armedPlacing;
                styledHover = hover;

                Color accent = armedPlacing ? AvInk.State(AvState.Caution) : AvInk.Select;
                AvRowChrome.Flat(back, selected, hover);
                checkIcon.color = accent;
                unitIcon.color = selected ? accent : AvInk.Dim;
                nameText.color = AvInk.Ink;
                tagText.color = armedPlacing ? accent : AvInk.Muted;
                divider.color = AvInk.Hairline.WithAlpha(.45f);
                divider.enabled = hasDivider;
            }
        }
    }

    private sealed class AresMunitionGrid : AvPart
    {
        private const int PageSize = 12;
        private const float Pad = 4f, Gap = 4f, TileH = 34f, PagerH = 26f, PagerGap = 4f, PagerBtnW = 68f;
        private readonly AvFrame box;
        private readonly TMP_Text pageLabel;
        private readonly AvControl prevBtn, nextBtn;
        private readonly MunitionTile[] tiles = new MunitionTile[PageSize];
        private Func<int, string> lastNameFn, lastKeyFn;
        private int totalCount, lastSelected = -1, pageIndex;
        private bool lastArmed, boundOnce;
        private float lastWidth = -1f;

        public AresMunitionGrid(RectTransform parent, float height, Action<int> onPick)
        {
            Rect = AvLay.Child(parent, "MunitionGrid");
            box = AvFrame.Add(Rect, "Box", default);
            box.Radius = 0f;
            box.Bracket = 0f;
            box.Stroke = 0f;
            box.Recessed = true;

            for (int i = 0; i < PageSize; i++)
                tiles[i] = new MunitionTile(Rect, onPick);

            AresWheelPager wheel = Rect.gameObject.AddComponent<AresWheelPager>();
            wheel.CanPage = () => totalCount > PageSize;
            wheel.Step = delta => SetPage(pageIndex + delta);

            prevBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Ares.Prev, () => SetPage(pageIndex - 1), AvButtonStyle.Default, AvIcon.ChevronLeft));
            prevBtn.SingleLine();
            nextBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Ares.Next, () => SetPage(pageIndex + 1), AvButtonStyle.Default, AvIcon.ChevronRight, iconRight: true));
            nextBtn.SingleLine();
            AvTip.Set(prevBtn.Rect, MfdStrings.Tips.PrevPage);
            AvTip.Set(nextBtn.Rect, MfdStrings.Tips.NextPage);
            pageLabel = AvText.Make(Rect, "PageLabel", AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            pageLabel.raycastTarget = false;
            AvText.Fit(pageLabel, false);

            Restyle();
        }

        private int PageCount => totalCount <= 0 ? 1 : (totalCount + PageSize - 1) / PageSize;

        private int VisibleCount => totalCount <= 0 ? 0 : Mathf.Clamp(totalCount - pageIndex * PageSize, 0, PageSize);

        private void SetPage(int next)
        {
            int clamped = Mathf.Clamp(next, 0, PageCount - 1);
            if (clamped == pageIndex) return;
            pageIndex = clamped;
            RenderPage();
            if (lastWidth > 0f) LayoutTiles(lastWidth);
            Changed();
        }

        public void Bind(int count, int selected, Func<int, string> nameFn, Func<int, string> keyFn, bool strikeArmed)
        {
            if (boundOnce && totalCount == count && lastSelected == selected && lastArmed == strikeArmed) return;
            boundOnce = true;
            int prevVisible = VisibleCount;
            bool prevPager = totalCount > PageSize;
            totalCount = count;
            lastSelected = selected;
            lastNameFn = nameFn;
            lastKeyFn = keyFn;
            lastArmed = strikeArmed;
            pageIndex = Mathf.Clamp(pageIndex, 0, PageCount - 1);
            RenderPage();
            if (lastWidth > 0f) LayoutTiles(lastWidth);
            if (prevVisible != VisibleCount || prevPager != (totalCount > PageSize)) Changed();
        }

        private void RenderPage()
        {
            int start = pageIndex * PageSize;
            int visible = VisibleCount;
            for (int i = 0; i < PageSize; i++)
            {
                bool active = i < visible;
                AvBind.Active(tiles[i].Rect, active);
                if (!active) continue;
                int itemIdx = start + i;
                string name = lastNameFn != null ? lastNameFn(itemIdx) : "";
                string key = lastKeyFn != null ? lastKeyFn(itemIdx) : "";
                AvIcon icon = IconForMunition(name, key);
                tiles[i].Bind(itemIdx, icon, name, key, itemIdx == lastSelected, itemIdx == lastSelected && lastArmed);
            }

            bool showPager = totalCount > PageSize;
            AvBind.Active(prevBtn.Rect, showPager);
            AvBind.Active(nextBtn.Rect, showPager);
            pageLabel.enabled = showPager;
            if (showPager)
            {
                prevBtn.Interactable = pageIndex > 0;
                nextBtn.Interactable = pageIndex < PageCount - 1;
                int end = Mathf.Min(totalCount, start + visible);
                AvText.Set(pageLabel, (start + 1) + "–" + end + " of " + totalCount + "  (" + (pageIndex + 1) + "/" + PageCount + ")");
            }
        }

        private static AvIcon IconForMunition(string name, string key)
        {
            _ = name;
            return key == "VG_Sa74N" ? AvIcon.Bolt : AvIcon.None;
        }

        private float BoxHeight()
        {
            int rows = (VisibleCount + 1) / 2;
            return rows > 0 ? 2f * Pad + rows * TileH + (rows - 1) * Gap : 0f;
        }

        private void LayoutTiles(float width)
        {
            float boxH = BoxHeight();
            AvLay.Place(box.rectTransform, 0f, 0f, width, boxH);
            float innerW = Mathf.Max(1f, width - 2f * Pad);
            float colW = AvFlowMath.ColumnWidth(innerW, 2, Gap);
            int visible = VisibleCount;
            for (int i = 0; i < visible; i++)
            {
                int col = i % 2;
                int row = i / 2;
                float x = Pad + col * (colW + Gap);
                float y = Pad + row * (TileH + Gap);
                tiles[i].Place(new AvSlot(x, y, colW, TileH));
            }
            if (totalCount > PageSize)
            {
                float py = boxH + PagerGap;
                AvLay.Place(prevBtn.Rect, 0f, py, PagerBtnW, PagerH);
                AvLay.Place(nextBtn.Rect, Mathf.Max(0f, width - PagerBtnW), py, PagerBtnW, PagerH);
                AvLay.Place(pageLabel.rectTransform, PagerBtnW + 4f, py, Mathf.Max(1f, width - 2f * PagerBtnW - 8f), PagerH);
            }
        }

        public override float Measure(float width) =>
            BoxHeight() + (totalCount > PageSize ? PagerGap + PagerH : 0f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastWidth = s.W;
            LayoutTiles(s.W);
        }

        public override void Restyle()
        {
            box.Paint(Color.clear, Color.clear);
            AvBind.Color(pageLabel, AvInk.Dim);
            prevBtn.Restyle();
            nextBtn.Restyle();
            for (int i = 0; i < tiles.Length; i++)
                tiles[i].Restyle();
        }

        private sealed class MunitionTile : AvPart
        {
            private const float PadX = 8f, IconSize = 14f;
            private readonly AvFrame frame;
            private readonly TMP_Text icon, label;
            private int index = -1;
            private bool selected, armed, hover, hasIcon, placed;
            private AvIcon boundIcon = (AvIcon)(-1);
            private string boundKey;
            private AvSlot lastSlot;
            private int styledGen = -1;
            private bool styledSelected, styledArmed, styledHover, styledHasIcon;

            public MunitionTile(RectTransform parent, Action<int> onPick)
            {
                Rect = AvLay.Child(parent, "MunitionTile");
                frame = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
                frame.Radius = 0f;
                AvLay.Fill(frame.rectTransform);

                icon = AvIcons.Make(Rect, AvIcon.Bolt, IconSize, Color.white);
                AvBind.Active(icon, false);
                label = AvText.Make(Rect, "Label", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft, true);
                AvText.Fit(label, true);
                label.raycastTarget = false;
                icon.raycastTarget = false;

                AvHit hit = AvHit.On(frame);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && index >= 0) onPick?.Invoke(index); };
                Restyle();
            }

            public void Bind(int idx, AvIcon glyph, string name, string key, bool isSelected, bool isArmed)
            {
                index = idx;
                bool wantIcon = glyph != AvIcon.None;
                bool iconVisChanged = wantIcon != hasIcon;
                hasIcon = wantIcon;
                AvBind.Active(icon, wantIcon);
                if (wantIcon && boundIcon != glyph)
                {
                    boundIcon = glyph;
                    AvIcons.Set(icon, glyph, IconSize);
                }
                AvBind.Text(label, name);
                if (boundKey != key)
                {
                    boundKey = key;
                    AvTip.Set(Rect, name + "\n" + MfdStrings.Ares.HelpPowers);
                }
                selected = isSelected;
                armed = isArmed;
                if (iconVisChanged && placed) Place(lastSlot);
                Restyle();
            }

            public override float Measure(float width) => TileH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                lastSlot = s;
                placed = true;
                if (hasIcon) AvBind.Place(icon.rectTransform, PadX, (s.H - IconSize) * .5f, IconSize, IconSize);
                float tx = hasIcon ? PadX + IconSize + 6f : PadX;
                AvBind.Place(label.rectTransform, tx, 2f, Mathf.Max(1f, s.W - tx - 6f), Mathf.Max(1f, s.H - 4f));
            }

            public override void Restyle()
            {
                int gen = AvStyleHost.FuiGeneration;
                if (gen == styledGen && selected == styledSelected && armed == styledArmed && hover == styledHover && hasIcon == styledHasIcon) return;
                styledGen = gen;
                styledSelected = selected;
                styledArmed = armed;
                styledHover = hover;
                styledHasIcon = hasIcon;

                Color accent = armed ? AvInk.State(AvState.Caution) : AvInk.Select;
                AvRowChrome.Flat(frame, selected, hover);
                if (hasIcon) AvBind.Color(icon, selected ? accent : AvInk.Dim);
                AvBind.Color(label, selected ? AvInk.Ink : AvInk.Dim);
            }
        }
    }
}
