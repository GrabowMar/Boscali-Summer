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

internal sealed partial class AresTabs : IMiscTab
{
    private const int Spawn = 0, Powers = 1, Cheats = 2;

    private static readonly string[] Labels = { "Spawn", "Powers", "Cheats" };
    private static readonly string[] Titles = { "ARES / Spawn", "ARES / Powers", "ARES / Cheats" };
    private static readonly AvIcon[] Icons = { AvIcon.MapPin, AvIcon.Bolt, AvIcon.Star };
    private static readonly string[] Helps =
    {
        "Select a unit and choose Place on map. Right-drag to set its heading.",
        "Pick a map tool, then right-click the map. Esc cancels.",
        "Pilot cheats apply to your aircraft. World changes can affect other players."
    };

    private readonly AresHost host;
    private readonly SettingsRegistry settings;
    private readonly ConditionalWeakTable<AvConsole, PickGroup> pickGroups = new ConditionalWeakTable<AvConsole, PickGroup>();

    private sealed class PickGroup
    {
        public readonly List<(int Page, AvControl Control, string Pick, string Idle)> Entries = new List<(int, AvControl, string, string)>(5);
        public bool Registered;
        private bool initialized;
        private bool wasArmed;
        private string wasPick;
        private int lastPage = -1;

        public void Tick(AresHost host, AvConsole console)
        {
            int page = console.CurrentPage;
            bool armed = host.Armed;
            string pick = armed ? host.PickLabel : null;
            if (initialized && page == lastPage && armed == wasArmed && pick == wasPick) return;
            initialized = true;
            lastPage = page;
            wasArmed = armed;
            wasPick = pick;
            for (int i = 0; i < Entries.Count; i++)
            {
                var entry = Entries[i];
                if (entry.Page != page) continue;
                bool on = armed && pick == entry.Pick;
                entry.Control.Armed = on;
                entry.Control.Label = on ? "Right-click map" : entry.Idle;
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

    private void PickButton(AvConsole console, AvFlow flow, int page, AvControl control, string pick)
    {
        AvTip.Set(control.Rect, Helps[1]);
        PickGroup group = pickGroups.GetOrCreateValue(console);
        group.Entries.Add((page, control, pick, control.Label));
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
        Action refresh = null;
        AvSegmented side = flow.Add(new AvSegmented(flow.Content, MfdStrings.Extras.Side, AresHost.SideLabels, () => host.Side,
            AsHost<int>(v => { if (v != host.Side) host.CancelPick(); host.Side = v; })));
        AvSegmented kind = flow.Add(new AvSegmented(flow.Content, MfdStrings.Extras.Kind, new[] { MfdStrings.Extras.Air, MfdStrings.Extras.Ground, MfdStrings.Extras.Naval, MfdStrings.Extras.Struct, MfdStrings.Extras.Kits },
            () => (int)host.Kind, AsHost<int>(v =>
            {
                if (host.Kind == (AresKind)v) return;
                if (host.Placing) host.CancelPick();
                host.Kind = (AresKind)v;
                host.Item = 0;
                refresh?.Invoke();
            })));

        AvSection listSection = flow.Section(AvIcon.ListDetails, "Catalog");
        AvTip.Set(side.Rect, "Choose a side for new units.");
        AvTip.Set(kind.Rect, "Filter the catalog by category.");
        var list = flow.Add(new AresRadioList(flow.Content, flow.Ticker, 5, AsHost<int>(i =>
        {
            if (i != host.Item && host.Placing) host.CancelPick();
            host.Item = i;
            refresh?.Invoke();
        })));

        var count = new AvStepper(flow.Content, MfdStrings.Extras.Count, () => host.Kind == AresKind.Kit ? "1 kit" : host.Count.ToString(),
            AsHost(() => host.Count--), AsHost(() => host.Count++));
        var altitude = new AvStepper(flow.Content, MfdStrings.Extras.AltAir, () => host.Kind == AresKind.Air ? Mathf.RoundToInt(host.Altitude) + " m" : "—",
            AsHost(() => host.Altitude -= host.Altitude > 3000f ? 1000f : 300f), AsHost(() => host.Altitude += host.Altitude >= 3000f ? 1000f : 300f));
        flow.Row(count, altitude);
        AvTip.Set(count.Rect, "Number of units per placement. Kits are placed as a group.");
        AvTip.Set(altitude.Rect, "Starting altitude for aircraft.");

        AvButtons actions = flow.Buttons(
            Button(MfdStrings.Extras.PlaceOnMap, () => host.TogglePlace(), AvIcon.MapPin, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.Undo, () => host.Undo(), AvIcon.ArrowBackUp, AvButtonStyle.Default),
            Button(MfdStrings.Extras.ClearAll, () => host.RequestClear(), AvIcon.Trash, AvButtonStyle.Danger));
        AvTip.Set(actions.Controls[0].Rect, Helps[0]);
        AvTip.Set(actions.Controls[1].Rect, "Undo the last placement.");
        AvTip.Set(actions.Controls[2].Rect, "Remove all units placed by ARES.");
        AvNote tally = flow.Add(new AvNote(flow.Content) { CollapseEmpty = true });

        int shownKind = -1, shownSpawned = -1, shownSide = -1, shownItem = -1;
        bool shownReady = false;
        void Refresh()
        {
            if (host == null || !host.CanUse) return;
            side.Refresh();
            kind.Refresh();
            bool kindChanged = shownKind != (int)host.Kind;
            if (kindChanged)
            {
                shownKind = (int)host.Kind;
                listSection.SetCaption(MfdStrings.Extras.Types(host.ItemCount));
                list.SetItems(host.ItemCount, host.Item, KindIcon(host.Kind), host.ItemName, host.ItemDetail);
            }
            else if (shownItem != host.Item)
            {
                list.SetSelected(host.Item);
            }
            for (int i = 0; i < AresHost.SideLabels.Length; i++) side.Options[i].Interactable = AresHost.SideHq(i) != null;
            count.Refresh();
            altitude.Refresh();
            count.Minus.Interactable = host.Kind != AresKind.Kit && host.Count > 1;
            count.Plus.Interactable = host.Kind != AresKind.Kit && host.Count < 8;
            altitude.Minus.Interactable = host.Kind == AresKind.Air && host.Altitude > 300f;
            altitude.Plus.Interactable = host.Kind == AresKind.Air && host.Altitude < 9000f;
            bool ready = side.Options[host.Side].Interactable && host.Item >= 0 && host.Item < host.ItemCount;
            int spawned = host.Spawned;
            actions.Controls[0].Interactable = host.Placing || ready;
            actions.Controls[0].Latched = host.Placing;
            actions.Controls[0].Label = host.Placing ? MfdStrings.Extras.StopPlacing : MfdStrings.Extras.PlaceOnMap;
            actions.Controls[1].Interactable = actions.Controls[2].Interactable = spawned > 0;
            actions.Controls[2].Armed = host.ConfirmingClear;
            actions.Controls[2].Label = host.ConfirmingClear ? "Confirm clear" : MfdStrings.Extras.ClearAll;
            if (kindChanged || shownSpawned != spawned || shownSide != host.Side || shownItem != host.Item || shownReady != ready)
            {
                shownSpawned = spawned;
                shownSide = host.Side;
                shownItem = host.Item;
                shownReady = ready;
                string selection = ready ? (spawned > 0 ? spawned + " placed" : "")
                    : host.ItemCount == 0 ? "No entries in this category" : "Select an available side";
                tally.Set(selection, ready ? AvState.Inert : AvState.Caution);
            }
        }
        refresh = Refresh;
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void BuildPowers(int page, AvFlow flow, AvConsole console)
    {
        AvSection strikeHead = flow.Section(AvIcon.Bolt, MfdStrings.Extras.Strike, MfdStrings.Extras.ForTheSpawnSide);
        var strikeCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, brackets: false));
        strikeCard.SetHighlight(Color.clear);
        AvFlow sf = strikeCard.Flow;
        var munition = new AvStepper(sf.Content, MfdStrings.Extras.Munition, () => host.MunitionName, AsHost(() => host.Munition--), AsHost(() => host.Munition++));
        munition.ValueMax = 220f;
        sf.Add(munition);
        AvSegmented pattern = sf.Add(AvSegmented.Strip(sf.Content, AresHost.Patterns, () => host.Pattern, AsHost<int>(v => host.Pattern = v)));
        AvButtons strike = sf.Buttons(Button(MfdStrings.Extras.StrikeOnMap, Pick("STRIKE", host.ArmStrike), AvIcon.Target, AvButtonStyle.Primary));
        PickButton(console, flow, page, strike.Controls[0], "STRIKE");
        for (int i = 0; i < pattern.Options.Length; i++)
            AvTip.Set(pattern.Options[i].Rect, PatternBrief[i]);
        bool prevArmed = false;
        flow.Ticker.Add(page, AvTickRate.Fast, () =>
        {
            bool armed = host.Armed && host.PickLabel == "STRIKE";
            strikeHead.SetCaption(armed ? MfdStrings.Extras.ArmedEscCancels : MfdStrings.Extras.ForTheSpawnSide);
            if (armed != prevArmed)
            {
                prevArmed = armed;
                Color c = AvInk.State(AvState.Caution);
                strikeCard.SetHighlight(Color.clear, armed ? c : null);
            }
        });

        flow.Section(AvIcon.Clock, MfdStrings.Extras.Time, MfdStrings.Extras.Host);
        var hour = new AvStepper(flow.Content, MfdStrings.Extras.Hour, () => AresMath.Hour(host.Hour), () => host.SetHour(host.Hour - 1f), () => host.SetHour(host.Hour + 1f));
        bool solo = GameManager.gameState == GameState.SinglePlayer;
        var speed = new AvStepper(flow.Content, MfdStrings.Extras.SpeedSp, () => !solo ? MfdStrings.Extras.SoloOnlyLabel :
            AresCheats.BulletTime ? "x0.35" : "x" + AresHost.Speeds[host.SpeedIndex].ToString("0.##"),
            () => host.SetSpeed(host.SpeedIndex - 1), () => host.SetSpeed(host.SpeedIndex + 1));
        flow.Row(hour, speed);

        AvSection opsHead = flow.Section(AvIcon.CallDown, MfdStrings.Extras.Ops);
        AvSegmented ops = flow.Add(AvSegmented.Strip(flow.Content, AresHost.OpsNames, () => host.OpsAction, AsHost<int>(v => host.OpsAction = v)));
        AvButtons cast = flow.Buttons(Button(MfdStrings.Extras.CastOnMap, Pick("CAST", host.ArmCast), AvIcon.CallDown, AvButtonStyle.Primary));
        PickButton(console, flow, page, cast.Controls[0], "CAST");

        flow.Section(AvIcon.Flame, MfdStrings.Extras.Ground, MfdStrings.Extras.AtAClick);
        AvButtons ground = flow.Buttons(
            Button(MfdStrings.Extras.IgniteFire, Pick("FIRE", host.ArmFire), AvIcon.Flame),
            Button(MfdStrings.Extras.Level200M, Pick("LEVEL", host.ArmLevel), AvIcon.Building, AvButtonStyle.Danger));
        PickButton(console, flow, page, ground.Controls[0], "FIRE");
        PickButton(console, flow, page, ground.Controls[1], "LEVEL");

        void Refresh()
        {
            munition.Refresh();
            pattern.Refresh();
            hour.Refresh();
            speed.Refresh();
            speed.Minus.Interactable = solo && host.SpeedIndex > 0;
            speed.Plus.Interactable = solo && host.SpeedIndex < AresHost.Speeds.Length - 1;
            ops.Refresh();
            bool available = SupportFrontState.CastHandler != null;
            opsHead.SetCaption(available ? MfdStrings.Extras.ForTheSpawnSide : MfdStrings.Extras.ModuleOffline);
            foreach (AvControl option in ops.Options) option.Interactable = available;
            cast.Controls[0].Interactable = available;
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private static readonly string[] PatternBrief = { "One round from 1.5 km", "8 rounds over 250 m", "One round from 12 km out" };

    private void BuildCheats(int page, AvFlow flow, AvConsole console)
    {
        flow.Section(AvIcon.Star, MfdStrings.Extras.Cheats, MfdStrings.Extras.TestingAids);
        AvCellGrid grid = flow.Grid(2);
        ConfigToggle(flow, grid, page, MfdStrings.Extras.BypassReqs, settings.Diagnostics.BypassRequirements,
            "Testing only. Waive authorization, tier and allocation requirements. The host controls this setting.");
        ConfigToggle(flow, grid, page, MfdStrings.Extras.NoOpsCooldown, settings.Diagnostics.DisableOpsCooldowns,
            "Remove the wait between Ops requests. The host controls this setting.");

        flow.Section(AvIcon.Pilot, MfdStrings.Extras.Pilot, MfdStrings.Extras.YourAircraft);
        AvCellGrid pilot = flow.Grid(2);
        Toggle(flow, pilot, page, MfdStrings.Extras.GodMode, "Repair and protect", () => AresCheats.God, v => host.SetGodMode(v));
        Toggle(flow, pilot, page, MfdStrings.Extras.InfiniteFuel, "No fuel burn", () => AresCheats.Fuel, v => AresCheats.Fuel = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.InfiniteAmmo, "Refill every 0.5 s", () => AresCheats.Ammo, v => AresCheats.Ammo = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.InfiniteFlares, "Includes chaff", () => AresCheats.Flares, v => AresCheats.Flares = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.NoBlackout, "Prevent G-LOC", () => AresCheats.NoBlackout, v => AresCheats.NoBlackout = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.OneHitKills, "50× damage", () => AresCheats.OneHit, v => AresCheats.OneHit = v);
        Toggle(flow, pilot, page, MfdStrings.Extras.BoostX2, "Double thrust", () => AresCheats.Boost, v => AresCheats.Boost = v);
        AvButtons repair = flow.Buttons(
            Button(MfdStrings.Extras.RepairPlane, () => host.RepairMe(), AvIcon.Refresh, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.PlayAsGigachad, () => host.PlayAsGigachad(), AvIcon.Plane));

        flow.Section(AvIcon.World, MfdStrings.Extras.World, MfdStrings.Extras.Everyone);
        AvCellGrid world = flow.Grid(2);
        Toggle(flow, world, page, MfdStrings.Extras.LowGravity, "30% gravity on host", () => AresCheats.LowGravity, v => host.SetLowGravity(v));
        Toggle(flow, world, page, MfdStrings.Extras.RevealAll, "Share with your side", () => AresCheats.Reveal, v => AresCheats.Reveal = v);
        Toggle(flow, world, page, MfdStrings.Extras.TimeStop, "Freeze other units", () => AresCheats.TimeStop, v => host.SetTimeStop(v));
        bool solo = GameManager.gameState == GameState.SinglePlayer;
        Toggle(flow, world, page, MfdStrings.Extras.BulletTime, solo ? "35% speed" : MfdStrings.Extras.SoloOnlyLabel,
            () => AresCheats.BulletTime, v => host.SetBulletTime(v)).Interactable = solo;
        AvButtons quick = flow.Buttons(
            Button(MfdStrings.Extras.FixMe, () => host.FixMe(), AvIcon.Refresh, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.TeleportMe, Pick("TELEPORT ME", host.ArmTeleportMe), AvIcon.ArrowUpRight),
            Button(MfdStrings.Extras.Value1000Credit, () => host.AddCredit(), AvIcon.Coins));
        PickButton(console, flow, page, quick.Controls[1], "TELEPORT ME");

        BuildHuntingWing(page, flow);
        BuildSa74Section(page, flow, console);

        flow.Section(AvIcon.Terminal, MfdStrings.Extras.Dev, MfdStrings.Extras.ThisMachine);
        AvCellGrid dev = flow.Grid(2);
        ConfigToggle(flow, dev, page, MfdStrings.Extras.VerboseLog, settings.Diagnostics.VerboseLogging);
        if (settings.TryGet("Debug", "WingVerboseLogging", out ConfigEntry<bool> wingVerbose))
            ConfigToggle(flow, dev, page, MfdStrings.Extras.WingLog, wingVerbose);
        if (settings.TryGet("Debug", "DevTools", out ConfigEntry<bool> devTools))
            ConfigToggle(flow, dev, page, MfdStrings.Extras.DevTools, devTools);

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
        AvControl minus = tierRow.AddTrailing(Button("", () => tier.Value = Mathf.Max(1, tier.Value - 1), AvIcon.Minus, AvButtonStyle.Quiet));
        AvControl plus = tierRow.AddTrailing(Button("", () => tier.Value = Mathf.Min(5, tier.Value + 1), AvIcon.Plus, AvButtonStyle.Quiet));
        flow.Add(tierRow);
        var result = new AvNote(flow.Content, "");
        AvButtons actions = flow.Buttons(
            Button(MfdStrings.Extras.SpawnWing, () => result.Set(WingRosterState.SpawnDebugWing?.Invoke(tier.Value) ?? "", AvState.Info), AvIcon.Skull, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.ClearMine, () => result.Set(WingRosterState.ClearDebugWings?.Invoke() ?? "", AvState.Info), AvIcon.Trash, AvButtonStyle.Danger));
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
            Button(MfdStrings.Extras.LaunchIcbm, Pick("SA74 LAUNCH", host.ArmSa74Launch), AvIcon.Target, AvButtonStyle.Primary),
            Button(MfdStrings.Extras.Abort, () => host.AbortSa74(), AvIcon.X, AvButtonStyle.Danger),
            Button(MfdStrings.Extras.ClearFallout, () => host.ClearSa74(), AvIcon.Trash, AvButtonStyle.Quiet));
        PickButton(console, flow, page, actions.Controls[0], "SA74 LAUNCH");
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

    private sealed class AresRadioList : AvPart
    {
        private readonly AvPagedStack<RadioUnitRow> stack;
        private int totalCount, selectedIndex;
        private AvIcon kindIcon = AvIcon.Plane;
        private Func<int, string> getName, getDetail;

        public AresRadioList(RectTransform parent, AvTicker ticker, int pageSize, Action<int> onPick)
        {
            Rect = AvLay.Child(parent, "UnitRadioList");
            stack = new AvPagedStack<RadioUnitRow>(Rect, ticker, pageSize, 0f,
                (p, _) => new RadioUnitRow(p, onPick),
                (i, r) =>
                {
                    string name = getName != null ? getName(i) : "";
                    string detail = getDetail != null ? getDetail(i) : "";
                    bool last = i == totalCount - 1 || (i % stack.PageSize) == stack.PageSize - 1;
                    r.Bind(i, kindIcon, name, detail, i == selectedIndex, !last);
                }, "Units", 12, pagerLead: 2f);
            stack.Parent = this;
        }

        public void SetItems(int count, int selected, AvIcon icon, Func<int, string> nameFn, Func<int, string> detailFn)
        {
            totalCount = count;
            selectedIndex = selected;
            kindIcon = icon;
            getName = nameFn;
            getDetail = detailFn;
            stack.SetCount(count);
            stack.Reveal(selected);
            Changed();
        }

        public void SetSelected(int selected)
        {
            if (selectedIndex == selected) return;
            selectedIndex = selected;
            stack.SetCount(totalCount);
        }

        public override float Measure(float width) => stack.Measure(width);
        public override void Place(AvSlot s) { base.Place(s); stack.Place(new AvSlot(0f, 0f, s.W, s.H)); }
        public override void Restyle() => stack.Restyle();

        private sealed class RadioUnitRow : AvPart
        {
            private const float H = 36f, Pad = 10f, IconSize = 16f;
            private readonly AvFrame back;
            private readonly Image divider;
            private readonly TMP_Text unitIcon, nameText, check;
            private int itemIndex = -1;
            private bool selected, hover, hasDivider = true;
            private int styledGen = -1;
            private bool styledSelected, styledHover;

            public RadioUnitRow(RectTransform parent, Action<int> onPick)
            {
                Rect = AvLay.Child(parent, "UnitRow");
                back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
                AvLay.Fill(back.rectTransform);

                check = AvIcons.Make(Rect, AvIcon.Check, IconSize, Color.white);
                unitIcon = AvIcons.Make(Rect, AvIcon.Plane, IconSize, Color.white);
                nameText = AvText.Make(Rect, "Name", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(nameText, true);
                divider = AvLay.Solid(Rect, "Divider", Color.clear);

                AvHit hit = AvHit.On(back);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && itemIndex >= 0) onPick?.Invoke(itemIndex); };
                Restyle();
            }

            public void Bind(int index, AvIcon icon, string name, string detail, bool isSelected, bool showDivider)
            {
                itemIndex = index;
                AvIcons.Set(unitIcon, icon, IconSize);
                AvBind.Text(nameText, name);
                AvTip.Set(Rect, detail == name ? null : detail);
                selected = isSelected;
                hasDivider = showDivider;
                check.enabled = isSelected;
                divider.enabled = showDivider;
                Restyle();
            }

            public override float Measure(float width) => H;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float y = (s.H - IconSize) * .5f;
                float nameX = Pad + IconSize + 8f;
                float end = s.W - nameX;
                AvLay.Place(unitIcon.rectTransform, Pad, y, IconSize, IconSize);
                AvLay.Place(check.rectTransform, s.W - Pad - IconSize, y, IconSize, IconSize);
                AvLay.Place(nameText.rectTransform, nameX, 0f, Mathf.Max(1f, end - nameX), s.H);
                AvLay.Place(divider.rectTransform, nameX, s.H - 1f, end - nameX, 1f);
            }

            public override void Restyle()
            {
                int gen = AvStyleHost.FuiGeneration;
                if (gen == styledGen && selected == styledSelected && hover == styledHover)
                {
                    divider.enabled = hasDivider;
                    return;
                }
                styledGen = gen;
                styledSelected = selected;
                styledHover = hover;

                Color cy = AvInk.Select;
                back.SetLeftBar(selected ? 3f : 0f, cy);
                back.Paint(selected ? Color.Lerp(AvInk.Raised, cy, hover ? .18f : .10f)
                    : hover ? AvInk.Raised : AvInk.Surface, Color.clear);
                check.color = cy;
                unitIcon.color = selected ? cy : AvInk.Dim;
                nameText.color = AvInk.Ink;
                divider.color = AvInk.Hairline;
                divider.enabled = hasDivider;
            }
        }
    }
}
