using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Configuration;
using BoscaliSummer.Features.Support.Domain.C2;
using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Presentation.Ops;
using BoscaliSummer.Features.Support.Presentation.Space;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation
{
    internal enum OpsTab : byte { Fronts = 1, Perks = 2, Space = 3 }

    internal sealed class CallsPanel : MfdPage
    {
        private readonly OpsPageView view = new OpsPageView();
        private readonly List<CallTile> tiles = new List<CallTile>(16);

        private readonly SupportManager manager;
        private readonly CallsController calls;
        private readonly FrontController fronts;
        private readonly SpaceDesk desk;
        private readonly SpaceDownlink downlink;
        private SpacePage space;
        private bool wantSpace;
        private AvRow allocationRow;
        private readonly FrontCardPart[] cards = new FrontCardPart[FrontRules.FrontCount];
        private readonly Dictionary<SupportActionId, PerkRowPart> perkRows = new Dictionary<SupportActionId, PerkRowPart>(16);
        private OrderStrip strip;
        private CruisePart cruisePart;
        private AvSection[] groups;
        private static readonly string[] AheadWords = CountWords("", "/" + FrontRules.FrontCount + " FRONTS AHEAD", FrontRules.FrontCount);
        private static readonly string[] AlertWords = CountWords("", " ALERTS", 12);
        private static readonly string[] ReadyWords = CountWords("", " PERKS READY", 32);

        private static string[] CountWords(string prefix, string suffix, int max)
        {
            var words = new string[max + 1];
            for (int i = 0; i < words.Length; i++) words[i] = prefix + i + suffix;
            words[1] = words[1].Replace("ALERTS", "ALERT").Replace("PERKS", "PERK");
            return words;
        }

        private static string Count(string[] words, int n) => words[Math.Max(0, Math.Min(n, words.Length - 1))];
        private OpsTab tab = OpsTab.Fronts;

        public override bool ForegroundsMapLayer => desk != null && desk.Active &&
            manager != null && manager.OpsMirror.Known && manager.OpsMirror.State.Active;

        private SupportActionId? inspectedPerk, lastArmed;

        private float failedUntil;
        private bool refreshFaulted;
        private Canvas pageCanvas;
        private int aimCellX = int.MinValue, aimCellZ;
        private string aimGrid = "";

        public CallsPanel(SupportManager supportManager, CallsController callsController, FrontController frontController, SpaceDesk spaceDesk, SpaceDownlink spaceDownlink)
            : base(MfdSlots.Ops, "SUPPORT", "BoscaliOperations.Screen", true, MfdMount.Claim,
                (AvIcon.Flag, "OPS FRONTS"), (AvIcon.Target, "PERKS"), (AvIcon.Satellite, "SPACE"))
        {
            Rail = new MfdRailInfo("SUPPORT", AvIcon.CallDown, MfdRailGroup.War, 2);
            manager = supportManager;
            calls = callsController;
            fronts = frontController;
            Log = ((ISupportHost)supportManager).Logger;
            desk = spaceDesk;
            downlink = spaceDownlink;
            if (desk != null)
            {
                desk.FocusSlot = slot => Focus(() => { if (space != null) space.FocusSlot(slot); else desk.Slot = slot; });
                desk.FocusHostile = id => Focus(() => { if (space != null) space.FocusHostile(id); else desk.Hostile = id; });
                desk.FocusPad = pad => Focus(() => { if (space != null) space.FocusPad(pad); else desk.Pad = pad; });
                desk.RehomeDrop = (slot, pad) => { if (fronts != null) fronts.Rehome(slot, pad); };
            }
        }

        // A map icon click: bring the panel up on SPACE with that satellite, pad or track selected and scrolled into view.
        private void Focus(Action select)
        {
            if (!Visible) Open();
            wantSpace = true;
            ShowSpace();
            select();
            RefreshSoon();
        }

        private void ShowSpace()
        {
            if (!wantSpace || Console == null) return;
            wantSpace = false;
            if (tab != OpsTab.Space) SelectTab(OpsTab.Space);
        }

        protected override float RefreshInterval => 0.2f;

        protected override void Clear()
        {
            allocationRow = null;
            groups = null; strip = null; cruisePart = null;
            for (int i = 0; i < cards.Length; i++) cards[i] = null;
            perkRows.Clear();
            tab = OpsTab.Fronts;
            inspectedPerk = lastArmed = null;
            failedUntil = 0f;
            pageCanvas = null;
            space = null;
            wantSpace = false;
            desk?.Reset();
        }

        protected override void Tick()
        {
            bool active = Console != null && Visible && tab == OpsTab.Space;
            if (desk != null)
            {
                if (desk.Active && !active) space?.Leave(); // panel closed on the SPACE tab: drop picks and drafts too
                desk.Active = active;
            }
            ShowSpace();
            space?.Tick();
            if (Time.unscaledTime >= failedUntil && Console != null && Visible) PollTabKeys();
        }

        public override void Refresh()
        {
            if (Time.unscaledTime < failedUntil) return;
            try { Paint(); refreshFaulted = false; }
            catch (Exception e)
            {
                failedUntil = Time.unscaledTime + 2f;
                if (!refreshFaulted) Log?.LogError("OPS refresh failed: " + e);
                refreshFaulted = true;
            }
        }

        private void PollTabKeys()
        {
            if (!Input.anyKeyDown) return;
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) return;
            if (GameplayUI.GameIsPaused || !Application.isFocused) return;
            if (!C2Tabs.KeyAllowed(PointerOverPage(), false, InputFieldChecker.InsideInputField)) return;
            for (int d = 1; d <= 3; d++)
            {
                if (!Input.GetKeyDown(KeyCode.Alpha0 + d) && !Input.GetKeyDown(KeyCode.Keypad0 + d)) continue;
                if (FavouriteOwns(KeyCode.Alpha0 + d) || FavouriteOwns(KeyCode.Keypad0 + d)) return;
                if ((OpsTab)d != tab) Console.SetPage(d - 1);
                return;
            }
        }

        private bool FavouriteOwns(KeyCode key)
        {
            for (int i = 0; i < calls.Favourites.Length; i++)
            {
                ConfigEntry<KeyboardShortcut> bound = FavouriteKey(i);
                if (bound != null && bound.Value.MainKey == key && !bound.Value.Modifiers.Any() && calls.Favourites[i].HasValue) return true;
            }
            return false;
        }

        private bool PointerOverPage()
        {
            RectTransform root = Console != null ? Console.Root : null;
            if (root == null || !root.gameObject.activeInHierarchy) return false;
            if (pageCanvas == null) pageCanvas = root.GetComponentInParent<Canvas>();
            Camera cam = pageCanvas != null && pageCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? pageCanvas.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint(root, Input.mousePosition, cam);
        }

        protected override RectTransform Build(RectTransform host, float height)
        {
            base.Build(host, height);
            AvConsole console = Console;
            strip = new OrderStrip(console.Root, StripPress, () => { if (calls != null) calls.Disarm(); RefreshSoon(); });
            console.Ticker.Register(strip);
            var bodyRect = (RectTransform)console.Page(0).Content.parent.parent;
            strip.Dock(AvGridTokens.Pad, console.Page(0).Inner, -bodyRect.anchoredPosition.y + 4f);
            console.SetPage(0);
            OnPage(0);
            return console.Root;
        }

        protected override void Compose(AvConsole console)
        {
            string[] hints =
            {
                "[1] Ops fronts: status, blocker, your skill grade, superiority, your support, what is building. OPEN shows CYBER and SOF in their window and SPACE on the SPACE tab.",
                "[2] Click a perk to arm it, aim (pod, map right-click or a team laser), then FIRE. The cruise block steers your salvo.",
                "[3] Space: (1) build/upgrade launch pads, (2) launch satellites or ASAT from pad bays, (3) use 0-AP satellite abilities and PIP downlink."
            };
            AvControl[] tabButtons = TabBar.Rect.GetComponentsInChildren<AvControl>(true);
            for (int i = 0; i < tabButtons.Length && i < hints.Length; i++) tabButtons[i].Help = hints[i];
            CountryStrip.Mount(console);
            console.PageChanged += OnPage;

            AvFlow p0 = console.Page(0);
            allocationRow = p0.Add(new AvRow(p0.Content));
            allocationRow.Help = "ALLOCATION: your own share, spent on perks, programmes and posted strikes. AHEAD counts the fronts where your side holds superiority.";
            for (int i = 0; i < cards.Length; i++) cards[i] = p0.Add(new FrontCardPart(p0.Content, (Front)i, OpenFront));

            float stripSpace = OrderStrip.Height - AvGridTokens.Gap;
            AvFlow p1 = console.Page(1);
            p1.Space(stripSpace);
            cruisePart = p1.Add(new CruisePart(p1.Content, () => { if (calls != null) calls.AddLeg(); }, () => { if (calls != null) calls.CancelPick(); }, () => { if (calls != null) calls.ClearRoute(); }));
            cruisePart.SetShown(false);
            groups = new AvSection[FrontRules.FrontCount];
            for (int f = 0; f < FrontRules.FrontCount; f++)
            {
                var front = (Front)f;
                groups[f] = p1.Section(f == 0 ? AvIcon.Satellite : f == 1 ? AvIcon.Antenna : AvIcon.UsersGroup, FrontRules.Name(front) + " PERKS");
                foreach (CallRow r in CallSheet.Rows)
                    if (r.Front == front) perkRows[r.Id] = p1.Add(new PerkRowPart(p1.Content, InspectPerk, r.Id));
            }

            space = new SpacePage(console, manager, fronts, desk ?? new SpaceDesk(), downlink,
                id => { if (calls != null) calls.Press(id); },
                (id, target) => { if (calls != null) calls.FireDirect(id, target); },
                RefreshSoon, ReleaseMap);

            console.Orders(0, "OPEN a front: CYBER and SOF open their window, SPACE opens the SPACE tab.");
            console.Orders(1, "Click a perk to arm it, aim (pod, laser or map), then FIRE. Nothing is spent until FIRE.");
            console.Orders(2, "1 · PADS builds/upgrades pads. 2 · LAUNCH launches satellites or pad ASAT. 3 · ORBIT fires 0-AP satellite abilities and opens PIP downlink.");
        }

        private void ReleaseMap()
        {
            if (calls != null && (calls.Armed != null || calls.TaskedArmedId != 0 || calls.SteeringCruise)) calls.Disarm();
        }

        private void OpenFront(Front front)
        {
            if (front == Front.Space) SelectTab(OpsTab.Space);
            else if (fronts != null) fronts.Open(front);
        }

        private void StripPress(bool fire, int id)
        {
            if (calls == null) return;
            var perk = (SupportActionId)id;
            if (fire) calls.FireArmed(perk); else calls.Arm(perk);
            RefreshSoon();
        }

        private void InspectPerk(SupportActionId id)
        {
            inspectedPerk = id;
            if (calls != null) calls.Arm(id);
            RefreshSoon();
        }

        private ConfigEntry<KeyboardShortcut> FavouriteKey(int slot)
        {
            SupportSettings s = manager != null ? manager.Settings : null;
            return slot == 0 ? s?.CallKey1 : slot == 1 ? s?.CallKey2 : slot == 2 ? s?.CallKey3 : s?.CallKey4;
        }

        private void OnPage(int page)
        {
            var next = (OpsTab)(page + 1);
            if (tab == OpsTab.Space && next != OpsTab.Space) space?.Leave();
            tab = next;
            Console.SetTitle(tab == OpsTab.Space ? "ORBITAL CONTROL" : null);
            RefreshSoon();
            if (strip != null) strip.Rect.gameObject.SetActive(tab == OpsTab.Perks);
        }

        internal void SelectTab(OpsTab next) => Console?.SetPage((int)next - 1);

        internal bool Installed => Screen != null;
        internal OpsTab Tab => tab;
        internal SpacePage Space => space;

        internal OpsPageView View => view;

        private void Paint()
        {
            if (tab == OpsTab.Space) { PaintSpace(); return; }
            float now = SupportManager.MissionNow();
            tiles.Clear();
            foreach (CallRow row in CallSheet.Rows)
                tiles.Add(CallsView.Tile(row, manager.Quote(row.Id), manager.LockReason(row.Id), manager.LocalAllocation,
                    manager.LocalCooldownRemaining(row.Id), calls.Armed == row.Id, calls.PendingAction == row.Id, !manager.Online));
            view.Allocation = (int)manager.LocalAllocation;
            FollowArm();
            OpsPageViews.Perks(view, tiles);
            FrontMirror fm = manager.FrontMirror;
            OpsPageViews.Cards(view, fm.State, fm.Known, now, manager.Online, manager.LocalGrades());
            OpsPageViews.Order(view, tiles, calls.AimNow, AimGridNow(), calls.Pending, calls.LastWords, inspectedPerk);
            view.CruiseFlying = manager.TryFlyingCruise(out int cruiseId, out view.CruiseLegs);
            view.CruiseRoute = view.CruiseFlying ? RouteLine(manager.CruiseLegs(cruiseId)) : "";
            view.Steering = calls.SteeringCruise;
            view.FrontWords = fronts != null && SupportManager.MissionNow() - fronts.LastWordsAt < 8f ? fronts.LastWords : "";
            view.FrontWordsTone = fronts != null ? fronts.LastWordsTone : AvState.Inert;
            Paint(view);
        }

        private void PaintSpace()
        {
            if (fronts == null || space == null || Console == null) return;
            space.Paint(fronts.SpaceView());
            fronts.Words(Front.Space, out string words, out AvState tone);
            Console.Footer.Set(words.Length > 0 ? words : "SPACE · OPERATIONS NET", words.Length > 0 ? tone : AvState.Inert);
        }

        // FRONTS card SPACE line: stage + capacity and NEXT from the same client fleet mirror as the SPACE tab.
        private void PaintSpaceCard()
        {
            FrontCardPart card = cards[(int)Front.Space];
            FrontRoomView v = fronts != null ? fronts.SpaceView() : null;
            if (card == null || v == null) return;
            if (v.Ops == null) { card.SpaceLine("—", ""); return; }
            float now = v.Now;
            SpaceStage stage = SpaceProgression.Stage(v.Slots, now);
            string capacity = SpaceProgression.CapacityText(v.Slots, now);
            card.SpaceLine(SpaceWords[(int)stage] + (capacity.Length > 0 ? " · " + capacity : ""),
                "NEXT: " + SpaceProgression.Next(v.Slots, now, SpacePage.AskFor(v, BirdKind.Radar, SatelliteBus.Wideband, 0)));
        }

        private static readonly string[] SpaceWords = { "S1 PAD", "S1 BUILDING", "S2 LAUNCH", "S3 LAUNCHING", "S4 OPERATE", "PADS FULL", "AT CAP", "PAD LOST" };

        private void FollowArm()
        {
            SupportActionId? armed = calls.Armed;
            if (armed != lastArmed) { lastArmed = armed; if (armed.HasValue) inspectedPerk = armed; }
        }

        private string AimGridNow()
        {
            if (!calls.Armed.HasValue || !calls.TryAimPoint(out GlobalPosition p)) { aimCellX = int.MinValue; aimGrid = ""; return ""; }
            int cx = Mathf.RoundToInt((float)(p.x / 100.0)), cz = Mathf.RoundToInt((float)(p.z / 100.0));
            if (cx != aimCellX || cz != aimCellZ) { aimCellX = cx; aimCellZ = cz; aimGrid = OpsKit.Grid((float)p.x, (float)p.z); }
            return aimGrid;
        }

        internal void Paint(OpsPageView v)
        {
            AvConsole console = Console;
            if (console == null) return;

            if (tab == OpsTab.Fronts)
            {
                allocationRow?.Set("ALLOCATION", Count(AheadWords, v.FrontsAhead), OpsPageViews.Ap(v.Allocation), v.Alerts > 0 ? AvState.Danger : v.Allocation > 0 ? AvState.Ready : AvState.Caution);
                for (int i = 0; i < cards.Length; i++) cards[i]?.Paint(v.Cards[i]);
                PaintSpaceCard();
            }

            if (tab == OpsTab.Perks)
            {
                bool cruiseOn = v.CruiseFlying || v.Steering;
                cruisePart.SetShown(cruiseOn);
                if (cruiseOn) cruisePart.Paint(v);
                foreach (PerkRowView p in v.Perks)
                    if (perkRows.TryGetValue(p.Id, out PerkRowPart row)) row.Paint(p);
                for (int f = 0; f < groups.Length; f++) groups[f].SetCaption(v.PowerLine[f]);
                strip?.Paint(v.PerkStrip.Has ? v.PerkStrip : OpsPageViews.Idle("WAITING FOR HOST", "NO PERKS READ YET", "", AvState.Inert));
            }

            string words; AvState tone;
            if (tab == OpsTab.Perks) { words = v.Words.Length > 0 ? v.Words : Count(ReadyWords, v.PerksReady); tone = v.Words.Length > 0 ? v.WordsTone : v.PerksReady > 0 ? AvState.Ready : AvState.Inert; }
            else if (v.FrontWords.Length > 0) { words = v.FrontWords; tone = v.FrontWordsTone; }
            else if (v.Alerts > 0) { words = Count(AlertWords, v.Alerts); tone = AvState.Danger; }
            else { words = "NO ALERTS"; tone = AvState.Ready; }
            console.Footer.Set(words, tone);
        }

        private static string RouteLine(IReadOnlyList<GlobalPosition> legs)
        {
            if (legs == null || legs.Count == 0) return "";
            var parts = new string[legs.Count];
            for (int i = 0; i < legs.Count; i++) parts[i] = OpsKit.Grid((float)legs[i].x, (float)legs[i].z);
            return string.Join(" › ", parts);
        }
    }
}
