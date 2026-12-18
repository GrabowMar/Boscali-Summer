using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Menu;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static partial class MenuGame
{
    private const float AirborneRadarAlt = 0.2f;
    private const float BayHold = 1e9f, BayHeldAbove = 1e6f;

    private static Aircraft flareOwner, bayDoorOwner, vtolOwner, slingOwner;
    private static FlareEjector[] flareEjectors;
    private static BayDoor[] bayDoors;
    private static bool hasVanillaVtol;
    private static SlingloadHook slingHook;
    private static LaserDesignator laserOwner;
    private static int laserSavedMax;
    private static readonly List<Unit> unitScratch = new List<Unit>(16);
    private static readonly List<Missile> missileScratch = new List<Missile>(16);

    private static Action Bind(MenuRow row) => BindVanilla(row) ?? BindContracts(row);

    private static void ReadAircraft(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a)) return;
        w.Aircraft = a.definition != null ? MenuText.Upper(a.definition.unitName) : "SELF";
        if (w.Aircraft.Length == 0) w.Aircraft = "SELF";
        w.Airborne = a.radarAlt >= AirborneRadarAlt;
        w.Gear = GearOf(a);
    }

    private static GearPhase GearOf(Aircraft a)
    {
        switch (a.gearState)
        {
            case LandingGear.GearState.LockedExtended: return GearPhase.Down;
            case LandingGear.GearState.LockedRetracted: return GearPhase.Up;
            case LandingGear.GearState.Extending: return GearPhase.Extending;
            case LandingGear.GearState.Retracting: return GearPhase.Retracting;
            default: return GearPhase.None;
        }
    }

    private static void ReadExternal(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a)) return;
        ExternalRadialBridge.ReadExternal(a, w);
    }

    private static void ReadFlight(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a)) return;
        var filter = a.GetControlsFilter();
        w.HasAssist = filter != null && filter.HasFlightAssist();
        w.Assist = a.flightAssist;
        if (AircraftCapabilityState.Aoa.Fitted)
        {
            w.HasAoaLimiter = true;
            if (AircraftCapabilityState.Aoa.TryRead(out AoaTelemetry aoa))
            {
                w.AoaOverrideEngaged = aoa.OverrideEngaged;
                w.AoaOverrideLatched = aoa.OverrideLatched;
                w.AoaLimiterDeg = aoa.LimiterDeg;
            }
            else
            {
                w.AoaOverrideEngaged = AircraftCapabilityState.Aoa.OverrideEngaged;
                w.AoaOverrideLatched = AircraftCapabilityState.Aoa.OverrideLatched;
            }
            w.AoaKeyLabel = AircraftCapabilityState.Aoa.KeyLabel ?? "";
        }
        w.HasHover = filter != null && filter.HasAutoHover();
        w.Hover = w.HasHover && a.IsAutoHoverEnabled();
        w.HasAutoland = CockpitState.Autopilot.Available;
        w.AutolandEngaged = w.HasAutoland && CockpitState.Autopilot.LandingEngaged;
        w.AutolandBlock = w.HasAutoland && CockpitState.Autopilot.CanLand ? null : "NOT AVAILABLE NOW";
        w.AutopilotAvailable = CockpitState.Autopilot.Available;
        w.AutopilotEngaged = w.AutopilotAvailable && CockpitState.Autopilot.Engaged;
        w.AutopilotNavActive = w.AutopilotAvailable && CockpitState.Autopilot.NavActive;
        w.AutopilotStatus = w.AutopilotAvailable ? (CockpitState.Autopilot.Status ?? "") : "";
        if (HasVanillaVtolOf(a))
        {
            w.HasVanillaVtol = true;
            ControlInputs inp = a.GetInputs();
            w.VanillaVtolUp = inp != null && inp.customAxis1 >= 0.5f;
        }
        w.Ignition = a.Ignition;
        w.CanEject = !a.HasEjected();
        w.GearAllowedOnGround = ExternalRadialBridge.GearAllowedOnGround(a);
    }

    private static void ReadLights(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a)) return;
        bool? nav = CockpitStateProbe.NavLightsOn(a);
        w.HasNav = CockpitStateProbe.HasNavLights(a) && nav.HasValue;
        w.NavOn = nav ?? false;
        LandingLight light = ActiveService<LandingLight>();
        w.HasLandingLight = light != null;
        w.LandingLight = light != null ? (int)light.Mode : 0;
        bool? nvg = CockpitStateProbe.NightVisionOn();
        w.HasNvg = NightVision.i != null && nvg.HasValue;
        w.NvgOn = nvg ?? false;
        w.HasNvgGain = NightVisionLink.OwnsGain;
        w.NvgGain = NightVisionLink.GainStep;
        if (CockpitState.Lighting.Available)
        {
            w.HasCockpitLights = true;
            w.CockpitLightMode = CockpitState.Lighting.Mode;
        }
    }

    private static T ActiveService<T>() where T : MonoBehaviour =>
        ModuleServices.TryGet(out T service) && service != null && service.isActiveAndEnabled ? service : null;

    private static void ReadWeapons(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a) || a.weaponManager == null || a.weaponStations == null) return;
        WeaponManager wm = a.weaponManager;
        int count = a.weaponStations.Count;
        for (int i = 0; i < count; i++)
        {
            WeaponStation s = a.weaponStations[i];
            var ws = new WorldStation { Name = "STATION " + (i + 1) };
            if (s != null && s.WeaponInfo != null)
            {
                WeaponInfo info = s.WeaponInfo;
                ws.Name = MenuText.Upper(!string.IsNullOrEmpty(info.shortName) ? info.shortName : info.weaponName, 14);
                CargoStationRead.ReadAmmo(s, out ws.Ammo, out _);
                ws.Cargo = CargoStationRead.KindOf(s);
                if (CargoStationRead.UsesLandingZone(s)) w.CargoZoneCapable = true;
                ws.Class = info.gun ? (s.HasTurret() ? StationClass.Turret : StationClass.Gun)
                    : info.bomb ? StationClass.Bomb
                    : info.missile ? (info.effectiveness.antiSurface > info.effectiveness.antiAir ? StationClass.Agm : StationClass.Missile) : StationClass.Other;
            }
            w.Stations.Add(ws);
            if (s != null && wm.currentWeaponStation == s) w.ActiveStation = i;
        }
        w.HasMultipleGuns = wm.HasMultipleGuns();
        w.GunsLinked = CockpitStateProbe.GunsLinked(wm) ?? false;
        w.HasTurrets = wm.StationsWithTurrets() > 0 && CombatHUD.i != null;
        w.TurretAuto = CombatHUD.i != null && CombatHUD.i.turretAutoControl;
        BayDoor[] doors = BayDoorsOf(a);
        w.HasBayDoors = doors.Length > 0;
        w.BayDoorsOpen = BayHeld(doors);
        SlingloadHook sling = SlingOf(a);
        if (sling != null)
        {
            w.HasSlingload = true;
            w.SlingloadDeployed = sling.deployState != SlingloadHook.DeployState.Retracted;
            w.SlingloadState = MenuText.Upper(sling.deployState.ToString(), 16);
        }
        HardpointSet[] hsets = wm.hardpointSets;
        if (hsets != null)
        {
            int extCount = 0;
            for (int i = 0; i < hsets.Length; i++)
            {
                HardpointSet hs = hsets[i];
                if (hs != null && IsExternalStore(hs.mount.WeaponMount)) extCount++;
            }
            if (extCount > 0)
            {
                w.HasJettisonStores = true;
                w.JettisonStoreCount = extCount;
                w.JettisonHostAllowed = GameAccess.IsServer();
            }
        }
        if (AircraftCapabilityState.CarrierBay.Available && AircraftCapabilityState.CarrierBay.TryRead(out CarrierBayStatus status))
        {
            w.HasFighterBay = true;
            w.FighterBaySlots = status.Slots;
            w.LaunchFighterBlocked = status.LaunchBlocked;
            w.LaunchBothBlocked = status.LaunchBothBlocked;
            w.RecallFightersBlocked = status.RecallBlocked;
            w.WaveOffBlocked = status.WaveOffBlocked;
            w.TaskFightersBlocked = status.TaskBlocked;
        }
        if (AircraftCapabilityState.Groza.Available && AircraftCapabilityState.Groza.TryRead(out GrozaControlStatus groza))
        {
            w.HasGrozaControl = true;
            w.GrozaFireMode = (int)groza.FireMode;
            w.GrozaBellyGun = groza.BellyGun ?? "";
            w.GrozaRailMode = (int)groza.RailMode;
            w.GrozaRailState = MenuText.Upper(groza.RailState, 16);
            w.GrozaHasCargo = groza.HasCargo;
            w.GrozaCargoRemaining = groza.CargoRemaining;
            w.GrozaCargoQueued = groza.CargoQueued;
            w.GrozaRampHeld = groza.RampHeld;
        }
        w.CargoZoneAvailable = LandingZoneState.Available;
        if (LandingZoneState.Available && LandingZoneState.TryGetLocal(out GlobalPosition point))
        {
            w.CargoZoneSet = true;
            GlobalPosition self = a.GlobalPosition();
            float dx = point.x - self.x, dz = point.z - self.z;
            float bearing = (Mathf.Atan2(dx, dz) * Mathf.Rad2Deg + 360f) % 360f;
            w.CargoZoneLeg = bearing.ToString("000", System.Globalization.CultureInfo.InvariantCulture) + " DEG / " +
                (new Vector2(dx, dz).magnitude / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " KM";
        }
        w.CargoFixAvailable = TryCargoGroundFix(out _, out string fixName);
        w.CargoFixName = fixName;
    }

    private static void ReadDefence(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a)) return;
        CountermeasureManager cm = a.countermeasureManager;
        IList stations = AircraftReadout.Stations(cm);

        Countermeasure active = cm != null && (stations == null || cm.activeIndex < stations.Count) ? cm.GetActiveCountermeasure() : null;
        w.HasCountermeasures = cm != null && active != null;
        ChaffDispenser chaff = ActiveService<ChaffDispenser>();
        if (w.HasCountermeasures)
        {
            w.Countermeasure = MenuText.Upper(active.displayName, 20);
            bool chaffStop = chaff != null && chaff.Fitted;
            if (stations != null && stations.Count + (chaffStop ? 1 : 0) > 1)
            {
                int index = cm.activeIndex.GetValueOrDefault();   // set whenever GetActiveCountermeasure found one
                w.CountermeasureIndex = index;
                bool last = index >= stations.Count - 1;
                w.NextCountermeasure = chaffStop && !chaff.Selected && last ? "CHAFF"
                    : MenuText.Upper(StationName(stations[last ? 0 : index + 1]), 20);
            }
            FlareEjector[] ejectors = FlaresOf(a);
            w.HasFlares = ejectors.Length > 0;
            foreach (FlareEjector e in ejectors) if (e != null) { w.Flares += e.GetAmmo(); w.FlaresMax += e.GetMaxAmmo(); }
        }
        w.HasRadar = a.radar != null;
        w.RadarOn = a.radar != null && a.radar.activated;
        LaserDesignator ld = a.GetLaserDesignator();
        if (ld != null)
        {
            w.HasLaser = true;
            int curMax = ld.GetMaxTargets();
            if (curMax > 0) { laserOwner = ld; laserSavedMax = curMax; }
            w.LaserArmed = curMax > 0;
        }
        w.HasDrones = AircraftCapabilityState.Drones.Available;
        if (w.HasDrones)
        {
            w.DronesStriking = AircraftCapabilityState.Drones.Striking;
            w.DronesCanStrike = AircraftCapabilityState.Drones.CanStrike;
            for (int i = 0; i < AircraftCapabilityState.Drones.Linkable; i++)
            {
                string name = AircraftCapabilityState.Drones.Name(i);
                w.DroneNames.Add(name);
                w.DroneStates.Add(AircraftCapabilityState.Drones.State(i));
                if (!AircraftCapabilityState.Drones.Owns(i)) continue;
                w.OwnDrones = true;
                if (name.StartsWith("REMORA", StringComparison.Ordinal)) w.OwnRemora = true;
            }
            w.DroneLinked = AircraftCapabilityState.Drones.LinkedIndex;
            w.DroneFeed = AircraftCapabilityState.Drones.FeedShown;
            w.DroneRamMode = AircraftCapabilityState.Drones.RamMode;
            w.DronePiloting = AircraftCapabilityState.Drones.Piloting;
            w.DronePilotBlock = w.DroneLinked >= 0 ? AircraftCapabilityState.Drones.PilotBlock(w.DroneLinked) ?? "" : "";
            w.DroneCanPilot = w.DroneLinked >= 0 && w.DronePilotBlock.Length == 0;
            w.DroneWeapon = MenuText.Upper(AircraftCapabilityState.Drones.PilotWeapon, 20);
            w.DroneTarget = MenuText.Upper(AircraftCapabilityState.Drones.PilotTarget, 22);
            w.DroneCanSwitchWeapon = AircraftCapabilityState.Drones.PilotCanSwitchWeapon;
            w.DroneCanTarget = AircraftCapabilityState.Drones.PilotCanTarget;
            w.DroneChase = AircraftCapabilityState.Drones.PilotChase;
            w.DroneLookWord = MenuText.Upper(AircraftCapabilityState.Drones.LookWord, 16);
            w.DroneZoomWord = MenuText.Upper(AircraftCapabilityState.Drones.ZoomWord, 16);
            if (AircraftCapabilityState.Drones.HasTacticalDrones && !w.DronePiloting)
            {
                w.TargetedAssaultBlock = AircraftCapabilityState.Drones.TacticalOrderBlock(DroneTacticalOrder.TargetedAssault);
                w.DispersedAssaultBlock = AircraftCapabilityState.Drones.TacticalOrderBlock(DroneTacticalOrder.DispersedAssault);
                w.GroundStrikeBlock = AircraftCapabilityState.Drones.TacticalOrderBlock(DroneTacticalOrder.GroundStrike);
                w.CoverBlock = AircraftCapabilityState.Drones.TacticalOrderBlock(DroneTacticalOrder.Cover);
                w.RadarDecoyBlock = AircraftCapabilityState.Drones.TacticalOrderBlock(DroneTacticalOrder.RadarDecoy);
                w.HasTacticalDrones = true;
            }
        }
        if (chaff != null && chaff.Fitted) { w.HasChaff = true; w.Chaff = chaff.Ammo; w.ChaffMax = chaff.MaxAmmo; }
    }

    private static string StationName(object station) => AircraftReadout.StationName(station) ?? "";

    private static FlareEjector[] FlaresOf(Aircraft a)
    {
        if (flareOwner != a) { flareOwner = a; flareEjectors = a.GetComponentsInChildren<FlareEjector>(true); }
        return flareEjectors;
    }

    private static void ReadView(MenuWorld w)
    {
        if (!TryAircraft(out Aircraft a)) return;
        CameraStateManager cams = Cameras;
        w.CameraFollowing = cams != null && cams.followingUnit == a;
        w.Camera = cams == null ? ViewKind.Other : InCockpit() ? ViewKind.Cockpit : InOrbit() ? ViewKind.Orbit : ViewKind.Other;
        w.HasCockpitPoint = a.cockpitViewPoint != null;
        w.CinematicCamera = CinematicViewPatch.Setting?.Value ?? true;
        w.MapAvailable = !DynamicMap.mapMaximized && SceneSingleton<DynamicMap>.i != null;
        HudBoard missiles = ActiveService<HudBoard>();
        if (missiles == null) return;
        w.MissileViewAvailable = true;
        w.MissileViewActive = missiles.MissileViewActive;
        w.CanEnterMissileView = missiles.MissileViewCanEnter;
        w.Missiles = missiles.MissileViewCount;
        w.MissileStatus = MenuText.Upper(missiles.MissileViewStatus, 30);
        w.MissileCurrent = MenuText.Upper(missiles.MissileViewCurrentLabel, 24);
    }

    private static void ReadTargets(MenuWorld w)
    {
        CombatHUD hud = CombatHUD.i;
        w.HudReady = hud != null;
        if (hud == null) return;
        w.HasTargetCycle = AircraftCapabilityState.TargetCycle.Available;
        w.TargetCycleOn = w.HasTargetCycle && AircraftCapabilityState.TargetCycle.Enabled;
        if (TryAircraft(out Aircraft own))
        {
            w.Threats = NearestThreat(own, out _, out float metres);
            w.ThreatKm = w.Threats > 0 ? metres / 1000f : -1f;
            MissileWarning warning = own.GetMissileWarningSystem();
            w.Inbound = warning != null && warning.knownMissiles != null ? warning.knownMissiles.Count : 0;
        }
        var targets = hud.GetTargetList();
        w.Targets = targets?.Count ?? 0;
        if (w.Targets == 0 || !TryAircraft(out Aircraft a)) return;
        float best = float.MaxValue;
        foreach (Unit t in targets)
            if (t != null) best = Mathf.Min(best, (t.transform.position - a.transform.position).magnitude);
        w.NearestKm = best == float.MaxValue ? -1f : best / 1000f;
    }

    private static Action BindVanilla(MenuRow row)
    {
        int index = row.Index;
        switch (row.Id)
        {
            case "weapons/jettison": return With(JettisonExternalStores);
            case "weapons/slingload": return With(a => { SlingloadHook h = SlingOf(a); if (h != null) h.SetState(); });
            case "weapons/link": return With(a => { if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.LinkGuns, a)) a.weaponManager.ToggleGunsLinked(); });
            case "weapons/turret": return With(a => { if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.TurretAuto, a) && CombatHUD.i != null) CombatHUD.i.ToggleAutoControl(); });
            case "defence/nav": return With(a => a.ToggleNavLights());
            case "defence/light": return () => { LandingLight light = ActiveService<LandingLight>(); if (light != null) light.Cycle(); };
            case "defence/cockpit-light": return CockpitState.Lighting.CycleMode;
            case "defence/laser": return With(ToggleLaser);

            case "view/nvg": return () => { if (GameAccess.TryGetNightVisionState(out bool on, out _)) GameAccess.SetNightVisionSelected(!on); };
            case "view/nvg-gain": return NightVisionLink.CycleGain;
            case "defence/dark": return With(GoDark);
            case "flight/gear": return With(ToggleGear);
            case "flight/assist": return With(a => { if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.FlightAssist, a)) a.TogglePitchLimiter(); });
            case "flight/aoa-override": return AircraftCapabilityState.Aoa.ToggleOverride;
            case "flight/hover": return With(a => { if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.AutoHover, a)) a.GetControlsFilter().ToggleAutoHover(); });
            case "flight/vtol-axis": return With(a => { ControlInputs inp = a.GetInputs(); if (inp != null) inp.customAxis1 = inp.customAxis1 >= 0.5f ? 0f : 1f; });
            case "flight/ap/level": return () => CockpitState.Autopilot.Command(AutopilotCommand.Level);
            case "flight/ap/alt": return () => CockpitState.Autopilot.Command(AutopilotCommand.Altitude);
            case "flight/ap/hdg": return () => CockpitState.Autopilot.Command(AutopilotCommand.Heading);
            case "flight/ap/vs": return () => CockpitState.Autopilot.Command(AutopilotCommand.VerticalSpeed);
            case "flight/ap/spd": return () => CockpitState.Autopilot.Command(AutopilotCommand.Speed);
            case "flight/ap/off": return () => CockpitState.Autopilot.Command(AutopilotCommand.Off);
            case "flight/autoland": return CockpitState.Autopilot.ToggleLanding;
            case "flight/engine": return With(a => { if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.Engine, a)) a.CmdToggleIgnition(); });
            case "flight/eject": return With(EjectAircraft);
            case "view/cam": return With(a => SwitchCamera(a, cockpit: InOrbit()));
            case "view/map": return OpenMap;
            case "view/cinematic": return () => { var s = CinematicViewPatch.Setting; if (s != null) s.Value = !s.Value; };
            case "defence/flares": return With(a => { if (a.radarAlt < AirborneRadarAlt) return; ChaffDispenser chaff = ActiveService<ChaffDispenser>(); if (chaff != null) chaff.Deselect(); if (a.countermeasureManager != null) a.countermeasureManager.PopFlares(); });
            case "defence/cm": return With(a => { if (a.countermeasureManager != null) a.countermeasureManager.NextCountermeasure(); });
            case "defence/radar": return With(a => { if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.Radar, a)) a.CmdToggleRadar(); });
            case "defence/chaff": return With(a => { if (a.radarAlt < AirborneRadarAlt) return; ChaffDispenser chaff = ActiveService<ChaffDispenser>(); if (chaff != null) chaff.Pop(); });
            case "weapons/bay": return With(ToggleBayDoors);
            case "weapons/groza/firemode": return AircraftCapabilityState.Groza.CycleFireMode;
            case "weapons/groza/cyclefire": return AircraftCapabilityState.TargetCycle.Toggle;
            case "weapons/groza/railmode": return AircraftCapabilityState.Groza.CycleRailMode;
            case "weapons/groza/ramphold": return AircraftCapabilityState.Groza.ToggleRampHold;
            case "weapons/groza/dropall": return AircraftCapabilityState.Groza.ToggleCargoDropAll;
            case "weapons/fighters/launch": return () => AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.Launch);
            case "weapons/fighters/launchboth": return () => AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.LaunchBoth);
            case "weapons/fighters/task": return () => AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.TaskTargets);
            case "weapons/fighters/recall": return () => AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.Recall);
            case "weapons/fighters/waveoff": return () => AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.WaveOff);
            case "weapons/cargo/setzone": return SetCargoZone;
            case "weapons/cargo/clearzone": return LandingZoneState.ClearLocal;
            case "weapons/cargo/map": return () => { OpenMap(); AvConsole.Open("MAP", MfdStrings.Rail.Map); };
            case "mods/reset": return ExternalRadialBridge.ResetExternalMenu;
        }
        if (row.Id.StartsWith("mods/ext/", StringComparison.Ordinal)) return With(a => ExternalRadialBridge.TriggerExternal(index, a));
        return null;
    }

    private static bool HasVanillaVtolOf(Aircraft a)
    {
        if (vtolOwner != a)
        {
            vtolOwner = a;
            hasVanillaVtol = a != null &&
                (a.GetComponentInChildren<SwivelDuctSystem>(true) != null ||
                 a.GetComponentInChildren<DuctedThrustSystem>(true) != null ||
                 a.GetComponentInChildren<SwingWingController>(true) != null ||
                 a.GetComponentInChildren<CompoundHeloController>(true) != null);
        }
        return hasVanillaVtol;
    }

    private static SlingloadHook SlingOf(Aircraft a)
    {
        if (slingOwner != a)
        {
            slingOwner = a;
            slingHook = a != null ? a.GetComponentInChildren<SlingloadHook>(true) : null;
        }
        return slingHook;
    }

    private static bool IsExternalStore(WeaponMount m) =>
        m != null && !m.turret && !m.missileBay && !m.radar && !m.tailHook && !m.slingloadHook &&
        !m.countermeasure && !m.Cargo && !m.Troops && !m.GunAmmo && (m.info == null || !m.info.gun);

    private static void JettisonExternalStores(Aircraft a)
    {
        if (a == null || a.disabled || a.weaponManager == null) return;
        if (!GameAccess.IsServer()) return;
        HardpointSet[] hsets = a.weaponManager.hardpointSets;
        if (hsets == null) return;
        bool removed = false;
        for (int i = 0; i < hsets.Length; i++)
        {
            HardpointSet hs = hsets[i];
            if (hs == null || !IsExternalStore(hs.mount.WeaponMount)) continue;
            hs.RemoveMounts();
            if (a.loadout != null && i < a.loadout.mounts.Count) a.loadout.mounts[i] = NuclearOption.SavedMission.Loadout.Mount.Empty;
            removed = true;
        }
        if (removed && a.weaponStations != null && a.weaponStations.Count > 0) a.SetActiveStation(0);
    }

    private static void ToggleLaser(Aircraft a)
    {
        LaserDesignator ld = a != null ? a.GetLaserDesignator() : null;
        if (ld == null || GameRefs.AircraftRefs.LaserDesignatorMaxTargets == null) return;
        int cur = ld.GetMaxTargets();
        if (cur > 0)
        {
            laserOwner = ld;
            laserSavedMax = cur;
            GameRefs.AircraftRefs.LaserDesignatorMaxTargets.SetValue(ld, 0);
        }
        else
        {
            GameRefs.AircraftRefs.LaserDesignatorMaxTargets.SetValue(ld, Math.Max(1, laserOwner == ld ? laserSavedMax : 1));
        }
    }

    private static void GoDark(Aircraft a)
    {
        if (a.radar != null && a.radar.activated) a.CmdToggleRadar();
        LaserDesignator ld = a.GetLaserDesignator();
        if (ld != null && ld.GetMaxTargets() > 0) ToggleLaser(a);
        if (CockpitStateProbe.NavLightsOn(a) == true) a.ToggleNavLights();
        LandingLight light = ActiveService<LandingLight>();
        if (light != null) light.SwitchOff();
        if (CockpitState.Lighting.Available)
        {
            for (int guard = 0; guard < 3 && CockpitState.Lighting.Mode != 0; guard++)
                CockpitState.Lighting.CycleMode();
        }
    }

    private static void EjectAircraft(Aircraft a)
    {
        if (a == null || a.disabled || a.HasEjected()) return;
        ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.Eject, a);
        if (!a.HasEjected()) a.StartEjectionSequence();
        if (a.IsLanded() && a.pilots != null && a.pilots.Length > 0 && a.pilots[0] != null)
            a.pilots[0].SwitchState(a.pilots[0].parkedState);
    }

    private static bool GearCanMove(Aircraft a) =>
        a.radarAlt >= AirborneRadarAlt &&
        (a.gearState == LandingGear.GearState.LockedExtended || a.gearState == LandingGear.GearState.LockedRetracted);

    private static void ToggleGear(Aircraft a)
    {
        if (GearCanMove(a))
        {
            if (!ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.Gear, a))
                a.SetGear(a.gearState == LandingGear.GearState.LockedRetracted);
            return;
        }
        if (ExternalRadialBridge.GearAllowedOnGround(a))
            ExternalRadialBridge.TryTriggerVanilla(RadialMenuAction.ActionType.Gear, a);
    }

    private static bool TryCargoGroundFix(out GlobalPosition point, out string name)
    {
        point = default; name = "";
        CombatHUD hud = CombatHUD.i;
        List<Unit> targets = hud != null ? hud.GetTargetList() : null;
        if (targets == null || targets.Count == 0) return false;
        Unit target = targets[0];
        if (target == null || target.disabled || target is Aircraft || target is Missile || target is Ship) return false;
        if (!GameManager.GetLocalHQ(out FactionHQ hq) || hq == null || !hq.TryGetKnownPosition(target, out point)) return false;
        name = target.definition != null ? MenuText.Upper(target.definition.unitName, 25) : "GROUND FIX";
        return true;
    }

    private static void SetCargoZone()
    {
        if (TryCargoGroundFix(out GlobalPosition point, out _)) LandingZoneState.SetLocal(point);
    }

    private static int NearestThreat(Aircraft a, out Aircraft nearest, out float metres)
    {
        nearest = null;
        metres = float.MaxValue;
        FactionHQ hq = a.NetworkHQ;
        if (hq == null) return 0;
        int count = 0;
        GlobalPosition here = a.GlobalPosition();
        IReadOnlyList<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < all.Count; i++)
        {
            Aircraft u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == hq || !hq.TryGetKnownPosition(u, out GlobalPosition known)) continue;
            count++;
            float d = FastMath.Distance(known, here);
            if (d < metres) { metres = d; nearest = u; }
        }
        return count;
    }

    private static BayDoor[] BayDoorsOf(Aircraft a)
    {
        if (bayDoorOwner != a) { bayDoorOwner = a; bayDoors = a.GetComponentsInChildren<BayDoor>(true); }
        return bayDoors;
    }

    private static bool BayHeld(BayDoor[] doors)
    {
        foreach (BayDoor door in doors)
            if (door != null && door.openTimer > BayHeldAbove) return true;
        return false;
    }

    private static void ToggleBayDoors(Aircraft a)
    {
        BayDoor[] doors = BayDoorsOf(a);
        float timer = BayHeld(doors) ? 0f : BayHold;
        foreach (BayDoor door in doors)
            if (door != null) door.OpenDoor(timer);
    }

    private static CameraStateManager Cameras => SceneSingleton<CameraStateManager>.i;
    private static bool InCockpit() => Cameras != null && Cameras.currentState == Cameras.cockpitState;
    private static bool InOrbit() => Cameras != null && Cameras.currentState == Cameras.orbitState;

    private static void SwitchCamera(Aircraft a, bool cockpit)
    {
        CameraStateManager cameras = Cameras;
        if (cameras == null || cameras.followingUnit != a) return;
        if (cockpit && a.cockpitViewPoint != null) cameras.SwitchState(cameras.cockpitState);
        else if (!cockpit) cameras.SwitchState(cameras.orbitState);
    }

    private static void OpenMap()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && !DynamicMap.mapMaximized) map.Maximize();
    }
}
