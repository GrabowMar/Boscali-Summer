using System;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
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

    private static void ReadRh68(MenuWorld w)
    {
        if (!AircraftCapabilityState.Rh68.Available || !AircraftCapabilityState.Rh68.Active) return;
        w.Rh68Active = true;
        w.Rh68FlightMode = AircraftCapabilityState.Rh68.FlightMode;
        w.Rh68Phase = AircraftCapabilityState.Rh68.Phase ?? "";
        w.Rh68DriveMode = AircraftCapabilityState.Rh68.DriveMode;
        w.Rh68DriveStatus = AircraftCapabilityState.Rh68.DriveStatus ?? "";
        w.Rh68EmconMode = AircraftCapabilityState.Rh68.EmconMode;
        w.Rh68EmconStatus = AircraftCapabilityState.Rh68.EmconStatus ?? "";
        w.Rh68AlphaBaysOpen = AircraftCapabilityState.Rh68.AlphaBaysOpen;
        w.Rh68TfrNoe = AircraftCapabilityState.Rh68.TfrNoe;
        w.Rh68CcaLink = AircraftCapabilityState.Rh68.CcaLink;
        w.Rh68DeckFolded = AircraftCapabilityState.Rh68.DeckFolded;
        w.Rh68DeckFoldBlock = AircraftCapabilityState.Rh68.DeckFoldBlock;
        w.Rh68HatchOpen = AircraftCapabilityState.Rh68.HatchOpen;
        w.Rh68HatchBlock = AircraftCapabilityState.Rh68.HatchBlock;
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

    private static void ReadCb43(MenuWorld w)
    {
        if (!AircraftCapabilityState.Cb43.Available || !AircraftCapabilityState.Cb43.Active) return;
        w.Cb43Active = true;
        w.Cb43EngineMode = AircraftCapabilityState.Cb43.EngineMode;
        w.Cb43Regime = AircraftCapabilityState.Cb43.Regime ?? "";
        w.Cb43RcsText = AircraftCapabilityState.Cb43.RcsText ?? "";
        w.Cb43PreOpenBays = AircraftCapabilityState.Cb43.PreOpenBays;
        w.Cb43RampHeld = AircraftCapabilityState.Cb43.RampHeld;
        w.Cb43DircmOn = AircraftCapabilityState.Cb43.DircmOn;
        w.Cb43DircmStatus = AircraftCapabilityState.Cb43.DircmStatus ?? "";
    }

    private static void ReadSupport(MenuWorld w)
    {
        if (AircraftCapabilityState.Skywell.Available && AircraftCapabilityState.Skywell.Carried)
        {
            w.SkywellCarried = true;
            w.SkywellDeployed = AircraftCapabilityState.Skywell.Deployed;
            w.SkywellStock = AircraftCapabilityState.Skywell.Stock ?? "";
        }
        w.CanExfil = TheaterState.AirAssault.CanRequestExfil;
    }

    private static void ReadCabin(MenuWorld w)
    {
        if (KeyHints.Live != null)
        {
            w.KeyHintsAvailable = true;
            w.KeyHintsOn = KeyHints.Live.Wanted;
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
            w.CanRecallToBay = WingRosterState.ExtendedOrders.CanRecallToBay;
            w.RecallToBayBlock = WingRosterState.ExtendedOrders.RecallToBayBlock;
        }
        else if (AircraftCapabilityState.CarrierBay.Available && AircraftCapabilityState.CarrierBay.TryRead(out CarrierBayStatus bayStatus))
        {
            w.CanRecallToBay = true;
            w.RecallToBayBlock = bayStatus.RecallBlocked;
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
            case "wing/escort": return () => WingRosterState.WingOrders.EscortMe();
            case "wing/scout": return () => WingRosterState.ExtendedOrders.ScoutAhead();
            case "wing/skywell": return () => WingRosterState.WingOrders.SkywellRearm(false);
            case "wing/skywell/cancel": return () => WingRosterState.WingOrders.SkywellRearm(true);
            case "wing/recall-bay": return RecallToBay;
            case "cockpit/radio": return ToggleRadio;
            case "cockpit/seek": return () => RadioState.ReceiverSeek(1);
            case "cockpit/chatter": return () => RadioState.ToggleMilitaryChatter();
            case "comms/ping/attack": return () => SendPing("ATTACK");
            case "comms/ping/defend": return () => SendPing("DEFEND");
            case "comms/ping/watch": return () => SendPing("WATCH");
            case "comms/ping/sead": return () => SendPing("SEAD");
            case "hud/keys": return () => { if (KeyHints.Live != null) KeyHints.Live.Toggle(); };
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
            case "flight/rh68/mode": return () => { if (AircraftCapabilityState.Rh68.Available) AircraftCapabilityState.Rh68.SetFlightMode((AircraftCapabilityState.Rh68.FlightMode + 1) % MenuCatalog.Rh68Modes.Length); };
            case "flight/rh68/drive": return () => { if (AircraftCapabilityState.Rh68.Available) AircraftCapabilityState.Rh68.SetDriveMode((AircraftCapabilityState.Rh68.DriveMode + 1) % MenuCatalog.Rh68Drives.Length); };
            case "flight/rh68/emcon": return () => { if (AircraftCapabilityState.Rh68.Available) AircraftCapabilityState.Rh68.SetEmcon((AircraftCapabilityState.Rh68.EmconMode + 1) % MenuCatalog.Rh68EmconModes.Length); };
            case "flight/rh68/bays": return () => AircraftCapabilityState.Rh68.ToggleAlphaBays();
            case "flight/rh68/tfr": return () => AircraftCapabilityState.Rh68.ToggleTfrNoe();
            case "flight/rh68/cca": return () => AircraftCapabilityState.Rh68.ToggleCcaLink();
            case "flight/rh68/fold": return () => AircraftCapabilityState.Rh68.ToggleDeckFold();
            case "flight/rh68/hatch": return () => AircraftCapabilityState.Rh68.ToggleHatch();
            case "flight/kr37/wingfold": return () => AircraftCapabilityState.Kr37.ToggleWingFold();
            case "flight/kr37/vector": return () => AircraftCapabilityState.Kr37.ToggleVectoring();
            case "flight/cb43/engine": return () => { if (AircraftCapabilityState.Cb43.Available) AircraftCapabilityState.Cb43.SetEngineMode((AircraftCapabilityState.Cb43.EngineMode + 1) % MenuCatalog.Cb43EngineModes.Length); };
            case "flight/cb43/bays": return () => AircraftCapabilityState.Cb43.TogglePreOpenBays();
            case "flight/cb43/ramp": return () => AircraftCapabilityState.Cb43.ToggleRampHold();
            case "flight/cb43/dircm": return () => AircraftCapabilityState.Cb43.ToggleDircm();
            case "support/skywell": return () => AircraftCapabilityState.Skywell.Toggle();
            case "support/exfil": return () => TheaterState.AirAssault.RequestExfil();
            case "view/mslnext": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.NextMissileView(); };
            case "view/mslprev": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.PrevMissileView(); };
            case "view/mslexit": return () => { if (ModuleServices.TryGet(out HudBoard b) && b != null && b.isActiveAndEnabled) b.ExitMissileView(); };
            case "view/cam/pilot": return CameraPreset(CameraViewKind.Pilot);
            case "view/cam/tail": return CameraPreset(CameraViewKind.Tail);
            case "view/cam/wingtip": return CameraPreset(CameraViewKind.Wingtip);
            case "view/cam/belly": return CameraPreset(CameraViewKind.Belly);
            case "view/cam/ground": return CameraPreset(CameraViewKind.Ground);
            case "view/cam/enemy": return CameraPreset(CameraViewKind.Enemy);
            case "view/cam/weapon": return CameraPreset(CameraViewKind.Weapon);
            case "weapons/drones/targeted-assault": return DroneOrder(DroneTacticalOrder.TargetedAssault);
            case "weapons/drones/dispersed-assault": return DroneOrder(DroneTacticalOrder.DispersedAssault);
            case "weapons/drones/follow": return DroneOrder(DroneTacticalOrder.Follow);
            case "weapons/drones/ramming": return DroneOrder(DroneTacticalOrder.Ramming);
            case "weapons/drones/return": return () => AircraftCapabilityState.Drones.StopPiloting();
            case "weapons/drones/weapon": return () => AircraftCapabilityState.Drones.PilotSwitchWeapon();
            case "weapons/drones/target": return () => AircraftCapabilityState.Drones.PilotNextTarget();
            case "weapons/drones/view": return () => AircraftCapabilityState.Drones.PilotSwitchView();
            case "wing/shape/next": return CycleShape;
        }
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

    private static Action DroneOrder(DroneTacticalOrder order) => () => AircraftCapabilityState.Drones.IssueTacticalOrder(order);

    private static Action CameraPreset(CameraViewKind kind) => () =>
    {
        HudBoard board = ActiveService<HudBoard>();
        if (board != null) board.ToggleCameraView(kind);
    };

    private static void ToggleRadio()
    {
        if (RadioState.ReceiverOn) RadioState.ReceiverToggle();
        else if (RadioState.DeckPlaying) RadioState.DeckTogglePlayback();
        else RadioState.ReceiverToggle();
    }

    private static void RecallToBay()
    {
        if (WingRosterState.ExtendedOrders.Available) WingRosterState.ExtendedOrders.RecallToBay();
        else AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.Recall);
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
