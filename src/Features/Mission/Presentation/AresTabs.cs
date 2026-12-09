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

internal sealed class AresTabs : IMiscTab
{
    private const int Spawn = 0, Powers = 1, Cheats = 2;

    private static readonly string[] Labels = { "Spawn", "Powers", "Cheats" };
    private static readonly string[] Titles = { "Extras", "Extras", "Extras" };
    private static readonly AvIcon[] Icons = { AvIcon.MapPin, AvIcon.Bolt, AvIcon.Star };
    private static readonly string[] Helps =
    {
        "Spawn aircraft, ground units, ships, buildings or whole kits on map clicks, for any side.",
        "Strikes anywhere, the clock, free OPS casts, fire and levelling.",
        "God mode, infinite fuel and ammo, boost, low gravity, reveal all, time stop, and the developer switches."
    };

    private readonly AresHost host;
    private readonly SettingsRegistry settings;
    private readonly ConditionalWeakTable<AvConsole, PickGroup> pickGroups = new ConditionalWeakTable<AvConsole, PickGroup>();

    private string resultSeen;
    private int resultPage;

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
                entry.Control.Label = on ? "Armed · click map" : entry.Idle;
            }
        }
    }

    public AresTabs(AresHost host, SettingsRegistry settings)
    {
        this.host = host;
        this.settings = settings;
        resultSeen = host.Result;
    }

    public int Count => Labels.Length;
    public AvIcon Icon(int tab) => Icons[tab];
    public string Label(int tab) => Labels[tab];
    public string Title(int tab) => Titles[tab];
    public string Help(int tab) => Helps[tab];

    public void Build(int tab, int page, AvFlow flow, AvConsole console)
    {
        switch (tab)
        {
            case Spawn: resultPage = page; BuildSpawn(page, flow, console); break;
            case Powers: BuildPowers(page, flow, console); break;
            case Cheats: BuildCheats(page, flow, console); break;
        }
        AvNote line = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { MinHeight = 14f });
        flow.Ticker.Add(page, AvTickRate.Slow, () =>
        {
            if (host.Result != resultSeen)
            {
                resultSeen = host.Result;
                resultPage = page;
            }
            line.Set(resultPage == page ? resultSeen : "", AvState.Info);
        });
    }

    private static AvControl.Spec Button(string label, Action press, AvIcon icon, AvButtonStyle style = AvButtonStyle.Default) =>
        new AvControl.Spec(label, press, style, icon);

    private void PickButton(AvConsole console, AvFlow flow, int page, AvControl control, string pick)
    {
        control.Help = "Then right-click the map. Esc cancels.";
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
        if (host.Armed && host.PickLabel == pick) host.Disarm();
        else arm();
    };

    private static readonly string[] KindTitles = { "Air units", "Ground units", "Naval units", "Structures", "Kits" };

    private void BuildSpawn(int page, AvFlow flow, AvConsole console)
    {
        AvSegmented side = flow.Add(new AvSegmented(flow.Content, "Side", AresHost.SideLabels, () => host.Side, v => host.Side = v));
        AresRadioList list = null;
        AvSection listSection = null;
        AvSegmented kind = flow.Add(new AvSegmented(flow.Content, "Kind", new[] { "Air", "Ground", "Naval", "Struct", "Kits" },
            () => (int)host.Kind, v =>
            {
                host.Kind = (AresKind)v;
                host.Item = 0;
                listSection?.SetCaption(host.ItemCount + " types");
                list?.SetItems(host.ItemCount, host.Item, KindIcon(host.Kind), host.ItemName, host.ItemDetail);
            }));

        listSection = flow.Section(AvIcon.ListDetails, KindTitles[(int)host.Kind], host.ItemCount + " types");
        list = flow.Add(new AresRadioList(flow.Content, flow.Ticker, 7, i =>
        {
            host.Item = i;
            list.SetSelected(i);
        }));

        var count = new AvStepper(flow.Content, "Count", () => host.Count.ToString(), () => host.Count--, () => host.Count++);
        var altitude = new AvStepper(flow.Content, "Alt (air)", () => Mathf.RoundToInt(host.Altitude) + " m",
            () => host.Altitude -= host.Altitude > 3000f ? 1000f : 300f, () => host.Altitude += host.Altitude >= 3000f ? 1000f : 300f);
        flow.Row(count, altitude);

        AvButtons actions = flow.Buttons(
            Button("Place on map", () => host.TogglePlace(), AvIcon.MapPin, AvButtonStyle.Primary),
            Button("Undo", () => host.Undo(), AvIcon.ArrowBackUp, AvButtonStyle.Default),
            Button("Clear all", () => host.ClearAll(), AvIcon.Trash, AvButtonStyle.Danger));
        actions.Controls[0].Help = "Arms the map: every click spawns the selection, a drag sets its heading. Esc or PLACE again stops.";
        actions.Controls[1].Help = "Removes the last thing you placed.";
        actions.Controls[2].Help = "Removes everything ARES spawned this mission.";
        AvNote tally = flow.Add(new AvNote(flow.Content, AvTextRole.ProseSmall) { MinHeight = 14f });

        int shownKind = -1, shownSpawned = -1, shownSide = -1, shownItem = -1;
        void Refresh()
        {
            side.Refresh();
            kind.Refresh();
            if (shownKind != (int)host.Kind)
            {
                shownKind = (int)host.Kind;
                listSection.SetCaption(host.ItemCount + " types");
                list.SetItems(host.ItemCount, host.Item, KindIcon(host.Kind), host.ItemName, host.ItemDetail);
            }
            else if (shownItem != host.Item)
            {
                list.SetSelected(host.Item);
            }
            for (int i = 0; i < AresHost.SideLabels.Length; i++) side.Options[i].Interactable = AresHost.SideHq(i) != null;
            count.Refresh();
            altitude.Refresh();
            actions.Controls[0].Latched = host.Placing;
            actions.Controls[0].Label = host.Placing ? "Stop placing" : "Place on map";
            if (shownSpawned != host.Spawned || shownSide != host.Side || shownItem != host.Item)
            {
                shownSpawned = host.Spawned;
                shownSide = host.Side;
                shownItem = host.Item;
                tally.Set(host.Spawned + " ARES unit(s) out · " + AresHost.SideName(host.Side) + " · " + host.ItemName(host.Item), AvState.Inert);
            }
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        console.Orders(page, "Pick a side, kind and unit, then place it on the map.");
    }

    private void BuildPowers(int page, AvFlow flow, AvConsole console)
    {
        AvSection strikeHead = flow.Section(AvIcon.Bolt, "Strike", "for the spawn side");
        var strikeCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, brackets: false));
        AvFlow sf = strikeCard.Flow;
        var munition = new AvStepper(sf.Content, "Munition", () => host.MunitionName, () => host.Munition--, () => host.Munition++);
        munition.ValueMax = 220f;
        sf.Add(munition);
        AvSegmented pattern = sf.Add(AvSegmented.Strip(sf.Content, AresHost.Patterns, () => host.Pattern, v => host.Pattern = v));
        AvButtons strike = sf.Buttons(Button("Strike on map", Pick("STRIKE", host.ArmStrike), AvIcon.Target, AvButtonStyle.Primary));
        PickButton(console, flow, page, strike.Controls[0], "STRIKE");
        strike.Controls[0].Help = "Arms the map: the next click is the target. Press again or Esc to cancel.";
        AvNote brief = sf.Add(new AvNote(sf.Content, AvTextRole.ProseSmall) { MinHeight = 14f });
        bool prevArmed = false;
        flow.Ticker.Add(page, AvTickRate.Fast, () =>
        {
            bool armed = host.Armed && host.PickLabel == "STRIKE";
            strikeHead.SetCaption(armed ? "armed · Esc cancels" : "for the spawn side");
            brief.Set(PatternBrief[host.Pattern], armed ? AvState.Caution : AvState.Inert);
            if (armed != prevArmed)
            {
                prevArmed = armed;
                Color c = AvInk.State(AvState.Caution);
                strikeCard.SetHighlight(armed ? c.WithAlpha(0.38f) : AvInk.Hairline.WithAlpha(0.35f), armed ? c : null);
            }
        });

        flow.Section(AvIcon.Clock, "Time", "host");
        var timeCard = flow.Add(new AvCard(flow.Content, flow.Ticker, flow.Inner, brackets: false));
        timeCard.SetHighlight(AvInk.Hairline.WithAlpha(0.35f), null);
        var hour = new AvStepper(timeCard.Flow.Content, "Hour", () => AresMath.Hour(host.Hour), () => host.SetHour(host.Hour - 1f), () => host.SetHour(host.Hour + 1f));
        var speed = new AvStepper(timeCard.Flow.Content, "Speed (SP)", () => "x" + AresHost.Speeds[host.SpeedIndex].ToString("0.##"),
            () => host.SetSpeed(host.SpeedIndex - 1), () => host.SetSpeed(host.SpeedIndex + 1));
        timeCard.Flow.Row(hour, speed);

        flow.Section(AvIcon.CallDown, "Ops", "free cast");
        AvSegmented ops = flow.Add(AvSegmented.Strip(flow.Content, AresHost.OpsNames, () => host.OpsAction, v => host.OpsAction = v));
        AvButtons cast = flow.Buttons(Button("Cast on map", Pick("CAST", host.ArmCast), AvIcon.CallDown, AvButtonStyle.Primary));
        PickButton(console, flow, page, cast.Controls[0], "CAST");
        cast.Controls[0].Help = "The OPS action at a map click, as your side. Switches BYPASS REQS and NO OPS COOLDOWN on.";

        flow.Section(AvIcon.Flame, "Ground", "at a click");
        AvButtons ground = flow.Buttons(
            Button("Ignite fire", Pick("FIRE", host.ArmFire), AvIcon.Flame),
            Button("Level 200 m", Pick("LEVEL", host.ArmLevel), AvIcon.Building, AvButtonStyle.Danger));
        PickButton(console, flow, page, ground.Controls[0], "FIRE");
        PickButton(console, flow, page, ground.Controls[1], "LEVEL");

        void Refresh()
        {
            munition.Refresh();
            pattern.Refresh();
            hour.Refresh();
            speed.Refresh();
            ops.Refresh();
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
        console.Orders(page, "An armed button glows amber until the map click lands.");
    }

    private static readonly string[] PatternBrief = { "One round from 1.5 km", "8 rounds over 250 m", "One round from 12 km out" };

    private void BuildCheats(int page, AvFlow flow, AvConsole console)
    {
        flow.Section(AvIcon.Star, "Cheats", "testing aids");
        AvCellGrid grid = flow.Grid(2);
        ConfigToggle(flow, grid, page, "Bypass reqs", settings.Diagnostics.BypassRequirements);
        ConfigToggle(flow, grid, page, "No OPS cooldown", settings.Diagnostics.DisableOpsCooldowns);

        flow.Section(AvIcon.Pilot, "Pilot", "your aircraft");
        AvCellGrid pilot = flow.Grid(2);
        Toggle(flow, pilot, page, "God mode", "Your aircraft takes no damage of any kind; repairs when switched on.", () => AresCheats.God, v => host.SetGodMode(v));
        Toggle(flow, pilot, page, "Infinite fuel", "Your engines burn nothing.", () => AresCheats.Fuel, v => AresCheats.Fuel = v);
        Toggle(flow, pilot, page, "Infinite ammo", "Every station refills twice a second.", () => AresCheats.Ammo, v => AresCheats.Ammo = v);
        Toggle(flow, pilot, page, "Infinite flares", "Flares and chaff refill twice a second.", () => AresCheats.Flares, v => AresCheats.Flares = v);
        Toggle(flow, pilot, page, "No blackout", "G-LOC never dims or takes the stick.", () => AresCheats.NoBlackout, v => AresCheats.NoBlackout = v);
        Toggle(flow, pilot, page, "One-hit kills", "What you hit takes fifty times the damage.", () => AresCheats.OneHit, v => AresCheats.OneHit = v);
        Toggle(flow, pilot, page, "Boost x2", "As much thrust again as your engines make.", () => AresCheats.Boost, v => AresCheats.Boost = v);
        Toggle(flow, pilot, page, "Low gravity", "Everything with physics on this machine falls at 30%.", () => AresCheats.LowGravity, v => host.SetLowGravity(v));
        AvButtons repair = flow.Buttons(
            Button("Repair plane", () => host.RepairMe(), AvIcon.Refresh, AvButtonStyle.Primary),
            Button("Play as Gigachad", () => host.PlayAsGigachad(), AvIcon.Plane));
        repair.Controls[0].Help = "Repairs your aircraft in one click (hit points, fires, fuel leaks and engines).";
        repair.Controls[1].Help = "Swaps your aircraft for the Gigafly where you are now, at the same speed. Needs the Gigafly airframe on.";

        flow.Section(AvIcon.World, "World", "everyone");
        AvCellGrid world = flow.Grid(2);
        Toggle(flow, world, page, "Reveal all", "Every enemy unit is tracked by your side and on your map.", () => AresCheats.Reveal, v => AresCheats.Reveal = v);
        Toggle(flow, world, page, "Time stop", "Every unit but your aircraft freezes where it is.", () => AresCheats.TimeStop, v => host.SetTimeStop(v));
        Toggle(flow, world, page, "Bullet time", "The whole game at 35% speed (single player).", () => AresCheats.BulletTime, v => host.SetBulletTime(v));
        AvButtons quick = flow.Buttons(
            Button("Fix me", () => host.FixMe(), AvIcon.Refresh, AvButtonStyle.Primary),
            Button("Teleport me", Pick("TELEPORT ME", host.ArmTeleportMe), AvIcon.ArrowUpRight),
            Button("+1000 credit", () => host.AddCredit(), AvIcon.Coins));
        PickButton(console, flow, page, quick.Controls[1], "TELEPORT ME");
        quick.Controls[0].Help = "Repairs, rearms and refuels your aircraft now.";

        BuildHuntingWing(page, flow);
        BuildSa74Section(page, flow, console);

        flow.Section(AvIcon.Terminal, "Dev", "this machine");
        AvCellGrid dev = flow.Grid(2);
        ConfigToggle(flow, dev, page, "Verbose log", settings.Diagnostics.VerboseLogging);
        if (settings.TryGet("Debug", "WingVerboseLogging", out ConfigEntry<bool> wingVerbose))
            ConfigToggle(flow, dev, page, "Wing log", wingVerbose);
        if (settings.TryGet("Debug", "DevTools", out ConfigEntry<bool> devTools))
            ConfigToggle(flow, dev, page, "Dev tools", devTools);

        console.Orders(page, "Cheats last until the game closes; on a server only the host's BYPASS and COOLDOWN count.");
    }

    private void BuildHuntingWing(int page, AvFlow flow)
    {
        flow.Section(AvIcon.Skull, "Hunting wing", "host only");
        if (!settings.TryGet("Debug", "HuntingWingTier", out ConfigEntry<int> tier) || tier == null)
        {
            AvNote off = flow.Add(new AvNote(flow.Content));
            off.Set("Enable Wing/Squad and restart to install Hunting Wing debug controls.", AvState.Caution);
            return;
        }
        var tierRow = new AvRow(flow.Content);
        AvControl minus = tierRow.AddTrailing(new AvControl.Spec("", () => tier.Value = Mathf.Max(1, tier.Value - 1), AvButtonStyle.Quiet, AvIcon.Minus));
        AvControl plus = tierRow.AddTrailing(new AvControl.Spec("", () => tier.Value = Mathf.Min(5, tier.Value + 1), AvButtonStyle.Quiet, AvIcon.Plus));
        tierRow.Help = tier.Description.Description;
        flow.Add(tierRow);
        var result = new AvNote(flow.Content, "");
        AvButtons actions = flow.Buttons(
            new AvControl.Spec("Spawn wing", () => result.Set(WingRosterState.SpawnDebugWing?.Invoke(tier.Value) ?? "", AvState.Info), AvButtonStyle.Primary, AvIcon.Skull),
            new AvControl.Spec("Clear mine", () => result.Set(WingRosterState.ClearDebugWings?.Invoke() ?? "", AvState.Info), AvButtonStyle.Danger, AvIcon.Trash));
        flow.Add(result);
        void Refresh()
        {
            tierRow.Set("Tier", tier.Value <= 2 ? "Two aircraft" : tier.Value <= 4 ? "Three aircraft" : "Four aircraft", tier.Value + "/5", AvState.Info);
            minus.Interactable = tier.Value > 1;
            plus.Interactable = tier.Value < 5;
            bool installed = WingRosterState.SpawnDebugWing != null;
            actions.Controls[0].Interactable = installed;
            actions.Controls[1].Interactable = WingRosterState.ClearDebugWings != null;
            if (!installed) result.Set("Enable Wing/Squad and restart to install Squad.", AvState.Caution);
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private void BuildSa74Section(int page, AvFlow flow, AvConsole console)
    {
        flow.Section(AvIcon.Rocket, "SA-74N Flashback · ICBM", "host only");
        AvSegmented mode = flow.Add(AvSegmented.Strip(flow.Content, AresHost.Sa74ModeNames, () => host.Sa74ModeIndex, v => host.Sa74ModeIndex = v));
        AvSegmented burst = flow.Add(AvSegmented.Strip(flow.Content, AresHost.Sa74BurstNames, () => host.Sa74BurstIndex, v => host.Sa74BurstIndex = v));
        AvSegmented yield = flow.Add(AvSegmented.Strip(flow.Content, AresHost.Sa74YieldNames, () => host.Sa74YieldIndex, v => host.Sa74YieldIndex = v));
        AvButtons actions = flow.Buttons(
            Button("Launch ICBM", Pick("SA74 LAUNCH", host.ArmSa74Launch), AvIcon.Target, AvButtonStyle.Primary),
            Button("Abort", () => host.AbortSa74(), AvIcon.X, AvButtonStyle.Danger),
            Button("Clear fallout", () => host.ClearSa74(), AvIcon.Trash, AvButtonStyle.Quiet));
        PickButton(console, flow, page, actions.Controls[0], "SA74 LAUNCH");
        actions.Controls[0].Help = "Arms the tactical map to launch or detonate an SA-74N warhead at the clicked coordinates.";
        actions.Controls[1].Help = "Terminates all in-flight SA-74N ICBMs before impact.";
        actions.Controls[2].Help = "Clears all SA-74N aftermath sites, craters, and winter effects.";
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
            status.Set(available ? Sa74ControlState.StatusSummary : "Enable Vanguard to arm SA-74N Flashback.",
                available ? (Sa74ControlState.ActiveLaunchCount > 0 ? AvState.Caution : AvState.Info) : AvState.Inert);
        }
        Refresh();
        flow.Ticker.Add(page, AvTickRate.Slow, Refresh);
    }

    private static AvCell Toggle(AvFlow flow, AvCellGrid grid, int page, string title, string help, Func<bool> get, Action<bool> set)
    {
        AvCell cell = grid.Toggle(title, "", get, set);
        cell.Help = help;
        flow.Ticker.Add(page, AvTickRate.Slow, cell.Refresh);
        return cell;
    }

    private static void ConfigToggle(AvFlow flow, AvCellGrid grid, int page, string title, ConfigEntry<bool> entry)
    {
        string help = entry.Description.Description;
        Toggle(flow, grid, page, title, help, () => entry.Value, v => entry.Value = v);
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
            private const float H = 38f, Pad = 12f, DotSize = 14f, IconSize = 14f, DetailW = 128f;
            private readonly AvFrame back, outerDot, innerDot;
            private readonly Image divider;
            private readonly TMP_Text unitIcon, nameText, detailText;
            private int itemIndex = -1;
            private bool selected, hover, hasDivider = true;
            private int styledGen = -1;
            private bool styledSelected, styledHover;

            public RadioUnitRow(RectTransform parent, Action<int> onPick)
            {
                Rect = AvLay.Child(parent, "UnitRow");
                back = AvLay.Framed(Rect, "Frame", default, Color.clear, Color.clear, 0f);
                AvLay.Fill(back.rectTransform);

                outerDot = AvLay.Framed(Rect, "RadioOuter", default, Color.clear, Color.clear, 1.5f);
                outerDot.Fill = false;
                outerDot.Radius = DotSize * 0.5f;

                innerDot = AvLay.Framed(Rect, "RadioInner", default, Color.clear, Color.clear, 0f);
                innerDot.Radius = 3f;

                unitIcon = AvIcons.Make(Rect, AvIcon.Plane, IconSize, Color.white);
                nameText = AvText.Make(Rect, "Name", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(nameText, false);
                detailText = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
                AvText.Fit(detailText, false);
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
                AvBind.Text(detailText, detail);
                selected = isSelected;
                hasDivider = showDivider;
                innerDot.gameObject.SetActive(isSelected);
                divider.enabled = showDivider;
                Restyle();
            }

            public override float Measure(float width) => H;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                AvLay.Place(outerDot.rectTransform, Pad, (s.H - DotSize) * 0.5f, DotSize, DotSize);
                AvLay.Place(innerDot.rectTransform, Pad + 4f, (s.H - 6f) * 0.5f, 6f, 6f);
                float ix = Pad + DotSize + 10f;
                AvLay.Place(unitIcon.rectTransform, ix, (s.H - IconSize) * 0.5f, IconSize, IconSize);
                float nx = ix + IconSize + 8f;
                float nw = Mathf.Max(40f, s.W - nx - DetailW - Pad - 8f);
                AvLay.Place(nameText.rectTransform, nx, 0f, nw, s.H);
                AvLay.Place(detailText.rectTransform, s.W - Pad - DetailW, 0f, DetailW, s.H);
                AvLay.Place(divider.rectTransform, 0f, s.H - 1f, s.W, 1f);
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

                Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface);
                Color s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
                Color picked = AvStyleHost.FuiColor("picked", AvTheme.Picked);
                Color cy = AvInk.Select;

                back.SetLeftBar(selected ? 3f : 0f, selected ? picked : Color.clear);
                back.SetBracket(selected ? 4f : 0f, picked.WithAlpha(0.5f));
                back.Paint(selected || hover ? s3 : s2, Color.clear);
                outerDot.Paint(Color.clear, selected ? picked : AvInk.Muted);
                innerDot.Paint(selected ? picked : Color.clear, Color.clear);
                unitIcon.color = selected ? picked : cy.WithAlpha(0.75f);
                nameText.color = AvInk.Ink;
                detailText.color = AvInk.Dim;
                divider.color = AvInk.Hairline;
                divider.enabled = hasDivider;
            }
        }
    }
}
