using System;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Presentation.Fronts;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Support.Presentation.Space
{
    // The SPACE tab owns section navigation, selection, map picks and second-press confirms.
    // Map picks go through SupportManager.ArmLocalPick (right-click completes, Esc cancels); nothing is armed until a button
    // asks, so the map's own right-click (Command menu, wing orders) stays free.
    internal sealed class SpacePage
    {
        private const float ConfirmSeconds = 5f;
        internal static readonly Color32 SelectionInk = new Color32(242, 183, 92, 255);
        internal static readonly Color32 PaperInk = new Color32(238, 232, 218, 255);

        private enum Section { Pads, Launch, Orbit }

        internal readonly SupportManager Manager;
        internal readonly FrontController Fronts;
        internal readonly SpaceDesk Desk;
        internal readonly SpaceDownlink Downlink;
        private readonly Action<SupportActionId> perk;
        private readonly Action<SupportActionId, GlobalPosition> perkAt;
        private readonly Action refresh, releaseMap;

        private readonly AvFlow body;
        private readonly SpaceConsoleBand band;
        private readonly AvCard[] sections;
        private readonly OrbitScope scope;
        private readonly TabHeader header;
        private readonly TabPad pad;
        private readonly TabWizard wizard;
        private readonly TabFleet fleet;
        private readonly TabPads pads;
        private readonly TabHostile hostile;

        private SpacePick armed;
        private bool perkPick;
        private int seenSlot = -1;
        private SpaceStage seenStage;
        private Section section = Section.Pads;
        private bool sectionChosen;
        private float failedUntil;
        private string confirmKey = "";
        private float confirmUntil;
        private Func<RectTransform> scrollTo;

        internal FrontRoomView View { get; private set; }
        internal SpaceFleet F => View.Slots;
        internal OpsStateData Ops => View.Ops;
        internal float Now => View.Now;
        internal SpaceStage Stage { get; private set; }
        internal bool PadsVisible => section == Section.Pads;
        internal bool LaunchVisible => section == Section.Launch;
        internal bool OrbitVisible => section == Section.Orbit;
        internal int SectionIndex => (int)section;
        internal bool Linked => View != null && View.Ops != null;
        internal SpacePick Armed => armed;
        internal bool PickingPad => armed == SpacePick.Pad;

        /// <summary>Last refused pad spot (shown under the pad buttons until the next pick).</summary>
        internal string PadMiss = "";

        public SpacePage(AvConsole console, SupportManager manager, FrontController fronts, SpaceDesk desk, SpaceDownlink downlink,
            Action<SupportActionId> perk, Action<SupportActionId, GlobalPosition> perkAt, Action refresh, Action releaseMap)
        {
            Manager = manager; Fronts = fronts; Desk = desk; Downlink = downlink;
            this.perk = perk; this.perkAt = perkAt; this.refresh = refresh; this.releaseMap = releaseMap;
            Desk.FireAbility = FirePerk;
            Desk.OpenPip = OpenPip;
            Desk.UpgradePad = UpgradePad;
            Desk.OpenLaunchFromPad = OpenLaunchFromPad;
            Desk.InterceptTrack = OpenLaunchAsat;
            body = console.Page(2);
            band = new SpaceConsoleBand(console.Root, i => OpenSection((Section)i, true));
            console.PageBand(2, band);
            header = new TabHeader(body, this);
            sections = new AvCard[3];
            for (int i = 0; i < sections.Length; i++)
                sections[i] = body.Add(new AvCard(body.Content, body.Ticker, body.Inner, brackets: false));
            AvFlow padsFlow = sections[(int)Section.Pads].Flow;
            AvFlow launchFlow = sections[(int)Section.Launch].Flow;
            AvFlow orbitFlow = sections[(int)Section.Orbit].Flow;
            pad = new TabPad(padsFlow, this);
            pads = new TabPads(padsFlow, this);
            wizard = new TabWizard(launchFlow, this);
            scope = orbitFlow.Add(new OrbitScope(orbitFlow.Content));
            scope.Set(this);
            fleet = new TabFleet(orbitFlow, this);
            hostile = new TabHostile(orbitFlow, this);
            ShowSection();
        }

        internal void Refresh() => refresh?.Invoke();
        internal void Touch() { if (Fronts != null) Fronts.Touch(); }

        // ---- selection ----------------------------------------------------------------------------------------------------------

        /// <summary>Card head click: toggles the expanded satellite.</summary>
        internal void ToggleSlot(int slot) => SelectSlot(Desk.Slot == slot ? -1 : slot);

        internal void SelectSlot(int slot)
        {
            Touch();
            if (slot != Desk.Slot) Deselected();
            Desk.Slot = seenSlot = slot;
            if (slot >= 0) Desk.Hostile = 0;
            Refresh();
        }

        // The selection moved (here, or behind our back: downlink kind buttons, a vanished slot): the old satellite's
        // MOVE ghost, RE-HOME and AIM picks and confirms must not carry over to the new one.
        private void Deselected()
        {
            if (SlotPick()) EndPicks();
            Desk.HasMove = false;
            if (Desk.Pick == SpacePick.Move) Desk.Pick = SpacePick.None;
            ClearConfirm();
        }

        private bool SlotPick() => armed == SpacePick.Move || armed == SpacePick.Rehome || armed == SpacePick.Aim;

        internal void SelectPad(int p) { Touch(); Desk.Pad = Desk.Pad == p ? -1 : p; Refresh(); }

        internal void SelectHostile(int id)
        {
            Touch();
            if (id != Desk.Hostile) ClearConfirm();
            Desk.Hostile = id;
            Refresh();
        }

        // Map callbacks (via CallsPanel) show the destination section before revealing its selection.
        internal void FocusSlot(int slot)
        {
            OpenSection(Section.Orbit, true);
            SelectSlot(slot);
            scrollTo = () => fleet.RectOf(slot);
        }

        internal void FocusPad(int p)
        {
            OpenSection(Section.Pads, true);
            Touch(); Desk.Pad = p; Refresh();
            scrollTo = () => pads.RectOf(p);
        }

        internal void FocusHostile(int id)
        {
            OpenSection(Section.Orbit, true);
            SelectHostile(id);
            scrollTo = () => hostile.RectOf(id);
        }

        internal void OpenSectionIndex(int index) => OpenSection((Section)Mathf.Clamp(index, 0, 2), true);

        internal void OpenPads() => OpenSection(Section.Pads, true);

        internal void OpenLaunchFromPad(int padIndex)
        {
            Touch();
            wizard.OpenSatellite(padIndex + 1);
            OpenSection(Section.Launch, true);
        }

        internal void OpenLaunchAsat(int trackId)
        {
            Touch();
            if (trackId > 0) Desk.Hostile = trackId;
            wizard.OpenAsat();
            OpenSection(Section.Launch, true);
        }

        internal void OpenPip(int slot)
        {
            Touch();
            if (slot >= 0 && Downlink != null) Downlink.Open(slot);
        }

        internal void UpgradePad(int padIndex)
        {
            Touch();
            if (!Linked || padIndex < 0 || padIndex >= SpaceProgression.MaxPads) return;
            if (!F.CanUpgradePad(padIndex)) return;
            Fronts.Queue(Front.Space, ProgrammeId.UplinkSite, (byte)(padIndex + 1));
        }

        private void OpenSection(Section next, bool chosen)
        {
            sectionChosen |= chosen;
            if (next == section) return;
            EndPicks();
            ClearConfirm();
            PadMiss = "";
            Desk.HasDraft = false;
            section = next;
            scrollTo = () => null;
            ShowSection();
            Refresh();
        }

        private void ShowSection()
        {
            for (int i = 0; i < sections.Length; i++) sections[i].SetShown(i == (int)section);
            band.Select((int)section);
        }

        // ---- second-press confirms ---------------------------------------------------------------------------------------------

        /// <summary>True on the second press of the same key within 5 s; the first press arms it.</summary>
        internal bool Confirm(string key)
        {
            float t = Time.unscaledTime;
            if (confirmKey == key && t < confirmUntil) { ClearConfirm(); return true; }
            confirmKey = key; confirmUntil = t + ConfirmSeconds;
            Refresh();
            return false;
        }

        internal bool Confirming(string key) => confirmKey == key && Time.unscaledTime < confirmUntil;
        internal void ClearConfirm() => confirmKey = "";

        // ---- picks ----------------------------------------------------------------------------------------------------------------

        /// <summary>Arms a map pick; pressing the same pick again cancels it.</summary>
        internal bool Arm(SpacePick kind, string label, string banner)
        {
            Touch();
            bool again = armed == kind;
            EndPicks();
            if (again) { Refresh(); return false; }
            releaseMap?.Invoke();
            if (Manager == null || !Manager.ArmLocalPick(label, q => Picked(kind, q))) { Refresh(); return false; }
            armed = kind;
            Desk.Pick = kind;
            Desk.Banner = banner;
            if (kind == SpacePick.Pad) PadMiss = "";
            Refresh();
            return true;
        }

        private bool Rearm(SpacePick kind, string label, string banner)
        {
            if (Manager == null || !Manager.ArmLocalPick(label, q => Picked(kind, q))) return false;
            armed = kind; Desk.Pick = kind; Desk.Banner = banner;
            return true;
        }

        // Runs inside SupportManager's update: never let a fault escape into it.
        private void Picked(SpacePick kind, GlobalPosition p)
        {
            try { OnPicked(kind, p); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void OnPicked(SpacePick kind, GlobalPosition p)
        {
            armed = SpacePick.None;
            Desk.Pick = SpacePick.None; Desk.Banner = "";
            MapFrame frame = FrontController.Frame();
            float u = GeoBird.ClampStation(frame.U(p.x)), v = GeoBird.ClampStation(frame.V(p.z));
            switch (kind)
            {
                case SpacePick.Station:
                    Desk.HasStation = true; Desk.StationU = u; Desk.StationV = v;
                    break;
                case SpacePick.Pad:
                    PadMiss = pad.Miss(frame.U(p.x), frame.V(p.z), p.x, p.z, out string near);
                    if (PadMiss.Length == 0) Fronts.Queue(Front.Space, ProgrammeId.UplinkSite, 0, true, frame.U(p.x), frame.V(p.z));
                    else Rearm(SpacePick.Pad, "LAUNCH PAD SITE", "RIGHT-CLICK: PAD SITE NEAR " + (near.Length > 0 ? near : "A HELD AIRBASE") + " · ESC CANCELS");
                    break;
                case SpacePick.Move:
                    // The ghost stays up and the pick re-arms, so the crossing can be moved again before CONFIRM.
                    Desk.HasMove = true; Desk.MoveU = u; Desk.MoveV = v;
                    if (!Rearm(SpacePick.Move, "NEW TRACK CROSSING", MoveBanner())) Desk.Pick = SpacePick.Move;
                    break;
                case SpacePick.Rehome:
                    int to = pads.PadAt(u, v);
                    if (to >= 0 && Desk.Slot >= 0) Fronts.Rehome(Desk.Slot, to);
                    else Rearm(SpacePick.Rehome, "RE-HOME PAD", "RIGHT-CLICK A LIVE PAD WITH ROOM · ESC CANCELS");
                    break;
                default:
                    if (Desk.Slot >= 0) { Desk.HasAim[Desk.Slot] = true; Desk.AimU[Desk.Slot] = u; Desk.AimV[Desk.Slot] = v; }
                    break;
            }
            Refresh();
        }

        /// <summary>AIM: one right-click sets the satellite's aim, then the pick ends; pressing again cancels.</summary>
        internal void Aim(int slot)
        {
            if (!Linked || slot < 0) return;
            if (Desk.Slot != slot) SelectSlot(slot);
            string name = SpaceTabText.Name(F, slot);
            Arm(SpacePick.Aim, "AIM " + name, "RIGHT-CLICK THE MAP TO AIM " + name + " · ESC CANCELS");
        }

        internal string MoveBanner() => "RIGHT-CLICK: NEW CROSSING FOR " + SpaceTabText.Name(F, Desk.Slot) + " · ESC CANCELS";

        /// <summary>Disarms our own pick (never someone else's) and drops the MOVE ghost.</summary>
        internal void EndPicks()
        {
            if (armed != SpacePick.None && Manager != null && Manager.LocalPickArmed) Manager.Disarm();
            armed = SpacePick.None;
            Desk.Pick = SpacePick.None; Desk.Banner = "";
            Desk.HasMove = false;
        }

        /// <summary>Perk button on a card: an armed pick of ours would block the perk's own map pick.</summary>
        internal void FirePerk(SupportActionId id)
        {
            Touch();
            EndPicks(); // the perk arms its own map pick
            perk?.Invoke(id);
            // The perk's own pick ignores the desk aim: say so on the map while it waits for a right-click.
            perkPick = Manager != null && Manager.LocalPickArmed;
            if (perkPick) Desk.Banner = "RIGHT-CLICK: ACTION TARGET · ESC CANCELS";
            Refresh();
        }

        /// <summary>Direct 1-click tasking against the satellite's active map aim.</summary>
        internal void FirePerkAtAim(SupportActionId id, float u, float v)
        {
            Touch();
            EndPicks();
            MapFrame frame = FrontController.Frame();
            var target = new GlobalPosition(frame.X(u), 0f, frame.Z(v));
            perkAt?.Invoke(id, target);
            Refresh();
        }

        // Every frame while the panel is installed.
        internal void Tick()
        {
            if (Time.unscaledTime < failedUntil) return;
            try
            {
                TickPicks();
                if (Desk.Active && section == Section.Orbit) scope.Tick();
            }
            catch (Exception e)
            {
                failedUntil = Time.unscaledTime + 2f;
                Debug.LogException(e);
            }
        }

        private void TickPicks()
        {
            if (Desk.Slot != seenSlot) { Deselected(); seenSlot = Desk.Slot; Refresh(); }
            if (perkPick && armed == SpacePick.None && (Manager == null || !Manager.LocalPickArmed))
            {
                perkPick = false;
                Desk.Banner = "";
            }
            if (armed != SpacePick.None && (Manager == null || !Manager.LocalPickArmed))
            {
                if (armed == SpacePick.Pad) PadMiss = "";
                // Esc, or someone else took the map: the pick and its ghost end.
                armed = SpacePick.None;
                Desk.Pick = SpacePick.None; Desk.Banner = ""; Desk.HasMove = false;
                Refresh();
            }
        }


        internal void Leave()
        {
            EndPicks();
            ClearConfirm();
            Desk.HasDraft = false;
            PadMiss = "";
            scrollTo = null;
        }

        private void Scroll()
        {
            if (scrollTo == null) return;
            RectTransform rect = scrollTo();
            scrollTo = null;
            ScrollRect sr = body.Content.GetComponentInParent<ScrollRect>();
            if (sr == null || sr.content != body.Content || sr.viewport == null) return;
            body.Relayout();
            float top = 0f;
            for (Transform t = rect; t != null && t != body.Content; t = t.parent)
                if (t is RectTransform r) top += -r.anchoredPosition.y;
            float max = Mathf.Max(0f, body.Content.rect.height - sr.viewport.rect.height);
            sr.StopMovement();
            body.Content.anchoredPosition = new Vector2(body.Content.anchoredPosition.x, Mathf.Clamp(top - 8f, 0f, max));
        }

        // ---- shared verbs --------------------------------------------------------------------------------------------------------

        /// <summary>RE-HOME: straight to the only pad with room, else a map pick of the pad.</summary>
        internal void Rehome(int slot)
        {
            Touch();
            if (!Linked || slot < 0) return;
            if (SpaceTabText.RehomeLock(F, slot, out int only).Length > 0) return;
            if (only >= 0) { Fronts.Rehome(slot, only); return; }
            if (Desk.Slot != slot) SelectSlot(slot);
            Arm(SpacePick.Rehome, "RE-HOME PAD", "RIGHT-CLICK A LIVE PAD WITH ROOM FOR " + SpaceTabText.Name(F, slot) + " · ESC CANCELS");
        }

        /// <summary>DODGE (second press): ±24 s, the direction that breaks an inbound conjunction, else whichever is possible.</summary>
        internal void Dodge(int slot)
        {
            Touch();
            if (!Linked || slot < 0 || slot >= SpaceDesk.Slots || SpaceTabText.DodgeLock(F, slot, Now).Length > 0) return;
            GeoBird g = F.Sat(slot).Geo;
            bool advance;
            bool threat = Ops.IncomingBird == slot && !Ops.IncomingClear;
            if (!(threat && AsatRules.TryDefenseRetime(g, Now, Ops.IncomingConjunctionAt, out advance)))
            {
                advance = GeoSpace.PlanRephase(g, Now, AsatRules.RetimeShift(true), out _) == GeoSpace.Refusal.None;
                if (!advance && GeoSpace.PlanRephase(g, Now, AsatRules.RetimeShift(false), out _) != GeoSpace.Refusal.None) return;
            }
            if (Confirm("DODGE" + slot)) Fronts.Dodge(slot, advance);
        }

        /// <summary>REBUILD a DOWN pad at its old spot (half price; a new spot is a full-price build).</summary>
        internal void Rebuild(int p)
        {
            Touch();
            if (!Linked || p < 0 || !SpaceTabText.RebuildText(F, p, Now, View.CostScale).StartsWith("REBUILD", StringComparison.Ordinal)) return;
            foreach (OpsSiteRow s in Ops.Sites)
            {
                if (s.Slot != p) continue;
                MapFrame frame = FrontController.Frame();
                Fronts.Queue(Front.Space, ProgrammeId.UplinkSite, (byte)(p + 1), true, frame.U(s.X), frame.V(s.Z));
                return;
            }
        }

        /// <summary>Front queue row of a pad build (Slot = pad) or a launch (Slot = satellite slot); false when none.</summary>
        internal bool QueueOf(ProgrammeId id, int slot, out FrontQueueView q) => QueueOf(View, id, slot, out q);

        internal static bool QueueOf(FrontRoomView v, ProgrammeId id, int slot, out FrontQueueView q)
        {
            for (int i = 0; v != null && i < v.Row.Queue.Count && i < v.Queue.Count; i++)
                if (v.Row.Queue[i].Id == id && v.Row.Queue[i].Slot == slot) { q = v.Queue[i]; return true; }
            q = default;
            return false;
        }

        internal static float Eta(in FrontQueueView q) => q.Building ? q.BuildLeft : q.BuildTotal;

        /// <summary>A NEXT-line ask: the draft plus the building pad's and the first queued launch's ETA.</summary>
        internal static SpaceAsk AskFor(FrontRoomView v, BirdKind kind, SatelliteBus bus, int padChoice)
        {
            float padEta = 0f, rowEta = 0f;
            int b = v.Slots.FirstPad(PadState.Building);
            if (b >= 0 && QueueOf(v, ProgrammeId.UplinkSite, b, out FrontQueueView pq)) padEta = Eta(pq);
            int r = v.Slots.FirstSat(SatPhase.Queued);
            if (r >= 0 && QueueOf(v, ProgrammeId.LaunchSatellite, r, out FrontQueueView lq)) rowEta = Eta(lq);
            return new SpaceAsk(kind, bus, padChoice, v.CostScale, padEta, rowEta);
        }

        // ---- paint --------------------------------------------------------------------------------------------------------------

        public void Paint(FrontRoomView v)
        {
            if (v == null) return;
            View = v;
            float now = v.Now;
            Stage = SpaceProgression.Stage(v.Slots, now);
            // S4's NEXT says "press AIM on it": select that satellite once on entering OPERATE (a deselect then stays).
            if (Stage == SpaceStage.Operate && seenStage != SpaceStage.Operate && Desk.Slot < 0 && Linked)
            {
                Desk.Slot = SpaceProgression.FirstLinked(v.Slots, now);
                if (Desk.Slot >= 0) Desk.Hostile = 0;
            }
            seenStage = Stage;
            if (Desk.Slot >= 0 && (!Linked || v.Slots.Sat(Desk.Slot).Phase == SatPhase.None))
            {
                if (SlotPick()) EndPicks();
                Desk.Slot = -1;
            }
            if (Desk.Hostile > 0 && !hostile.Has(Desk.Hostile)) Desk.Hostile = 0;
            if (Desk.Pad >= 0 && (!Linked || v.Slots.State(Desk.Pad) == PadState.None)) Desk.Pad = -1;
            for (int i = 0; i < SpaceDesk.Slots; i++) if (Linked && v.Slots.Sat(i).Phase == SatPhase.None) Desk.HasAim[i] = false;

            if (!sectionChosen && Linked && armed == SpacePick.None && !perkPick)
                OpenSection(v.Slots.FirstSat(SatPhase.Orbit) >= 0 ? Section.Orbit : v.Slots.LivePads > 0 ? Section.Launch : Section.Pads, false);

            band.Paint(v, Stage, Linked);
            wizard.Paint(v);
            header.Paint(v, wizard.Ask(v));
            pad.Paint(v);
            fleet.Paint(v);
            pads.Paint(v);
            hostile.Paint(v);
            Scroll();
        }
    }
}
