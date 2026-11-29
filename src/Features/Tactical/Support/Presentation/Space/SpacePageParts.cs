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
    // The OPS panel SPACE tab (design §4): header, S1 pad, launch wizard, fleet, pads, hostile space. This class owns the
    // selection, the map picks and the second-press confirms; the Tab* parts paint and call back into it.
    // Map picks go through SupportManager.ArmLocalPick (right-click completes, Esc cancels); with nothing armed the selected
    // satellite holds a default AIM pick so a right-click sets its aim.
    internal sealed class SpacePage
    {
        private const float ConfirmSeconds = 5f, DefaultRetrySeconds = 3f;

        internal readonly SupportManager Manager;
        internal readonly FrontController Fronts;
        internal readonly SpaceDesk Desk;
        internal readonly SpaceDownlink Downlink;
        private readonly Action<SupportActionId> perk;
        private readonly Action refresh, releaseMap;

        private readonly TabHeader header;
        private readonly TabPad pad;
        private readonly TabWizard wizard;
        private readonly TabFleet fleet;
        private readonly TabPads pads;
        private readonly TabHostile hostile;

        private SpacePick armed;
        private bool armedDefault, aimSuppressed, perkPick;
        private int seenSlot = -1;
        private SpaceStage seenStage;
        private float nextDefault, failedUntil;
        private string confirmKey = "";
        private float confirmUntil;
        private RectTransform scrollTo;
        private int scrollFrames;

        internal FrontRoomView View { get; private set; }
        internal SpaceFleet F => View.Slots;
        internal OpsStateData Ops => View.Ops;
        internal float Now => View.Now;
        internal SpaceStage Stage { get; private set; }
        internal int StepIndex { get; private set; }
        internal bool Linked => View != null && View.Ops != null;
        internal SpacePick Armed => armed;
        internal bool PickingPad => armed == SpacePick.Pad;

        /// <summary>Last refused pad spot (shown under the pad buttons until the next pick).</summary>
        internal string PadMiss = "";

        public SpacePage(AvFlow p, SupportManager manager, FrontController fronts, SpaceDesk desk, SpaceDownlink downlink,
            Action<SupportActionId> perk, Action refresh, Action releaseMap)
        {
            Manager = manager; Fronts = fronts; Desk = desk; Downlink = downlink;
            this.perk = perk; this.refresh = refresh; this.releaseMap = releaseMap;
            header = new TabHeader(p, this);
            pad = new TabPad(p, this);
            wizard = new TabWizard(p, this);
            fleet = new TabFleet(p, this);
            pads = new TabPads(p, this);
            hostile = new TabHostile(p, this);
        }

        internal void Refresh() => refresh?.Invoke();
        // Any press on the tab: also lifts the Esc hold on the default AIM pick.
        internal void Touch() { aimSuppressed = false; if (Fronts != null) Fronts.Touch(); }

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
        // MOVE ghost, RE-HOME pick, default AIM and confirms must not carry over to the new one.
        private void Deselected()
        {
            if (armed == SpacePick.Move || armed == SpacePick.Rehome || armedDefault) EndPicks();
            Desk.HasMove = false;
            if (Desk.Pick == SpacePick.Move) Desk.Pick = SpacePick.None;
            ClearConfirm();
            aimSuppressed = false;
        }

        internal void SelectPad(int p) { Touch(); Desk.Pad = Desk.Pad == p ? -1 : p; Refresh(); }

        internal void SelectHostile(int id)
        {
            Touch();
            if (id != Desk.Hostile) ClearConfirm();
            Desk.Hostile = id;
            Refresh();
        }

        // Map callbacks (via CallsPanel): select without toggling and scroll the card into view.
        internal void FocusSlot(int slot) { SelectSlot(slot); ScrollTo(fleet.RectOf(slot)); }
        internal void FocusPad(int p) { Touch(); Desk.Pad = p; Refresh(); ScrollTo(pads.RectOf(p)); }
        internal void FocusHostile(int id) { SelectHostile(id); ScrollTo(hostile.RectOf(id)); }

        private void ScrollTo(RectTransform rect)
        {
            scrollTo = rect;
            scrollFrames = 2; // after the flow has placed the newly expanded card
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
            bool again = armed == kind && !armedDefault;
            EndPicks();
            if (again) { Refresh(); return false; }
            releaseMap?.Invoke();
            if (Manager == null || !Manager.ArmLocalPick(label, q => Picked(kind, q))) { Refresh(); return false; }
            armed = kind; armedDefault = false; aimSuppressed = false;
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
            bool wasDefault = armedDefault;
            armed = SpacePick.None; armedDefault = false;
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
                    if (wasDefault) nextDefault = 0f;
                    break;
            }
            Refresh();
        }

        internal string MoveBanner() => "RIGHT-CLICK: NEW CROSSING FOR " + SpaceTabText.Name(F, Desk.Slot) + " · ESC CANCELS";

        /// <summary>Disarms our own pick (never someone else's) and drops the MOVE ghost.</summary>
        internal void EndPicks()
        {
            if (armed != SpacePick.None && Manager != null && Manager.LocalPickArmed) Manager.Disarm();
            armed = SpacePick.None; armedDefault = false;
            Desk.Pick = SpacePick.None; Desk.Banner = "";
            Desk.HasMove = false;
        }

        /// <summary>Perk button on a card: our default AIM would block the perk's own map pick.</summary>
        internal void FirePerk(SupportActionId id)
        {
            Touch();
            EndPicks(); // the perk arms its own map pick; the default AIM waits until it is gone
            perk?.Invoke(id);
            // The perk's own pick ignores the desk aim: say so on the map while it waits for a right-click.
            perkPick = Manager != null && Manager.LocalPickArmed;
            if (perkPick) Desk.Banner = "RIGHT-CLICK: ACTION TARGET · ESC CANCELS";
            Refresh();
        }

        // Every frame while the panel is installed.
        internal void Tick()
        {
            if (Time.unscaledTime < failedUntil) return;
            try { TickPicks(); }
            catch (Exception e)
            {
                failedUntil = Time.unscaledTime + 2f;
                Debug.LogException(e);
            }
        }

        private void TickPicks()
        {
            if (scrollFrames > 0 && --scrollFrames == 0) Scroll(scrollTo);
            if (Desk.Slot != seenSlot) { Deselected(); seenSlot = Desk.Slot; Refresh(); }
            if (perkPick && armed == SpacePick.None && (Manager == null || !Manager.LocalPickArmed))
            {
                perkPick = false;
                Desk.Banner = "";
            }
            if (armed != SpacePick.None && (Manager == null || !Manager.LocalPickArmed))
            {
                if (armed == SpacePick.Pad) PadMiss = "";
                // Esc, or someone else took the map: the pick and its ghost end; the default AIM waits for the next selection.
                armed = SpacePick.None; armedDefault = false;
                Desk.Pick = SpacePick.None; Desk.Banner = ""; Desk.HasMove = false;
                aimSuppressed = true;
                Refresh();
            }
            DefaultAim();
        }

        private void DefaultAim()
        {
            if (armed != SpacePick.None || aimSuppressed || Manager == null || View == null || !Desk.Active || Desk.Slot < 0) return;
            if (Time.unscaledTime < nextDefault || !DynamicMap.mapMaximized || (Fronts != null && Fronts.IsOpen)) return;
            if (Manager.LocalPickArmed || Manager.ArmedAction.HasValue || MapPicker.IsBusy || F.Sat(Desk.Slot).Phase != SatPhase.Orbit) return;
            nextDefault = Time.unscaledTime + DefaultRetrySeconds;
            string name = SpaceTabText.Name(F, Desk.Slot);
            if (!Manager.ArmLocalPick("AIM " + name, q => Picked(SpacePick.Aim, q))) return;
            armed = SpacePick.Aim; armedDefault = true;
            Desk.Pick = SpacePick.Aim;
            Desk.Banner = "RIGHT-CLICK: AIM " + name;
        }

        internal void Leave()
        {
            EndPicks();
            ClearConfirm();
            Desk.HasDraft = false;
            aimSuppressed = false;
            PadMiss = "";
        }

        private static void Scroll(RectTransform rect)
        {
            if (rect == null || !rect.gameObject.activeInHierarchy) return;
            ScrollRect sr = rect.GetComponentInParent<ScrollRect>();
            if (sr == null || sr.content == null || sr.viewport == null) return;
            float top = 0f;
            for (Transform t = rect; t != null && t != sr.content; t = t.parent)
                if (t is RectTransform r) top += -r.anchoredPosition.y;
            float max = Mathf.Max(0f, sr.content.rect.height - sr.viewport.rect.height);
            sr.StopMovement();
            sr.content.anchoredPosition = new Vector2(sr.content.anchoredPosition.x, Mathf.Clamp(top - 8f, 0f, max));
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
            // S4's NEXT says "right-click to aim": select that satellite once on entering OPERATE (a deselect then stays).
            if (Stage == SpaceStage.Operate && seenStage != SpaceStage.Operate && Desk.Slot < 0 && Linked)
            {
                Desk.Slot = SpaceProgression.FirstLinked(v.Slots, now);
                if (Desk.Slot >= 0) Desk.Hostile = 0;
            }
            seenStage = Stage;
            if (Desk.Slot >= 0 && (!Linked || v.Slots.Sat(Desk.Slot).Phase == SatPhase.None))
            {
                if (armed == SpacePick.Move || armed == SpacePick.Rehome || armedDefault) EndPicks();
                Desk.Slot = -1;
            }
            if (Desk.Hostile > 0 && !hostile.Has(Desk.Hostile)) Desk.Hostile = 0;
            if (Desk.Pad >= 0 && (!Linked || v.Slots.State(Desk.Pad) == PadState.None)) Desk.Pad = -1;
            for (int i = 0; i < SpaceDesk.Slots; i++) if (Linked && v.Slots.Sat(i).Phase == SatPhase.None) Desk.HasAim[i] = false;

            wizard.Paint(v);
            StepIndex = SpaceTabText.Step(Stage, v.Slots, wizard.DrivePicked, wizard.PayloadPicked);
            header.Paint(v, wizard.Ask(v));
            pad.Paint(v);
            fleet.Paint(v);
            pads.Paint(v);
            hostile.Paint(v);
        }
    }
}
