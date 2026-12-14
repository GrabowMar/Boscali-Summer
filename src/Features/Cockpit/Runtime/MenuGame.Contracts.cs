using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Menu;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static partial class MenuGame
{
    private const int MaxCalls = 12, MaxFilters = 16;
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

    private static void ReadSv78(MenuWorld w)
    {
        if (!AircraftCapabilityState.Sv78.Available || !AircraftCapabilityState.Sv78.Active) return;
        w.Sv78Active = true;
        w.Sv78Mode = AircraftCapabilityState.Sv78.Mode;
        w.Sv78Phase = AircraftCapabilityState.Sv78.Phase ?? "";
        w.Sv78DoorsOpen = AircraftCapabilityState.Sv78.DoorsOpen;
        w.Sv78DoorsBlock = AircraftCapabilityState.Sv78.DoorsBlock;
        w.Sv78HoistDeployed = AircraftCapabilityState.Sv78.HoistDeployed;
        w.Sv78HoistBlock = AircraftCapabilityState.Sv78.HoistBlock;
        w.Sv78EmconMode = AircraftCapabilityState.Sv78.EmconMode;
        w.Sv78EmconStatus = AircraftCapabilityState.Sv78.EmconStatus ?? "";
        w.Sv78QuietRotor = AircraftCapabilityState.Sv78.QuietRotor;
        w.Sv78TfrNoe = AircraftCapabilityState.Sv78.TfrNoe;
    }

    private static void ReadKr37(MenuWorld w)
    {
        if (!AircraftCapabilityState.Kr37.Available || !AircraftCapabilityState.Kr37.Active) return;
        w.Kr37Active = true;
        w.Kr37WingFolded = AircraftCapabilityState.Kr37.WingFolded;
        w.Kr37WingFoldBlock = AircraftCapabilityState.Kr37.WingFoldBlocked;
        w.Kr37VerticalSelected = AircraftCapabilityState.Kr37.VerticalSelected;
        w.Kr37VectoringBlocked = AircraftCapabilityState.Kr37.VectoringBlocked;
    }

    private static void ReadSupport(MenuWorld w)
    {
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
        w.BoardDeclutter = (int)TacBoardState.Declutter;
        w.BoardStyle = (int)TacBoardState.Style;
        w.MissileCamOn = TacBoardState.PageMissileCam;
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
        if (CockpitState.Markpoint.Available)
        {
            w.MarkpointAvailable = true;
            w.MarkpointActive = CockpitState.Markpoint.Active;
            w.MarkpointLabel = CockpitState.Markpoint.Label ?? "MK1";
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
        w.MilitaryChatterAvailable = true;
        w.MilitaryChatterOn = RadioState.MilitaryChatterOn;
    }

    private static void ReadComms(MenuWorld w)
    {
        if (CommsState.QuickCalls.Available)
        {
            w.CallsAvailable = true;
            w.CanCall = CommsState.QuickCalls.CanCall;
            int count = Math.Min(CommsState.QuickCalls.CallCount, MaxCalls);
            for (int i = 0; i < count; i++) w.CallLabels.Add(CommsState.QuickCalls.CallLabel(i) ?? "");
        }
        if (CommsState.Pings.Available)
        {
            w.PingsAvailable = true;
            w.CanPing = CommsState.Pings.CanPing;
            if (TryGetHudTargetPos(out _, out string label)) w.PingTargetLabel = label;
            else if (CockpitState.Markpoint.Available && CockpitState.Markpoint.Active) w.PingTargetLabel = "MARK MK1";
            else w.PingTargetLabel = "AIRCRAFT";
        }
    }

    private static void ReadWing(MenuWorld w)
    {
        if (WingRosterState.WingOrders.Available)
        {
            w.Wingmen = WingRosterState.WingOrders.Members;
            w.SkywellWingman = WingRosterState.WingOrders.SkywellAvailable;
            w.SkywellRequested = WingRosterState.WingOrders.SkywellActive;
            w.Shape = MenuText.Upper(WingRosterState.WingOrders.Shape, 40);
            for (int i = 0, n = WingRosterState.WingOrders.ShapeCount; i < n; i++)
                w.Shapes.Add(new WorldShape
                {
                    Name = WingRosterState.WingOrders.ShapeLabel(i),
                    Family = WingRosterState.WingOrders.ShapeFamily(i),
                    Active = WingRosterState.WingOrders.ShapeActive(i),
                });
        }
        if (WingRosterState.ExtendedOrders.Available)
        {
            w.WingExtendedAvailable = true;
            w.CanCallWingman = WingRosterState.ExtendedOrders.CanCallWingman;
            w.HasParkedWing = WingRosterState.ExtendedOrders.HasParkedWing;
            w.HasSecondElement = WingRosterState.ExtendedOrders.HasSecondElement;
            w.WingRescueAvailable = WingRosterState.ExtendedOrders.RescueAvailable;
            w.WingLaunchField = WingRosterState.ExtendedOrders.LaunchFieldName ?? "";
            w.WingSpacing = WingRosterState.ExtendedOrders.SpacingLabel ?? "";
        }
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
            case "wing/skywell": return () => WingRosterState.WingOrders.SkywellRearm(false);
            case "wing/skywell/cancel": return () => WingRosterState.WingOrders.SkywellRearm(true);
            case "wing/call": return () => WingRosterState.ExtendedOrders.CallWingman();
            case "wing/parked": return () => WingRosterState.ExtendedOrders.LaunchParked();
            case "wing/field": return () => WingRosterState.ExtendedOrders.NextLaunchField();
            case "wing/buddy": return () => WingRosterState.ExtendedOrders.BuddyAttack();
            case "wing/scout": return () => WingRosterState.ExtendedOrders.ScoutAhead();
            case "wing/orbit": return () => WingRosterState.ExtendedOrders.OrbitHere();
            case "wing/spacing": return () => WingRosterState.ExtendedOrders.CycleSpacing();
            case "wing/rescue": return () => WingRosterState.ExtendedOrders.OrderRescue();
            case "cockpit/music": return () => RadioState.DeckTogglePlayback();
            case "cockpit/trknext": return () => RadioState.DeckNext();
            case "cockpit/trkprev": return () => RadioState.DeckPrevious();
            case "cockpit/receiver": return () => RadioState.ReceiverToggle();
            case "cockpit/seek": return () => RadioState.ReceiverSeek(1);
            case "cockpit/chatter": return () => RadioState.ToggleMilitaryChatter();
            case "view/mark/drop": return () => CockpitState.Markpoint.DropBoresight();
            case "view/mark/clear": return () => CockpitState.Markpoint.Clear();
            case "comms/ping/attack": return () => SendPing("ATTACK");
            case "comms/ping/defend": return () => SendPing("DEFEND");
            case "comms/ping/watch": return () => SendPing("WATCH");
            case "comms/ping/sead": return () => SendPing("SEAD");
            case "cockpit/kneeboard": return () => { if (CockpitState.Kneeboard.Available) CockpitState.Kneeboard.Selected = CockpitState.Kneeboard.Selected + 1; };
            case "hud/grid": return () => { if (CommandOverlayState.GetTerrainGhost != null) CommandOverlayState.TerrainGhost = Next(MenuCatalog.GhostSteps, CommandOverlayState.TerrainGhost); };
            case "flight/sk/drive": return () => { if (AircraftCapabilityState.Skylark.Available) AircraftCapabilityState.Skylark.SetDrive((AircraftCapabilityState.Skylark.Drive + 1) % MenuCatalog.SkylarkDrives.Length); };
            case "flight/sk/vector": return () => { if (AircraftCapabilityState.Skylark.Available) AircraftCapabilityState.Skylark.SetVector((AircraftCapabilityState.Skylark.Vector + 1) % MenuCatalog.SkylarkVectors.Length); };
            case "flight/sk/mast": return () => AircraftCapabilityState.Skylark.ToggleMast();
            case "flight/sv78/mode": return () => { if (AircraftCapabilityState.Sv78.Available) AircraftCapabilityState.Sv78.SetMode((AircraftCapabilityState.Sv78.Mode + 1) % MenuCatalog.Sv78Modes.Length); };
            case "flight/sv78/emcon": return () => { if (AircraftCapabilityState.Sv78.Available) AircraftCapabilityState.Sv78.SetEmcon((AircraftCapabilityState.Sv78.EmconMode + 1) % MenuCatalog.Sv78EmconModes.Length); };
            case "flight/sv78/quiet": return () => AircraftCapabilityState.Sv78.ToggleQuietRotor();
            case "flight/sv78/tfr": return () => AircraftCapabilityState.Sv78.ToggleTfrNoe();
            case "flight/sv78/doors": return () => AircraftCapabilityState.Sv78.ToggleDoors();
            case "flight/sv78/hoist": return () => AircraftCapabilityState.Sv78.ToggleHoist();
            case "flight/kr37/wingfold": return () => AircraftCapabilityState.Kr37.ToggleWingFold();
            case "flight/kr37/vector": return () => AircraftCapabilityState.Kr37.ToggleVectoring();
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
            case "hud/declutter": return OnBoard(() => TacBoardState.Declutter = (BoardDeclutter)(((int)TacBoardState.Declutter + 1) % 3));
            case "hud/style": return OnBoard(() => TacBoardState.Style = (HudLook)(((int)TacBoardState.Style + 1) % 2));
            case "hud/mslcam": return OnBoard(() => TacBoardState.PageMissileCam = !TacBoardState.PageMissileCam);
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
        if (row.Id.StartsWith("general/", StringComparison.Ordinal))
            return GeneralRadialBridge.Bind(row);
        if (row.Id.StartsWith("support/pit/first/", StringComparison.Ordinal))
            return () => AircraftCapabilityState.Skywell.PrioritiseStation(index);
        if (row.Id.StartsWith("ops/", StringComparison.Ordinal))
            return OpsRadialBridge.Bind(row);
        if (row.Id.StartsWith("comms/c", StringComparison.Ordinal)) return () => CommsState.QuickCalls.Call(index);
        const string Filters = "targets/filters/";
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

    private static bool TryGetHudTargetPos(out GlobalPosition pos, out string label)
    {
        pos = default;
        label = "";
        CombatHUD hud = CombatHUD.i;
        System.Collections.Generic.List<Unit> targets = hud != null ? hud.GetTargetList() : null;
        for (int i = 0; targets != null && i < targets.Count; i++)
        {
            Unit u = targets[i];
            if (u == null || u.disabled) continue;
            pos = u.GlobalPosition();
            label = u.definition != null ? u.definition.unitName : "HUD TGT";
            return true;
        }
        return false;
    }

    private static void SendPing(string code)
    {
        if (!CommsState.Pings.Available || !CommsState.Pings.CanPing) return;
        if (TryGetHudTargetPos(out GlobalPosition pos, out _)) { CommsState.Pings.SendWorldPing(code, pos.x, pos.y, pos.z); return; }
        if (CockpitState.Markpoint.Available && CockpitState.Markpoint.Active)
        {
            GlobalPosition mp = CockpitState.Markpoint.GlobalPos;
            CommsState.Pings.SendWorldPing(code, mp.x, mp.y, mp.z);
            return;
        }
        if (TryAircraft(out Aircraft a))
        {
            GlobalPosition ap = a.GlobalPosition();
            CommsState.Pings.SendWorldPing(code, ap.x, ap.y, ap.z);
        }
    }
}
