using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal sealed class DroneMfdPanel : MfdPage
{
    private readonly Dictionary<int, Unit> rosterTracks = new Dictionary<int, Unit>();
    private AvCard remoteCard, sensorCard;
    private AvSection rosterSection, feedSection, remoteSection;
    private AvList roster;
    private AvRow telemetryRow;
    private AvNote selectionHint, remoteStatus;
    private AvButtons flight, optics, remote;
    private AvControl locate, pilot, share, look, zoom, hud, weapon, target, chase;
    private FeedPicture feed;
    private int lastSelection = -1;

    public DroneMfdPanel() : base(MfdSlots.Drones, "DRONES", "BoscaliDrones.Screen", false, MfdMount.Host, (AvIcon.Drone, "DRONES"))
    {
        Rail = new MfdRailInfo("DRONES", AvIcon.Drone, MfdRailGroup.Map, 3);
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
        AvConsole.Open(MfdSlots.Drones, "DRONES");
    }

    protected override float RefreshInterval => 0f;
    public override bool Enabled => AircraftCapabilityState.Drones.Available &&
        MissionProfile.AllowsModule("command") &&
        (CommandSettings.Current == null || CommandSettings.Current.Enabled.Value);

    protected override void Clear()
    {
        remoteCard = sensorCard = null;
        rosterSection = feedSection = remoteSection = null;
        roster = null;
        telemetryRow = null;
        selectionHint = remoteStatus = null;
        flight = optics = remote = null;
        locate = pilot = share = look = zoom = hud = weapon = target = chase = null;
        feed = null;
        lastSelection = -1;
        rosterTracks.Clear();
    }

    protected override void Tick()
    {
        if (Console != null && Console.Root.gameObject.activeInHierarchy && feed.Shown && AircraftCapabilityState.Drones.Available)
            feed.Show(AircraftCapabilityState.Drones.WantFeed());
    }

    protected override void OnInstalled() => Refresh();

    protected override void Compose(AvConsole console)
    {
        AvFlow page = console.Page(0);
        AvCard fleetCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "DRONE FLEET"));
        rosterSection = fleetCard.Flow.Section(AvIcon.ListDetails, "AIRBORNE");
        roster = fleetCard.Flow.Add(new AvList(fleetCard.Flow.Content, console.Ticker, 4, BindDrone) { RowClicked = Link });
        selectionHint = fleetCard.Flow.Add(new AvNote(fleetCard.Flow.Content));
        flight = fleetCard.Flow.Buttons(
            new AvControl.Spec("LOCATE", Locate, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec("TAKE CONTROL", Pilot, AvButtonStyle.Primary, AvIcon.Pilot),
            new AvControl.Spec("SHARE WITH TEAM", Share, AvButtonStyle.Toggle, AvIcon.Link));
        locate = flight.Controls[0];
        pilot = flight.Controls[1];
        share = flight.Controls[2];
        locate.Help = "Center the tactical map on the selected drone.";
        share.Help = "Allow teammates to pilot this drone. Press again to make it private.";

        remoteCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "REMOTE TASKING"));
        remoteSection = remoteCard.Flow.Section(AvIcon.Pilot, "REMOTE FLIGHT");
        remoteStatus = remoteCard.Flow.Add(new AvNote(remoteCard.Flow.Content));
        remote = remoteCard.Flow.Buttons(
            new AvControl.Spec("SWITCH WEAPON", () => { AircraftCapabilityState.Drones.PilotSwitchWeapon(); Refresh(); }, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec("NEXT TARGET", () => { AircraftCapabilityState.Drones.PilotNextTarget(); Refresh(); }, AvButtonStyle.Default, AvIcon.Focus2),
            new AvControl.Spec("CHASE VIEW", () => { AircraftCapabilityState.Drones.PilotSwitchView(); Refresh(); }, AvButtonStyle.Toggle, AvIcon.Eye));
        weapon = remote.Controls[0];
        target = remote.Controls[1];
        chase = remote.Controls[2];
        weapon.Help = "Switch between the drone's cannon and its missiles.";
        target.Help = "Step to the next target off the nose. Past the last one the drone picks automatically again.";
        chase.Help = "Fly from behind the drone instead of its nose camera.";

        sensorCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "SENSOR TELEMETRY"));
        feedSection = sensorCard.Flow.Section(AvIcon.Camera, "SENSOR");
        telemetryRow = sensorCard.Flow.Add(new AvRow(sensorCard.Flow.Content));
        telemetryRow.Help = "Selected drone status, camera mode and magnification.";
        feed = sensorCard.Flow.Add(new FeedPicture(sensorCard.Flow.Content));
        optics = sensorCard.Flow.Buttons(
            new AvControl.Spec("VIEW", () => AircraftCapabilityState.Drones.ToggleLook(), AvButtonStyle.Default, AvIcon.Eye),
            new AvControl.Spec("ZOOM", () => AircraftCapabilityState.Drones.CycleZoom(), AvButtonStyle.Default, AvIcon.Maximize),
            new AvControl.Spec("HUD FEED", () => AircraftCapabilityState.Drones.ToggleFeed(), AvButtonStyle.Toggle, AvIcon.Camera));
        look = optics.Controls[0];
        zoom = optics.Controls[1];
        hud = optics.Controls[2];
        look.Help = "Switch the sensor view.";
        zoom.Help = "Cycle the sensor magnification.";
        hud.Help = "Show or hide the selected drone's picture on the flight HUD.";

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

    private void BindDrone(int index, AvRow row)
    {
        if (!AircraftCapabilityState.Drones.Available) return;
        rosterTracks[index] = AircraftCapabilityState.Drones.Track(index);
        bool selected = index == AircraftCapabilityState.Drones.LinkedIndex;
        string access = AircraftCapabilityState.Drones.Owns(index)
            ? (AircraftCapabilityState.Drones.IsShared(index) ? "SHARED" : "PRIVATE")
            : "TEAM";
        row.Set(AircraftCapabilityState.Drones.Name(index), AircraftCapabilityState.Drones.State(index), access, selected ? AvState.Ready : AvState.Info);
        row.Armed = selected;
        row.Help = "Select this drone for the sensor and flight controls.";
    }

    public override void Refresh()
    {
        AvConsole console = Console;
        if (console == null || !AircraftCapabilityState.Drones.Available) return;
        int selected = AircraftCapabilityState.Drones.LinkedIndex;
        bool linked = selected >= 0;
        bool own = linked && AircraftCapabilityState.Drones.Owns(selected);
        bool shared = linked && AircraftCapabilityState.Drones.IsShared(selected);
        bool piloting = AircraftCapabilityState.Drones.Piloting;
        int linkable = AircraftCapabilityState.Drones.Linkable;
        roster.SetShown(linkable > 0);
        selectionHint.SetShown(!linked);
        if (!linked) selectionHint.Set(linkable > 0
            ? "Select a drone to view its sensor and controls."
            : "Your airborne drones and any shared by teammates appear here.");
        flight.SetShown(linked || piloting);
        sensorCard.SetShown(linked);
        feedSection.SetShown(linked);
        telemetryRow.SetShown(linked);
        feed.SetShown(linked);
        optics.SetShown(linked);
        if (linked)
        {
            string opt = AircraftCapabilityState.Drones.LookWord + " · " + AircraftCapabilityState.Drones.ZoomWord;
            telemetryRow.Set(AircraftCapabilityState.Drones.Name(selected), AircraftCapabilityState.Drones.State(selected),
                opt, piloting ? AvState.Ready : AvState.Info);
        }
        locate.Interactable = linked && AircraftCapabilityState.Drones.Track(selected) != null;
        string blocked = piloting || !linked ? null : AircraftCapabilityState.Drones.PilotBlock(selected);
        pilot.Interactable = piloting || (linked && blocked == null);
        pilot.Label = piloting ? "RETURN TO AIRCRAFT" : "TAKE CONTROL";
        string pilotHelp = piloting ? "Give the drone back to its automatic flight logic."
            : blocked != null ? "Unavailable: " + blocked.ToLowerInvariant() + "."
            : "Fly the selected drone with your normal aircraft controls.";
        if (pilot.Help != pilotHelp) pilot.Help = pilotHelp;
        remoteCard.SetShown(piloting);
        remoteSection.SetShown(piloting);
        remoteStatus.SetShown(piloting);
        remote.SetShown(piloting);
        if (piloting)
        {
            string armed = AircraftCapabilityState.Drones.PilotWeapon, aimed = AircraftCapabilityState.Drones.PilotTarget;
            remoteStatus.Set((armed.Length > 0 ? armed : "UNARMED") +
                (AircraftCapabilityState.Drones.PilotCanTarget ? "  ·  TARGET " + (aimed.Length > 0 ? aimed : "AUTO, NONE ON THE NOSE") : ""));
            weapon.Interactable = AircraftCapabilityState.Drones.PilotCanSwitchWeapon;
            target.Interactable = AircraftCapabilityState.Drones.PilotCanTarget;
            chase.Latched = AircraftCapabilityState.Drones.PilotChase;
        }
        share.Interactable = own;
        share.Latched = shared;
        share.Label = own && shared ? "MAKE PRIVATE" : "SHARE WITH TEAM";
        look.Interactable = zoom.Interactable = hud.Interactable = linked;
        look.Label = "VIEW " + AircraftCapabilityState.Drones.LookWord;
        zoom.Label = "ZOOM " + AircraftCapabilityState.Drones.ZoomWord;
        hud.Latched = AircraftCapabilityState.Drones.FeedShown;
        rosterSection.SetCaption(linkable == 0 ? "NO DRONES" : AvNum.Fixed(linkable, 0) + " AVAILABLE");
        rosterTracks.Clear();
        roster.SetCount(linkable);
        if (selected != lastSelection && linked) roster.Reveal(selected);
        lastSelection = selected;
        feedSection.SetCaption(linked ? AircraftCapabilityState.Drones.Name(selected) : "NO SELECTION");
        console.Footer.Set(piloting ? "REMOTE FLIGHT ACTIVE"
            : blocked != null ? "CANNOT TAKE CONTROL: " + blocked
            : linked ? AircraftCapabilityState.Drones.State(selected)
            : "");
    }

    private sealed class FeedPicture : AvPart
    {
        private readonly RawImage picture;
        private readonly TMP_Text idle;

        internal FeedPicture(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "DroneFeed");
            AvLay.Fill(AvLay.Solid(Rect, "Back", Color.black).rectTransform);
            picture = new GameObject("Picture", typeof(RectTransform), typeof(CanvasRenderer)).AddComponent<RawImage>();
            picture.rectTransform.SetParent(Rect, false);
            picture.raycastTarget = false;
            AvLay.Fill(picture.rectTransform);
            idle = AvText.Make(Rect, "Idle", AvTextRole.DataSmall, "NO SIGNAL", TextAlignmentOptions.Center);
            AvLay.Fill(idle.rectTransform);
            Restyle();
        }

        internal void Show(Texture texture)
        {
            if (picture.texture != texture) picture.texture = texture;
            picture.enabled = texture != null;
            AvBind.Active(idle, texture == null);
        }

        public override float Measure(float width) => Mathf.Round(width * 9f / 16f);

        public override void Restyle() => idle.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
    }
}
