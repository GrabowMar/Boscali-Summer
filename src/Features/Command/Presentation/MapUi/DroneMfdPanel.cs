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
    private AvMetric[] tiles;
    private DroneRosterPart roster;
    private AirframeStatusCard airframeCard;
    private AvNote remoteStatus;
    private ActionBarPart actionBar;
    private OpticsBarPart opticsBar;
    private ShareRowCard shareCard;
    private AvCard remoteCard;
    private AvButtons remote;
    private AvControl locate, pilot, look, zoom, weapon, target, chase;
    private VanillaMfdRebuild.PillSwitch hudSwitch;
    private FeedPicture feed;
    private int lastSelection = -1;

    public DroneMfdPanel() : base(MfdSlots.Drones, MfdStrings.Drones.Title, "BoscaliDrones.Screen", false, MfdMount.Host, (AvIcon.Drone, "Drones"))
    {
        Rail = new MfdRailInfo(MfdStrings.Drones.Title, AvIcon.Drone, MfdRailGroup.Map, 3);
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
        tiles = console.Metrics(MfdStrings.Drones.Airborne, MfdStrings.Drones.Bays, MfdStrings.Drones.Link);
        AvTip.Set(tiles[0].Rect, "Available drones include those shared by your team.");
        AvTip.Set(tiles[1].Rect, "Drone capacity on your current aircraft.");
        AvTip.Set(tiles[2].Rect, "Shows whether you are connected to a drone or flying it remotely.");
        for (int i = 0; i < tiles.Length; i++) tiles[i].Set("—", "", 0f, AvState.Inert);

        AvFlow page = console.Page(0);
        rosterSection = page.Section(AvIcon.ListDetails, MfdStrings.Drones.Airborne);
        roster = page.Add(new DroneRosterPart(page.Content, Link, page.RequestRelayout));
        AvTip.Set(roster.Rect, "Select a drone to view its camera.");
        airframeCard = page.Add(new AirframeStatusCard(page.Content));

        feedSection = page.Section(AvIcon.Camera, MfdStrings.Drones.Sensor);
        feed = page.Add(new FeedPicture(page.Content));

        opticsBar = page.Add(new OpticsBarPart(page.Content,
            () => { AircraftCapabilityState.Drones.ToggleLook(); Refresh(); },
            () => { AircraftCapabilityState.Drones.CycleZoom(); Refresh(); },
            () => { AircraftCapabilityState.Drones.ToggleFeed(); Refresh(); }));
        look = opticsBar.LookButton;
        zoom = opticsBar.ZoomButton;
        hudSwitch = opticsBar.HudSwitch;
        AvTip.Set(look.Rect, "Cycle camera views.");
        AvTip.Set(zoom.Rect, "Cycle magnification.");
        AvTip.Set(hudSwitch.Rect, "Show or hide this feed on your HUD.");

        actionBar = page.Add(new ActionBarPart(page.Content, Locate, Pilot));
        locate = actionBar.LocateButton;
        AvTip.Set(locate.Rect, "Center the map on this drone.");
        pilot = actionBar.PilotButton;

        remoteSection = page.Section(AvIcon.Pilot, MfdStrings.Drones.RemoteFlight);
        remoteCard = page.Add(new AvCard(page.Content, console.Ticker, page.Inner, brackets: false));
        remoteStatus = remoteCard.Flow.Add(new AvNote(remoteCard.Flow.Content));
        remote = remoteCard.Flow.Buttons(
            new AvControl.Spec(MfdStrings.Drones.SwitchWeapon, () => { AircraftCapabilityState.Drones.PilotSwitchWeapon(); Refresh(); }, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec(MfdStrings.Drones.NextTarget, () => { AircraftCapabilityState.Drones.PilotNextTarget(); Refresh(); }, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec(MfdStrings.Drones.ChaseView, () => { AircraftCapabilityState.Drones.PilotSwitchView(); Refresh(); }, AvButtonStyle.Toggle, AvIcon.Eye));
        weapon = remote.Controls[0];
        target = remote.Controls[1];
        chase = remote.Controls[2];
        AvTip.Set(chase.Rect, "Switch between the drone camera and chase view.");

        shareCard = page.Add(new ShareRowCard(page.Content, Share));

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

        if (tiles != null && tiles.Length >= 3)
        {
            tiles[0].Set(AvNum.Fixed(linkable, 0), "", linkable > 0 ? 1f : 0f, linkable > 0 ? AvState.Ready : AvState.Inert);
            string bayText = hasBay ? (!string.IsNullOrEmpty(bayStatus.Slots) ? bayStatus.Slots : MfdStrings.Drones.Ready)
                : hasTactical ? MfdStrings.Drones.Fitted : MfdStrings.Drones.None;
            tiles[1].Set(bayText, "", airframeHasDrones ? 1f : 0f, airframeHasDrones ? AvState.Ready : AvState.Inert);
            string linkText = piloting ? MfdStrings.Drones.Pilot : linked ? MfdStrings.Drones.Locked : linkable > 0 ? MfdStrings.Drones.ReadyUpper : MfdStrings.Drones.Idle;
            AvState linkState = piloting ? AvState.Caution : linked ? AvState.Ready : linkable > 0 ? AvState.Info : AvState.Inert;
            tiles[2].Set(linkText, "", piloting || linked ? 1f : linkable > 0 ? 0.5f : 0f, linkState);
        }

        roster.SetShown(linkable > 0);
        rosterSection.SetShown(linkable > 0);
        if (airframeCard != null)
        {
            bool showAirframe = !linked;
            airframeCard.SetShown(showAirframe);
            if (showAirframe) airframeCard.Set(linkable, airframeHasDrones);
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
        if (linked || piloting) AvTip.Set(pilot.Rect, piloting ? "Return to your aircraft." : blocked ?? "Take over the linked drone.");
        pilot.Label = piloting ? MfdStrings.Drones.ReturnToAircraft : MfdStrings.Drones.TakeControl;

        remoteSection.SetShown(piloting);
        remoteCard.SetShown(piloting);
        if (piloting)
        {
            string armed = AircraftCapabilityState.Drones.PilotWeapon, aimed = AircraftCapabilityState.Drones.PilotTarget;
            string armament = armed.Length > 0 ? armed : MfdStrings.Drones.Unarmed;
            remoteStatus.Set(AircraftCapabilityState.Drones.PilotCanTarget
                ? MfdStrings.Drones.RemoteArmament(armament, aimed.Length > 0 ? aimed : MfdStrings.Drones.NoAutoTarget)
                : armament);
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
            look.Label = MfdStrings.Drones.View(AircraftCapabilityState.Drones.LookWord);
            zoom.Label = MfdStrings.Drones.Zoom(AircraftCapabilityState.Drones.ZoomWord);
            hudSwitch.On = AircraftCapabilityState.Drones.FeedShown;
            feed.SetTelemetry(
                AircraftCapabilityState.Drones.LookWord + " · " + AircraftCapabilityState.Drones.ZoomWord,
                name, selTrack, piloting);
            feedSection.SetCaption(name);
        }
        else
        {
            feedSection.SetCaption(MfdStrings.Drones.NoSelection);
        }

        rosterTracks.Clear();
        for (int i = 0; i < linkable; i++) rosterTracks[i] = AircraftCapabilityState.Drones.Track(i);
        roster.Bind(linkable, selected, lastSelection != selected);
        lastSelection = selected;

        console.Footer.Set(piloting ? MfdStrings.Drones.RemoteFlightActive
            : blocked != null ? MfdStrings.Drones.CannotTakeControl(blocked)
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
            public bool Selected, StyledSelected;
            public int StyledIndex = -1;
            public Action<int> Clicked;

            public void OnPointerClick(PointerEventData _) => Clicked?.Invoke(Index);
        }

        public DroneRosterPart(RectTransform parent, Action<int> onPick, Action relayout)
        {
            this.onPick = onPick;
            this.relayout = relayout;
            Rect = AvLay.Child(parent, "DroneRoster");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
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
            }

            prevBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Drones.Prev, () => Step(-1), AvButtonStyle.Default), "sm");
            pageLabel = AvText.Make(Rect, "Page", AvTextRole.Micro, "", TextAlignmentOptions.Center);
            nextBtn = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Drones.Next, () => Step(1), AvButtonStyle.Default), "sm");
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
                if (row.StyledIndex != idx || row.StyledSelected != sel)
                {
                    row.StyledIndex = idx;
                    row.StyledSelected = sel;
                    row.Back.Paint(sel ? raised : Color.clear, Color.clear);
                    row.Back.SetLeftBar(sel ? 3f : 0f, picked);
                    row.Shape.color = friendly;
                    row.Name.color = sel ? picked : ink;
                }
                AvText.Set(row.Name, AircraftCapabilityState.Drones.Name(idx));

                string state = AircraftCapabilityState.Drones.State(idx);
                Unit trk = AircraftCapabilityState.Drones.Track(idx);
                if (trk != null && !trk.disabled)
                {
                    GlobalPosition pos = trk.GlobalPosition();
                    string meters = AvNum.Fixed(Mathf.Max(0f, pos.y), 0);
                    float km = hasOwn ? FastMath.Distance(own, pos) / 1000f : float.NaN;
                    string telemetry = float.IsFinite(km)
                        ? MfdStrings.Drones.RangeAndAltitude(AvNum.Fixed(km, 1), meters)
                        : MfdStrings.Drones.Altitude(meters);
                    AvText.Set(row.Telemetry, string.IsNullOrEmpty(state)
                        ? telemetry : MfdStrings.Drones.TelemetryState(telemetry, state));
                }
                else
                {
                    AvText.Set(row.Telemetry, state);
                }

                bool ownDrone = AircraftCapabilityState.Drones.Owns(idx);
                bool shared = ownDrone && AircraftCapabilityState.Drones.IsShared(idx);
                row.Chip.Set(ownDrone ? (shared ? MfdStrings.Drones.Shared : MfdStrings.Drones.Private) : MfdStrings.Drones.Team,
                    ownDrone ? (shared ? AvState.Ready : AvState.Inert) : AvState.Info,
                    showDot: false, selectedAccent: sel);
            }

            bool paged = totalCount > MaxRosterRows;
            AvLay.Show(prevBtn.Rect, paged);
            AvLay.Show(pageLabel.rectTransform, paged);
            AvLay.Show(nextBtn.Rect, paged);
            if (paged)
            {
                AvText.Set(pageLabel, (pageIndex + 1) + " / " + pages);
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
                rows[i].StyledIndex = -1;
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
            LookButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Drones.ViewTv, onLook, AvButtonStyle.Default, AvIcon.Eye));
            ZoomButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Drones.Zoom1, onZoom, AvButtonStyle.Default, AvIcon.Maximize));
            hudLabel = AvText.Make(Rect, "HudLabel", AvTextRole.ProseSmall, MfdStrings.Drones.HudFeed, TextAlignmentOptions.MidlineRight);
            HudSwitch = new VanillaMfdRebuild.PillSwitch(Rect, onHud);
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
            LocateButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Drones.Locate, onLocate, AvButtonStyle.Default, AvIcon.Focus2));
            PilotButton = AvControl.Make(Rect, new AvControl.Spec(MfdStrings.Drones.TakeControl, onPilot, AvButtonStyle.Primary, AvIcon.Pilot));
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
            frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            title = AvText.Make(Rect, "Title", AvTextRole.Prose, MfdStrings.Drones.ShareWithTeam, TextAlignmentOptions.MidlineLeft);
            subtitle = AvText.Make(Rect, "Sub", AvTextRole.ProseSmall, MfdStrings.Drones.TeammatesSeeThisDroneInTheirList, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(subtitle, false);
            Switch = new VanillaMfdRebuild.PillSwitch(Rect, onShare);
            Restyle();
        }

        public void SetDrone(string name, bool own, bool shared)
        {
            Switch.Interactable = own;
            Switch.On = shared;
            AvText.Set(subtitle, !own ? MfdStrings.Drones.SharedByTeammate
                : string.IsNullOrEmpty(name) ? MfdStrings.Drones.TeammatesSeeThisDroneInTheirList
                : MfdStrings.Drones.TeammatesSeeInTheirList(name));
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
        private readonly Image topBand, bottomBand;
        private readonly TMP_Text idle, topLeft, topRight, bottomLeft, bottomRight;
        private readonly Image[] reticle = new Image[10];

        internal FeedPicture(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "DroneFeed");
            frame = AvFrame.Add(Rect, "Back", default);
            frame.Radius = 0f; frame.Stroke = 1f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);
            picture = new GameObject("Picture", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<RawImage>();
            picture.rectTransform.SetParent(Rect, false);
            picture.raycastTarget = false;
            AvLay.Fill(picture.rectTransform);
            // Back the corner readouts independently of the light level in the camera feed.
            topBand = AvLay.Solid(Rect, "TopBand", Color.clear);
            bottomBand = AvLay.Solid(Rect, "BottomBand", Color.clear);
            for (int i = 0; i < reticle.Length; i++)
            {
                reticle[i] = AvLay.Solid(Rect, "Reticle " + i, Color.white);
                reticle[i].raycastTarget = false;
            }
            idle = AvText.Make(Rect, "Idle", AvTextRole.DataSmall, MfdStrings.Drones.NoSignal, TextAlignmentOptions.Center);
            AvLay.Fill(idle.rectTransform);
            topLeft = AvText.Make(Rect, "TL", AvTextRole.DataSmall, "", TextAlignmentOptions.TopLeft);
            topRight = AvText.Make(Rect, "TR", AvTextRole.DataSmall, "", TextAlignmentOptions.TopRight);
            bottomLeft = AvText.Make(Rect, "BL", AvTextRole.DataSmall, "", TextAlignmentOptions.BottomLeft);
            bottomRight = AvText.Make(Rect, "BR", AvTextRole.DataSmall, "", TextAlignmentOptions.BottomRight);
            AvText.Fit(topLeft, false);
            AvText.Fit(topRight, false);
            AvText.Fit(bottomLeft, false);
            AvText.Fit(bottomRight, false);
            Restyle();
        }

        internal void SetTelemetry(string optics, string name, Unit track, bool piloting)
        {
            AvText.Set(topLeft, optics);
            if (track != null && !track.disabled)
            {
                GlobalPosition pos = track.GlobalPosition();
                AvText.Set(topRight, name + " · " + AvNum.Fixed(Mathf.Max(0f, pos.y), 0) + " m");
                AvText.Set(bottomLeft, VanillaMfdRebuild.GlassKit.FormatGridFix(SceneSingleton<DynamicMap>.i, pos));
            }
            else
            {
                AvText.Set(topRight, name);
                AvText.Set(bottomLeft, "—");
            }
            AvText.Set(bottomRight, piloting ? MfdStrings.Drones.Pilot : MfdStrings.Drones.Auto);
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

            const float inset = 24f;
            float usable = Mathf.Max(0f, s.W - 2f * inset - 8f);
            float opticsWidth = usable * .39f;
            AvLay.Place(topBand.rectTransform, 0f, 0f, s.W, 34f);
            AvLay.Place(bottomBand.rectTransform, 0f, s.H - 34f, s.W, 34f);
            AvLay.Place(topLeft, inset, pad + 2f, opticsWidth, 18f);
            AvLay.Place(topRight, inset + opticsWidth + 8f, pad + 2f, usable - opticsWidth, 18f);
            AvLay.Place(bottomLeft, inset, s.H - pad - 20f, usable - opticsWidth, 18f);
            AvLay.Place(bottomRight, s.W - inset - opticsWidth, s.H - pad - 20f, opticsWidth, 18f);
        }

        public override void Restyle()
        {
            frame.Paint(VanillaMfdRebuild.GlassKit.Sunken(), VanillaMfdRebuild.GlassKit.Hairline());
            Color scopeTint = AvTextures.ScopeTint.WithAlpha(0.15f);
            AvTextures.AttachBacking(Rect, "PhosphorScope", AvTextures.PhosphorScope, scopeTint);
            frame.rectTransform.SetAsFirstSibling();
            idle.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
            topBand.color = bottomBand.color = AvInk.Ground.WithAlpha(.88f);
            Color hudInk = AvInk.Ink;
            topLeft.color = topRight.color = bottomLeft.color = hudInk;
            Color retCol = VanillaMfdRebuild.GlassKit.Select().WithAlpha(0.45f);
            for (int i = 0; i < reticle.Length; i++) reticle[i].color = retCol;
        }
    }

    private sealed class AirframeStatusCard : AvPart
    {
        private const float PadX = 18f, PadY = 14f, IconSize = 24f, TextGap = 12f;
        private readonly AvFrame frame;
        private readonly TMP_Text icon, headline;
        private readonly MfdPlateArt radioArt;
        private int mode = -1;
        private int styledGen = -1;

        public AirframeStatusCard(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "AirframeStatusCard");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
            AvLay.Fill(frame.rectTransform);

            radioArt = AvLay.Child(Rect, "Relay").gameObject.AddComponent<MfdPlateArt>();
            MfdPlates.Apply(radioArt, MfdPlate.Signals);

            icon = AvIcons.Make(Rect, AvIcon.Plane, IconSize, Color.white);
            headline = AvText.Make(Rect, "Headline", AvTextRole.Title, MfdStrings.Drones.NoDroneBaysFittedOnCurrentAirframe, TextAlignmentOptions.MidlineLeft);
            AvText.Fit(headline, true);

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
                AvText.Set(headline, MfdStrings.Drones.SelectADroneTrack);
                AvTip.Set(Rect, MfdStrings.Drones.PickAnAirborneOrSharedDroneAbove);
            }
            else if (nextMode == 1)
            {
                AvIcons.Set(icon, AvIcon.Drone, IconSize);
                AvText.Set(headline, MfdStrings.Drones.DroneBaysReady0Airborne);
                AvTip.Set(Rect, MfdStrings.Drones.LaunchDronesFromYourWingBaysOr);
            }
            else
            {
                AvIcons.Set(icon, AvIcon.Plane, IconSize);
                AvText.Set(headline, MfdStrings.Drones.NoDroneBaysFittedOnCurrentAirframe);
                AvTip.Set(Rect, MfdStrings.Drones.TeamSharedAirborneDronesStillAppearHere);
            }
            styledGen = -1;
            Restyle();
            Changed();
        }

        private float ArtWidth(float width) => width >= 380f && AvConsoleLook.Art && radioArt.texture != null ? 88f : 0f;

        public override float Measure(float width)
        {
            float tx = PadX + IconSize + TextGap;
            float textW = Mathf.Max(80f, width - tx - PadX - ArtWidth(width));
            return Mathf.Max(ArtWidth(width) + 8f, Mathf.Max(68f, AvText.Height(headline, textW) + 2f * PadY));
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float tx = PadX + IconSize + TextGap;
            float artWidth = ArtWidth(s.W);
            radioArt.enabled = artWidth > 0f;
            if (radioArt.enabled) AvLay.Place(radioArt.rectTransform, s.W - artWidth, (s.H - artWidth) * .5f, artWidth, artWidth);
            float textW = Mathf.Max(80f, s.W - tx - PadX - artWidth);
            float titleH = Mathf.Max(20f, AvText.Height(headline, textW));
            float top = (s.H - titleH) * 0.5f;
            AvLay.Place(icon.rectTransform, PadX, top + (titleH - IconSize) * 0.5f, IconSize, IconSize);
            AvLay.Place(headline.rectTransform, tx, top, textW, titleH);
        }

        public override void Restyle()
        {
            int gen = AvStyleHost.FuiGeneration;
            if (gen == styledGen) return;
            styledGen = gen;

            radioArt.color = MfdPlates.Tint(background: true);
            frame.Paint(VanillaMfdRebuild.GlassKit.Card(), Color.clear);
            Color iconCol = mode == 2 ? AvInk.State(AvState.Ready)
                : mode == 1 ? AvInk.State(AvState.Info)
                : AvInk.Muted;
            frame.SetLeftBar(3f, iconCol);
            icon.color = iconCol;
            headline.color = AvStyleHost.FuiInk("ink", AvInk.Ink);
        }
    }

}
