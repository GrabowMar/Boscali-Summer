using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal sealed class DroneMfdPanel : MfdPage
{
    private const int MaxRosterRows = 6;
    private readonly Dictionary<int, Unit> rosterTracks = new Dictionary<int, Unit>();
    private AvSection rosterSection, feedSection, remoteSection;
    private VanillaMfdRebuild.InlineChip headerChip;
    private AvMetric[] tiles;
    private DroneRosterPart roster;
    private AirframeStatusCard airframeCard;
    private GcsStandbyScopeCard standbyScope;
    private CarrierPlatformsCard carrierCard;
    private AvNote remoteStatus;
    private ActionBarPart actionBar;
    private OpticsBarPart opticsBar;
    private ShareRowCard shareCard;
    private AvCard remoteCard;
    private AvButtons remote;
    private AvControl locate, pilot, look, zoom, weapon, target, chase;
    private VanillaMfdRebuild.PillSwitch hudSwitch, shareSwitch;
    private FeedPicture feed;
    private int lastSelection = -1;

    public DroneMfdPanel() : base(MfdSlots.Drones, "Drones", "BoscaliDrones.Screen", false, MfdMount.Host, (AvIcon.Drone, "Drones"))
    {
        Rail = new MfdRailInfo("Drones", AvIcon.Drone, MfdRailGroup.Map, 3);
    }

    internal static int IndexOf(Unit track)
    {
        if (!AircraftCapabilityState.Drones.Available || track == null || track.disabled) return -1;
        for (int i = 0; i < AircraftCapabilityState.Drones.Linkable; i++)
            if (AircraftCapabilityState.Drones.Track(i) == track) return i;
        return -1;
    }

    internal static void OpenTrack(Unit track)
    {
        if (!AircraftCapabilityState.Drones.Available) return;
        int index = IndexOf(track);
        if (index < 0) return;
        AircraftCapabilityState.Drones.Link(index);
        AvConsole.Open(MfdSlots.Drones, "Drones");
    }

    protected override float RefreshInterval => 0f;
    public override bool Enabled => AircraftCapabilityState.Drones.Available &&
        MissionProfile.AllowsModule("command") &&
        (CommandSettings.Current == null || CommandSettings.Current.Enabled.Value);

    protected override void Clear()
    {
        feed = null;
        tiles = null;
        airframeCard = null;
        standbyScope = null;
        carrierCard = null;
        lastSelection = -1;
        rosterTracks.Clear();
    }

    protected override void Tick()
    {
        if (Console != null && Console.Root.gameObject.activeInHierarchy && feed != null && feed.Shown && AircraftCapabilityState.Drones.Available)
            feed.Show(AircraftCapabilityState.Drones.WantFeed());
    }

    protected override void OnInstalled() => Refresh();

    protected override void Compose(AvConsole console)
    {
        headerChip = new VanillaMfdRebuild.InlineChip(console.Root, "0 airborne");
        console.HeaderRight(headerChip, 140f);
        tiles = console.Metrics("Airborne", "Bays", "Link");
        for (int i = 0; i < tiles.Length; i++) tiles[i].Set("—", "", 0f, AvState.Inert);

        AvFlow page = console.Page(0);
        rosterSection = page.Section(AvIcon.ListDetails, "Airborne");
        roster = page.Add(new DroneRosterPart(page.Content, Link, page.RequestRelayout));
        airframeCard = page.Add(new AirframeStatusCard(page.Content));
        standbyScope = page.Add(new GcsStandbyScopeCard(page.Content));
        carrierCard = page.Add(new CarrierPlatformsCard(page.Content));

        feedSection = page.Section(AvIcon.Camera, "Sensor");
        feed = page.Add(new FeedPicture(page.Content));

        opticsBar = page.Add(new OpticsBarPart(page.Content,
            () => { AircraftCapabilityState.Drones.ToggleLook(); Refresh(); },
            () => { AircraftCapabilityState.Drones.CycleZoom(); Refresh(); },
            () => { AircraftCapabilityState.Drones.ToggleFeed(); Refresh(); }));
        look = opticsBar.LookButton;
        zoom = opticsBar.ZoomButton;
        hudSwitch = opticsBar.HudSwitch;

        actionBar = page.Add(new ActionBarPart(page.Content, Locate, Pilot));
        locate = actionBar.LocateButton;
        pilot = actionBar.PilotButton;
        locate.Help = "Center the tactical map on the selected drone.";

        remoteSection = page.Section(AvIcon.Pilot, "Remote flight");
        remoteCard = page.Add(new AvCard(page.Content, console.Ticker, page.Inner, brackets: false));
        remoteStatus = remoteCard.Flow.Add(new AvNote(remoteCard.Flow.Content));
        remote = remoteCard.Flow.Buttons(
            new AvControl.Spec("Switch weapon", () => { AircraftCapabilityState.Drones.PilotSwitchWeapon(); Refresh(); }, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec("Next target", () => { AircraftCapabilityState.Drones.PilotNextTarget(); Refresh(); }, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec("Chase view", () => { AircraftCapabilityState.Drones.PilotSwitchView(); Refresh(); }, AvButtonStyle.Toggle, AvIcon.Eye));
        weapon = remote.Controls[0];
        target = remote.Controls[1];
        chase = remote.Controls[2];
        weapon.Help = "Switch between the drone's cannon and its missiles.";
        target.Help = "Step to the next target off the nose. Past the last one the drone picks automatically again.";
        chase.Help = "Fly from behind the drone instead of its nose camera.";

        shareCard = page.Add(new ShareRowCard(page.Content, Share));
        shareSwitch = shareCard.Switch;
        shareSwitch.Help = "Allow teammates to pilot this drone. Press again to make it private.";

        console.Orders(0, "Select a drone track to inspect its sensor feed, share with teammates, or take remote control.");
        console.Ticker.Add(0, AvTickRate.Fast, Refresh);
    }

    private void Link(int index)
    {
        if (!AircraftCapabilityState.Drones.Available || !rosterTracks.TryGetValue(index, out Unit track)) return;
        index = IndexOf(track);
        if (index < 0) return;
        AircraftCapabilityState.Drones.Link(index);
        Refresh();
    }

    private static void Locate()
    {
        if (!AircraftCapabilityState.Drones.Available || AircraftCapabilityState.Drones.LinkedIndex < 0) return;
        Unit track = AircraftCapabilityState.Drones.Track(AircraftCapabilityState.Drones.LinkedIndex);
        if (MapFocus.ToAirTrack(track, true)) MfdMapInteractions.Echo(AircraftCapabilityState.Drones.Name(AircraftCapabilityState.Drones.LinkedIndex));
    }

    private void Pilot()
    {
        if (!AircraftCapabilityState.Drones.Available) return;
        if (AircraftCapabilityState.Drones.Piloting) AircraftCapabilityState.Drones.StopPiloting();
        else if (AircraftCapabilityState.Drones.CanPilot(AircraftCapabilityState.Drones.LinkedIndex))
            AircraftCapabilityState.Drones.Pilot(AircraftCapabilityState.Drones.LinkedIndex);
        Refresh();
    }

    private void Share()
    {
        if (!AircraftCapabilityState.Drones.Available || !AircraftCapabilityState.Drones.Owns(AircraftCapabilityState.Drones.LinkedIndex)) return;
        AircraftCapabilityState.Drones.ToggleShare(AircraftCapabilityState.Drones.LinkedIndex);
        Refresh();
    }

    public override void Refresh()
    {
        AvConsole console = Console;
        if (console == null || feed == null || !AircraftCapabilityState.Drones.Available) return;
        int selected = AircraftCapabilityState.Drones.LinkedIndex;
        bool linked = selected >= 0;
        bool own = linked && AircraftCapabilityState.Drones.Owns(selected);
        bool shared = linked && AircraftCapabilityState.Drones.IsShared(selected);
        bool piloting = AircraftCapabilityState.Drones.Piloting;
        int linkable = AircraftCapabilityState.Drones.Linkable;
        bool hasBay = AircraftCapabilityState.CarrierBay.TryRead(out CarrierBayStatus bayStatus);
        bool hasTactical = AircraftCapabilityState.Drones.HasTacticalDrones;
        bool airframeHasDrones = hasBay || hasTactical || AircraftCapabilityState.Drones.Ready > 0;

        headerChip.Set(linkable == 0 ? "No drones" : AvNum.Fixed(linkable, 0) + " airborne",
            linkable > 0 ? AvState.Ready : AvState.Inert);

        if (tiles != null && tiles.Length >= 3)
        {
            tiles[0].Set(AvNum.Fixed(linkable, 0), "", linkable > 0 ? 1f : 0f, linkable > 0 ? AvState.Ready : AvState.Inert);
            string bayText = hasBay ? (!string.IsNullOrEmpty(bayStatus.Slots) ? bayStatus.Slots : "Ready")
                : hasTactical ? "Fitted" : "None";
            tiles[1].Set(bayText, "", airframeHasDrones ? 1f : 0f, airframeHasDrones ? AvState.Ready : AvState.Inert);
            string linkText = piloting ? "PILOT" : linked ? "LOCKED" : linkable > 0 ? "READY" : "IDLE";
            AvState linkState = piloting ? AvState.Caution : linked ? AvState.Ready : linkable > 0 ? AvState.Info : AvState.Inert;
            tiles[2].Set(linkText, "", piloting || linked ? 1f : linkable > 0 ? 0.5f : 0f, linkState);
        }

        roster.SetShown(linkable > 0);
        if (airframeCard != null)
        {
            airframeCard.SetShown(!linked);
            if (!linked) airframeCard.Set(linkable, airframeHasDrones);
        }
        if (standbyScope != null)
        {
            standbyScope.SetShown(!linked);
            if (!linked) standbyScope.Set(linkable, airframeHasDrones);
        }
        if (carrierCard != null)
        {
            carrierCard.SetShown(!linked && !airframeHasDrones);
        }

        feedSection.SetShown(linked);
        feed.SetShown(linked);
        opticsBar.SetShown(linked);
        actionBar.SetShown(linked || piloting);
        shareCard.SetShown(linked);

        Unit selTrack = linked ? AircraftCapabilityState.Drones.Track(selected) : null;
        locate.Interactable = linked && selTrack != null;
        string blocked = piloting || !linked ? null : AircraftCapabilityState.Drones.PilotBlock(selected);
        pilot.Interactable = piloting || (linked && blocked == null);
        pilot.Label = piloting ? "Return to aircraft" : "Take control";
        string pilotHelp = piloting ? "Give the drone back to its automatic flight logic."
            : blocked != null ? "Unavailable: " + blocked.ToLowerInvariant() + "."
            : "Fly the selected drone with your normal aircraft controls.";
        if (pilot.Help != pilotHelp) pilot.Help = pilotHelp;

        remoteSection.SetShown(piloting);
        remoteCard.SetShown(piloting);
        if (piloting)
        {
            string armed = AircraftCapabilityState.Drones.PilotWeapon, aimed = AircraftCapabilityState.Drones.PilotTarget;
            remoteStatus.Set((armed.Length > 0 ? armed : "Unarmed") +
                (AircraftCapabilityState.Drones.PilotCanTarget ? "  ·  Target " + (aimed.Length > 0 ? aimed : "auto, none on the nose") : ""));
            weapon.Interactable = AircraftCapabilityState.Drones.PilotCanSwitchWeapon;
            target.Interactable = AircraftCapabilityState.Drones.PilotCanTarget;
            chase.Latched = AircraftCapabilityState.Drones.PilotChase;
        }

        if (linked)
        {
            string name = AircraftCapabilityState.Drones.Name(selected);
            shareCard.SetDrone(name, own, shared);
            look.Interactable = zoom.Interactable = true;
            hudSwitch.Interactable = true;
            look.Label = "View · " + AircraftCapabilityState.Drones.LookWord;
            zoom.Label = "Zoom · " + AircraftCapabilityState.Drones.ZoomWord;
            hudSwitch.On = AircraftCapabilityState.Drones.FeedShown;
            feed.SetTelemetry(
                AircraftCapabilityState.Drones.LookWord + " · " + AircraftCapabilityState.Drones.ZoomWord,
                name, selTrack, piloting);
            feedSection.SetCaption(name);
        }
        else
        {
            feedSection.SetCaption("no selection");
        }

        rosterSection.SetCaption(linkable == 0 ? "none" : AvNum.Fixed(linkable, 0) + " linked");
        rosterTracks.Clear();
        for (int i = 0; i < linkable; i++) rosterTracks[i] = AircraftCapabilityState.Drones.Track(i);
        roster.Bind(linkable, selected, lastSelection != selected);
        lastSelection = selected;

        console.Footer.Set(piloting ? "Remote flight active"
            : blocked != null ? "Cannot take control: " + blocked
            : linked ? AircraftCapabilityState.Drones.State(selected)
            : "");
    }

    private sealed class DroneRosterPart : AvPart
    {
        private const float RowH = 48f, PagerH = 26f;
        private readonly AvFrame frame;
        private readonly RowView[] rows = new RowView[MaxRosterRows];
        private readonly TMP_Text pageLabel;
        private readonly AvControl prevBtn, nextBtn;
        private readonly Action<int> onPick;
        private readonly Action relayout;
        private int pageIndex, totalCount, visibleCount;

        private sealed class RowView : MonoBehaviour, IPointerClickHandler
        {
            public AvFrame Back;
            public Image Rule;
            public VanillaMfdRebuild.App6Graphic Shape;
            public TMP_Text Name, Telemetry;
            public VanillaMfdRebuild.InlineChip Chip;
            public int Index;
            public bool Selected;
            public Action<int> Clicked;

            public void OnPointerClick(PointerEventData _) => Clicked?.Invoke(Index);
        }

        public DroneRosterPart(RectTransform parent, Action<int> onPick, Action relayout)
        {
            this.onPick = onPick;
            this.relayout = relayout;
            Rect = AvLay.Child(parent, "DroneRoster");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            for (int i = 0; i < MaxRosterRows; i++)
            {
                RectTransform r = AvLay.Child(Rect, "Drone " + i);
                AvFrame back = AvFrame.Add(r, "Back", default);
                back.Radius = 0f; back.Stroke = 0f; back.Bracket = 0f;
                back.raycastTarget = true;
                AvLay.Fill(back.rectTransform);
                RowView row = r.gameObject.AddComponent<RowView>();
                row.Back = back;
                row.Rule = AvLay.Solid(r, "Rule", VanillaMfdRebuild.GlassKit.Hairline());
                row.Shape = VanillaMfdRebuild.App6Graphic.Make(r, "App6", VanillaMfdRebuild.App6Kind.Friendly);
                row.Name = AvText.Make(r, "Name", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                row.Telemetry = AvText.Make(r, "Telemetry", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
                row.Chip = new VanillaMfdRebuild.InlineChip(r);
                AvText.Fit(row.Name, false);
                AvText.Fit(row.Telemetry, false);
                rows[i] = row;
                AvLay.Show(r, false);
                AvHelpTip.Attach(back.gameObject, "Select this drone for the sensor and flight controls.");
            }

            prevBtn = AvControl.Make(Rect, new AvControl.Spec("‹ Prev", () => Step(-1), AvButtonStyle.Default), "sm");
            pageLabel = AvText.Make(Rect, "Page", AvTextRole.Micro, "", TextAlignmentOptions.Center);
            nextBtn = AvControl.Make(Rect, new AvControl.Spec("Next ›", () => Step(1), AvButtonStyle.Default), "sm");
            AvLay.Show(prevBtn.Rect, false);
            AvLay.Show(pageLabel.rectTransform, false);
            AvLay.Show(nextBtn.Rect, false);
            Restyle();
        }

        private void Step(int delta)
        {
            int pages = Mathf.Max(1, Mathf.CeilToInt(totalCount / (float)MaxRosterRows));
            int next = Mathf.Clamp(pageIndex + delta, 0, pages - 1);
            if (next == pageIndex) return;
            pageIndex = next;
            relayout?.Invoke();
        }

        public void Bind(int count, int selectedIndex, bool revealSelected)
        {
            int prevVisible = visibleCount;
            totalCount = count;
            int pages = Mathf.Max(1, Mathf.CeilToInt(totalCount / (float)MaxRosterRows));
            if (revealSelected && selectedIndex >= 0 && selectedIndex < totalCount)
                pageIndex = selectedIndex / MaxRosterRows;
            if (pageIndex >= pages) pageIndex = pages - 1;
            int start = pageIndex * MaxRosterRows;
            visibleCount = Mathf.Clamp(totalCount - start, 0, MaxRosterRows);

            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            bool hasOwn = hud != null && hud.aircraft != null;
            GlobalPosition own = hasOwn ? hud.aircraft.GlobalPosition() : default;
            Color picked = VanillaMfdRebuild.GlassKit.Picked();
            Color raised = VanillaMfdRebuild.GlassKit.Raised();
            Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
            Color friendly = VanillaMfdRebuild.GlassKit.FriendlyBlue();

            for (int i = 0; i < MaxRosterRows; i++)
            {
                RowView row = rows[i];
                bool active = i < visibleCount;
                AvLay.Show((RectTransform)row.transform, active);
                if (!active) continue;
                int idx = start + i;
                bool sel = idx == selectedIndex;
                row.Index = idx;
                row.Selected = sel;
                row.Clicked = onPick;
                row.Back.Paint(sel ? raised : Color.clear, Color.clear);
                row.Back.SetLeftBar(sel ? 3f : 0f, picked);
                row.Shape.color = friendly;
                row.Name.text = AircraftCapabilityState.Drones.Name(idx);
                row.Name.color = sel ? picked : ink;

                string state = AircraftCapabilityState.Drones.State(idx);
                Unit trk = AircraftCapabilityState.Drones.Track(idx);
                if (trk != null && !trk.disabled)
                {
                    GlobalPosition pos = trk.GlobalPosition();
                    string alt = AvNum.Fixed(Mathf.Max(0f, pos.y), 0) + " m";
                    if (hasOwn)
                    {
                        float km = FastMath.Distance(own, pos) / 1000f;
                        row.Telemetry.text = (float.IsFinite(km) ? AvNum.Fixed(km, 1) + " km · " : "") + alt +
                            (string.IsNullOrEmpty(state) ? "" : " · " + state);
                    }
                    else
                    {
                        row.Telemetry.text = alt + (string.IsNullOrEmpty(state) ? "" : " · " + state);
                    }
                }
                else
                {
                    row.Telemetry.text = state;
                }

                bool ownDrone = AircraftCapabilityState.Drones.Owns(idx);
                bool shared = ownDrone && AircraftCapabilityState.Drones.IsShared(idx);
                row.Chip.Set(ownDrone ? (shared ? "Shared" : "Private") : "Team",
                    ownDrone ? (shared ? AvState.Ready : AvState.Inert) : AvState.Info,
                    showDot: false, selectedAccent: sel);
            }

            bool paged = totalCount > MaxRosterRows;
            AvLay.Show(prevBtn.Rect, paged);
            AvLay.Show(pageLabel.rectTransform, paged);
            AvLay.Show(nextBtn.Rect, paged);
            if (paged)
            {
                pageLabel.text = (pageIndex + 1) + " / " + pages;
                prevBtn.Interactable = pageIndex > 0;
                nextBtn.Interactable = pageIndex < pages - 1;
            }
            if (visibleCount != prevVisible) relayout?.Invoke();
        }

        public override float Measure(float width) =>
            (visibleCount == 0 ? 0f : visibleCount * RowH) + (totalCount > MaxRosterRows ? PagerH + 6f : 0f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float bodyH = visibleCount * RowH;
            AvLay.Place(frame.rectTransform, 0f, 0f, s.W, bodyH);
            for (int i = 0; i < visibleCount; i++)
            {
                RowView row = rows[i];
                float y = i * RowH;
                AvLay.Place((RectTransform)row.transform, 0f, y, s.W, RowH);
                AvLay.Place(row.Rule.rectTransform, 10f, RowH - 1f, s.W - 20f, 1f);
                row.Rule.gameObject.SetActive(i < visibleCount - 1);
                AvLay.Place(row.Shape.rectTransform, 12f, (RowH - 14f) * 0.5f, 16f, 14f);
                float cw = row.Chip.PreferredWidth();
                row.Chip.Place(new AvSlot(s.W - cw - 10f, (RowH - 22f) * 0.5f, cw, 22f));
                float textW = Mathf.Max(80f, s.W - 36f - cw - 18f);
                AvLay.Place(row.Name, 36f, 6f, textW, 18f);
                AvLay.Place(row.Telemetry, 36f, 25f, textW, 16f);
            }
            if (totalCount > MaxRosterRows)
            {
                float py = bodyH + 6f;
                AvLay.Place(prevBtn.Rect, 0f, py, 68f, PagerH);
                AvLay.Place(pageLabel, 72f, py, s.W - 144f, PagerH);
                AvLay.Place(nextBtn.Rect, s.W - 68f, py, 68f, PagerH);
            }
        }

        public override void Restyle()
        {
            frame.Paint(VanillaMfdRebuild.GlassKit.Card(), Color.clear);
            Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
            Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
            Color picked = VanillaMfdRebuild.GlassKit.Picked();
            Color raised = VanillaMfdRebuild.GlassKit.Raised();
            Color hair = VanillaMfdRebuild.GlassKit.Hairline();
            for (int i = 0; i < MaxRosterRows; i++)
            {
                rows[i].Back.Paint(rows[i].Selected ? raised : Color.clear, Color.clear);
                rows[i].Back.SetLeftBar(rows[i].Selected ? 3f : 0f, picked);
                rows[i].Name.color = rows[i].Selected ? picked : ink;
                rows[i].Telemetry.color = sub;
                rows[i].Rule.color = hair;
                rows[i].Chip.Restyle();
            }
            pageLabel.color = sub;
            prevBtn.Restyle();
            nextBtn.Restyle();
        }
    }

    private sealed class OpticsBarPart : AvPart
    {
        private const float RowH = 28f, Gap = 6f;
        private readonly TMP_Text hudLabel;
        public readonly AvControl LookButton, ZoomButton;
        public readonly VanillaMfdRebuild.PillSwitch HudSwitch;

        public OpticsBarPart(RectTransform parent, Action onLook, Action onZoom, Action onHud)
        {
            Rect = AvLay.Child(parent, "OpticsBar");
            LookButton = AvControl.Make(Rect, new AvControl.Spec("View · TV", onLook, AvButtonStyle.Default, AvIcon.Eye));
            ZoomButton = AvControl.Make(Rect, new AvControl.Spec("Zoom · 1×", onZoom, AvButtonStyle.Default, AvIcon.Maximize));
            hudLabel = AvText.Make(Rect, "HudLabel", AvTextRole.ProseSmall, "HUD feed", TextAlignmentOptions.MidlineRight);
            HudSwitch = new VanillaMfdRebuild.PillSwitch(Rect, onHud, "Show or hide the selected drone's picture on the flight HUD.");
            Restyle();
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float lw = Mathf.Clamp(LookButton.PreferredWidth, 84f, 128f);
            float zw = Mathf.Clamp(ZoomButton.PreferredWidth, 84f, 128f);
            AvLay.Place(LookButton.Rect, 0f, 0f, lw, RowH);
            AvLay.Place(ZoomButton.Rect, lw + Gap, 0f, zw, RowH);
            float sw = VanillaMfdRebuild.PillSwitch.SwitchW;
            HudSwitch.Place(new AvSlot(s.W - sw, (RowH - VanillaMfdRebuild.PillSwitch.SwitchH) * 0.5f, sw, VanillaMfdRebuild.PillSwitch.SwitchH));
            AvLay.Place(hudLabel, lw + zw + Gap * 2f, 0f, Mathf.Max(40f, s.W - sw - 8f - lw - zw - Gap * 2f), RowH);
        }

        public override void Restyle()
        {
            LookButton.Restyle();
            ZoomButton.Restyle();
            HudSwitch.Restyle();
            hudLabel.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
        }
    }

    private sealed class ActionBarPart : AvPart
    {
        private const float RowH = 32f, Gap = 6f;
        public readonly AvControl LocateButton, PilotButton;

        public ActionBarPart(RectTransform parent, Action onLocate, Action onPilot)
        {
            Rect = AvLay.Child(parent, "ActionBar");
            LocateButton = AvControl.Make(Rect, new AvControl.Spec("Locate", onLocate, AvButtonStyle.Default, AvIcon.Focus2));
            PilotButton = AvControl.Make(Rect, new AvControl.Spec("Take control", onPilot, AvButtonStyle.Primary, AvIcon.Pilot));
            Restyle();
        }

        public override float Measure(float width) => RowH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float lw = Mathf.Clamp(LocateButton.PreferredWidth, 92f, 124f);
            AvLay.Place(LocateButton.Rect, 0f, 0f, lw, RowH);
            AvLay.Place(PilotButton.Rect, lw + Gap, 0f, Mathf.Max(100f, s.W - lw - Gap), RowH);
        }

        public override void Restyle()
        {
            LocateButton.Restyle();
            PilotButton.Restyle();
        }
    }

    private sealed class ShareRowCard : AvPart
    {
        private const float Height = 48f;
        private readonly AvFrame frame;
        private readonly TMP_Text title, subtitle;
        public readonly VanillaMfdRebuild.PillSwitch Switch;

        public ShareRowCard(RectTransform parent, Action onShare)
        {
            Rect = AvLay.Child(parent, "ShareCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            title = AvText.Make(Rect, "Title", AvTextRole.Prose, "Share with team", TextAlignmentOptions.MidlineLeft);
            subtitle = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, "Teammates see this drone in their list", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(subtitle, false);
            Switch = new VanillaMfdRebuild.PillSwitch(Rect, onShare);
            Restyle();
        }

        public void SetDrone(string name, bool own, bool shared)
        {
            Switch.Interactable = own;
            Switch.On = shared;
            subtitle.text = !own ? "Shared by teammate"
                : string.IsNullOrEmpty(name) ? "Teammates see this drone in their list"
                : "Teammates see " + name + " in their list";
        }

        public override float Measure(float width) => Height;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float sw = VanillaMfdRebuild.PillSwitch.SwitchW;
            float textW = Mathf.Max(80f, s.W - 24f - sw - 12f);
            AvLay.Place(title, 12f, 7f, textW, 18f);
            AvLay.Place(subtitle, 12f, 25f, textW, 16f);
            Switch.Place(new AvSlot(s.W - 12f - sw, (s.H - VanillaMfdRebuild.PillSwitch.SwitchH) * 0.5f, sw, VanillaMfdRebuild.PillSwitch.SwitchH));
        }

        public override void Restyle()
        {
            frame.Paint(VanillaMfdRebuild.GlassKit.Card(), Color.clear);
            title.color = AvStyleHost.FuiInk("ink", AvInk.Ink);
            subtitle.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
            Switch.Restyle();
        }
    }

    private sealed class FeedPicture : AvPart
    {
        private readonly AvFrame frame;
        private readonly RawImage picture;
        private readonly TMP_Text idle, topLeft, topRight, bottomLeft, bottomRight;
        private readonly Image[] reticle = new Image[10];

        internal FeedPicture(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "DroneFeed");
            frame = AvFrame.Add(Rect, "Back", default);
            frame.Radius = 4f; frame.Stroke = 1f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            picture = new GameObject("Picture", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<RawImage>();
            picture.rectTransform.SetParent(Rect, false);
            picture.raycastTarget = false;
            AvLay.Fill(picture.rectTransform);
            for (int i = 0; i < reticle.Length; i++)
            {
                reticle[i] = AvLay.Solid(Rect, "Reticle " + i, Color.white);
                reticle[i].raycastTarget = false;
            }
            idle = AvText.Make(Rect, "Idle", AvTextRole.DataSmall, "No signal", TextAlignmentOptions.Center);
            AvLay.Fill(idle.rectTransform);
            topLeft = AvText.Make(Rect, "TL", AvTextRole.DataSmall, "", TextAlignmentOptions.TopLeft);
            topRight = AvText.Make(Rect, "TR", AvTextRole.DataSmall, "", TextAlignmentOptions.TopRight);
            bottomLeft = AvText.Make(Rect, "BL", AvTextRole.DataSmall, "", TextAlignmentOptions.BottomLeft);
            bottomRight = AvText.Make(Rect, "BR", AvTextRole.DataSmall, "", TextAlignmentOptions.BottomRight);
            topLeft.raycastTarget = topRight.raycastTarget = bottomLeft.raycastTarget = bottomRight.raycastTarget = false;
            Restyle();
        }

        internal void SetTelemetry(string optics, string name, Unit track, bool piloting)
        {
            topLeft.text = optics ?? "";
            if (track != null && !track.disabled)
            {
                GlobalPosition pos = track.GlobalPosition();
                topRight.text = name + " · " + AvNum.Fixed(Mathf.Max(0f, pos.y), 0) + " m";
                bottomLeft.text = VanillaMfdRebuild.GlassKit.FormatGridFix(SceneSingleton<DynamicMap>.i, pos);
            }
            else
            {
                topRight.text = name ?? "";
                bottomLeft.text = "—";
            }
            bottomRight.text = piloting ? "PILOT" : "AUTO";
            bottomRight.color = piloting ? VanillaMfdRebuild.GlassKit.Select() : AvInk.State(AvState.Ready);
        }

        internal void Show(Texture texture)
        {
            if (picture.texture != texture) picture.texture = texture;
            picture.enabled = texture != null;
            AvBind.Active(idle, texture == null);
        }

        public override float Measure(float width) => Mathf.Round(width * 9f / 16f);

        public override void Place(AvSlot s)
        {
            base.Place(s);
            const float pad = 10f, bw = 12f, bt = 1f;
            float cx = s.W * 0.5f, cy = s.H * 0.5f;
            // 4 corner bracket pairs (0..7)
            AvLay.Place(reticle[0].rectTransform, pad, pad, bw, bt);
            AvLay.Place(reticle[1].rectTransform, pad, pad, bt, bw);
            AvLay.Place(reticle[2].rectTransform, s.W - pad - bw, pad, bw, bt);
            AvLay.Place(reticle[3].rectTransform, s.W - pad - bt, pad, bt, bw);
            AvLay.Place(reticle[4].rectTransform, pad, s.H - pad - bt, bw, bt);
            AvLay.Place(reticle[5].rectTransform, pad, s.H - pad - bw, bt, bw);
            AvLay.Place(reticle[6].rectTransform, s.W - pad - bw, s.H - pad - bt, bw, bt);
            AvLay.Place(reticle[7].rectTransform, s.W - pad - bt, s.H - pad - bw, bt, bw);
            // Center crosshair (8..9)
            AvLay.Place(reticle[8].rectTransform, cx - 10f, cy, 20f, 1f);
            AvLay.Place(reticle[9].rectTransform, cx, cy - 10f, 1f, 20f);

            float half = Mathf.Max(60f, s.W * 0.5f - pad);
            AvLay.Place(topLeft, pad, pad + 3f, half, 18f);
            AvLay.Place(topRight, s.W - pad - half, pad + 3f, half, 18f);
            AvLay.Place(bottomLeft, pad, s.H - pad - 21f, half, 18f);
            AvLay.Place(bottomRight, s.W - pad - half, s.H - pad - 21f, half, 18f);
        }

        public override void Restyle()
        {
            frame.Paint(VanillaMfdRebuild.GlassKit.Sunken(), VanillaMfdRebuild.GlassKit.Hairline());
            idle.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
            Color hudInk = AvStyleHost.FuiInk("ink", AvInk.Ink).WithAlpha(0.85f);
            topLeft.color = topRight.color = bottomLeft.color = hudInk;
            Color retCol = VanillaMfdRebuild.GlassKit.Select().WithAlpha(0.45f);
            for (int i = 0; i < reticle.Length; i++) reticle[i].color = retCol;
        }
    }

    private sealed class AirframeStatusCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, IconSize = 18f, TextGap = 10f;
        private readonly AvFrame frame;
        private readonly TMP_Text icon, headline, detail;
        private int mode = -1;
        private int styledGen = -1;

        public AirframeStatusCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "AirframeStatusCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            icon = AvIcons.Make(Rect, AvIcon.Plane, IconSize, Color.white);
            headline = AvText.Make(Rect, "Headline", AvTextRole.Head, "No drone bays fitted on current airframe", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headline, false);
            detail = AvText.Make(Rect, "Detail", AvTextRole.ProseSmall,
                "Team-shared airborne drones still appear here when teammates share a link.", TextAlignmentOptions.TopLeft, true);

            AvHelpTip.Attach(frame.gameObject, "Airframe drone bay capability and datalink status.", headline);
            Restyle();
        }

        public void Set(int linkable, bool airframeHasDrones)
        {
            int nextMode = linkable > 0 ? 2 : airframeHasDrones ? 1 : 0;
            if (mode == nextMode) return;
            mode = nextMode;

            if (nextMode == 2)
            {
                AvIcons.Set(icon, AvIcon.Drone, IconSize);
                AvText.Set(headline, "Select a drone track");
                AvText.Set(detail, "Pick an airborne or shared drone above to view its sensor feed and controls.");
            }
            else if (nextMode == 1)
            {
                AvIcons.Set(icon, AvIcon.Drone, IconSize);
                AvText.Set(headline, "Drone bays ready · 0 airborne");
                AvText.Set(detail, "Launch drones from your wing bays or pick a shared teammate track when airborne.");
            }
            else
            {
                AvIcons.Set(icon, AvIcon.Plane, IconSize);
                AvText.Set(headline, "No drone bays fitted on current airframe");
                AvText.Set(detail, "Team-shared airborne drones still appear here when teammates share a link.");
            }
            styledGen = -1;
            Restyle();
            Changed();
        }

        public override float Measure(float width)
        {
            float tx = PadX + IconSize + TextGap;
            float textW = Mathf.Max(80f, width - tx - PadX);
            float h = 18f + 2f + AvText.Height(detail, textW);
            return Mathf.Max(56f, h + 2f * PadY);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tx = PadX + IconSize + TextGap;
            float textW = Mathf.Max(80f, s.W - tx - PadX);
            float dh = AvText.Height(detail, textW);
            float contentH = 18f + 2f + dh;
            float top = (s.H - contentH) * 0.5f;
            AvLay.Place(icon.rectTransform, PadX, top + (18f - IconSize) * 0.5f, IconSize, IconSize);
            AvLay.Place(headline.rectTransform, tx, top, textW, 18f);
            AvLay.Place(detail.rectTransform, tx, top + 20f, textW, dh);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;

            frame.Paint(VanillaMfdRebuild.GlassKit.Card(), Color.clear);
            Color iconCol = mode == 2 ? AvInk.State(AvState.Ready)
                : mode == 1 ? AvInk.State(AvState.Info)
                : AvInk.Muted;
            icon.color = iconCol;
            headline.color = AvStyleHost.FuiInk("ink", AvInk.Ink);
            detail.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
        }
    }

    private sealed class GcsStandbyScopeCard : AvPart
    {
        private const float Height = 196f, Pad = 12f, BusH = 22f, BusGap = 6f;
        private readonly AvFrame frame;
        private readonly AvVector scopeVector;
        private readonly TMP_Text headerLeft, headerRight;
        private readonly AvFrame[] busFrames = new AvFrame[4];
        private readonly AvFrame[] busDots = new AvFrame[4];
        private readonly TMP_Text[] busLabels = new TMP_Text[4];
        private int mode = -1, linkCount = -1, styledGen = -1;
        private float placedW, placedH;

        public GcsStandbyScopeCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "GcsStandbyScopeCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f; frame.Stroke = 1f; frame.Bracket = 4f;
            AvLay.Fill(frame.rectTransform);

            scopeVector = AvVector.Create(Rect, "Scope", 192);

            headerLeft = AvText.Make(Rect, "HeaderLeft", AvTextRole.Micro, "GCS // DATALINK SCOPE", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headerLeft, false);
            headerRight = AvText.Make(Rect, "HeaderRight", AvTextRole.Micro, "DL-01..04 // STANDBY", TextAlignmentOptions.MidlineRight);
            AvText.Fit(headerRight, false);

            for (int i = 0; i < 4; i++)
            {
                AvFrame cell = AvFrame.Add(Rect, "Bus " + i, default);
                cell.Radius = 3f; cell.Stroke = 1f; cell.Bracket = 0f;
                busFrames[i] = cell;

                AvFrame dot = AvFrame.Add(cell.rectTransform, "Dot", default);
                dot.Radius = 2.5f; dot.Stroke = 0f; dot.Bracket = 0f;
                busDots[i] = dot;

                TMP_Text lbl = AvText.Make(cell.rectTransform, "Label", AvTextRole.Micro, "DL-0" + (i + 1) + " // STANDBY", TextAlignmentOptions.MidlineLeft);
                AvText.Fit(lbl, false);
                busLabels[i] = lbl;
            }

            AvHelpTip.Attach(frame.gameObject, "UAV Ground Control Station datalink scope and 4-channel bus status.", headerLeft);
            Restyle();
        }

        public void Set(int linkable, bool airframeHasDrones)
        {
            int nextMode = linkable > 0 ? 2 : airframeHasDrones ? 1 : 0;
            int clampedLinks = Mathf.Clamp(linkable, 0, 4);
            if (mode == nextMode && linkCount == clampedLinks) return;
            mode = nextMode;
            linkCount = clampedLinks;

            AvText.Set(headerRight, mode == 2 ? "DL-01..04 // READY" : mode == 1 ? "DL-01..04 // ARMED" : "DL-01..04 // STANDBY");
            for (int i = 0; i < 4; i++)
            {
                string tag = i < linkCount ? "READY" : "STANDBY";
                AvText.Set(busLabels[i], "DL-0" + (i + 1) + " // " + tag);
            }
            styledGen = -1;
            Restyle();
        }

        public override float Measure(float width) => Height;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float innerW = Mathf.Max(80f, s.W - 2f * Pad);
            AvLay.Place(headerLeft, Pad, 9f, innerW * 0.52f, 15f);
            AvLay.Place(headerRight, Pad + innerW * 0.48f, 9f, innerW * 0.52f, 15f);

            float colW = (innerW - 3f * BusGap) / 4f;
            float busY = s.H - Pad - BusH;
            for (int i = 0; i < 4; i++)
            {
                float x = Pad + i * (colW + BusGap);
                float cellW = i == 3 ? Mathf.Max(20f, Pad + innerW - x) : colW;
                AvLay.Place(busFrames[i].rectTransform, x, busY, cellW, BusH);
                AvLay.Place(busDots[i].rectTransform, 6f, (BusH - 5f) * 0.5f, 5f, 5f);
                AvLay.Place(busLabels[i], 14f, 0f, Mathf.Max(20f, cellW - 18f), BusH);
            }

            bool resized = !Mathf.Approximately(placedW, s.W) || !Mathf.Approximately(placedH, s.H);
            placedW = s.W;
            placedH = s.H;
            if (resized) RedrawScope(force: true);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;

            Color accent = mode == 2 ? AvInk.State(AvState.Ready)
                : mode == 1 ? AvInk.State(AvState.Info)
                : AvInk.Muted;
            Color sunken = VanillaMfdRebuild.GlassKit.Sunken();
            Color hair = VanillaMfdRebuild.GlassKit.Hairline();

            frame.Paint(VanillaMfdRebuild.GlassKit.Card(), hair.WithAlpha(0.55f));
            frame.SetBracket(4f, accent.WithAlpha(0.5f));
            headerLeft.color = AvInk.Dim;
            headerRight.color = accent;

            for (int i = 0; i < 4; i++)
            {
                bool active = i < linkCount;
                Color chCol = active ? AvInk.State(AvState.Ready) : mode == 1 ? AvInk.State(AvState.Info).WithAlpha(0.7f) : AvInk.Muted;
                busFrames[i].Paint(sunken, active ? chCol.WithAlpha(0.5f) : hair.WithAlpha(0.45f));
                busDots[i].Paint(chCol, Color.clear);
                busLabels[i].color = active ? AvInk.Ink : AvInk.Dim;
            }

            RedrawScope(force: true);
        }

        private void RedrawScope(bool force)
        {
            if (scopeVector == null || placedW <= 0f || placedH <= 0f) return;
            if (!force) return;

            AvQuadBuffer b = scopeVector.Buffer;
            b.Clear();

            float cx = placedW * 0.5f;
            float cy = placedH * 0.5f + 7f;
            Color accent = mode == 2 ? AvInk.State(AvState.Ready)
                : mode == 1 ? AvInk.State(AvState.Info)
                : AvInk.Muted;
            Rgba ringCol = accent.WithAlpha(mode == 0 ? 0.24f : 0.42f).ToRgba();
            Rgba hairCol = VanillaMfdRebuild.GlassKit.Hairline().WithAlpha(0.45f).ToRgba();
            Rgba retCol = accent.WithAlpha(mode == 0 ? 0.50f : 0.85f).ToRgba();

            // Concentric range rings
            AvStrokes.Ring(b, cx, cy, 54f, 40, 1.1f, ringCol);
            AvStrokes.DashedRing(b, cx, cy, 36f, 24, 0.55f, 1.0f, ringCol);
            AvStrokes.DashedRing(b, cx, cy, 18f, 16, 0.50f, 0.9f, hairCol);

            // Crosshair reticle with center targeting diamond/cross
            AvStrokes.Line(b, cx - 62f, cy, cx - 14f, cy, 1.0f, hairCol);
            AvStrokes.Line(b, cx + 14f, cy, cx + 62f, cy, 1.0f, hairCol);
            AvStrokes.Line(b, cx, cy - 62f, cx, cy - 14f, 1.0f, hairCol);
            AvStrokes.Line(b, cx, cy + 14f, cx, cy + 62f, 1.0f, hairCol);

            // 45° azimuth tick marks + prominent cardinal N/E/S/W ticks around outer bezel
            for (int i = 0; i < 8; i++)
            {
                float rad = i * 45f * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
                bool cardinal = (i & 1) == 0;
                float rIn = cardinal ? 46f : 50.5f;
                float rOut = cardinal ? 58f : 55.5f;
                AvStrokes.Line(b, cx + cos * rIn, cy + sin * rIn, cx + cos * rOut, cy + sin * rOut,
                    cardinal ? 1.6f : 1.0f, cardinal ? retCol : ringCol);
            }
            // North cardinal index pip at 12 o'clock
            AvStrokes.Line(b, cx - 3f, cy + 59f, cx + 3f, cy + 59f, 1.5f, retCol);

            // Radar sweep vector + trailing phosphor trail lines
            const float sweepDeg = 38f;
            float sRad = sweepDeg * Mathf.Deg2Rad;
            Rgba sweepCol = AvInk.Select.WithAlpha(mode == 0 ? 0.65f : 0.90f).ToRgba();
            AvStrokes.Line(b, cx + Mathf.Cos(sRad) * 11f, cy + Mathf.Sin(sRad) * 11f,
                cx + Mathf.Cos(sRad) * 53.5f, cy + Mathf.Sin(sRad) * 53.5f, 1.6f, sweepCol);
            for (int k = 1; k <= 3; k++)
            {
                float tRad = (sweepDeg + k * 7f) * Mathf.Deg2Rad;
                Rgba trailCol = AvInk.Select.WithAlpha((mode == 0 ? 0.22f : 0.34f) * (1f - k * 0.24f)).ToRgba();
                AvStrokes.Line(b, cx + Mathf.Cos(tRad) * 14f, cy + Mathf.Sin(tRad) * 14f,
                    cx + Mathf.Cos(tRad) * 52f, cy + Mathf.Sin(tRad) * 52f, 1.0f, trailCol);
            }

            // Inner targeting reticle brackets + center crosshair pip
            AvStrokes.Bracket(b, cx - 11f, cy - 11f, 22f, 22f, 5f, 1.2f, retCol);
            AvStrokes.Cross(b, cx, cy, 4f, 1.2f, retCol);

            scopeVector.Commit();
        }
    }

    private sealed class CarrierPlatformsCard : AvPart
    {
        private const float PadX = 12f, PadY = 10f, HeaderH = 16f, CellH = 28f, Gap = 6f;

        private static readonly (string Name, string Role, AvIcon Glyph)[] Platforms =
        {
            ("EW-25 MEDUSA", "EW · UAV", AvIcon.Plane),
            ("SFB-81 DARKREACH", "BMB · BAY", AvIcon.Plane),
            ("KR-67 IFRIT", "FTR · BAY", AvIcon.Plane),
            ("VL-49 TARANTULA", "HEL · BAY", AvIcon.Helicopter),
        };

        private readonly AvFrame frame;
        private readonly TMP_Text headerLeft, headerRight;
        private readonly AvFrame[] cells = new AvFrame[Platforms.Length];
        private readonly TMP_Text[] icons = new TMP_Text[Platforms.Length];
        private readonly TMP_Text[] names = new TMP_Text[Platforms.Length];
        private readonly TMP_Text[] roles = new TMP_Text[Platforms.Length];
        private int styledGen = -1;

        public CarrierPlatformsCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "CarrierPlatformsCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 4f; frame.Stroke = 1f; frame.Bracket = 3.5f;
            AvLay.Fill(frame.rectTransform);

            headerLeft = AvText.Make(Rect, "HeaderLeft", AvTextRole.Micro, "CARRIER PLATFORMS", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headerLeft, false);
            headerRight = AvText.Make(Rect, "HeaderRight", AvTextRole.Micro, "DRONE BAY CAPABLE", TextAlignmentOptions.MidlineRight);
            AvText.Fit(headerRight, false);

            for (int i = 0; i < Platforms.Length; i++)
            {
                AvFrame cell = AvFrame.Add(Rect, "Platform " + i, default);
                cell.Radius = 3f; cell.Stroke = 1f; cell.Bracket = 0f;
                cells[i] = cell;
                icons[i] = AvIcons.Make(cell.rectTransform, Platforms[i].Glyph, 14f, Color.white);
                names[i] = AvText.Make(cell.rectTransform, "Name", AvTextRole.Micro, Platforms[i].Name, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(names[i], false);
                roles[i] = AvText.Make(cell.rectTransform, "Role", AvTextRole.Micro, Platforms[i].Role, TextAlignmentOptions.MidlineRight);
                AvText.Fit(roles[i], false);
            }

            AvHelpTip.Attach(frame.gameObject, "Airframes equipped with internal drone or wingman launch bays.", headerLeft);
            Restyle();
        }

        public override float Measure(float width) => 2f * PadY + HeaderH + 6f + 2f * CellH + Gap;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float innerW = Mathf.Max(80f, s.W - 2f * PadX);
            AvLay.Place(headerLeft, PadX, PadY, innerW * 0.55f, HeaderH);
            AvLay.Place(headerRight, PadX + innerW * 0.45f, PadY, innerW * 0.55f, HeaderH);

            float topY = PadY + HeaderH + 6f;
            float colW = (innerW - Gap) * 0.5f;
            for (int i = 0; i < Platforms.Length; i++)
            {
                int col = i % 2, row = i / 2;
                float x = PadX + col * (colW + Gap);
                float w = col == 1 ? Mathf.Max(40f, PadX + innerW - x) : colW;
                float y = topY + row * (CellH + Gap);
                AvLay.Place(cells[i].rectTransform, x, y, w, CellH);
                AvLay.Place(icons[i].rectTransform, 7f, (CellH - 14f) * 0.5f, 14f, 14f);
                float roleW = Mathf.Min(74f, w * 0.38f);
                float nameW = Mathf.Max(30f, w - 26f - roleW - 6f);
                AvLay.Place(names[i], 25f, 0f, nameW, CellH);
                AvLay.Place(roles[i], w - roleW - 6f, 0f, roleW, CellH);
            }
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;

            Color hair = VanillaMfdRebuild.GlassKit.Hairline();
            Color sunken = VanillaMfdRebuild.GlassKit.Sunken();
            Color select = VanillaMfdRebuild.GlassKit.Select();
            frame.Paint(VanillaMfdRebuild.GlassKit.Card(), hair.WithAlpha(0.55f));
            frame.SetBracket(3.5f, hair.WithAlpha(0.65f));
            headerLeft.color = AvInk.Dim;
            headerRight.color = AvInk.Muted;

            for (int i = 0; i < Platforms.Length; i++)
            {
                cells[i].Paint(sunken, hair.WithAlpha(0.45f));
                icons[i].color = select.WithAlpha(0.85f);
                names[i].color = AvInk.Ink;
                roles[i].color = AvInk.Muted;
            }
        }
    }
}
