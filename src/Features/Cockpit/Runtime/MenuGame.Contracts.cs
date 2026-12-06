using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Menu;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static partial class MenuGame
{
    private const int MaxCalls = 12, MaxFilters = 8;
    private const string FilterOn = " [ON]";

    private static void ReadSkylark(MenuWorld w)
    {
        if (!AircraftCapabilityState.Skylark.Available || !AircraftCapabilityState.Skylark.Active) return;
        w.SkylarkActive = true;
        w.SkylarkDrive = AircraftCapabilityState.Skylark.Drive;
        w.SkylarkVector = AircraftCapabilityState.Skylark.Vector;
        w.SkylarkMast = AircraftCapabilityState.Skylark.MastDeployed;
        w.SkylarkBattery = AircraftCapabilityState.Skylark.Battery ?? "";
    }

    private static void ReadSupport(MenuWorld w)
    {
        if (SupportFrontState.CameraTarget.Available)
        {
            w.MarkAvailable = true;
            w.HasMark = SupportFrontState.CameraTarget.HasMark;
            w.MarkAgeSeconds = SupportFrontState.CameraTarget.AgeSeconds;
            w.CanCapture = SupportFrontState.CameraTarget.CanCapture;
            w.CanCallAtMark = SupportFrontState.CameraTarget.CanCallAtMark;
            w.Armed = MenuText.Upper(SupportFrontState.CameraTarget.ArmedActionName, 18);
        }
        if (SupportFrontState.Perks.Available)
        {
            w.PerksAvailable = true;
            int count = Math.Min(SupportFrontState.Perks.PerkCount, SupportFrontState.Perks.MaxPerks);
            for (int i = 0; i < count; i++)
            {
                string label = SupportFrontState.Perks.PerkLabel(i);
                if (string.IsNullOrEmpty(label)) continue;
                w.Perks.Add(new WorldPerk
                {
                    Label = label,
                    Note = MenuText.Upper(SupportFrontState.Perks.PerkNote(i), 30),
                    Armed = SupportFrontState.Perks.PerkArmed(i),
                    Front = SupportFrontState.Perks.PerkFront(i) ?? "",
                    Cooldown = SupportFrontState.Perks.PerkCooldown(i),
                });
            }
        }
        if (AircraftCapabilityState.Skywell.Available && AircraftCapabilityState.Skywell.Carried)
        {
            w.SkywellCarried = true;
            w.SkywellDeployed = AircraftCapabilityState.Skywell.Deployed;
            w.SkywellStock = AircraftCapabilityState.Skywell.Stock ?? "";
        }
        if (AircraftCapabilityState.Skywell.Available && AircraftCapabilityState.Skywell.PitAvailable)
        {
            w.PitAvailable = true;
            w.PitMode = AircraftCapabilityState.Skywell.PitMode;
            for (int i = 0, n = Math.Min(AircraftCapabilityState.Skywell.PitStationCount, 8); i < n; i++)
            {
                int station = AircraftCapabilityState.Skywell.PitStationAt(i);
                string label = AircraftCapabilityState.Skywell.PitStationLabel(station);
                if (station < 0 || string.IsNullOrEmpty(label)) continue;
                string state = AircraftCapabilityState.Skywell.PitStationStatus(station) ?? "";
                w.PitStations.Add(new WorldPitStation
                {
                    Index = station,
                    Label = label,
                    State = state,
                    First = state.EndsWith("FIRST", StringComparison.Ordinal),
                });
            }
        }
        w.CanExfil = TheaterState.AirAssault.CanRequestExfil;
    }

    private static void ReadBoard(MenuWorld w)
    {
        if (!TacBoardState.Available) return;
        w.BoardAvailable = true;
        w.BoardOn = TacBoardState.Enabled;
        w.BoardScope = MenuCatalog.ScopeIndex(TacBoardState.ScopeMode);
    }

    private static void ReadCabin(MenuWorld w)
    {
        if (CockpitState.Kneeboard.Available && CockpitState.Kneeboard.Count > 1)
        {
            w.KneeboardAvailable = true;
            w.KneeboardCard = CockpitState.Kneeboard.Name(CockpitState.Kneeboard.Selected) ?? "";
        }
        if (CommandOverlayState.GetTerrainGhost != null)
        {
            w.TerrainAvailable = true;
            w.TerrainGhost = MenuCatalog.Nearest(MenuCatalog.GhostSteps, CommandOverlayState.TerrainGhost);
        }
    }

    private static void ReadRadio(MenuWorld w)
    {
        if (!RadioState.Available) return;
        w.DeckAvailable = RadioState.DeckAvailable;
        w.DeckPlaying = RadioState.DeckPlaying;
        w.DeckTitle = RadioState.DeckTitle ?? "";
        w.ReceiverAvailable = RadioState.ReceiverAvailable;
        w.ReceiverOn = RadioState.ReceiverOn;
        w.Station = RadioState.ReceiverStation ?? "";
    }

    private static void ReadComms(MenuWorld w)
    {
        if (!CommsState.QuickCalls.Available) return;
        w.CallsAvailable = true;
        w.CanCall = CommsState.QuickCalls.CanCall;
        int count = Math.Min(CommsState.QuickCalls.CallCount, MaxCalls);
        for (int i = 0; i < count; i++) w.CallLabels.Add(CommsState.QuickCalls.CallLabel(i) ?? "");
    }

    private static void ReadWing(MenuWorld w)
    {
        if (!WingRosterState.WingOrders.Available) return;
        w.Wingmen = WingRosterState.WingOrders.Members;
        w.Shape = MenuText.Upper(WingRosterState.WingOrders.Shape, 40);
        for (int i = 0, n = WingRosterState.WingOrders.ShapeCount; i < n; i++)
            w.Shapes.Add(new WorldShape
            {
                Name = WingRosterState.WingOrders.ShapeLabel(i),
                Family = WingRosterState.WingOrders.ShapeFamily(i),
                Active = WingRosterState.WingOrders.ShapeActive(i),
            });
    }

    private static void ReadFilters(MenuWorld w)
    {
        IRadialMenuPage page = RadialPageRegistry.Pages.Count > 0 ? RadialPageRegistry.Pages[0] : null;
        if (page == null) return;
        int count = Math.Min(page.EntryCount, MaxFilters);
        for (int i = 0; i < count; i++)
        {
            string label = page.EntryLabel(i);
            if (string.IsNullOrEmpty(label)) continue;
            w.Filters.Add(new WorldFilter
            {
                Name = FilterName(label),
                Active = label.EndsWith(FilterOn, StringComparison.Ordinal),
                Allowed = page.EntryAllowed(i),
                Slot = i + 1,
            });
        }
    }

    private static string FilterName(string label) =>
        label.EndsWith(FilterOn, StringComparison.Ordinal) ? label.Substring(0, label.Length - FilterOn.Length) : label;

    private static Action BySlug<T>(string id, T owner, string prefix, Func<T, int> count, Func<T, int, string> label, Action<T, int> press) where T : class
    {
        string slug = id.Substring(prefix.Length);
        return () =>
        {
            if (owner == null) return;
            for (int i = 0, n = count(owner); i < n; i++)
                if (MenuText.Slug(label(owner, i) ?? "") == slug) { press(owner, i); return; }
        };
    }

    private static Action BindContracts(MenuRow row)
    {
        int index = row.Index;
        switch (row.Id)
        {
            case "wing/formup": return () => WingRosterState.WingOrders.FormUp();
            case "wing/engage": return () => WingRosterState.WingOrders.Engage();
            case "wing/breakoff": return () => WingRosterState.WingOrders.BreakOff();
            case "wing/six": return () => WingRosterState.WingOrders.ClearMySix();
            case "wing/dope": return () => WingRosterState.WingOrders.BogeyDope();
            case "wing/escort": return () => WingRosterState.WingOrders.EscortMe();
            case "wing/rtb": return () => WingRosterState.WingOrders.ReturnToBase();
            case "cockpit/music": return () => RadioState.DeckTogglePlayback();
            case "cockpit/trknext": return () => RadioState.DeckNext();
            case "cockpit/trkprev": return () => RadioState.DeckPrevious();
            case "cockpit/receiver": return () => RadioState.ReceiverToggle();
            case "cockpit/seek": return () => RadioState.ReceiverSeek(1);
            case "cockpit/kneeboard": return () => { if (CockpitState.Kneeboard.Available) CockpitState.Kneeboard.Selected = CockpitState.Kneeboard.Selected + 1; };
            case "hud/grid": return () => { if (CommandOverlayState.GetTerrainGhost != null) CommandOverlayState.TerrainGhost = Next(MenuCatalog.GhostSteps, CommandOverlayState.TerrainGhost); };
            case "support/mark": return () => SupportFrontState.CameraTarget.Capture();
            case "support/callmark": return () => SupportFrontState.CameraTarget.CallAtMark();
            case "support/clearmark": return () => SupportFrontState.CameraTarget.Clear();
            case "flight/sk/drive": return () => { if (AircraftCapabilityState.Skylark.Available) AircraftCapabilityState.Skylark.SetDrive((AircraftCapabilityState.Skylark.Drive + 1) % MenuCatalog.SkylarkDrives.Length); };
            case "flight/sk/vector": return () => { if (AircraftCapabilityState.Skylark.Available) AircraftCapabilityState.Skylark.SetVector((AircraftCapabilityState.Skylark.Vector + 1) % MenuCatalog.SkylarkVectors.Length); };
            case "flight/sk/mast": return () => AircraftCapabilityState.Skylark.ToggleMast();
            case "support/skywell": return () => AircraftCapabilityState.Skywell.Toggle();
            case "support/pit/cycle": return () => { if (AircraftCapabilityState.Skywell.Available) AircraftCapabilityState.Skywell.SetPitMode((byte)((AircraftCapabilityState.Skywell.PitMode + 1) % 3)); };
            case "support/pit/both": return () => AircraftCapabilityState.Skywell.SetPitMode(0);
            case "support/pit/fuel": return () => AircraftCapabilityState.Skywell.SetPitMode(1);
            case "support/pit/mun": return () => AircraftCapabilityState.Skywell.SetPitMode(2);
            case "support/pit/auto": return () => AircraftCapabilityState.Skywell.PrioritiseStation(-1);
            case "support/exfil": return () => TheaterState.AirAssault.RequestExfil();
            case "view/mslview": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.EnterMissileView(); };
            case "view/mslnext": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.NextMissileView(); };
            case "view/mslprev": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.PrevMissileView(); };
            case "view/mslexit": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.ExitMissileView(); };
            case "view/drone-command/targeted-assault": return DroneOrder(DroneTacticalOrder.TargetedAssault);
            case "view/drone-command/dispersed-assault": return DroneOrder(DroneTacticalOrder.DispersedAssault);
            case "view/drone-command/ground-strike": return DroneOrder(DroneTacticalOrder.GroundStrike);
            case "view/drone-command/cover": return DroneOrder(DroneTacticalOrder.Cover);
            case "view/drone-command/radar-decoy": return DroneOrder(DroneTacticalOrder.RadarDecoy);
            case "hud/board": return OnBoard(() => TacBoardState.Enabled = !TacBoardState.Enabled);
            case "hud/scope": return OnBoard(CycleScope);
            case "hud/sway": return OnBoard(() => TacBoardState.Sway = !TacBoardState.Sway);
            case "hud/reset": return OnBoard(TacBoardState.ResetToDefaults);
            case "weapons/drones/attack": return StrikeOrScreen;
            case "weapons/drones/pilot": return () => { if (AircraftCapabilityState.Drones.Available && AircraftCapabilityState.Drones.LinkedIndex >= 0) AircraftCapabilityState.Drones.Pilot(AircraftCapabilityState.Drones.LinkedIndex); };
            case "weapons/drones/link/next": return () => { if (AircraftCapabilityState.Drones.Available && AircraftCapabilityState.Drones.Linkable > 1) AircraftCapabilityState.Drones.Link((AircraftCapabilityState.Drones.LinkedIndex + 1) % AircraftCapabilityState.Drones.Linkable); };
            case "weapons/drones/ram": return () => AircraftCapabilityState.Drones.ToggleRamMode();
            case "weapons/drones/return": return () => AircraftCapabilityState.Drones.StopPiloting();
            case "weapons/drones/feed": return () => AircraftCapabilityState.Drones.ToggleFeed();
            case "weapons/drones/look": return () => AircraftCapabilityState.Drones.ToggleLook();
            case "weapons/drones/zoom": return () => AircraftCapabilityState.Drones.CycleZoom();
            case "weapons/drones/weapon": return () => AircraftCapabilityState.Drones.PilotSwitchWeapon();
            case "weapons/drones/target": return () => AircraftCapabilityState.Drones.PilotNextTarget();
            case "weapons/drones/view": return () => AircraftCapabilityState.Drones.PilotSwitchView();
            case "weapons/drones/map": return () => { OpenMap(); AvConsole.Open(MfdSlots.Drones, "DRONES"); };
            case "wing/shape/next": return CycleShape;
        }
        if (row.Id.StartsWith("comms/c", StringComparison.Ordinal)) return () => CommsState.QuickCalls.Call(index);
        const string Perks = "support/perks/", Filters = "targets/filters/";
        if (row.Id.StartsWith(Perks, StringComparison.Ordinal))
            return BySlug(row.Id, SupportFrontState.Perks.Available ? row : null, Perks, _ => SupportFrontState.Perks.PerkCount, (_, i) => SupportFrontState.Perks.PerkLabel(i), (_, i) => SupportFrontState.Perks.PerkPress(i));
        if (row.Id.StartsWith(Filters, StringComparison.Ordinal))
        {
            IRadialMenuPage page = RadialPageRegistry.Pages.Count > 0 ? RadialPageRegistry.Pages[0] : null;
            if (page == null) return null;
            return BySlug(row.Id, page, Filters, p => Math.Min(p.EntryCount, MaxFilters), (p, i) => FilterName(p.EntryLabel(i) ?? ""), (p, i) => p.InvokeEntry(i));
        }
        return null;
    }

    private static float Next(float[] steps, float value) => steps[(MenuCatalog.Nearest(steps, value) + 1) % steps.Length];

    private static void CycleScope() =>
        TacBoardState.ScopeMode = MenuCatalog.ScopeAt((MenuCatalog.ScopeIndex(TacBoardState.ScopeMode) + 1) % MenuCatalog.BoardScopes.Length);

    private static Action OnBoard(Action run) => () => { if (TacBoardState.Available) run(); };

    private static Action DroneOrder(DroneTacticalOrder order) => () => AircraftCapabilityState.Drones.IssueTacticalOrder(order);

    private static void StrikeOrScreen()
    {
        if (!AircraftCapabilityState.Drones.Available) return;
        if (AircraftCapabilityState.Drones.Striking) AircraftCapabilityState.Drones.Screen();
        else AircraftCapabilityState.Drones.Strike();
    }

    private static void CycleShape()
    {
        if (!WingRosterState.WingOrders.Available) return;
        int n = WingRosterState.WingOrders.ShapeCount;
        if (n <= 1) return;
        int cur = 0;
        for (int i = 0; i < n; i++) if (WingRosterState.WingOrders.ShapeActive(i)) { cur = i; break; }
        WingRosterState.WingOrders.SelectShape((cur + 1) % n);
    }
}
