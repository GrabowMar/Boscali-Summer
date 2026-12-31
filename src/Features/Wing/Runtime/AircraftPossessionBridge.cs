using System;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Wing.Runtime;

/// <summary>
/// Clean Host/Singleplayer live takeover of any friendly AI <see cref="Aircraft"/> or mechanical-pilot drone.
/// <para>
/// Fixes all verified Nuclear Option 0.35 handoff pitfalls:
/// 1) Cleanly hands the player's previous aircraft back to AI BEFORE calling <c>Player.SetAircraft(target)</c>
///    so <c>Player.SetAircraft</c> never calls <c>oldAc.StartEjectionSequence()</c> and destroys your old plane.
/// 2) Removes stale <c>GLOC</c> components before entering <c>PilotPlayerState</c> (prevents duplicate GLOC leaks).
/// 3) Unsubscribes <c>StatusDisplay.StatusDisplay_OnDisable</c> and destroys old HUDExtras/physicalHUDExtras/StatusDisplay
///    clones and resets <c>CombatHUD</c>, <c>FlightHud</c>, <c>HUDAppManager</c>, <c>MFDAppManager</c>, <c>TargetCam</c>, and <c>DynamicMap</c>.
/// 4) Notifies <see cref="WingService"/> if the target belonged to the player's wingman roster.
/// </para>
/// </summary>
internal static class AircraftPossessionBridge
{
    public static bool IsDrone(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
            return false;
        Pilot p = aircraft.pilots[0];
        return p != null && p.category == Pilot.Category.Mechanical;
    }

    public static bool CanPossess(Aircraft target, Player localPlayer, out string reason)
    {
        reason = string.Empty;
        if (target == null || target.disabled)
        {
            reason = "Aircraft unavailable";
            return false;
        }
        if (localPlayer == null)
        {
            reason = "No local player";
            return false;
        }
        if (!GameAccess.IsServer())
        {
            reason = "Aircraft takeover is host / single-player only";
            return false;
        }
        if (!target.LocalSim)
        {
            reason = "Aircraft is remotely simulated";
            return false;
        }
        if (target.Player != null)
        {
            reason = target.Player == localPlayer ? "Already piloting this aircraft" : "Piloted by another player";
            return false;
        }
        if (target.HasEjected() || target.pilots == null || target.pilots.Length == 0 || target.pilots[0] == null || target.pilots[0].dead)
        {
            reason = "No live pilot or flight core";
            return false;
        }
        if (localPlayer.HQ == null || target.NetworkHQ != localPlayer.HQ)
        {
            reason = "Not a friendly aircraft";
            return false;
        }
        return true;
    }

    public static bool TryTakeOverAircraft(Aircraft target, Player localPlayer, out string statusMessage)
    {
        if (!CanPossess(target, localPlayer, out statusMessage))
            return false;

        Aircraft previous = localPlayer.Aircraft;
        if (previous != null && previous == target)
        {
            statusMessage = "Already piloting " + target.unitName;
            return true;
        }

        try
        {
            // Step 1: Detach & return previous aircraft to AI cleanly so Player.SetAircraft never ejects it!
            if (previous != null)
                DetachAndReturnAircraftToAi(previous, localPlayer);

            // Step 2: Clear wingman roster slot if this friendly AI aircraft is in the player's wing
            WingService wing = WingService.Instance;
            if (wing != null && wing.Members != null)
            {
                for (int i = 0; i < wing.Members.Count; i++)
                {
                    WingMember m = wing.Members[i];
                    if (m != null && m.Aircraft == target)
                    {
                        wing.TakenOver(m);
                        break;
                    }
                }
            }

            // Step 3: Remove any stale GLOC component before PilotPlayerState.EnterState adds one
            Pilot pilot = target.pilots[0];
            GLOC[] existingGlocs = pilot.GetComponents<GLOC>();
            if (existingGlocs != null)
            {
                for (int i = 0; i < existingGlocs.Length; i++)
                {
                    if (existingGlocs[i] != null)
                        UnityEngine.Object.Destroy(existingGlocs[i]);
                }
            }

            // Step 4: Bind player & network identity onto target aircraft
            localPlayer.SetAircraft(target);
            localPlayer.AttachToAircraft(target);
            target.NetworkplayerRef = new PlayerRef(localPlayer);
            pilot.player = localPlayer;
            pilot.playerControlled = true;
            target.SetUnitName();
            if (target.simplePhysics)
                target.SetComplexPhysics();

            // Step 5: Initialize local player HUD, status display, cockpit camera, and CombatHUD/FlightHud
            CombatHUD combat = SceneSingleton<CombatHUD>.i;
            if (combat != null)
            {
                combat.RemoveAircraft();
                combat.SetAircraft(target);
            }

            FlightHud flightHud = SceneSingleton<FlightHud>.i;
            if (flightHud != null)
                flightHud.SetAircraft(target);

            pilot.SwitchState(pilot.playerState);
            InstallLocalAircraftUi(target, flightHud);

            if (combat != null && target.weaponManager != null)
                combat.ShowWeaponStation(target.weaponManager.currentWeaponStation);

            if (target.targetCam != null)
                target.targetCam.Initialize();

            OnFootState.End(); // a walk would take the camera back
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam != null)
            {
                cam.SetFollowingUnit(target);
                cam.SwitchState(cam.cockpitState);
            }

            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null)
            {
                map.DeselectAllIcons();
                if (DynamicMap.mapMaximized)
                    map.Minimize();
                DynamicMap.EnableCanvas(true);
            }
            FlightHud.EnableCanvas(true);

            statusMessage = (IsDrone(target) ? "PILOTING DRONE: " : "FLYING: ") + target.unitName;
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnitControl.AircraftTakeOver", ex);
            statusMessage = "Aircraft takeover failed (see LogOutput.log)";
            return false;
        }
    }

    internal static void DetachAndReturnAircraftToAi(Aircraft oldAc, Player localPlayer)
    {
        if (oldAc == null) return;

        // 1. Cleanly tear down HUD extras, physical HUD extras, and StatusDisplay (unsubscribing onDisableUnit!)
        TeardownAircraftLocalUi(oldAc);

        // 2. Clear CombatHUD, FlightHud, and map selections
        CombatHUD combat = SceneSingleton<CombatHUD>.i;
        if (combat != null && combat.aircraft == oldAc)
            combat.RemoveAircraft();

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null)
            map.DeselectAllIcons();

        // 3. Clear player reference on Player & Aircraft BEFORE switching pilot state
        if (GameRefs.UnitControlRefs.PlayerRemoveAircraftAuthorityFn != null &&
            oldAc.Identity != null && localPlayer != null && localPlayer.Identity != null &&
            oldAc.Identity.Owner == localPlayer.Identity.Owner)
        {
            try { GameRefs.UnitControlRefs.PlayerRemoveAircraftAuthorityFn(localPlayer, oldAc); }
            catch (Exception ex) { ModLog.WarnOnce("UnitControl.RemoveAircraftAuthority", ex); }
        }
        localPlayer.RemoveAircraft(oldAc);
        oldAc.NetworkplayerRef = default;

        if (UnitRegistry.TryGetPersistentUnit(oldAc.persistentID, out PersistentUnit pu) && pu != null && pu.player == localPlayer)
            pu.player = null;

        oldAc.SetUnitName();

        // 4. Hand pilot cleanly back to AI (initializing AI states once if this was a player-spawned plane)
        if (!oldAc.disabled && oldAc.pilots != null && oldAc.pilots.Length > 0 && oldAc.pilots[0] != null && !oldAc.pilots[0].dead)
        {
            Pilot oldPilot = oldAc.pilots[0];
            oldPilot.player = null;
            oldPilot.playerControlled = false;

            GLOC[] oldGlocs = oldPilot.GetComponents<GLOC>();
            if (oldGlocs != null)
            {
                for (int i = 0; i < oldGlocs.Length; i++)
                {
                    if (oldGlocs[i] != null)
                        UnityEngine.Object.Destroy(oldGlocs[i]);
                }
            }

            SwitchPilotToAi(oldPilot, oldAc);
        }
    }

    private static void SwitchPilotToAi(Pilot pilot, Aircraft ac)
    {
        if (pilot == null || ac == null || !ac.IsServer) return;

        bool airborne = ac.radarAlt > (ac.definition != null ? ac.definition.spawnOffset.y + 1f : 2f);
        if (pilot.pilotType == Pilot.PilotType.Plane)
        {
            if (pilot.AICombatState != null && pilot.AITaxiState != null)
                pilot.SwitchState(airborne ? (PilotBaseState)pilot.AICombatState : pilot.AITaxiState);
            else
                pilot.SetStartingAiState();
        }
        else if (pilot.pilotType == Pilot.PilotType.Helo || pilot.pilotType == Pilot.PilotType.Tiltwing)
        {
            if (pilot.AIHeloCombatState != null && pilot.AIHeloTakeoffState != null)
                pilot.SwitchState(airborne ? (PilotBaseState)pilot.AIHeloCombatState : pilot.AIHeloTakeoffState);
            else
                pilot.SetStartingAiState();
        }
        else
        {
            pilot.SetStartingAiState();
        }
    }

    // In flight the parts of a plane are no children of it, so its cockpit is found by its owner.
    private static global::Cockpit[] CockpitsOf(Aircraft aircraft) =>
        Array.FindAll(UnityEngine.Object.FindObjectsByType<global::Cockpit>(FindObjectsInactive.Include, FindObjectsSortMode.None), c => c.aircraft == aircraft);

    // The game builds the cockpit screen only for the plane the player spawns in, so a plane the AI flew has a black one.
    private static void InstallCockpitScreen(Aircraft target)
    {
        foreach (global::Cockpit cockpit in CockpitsOf(target))
        {
            if (cockpit.tacScreen != null || cockpit.tacScreenUIPrefab == null) continue;
            cockpit.Cockpit_OnAircraftInitialize();
            if (cockpit.tacScreen == null) continue;
            // Its engines run already: the screen's start-up would wait for the throttle and switch the ignition.
            foreach (BootHandler boot in cockpit.tacScreen.GetComponentsInChildren<BootHandler>(true)) boot.enabled = false;
        }
    }

    private static void RemoveCockpitScreen(Aircraft oldAc)
    {
        foreach (global::Cockpit cockpit in CockpitsOf(oldAc))
        {
            if (cockpit.tacScreen == null) continue;
            oldAc.onDisableUnit -= cockpit.Cockpit_OnAircraftDisable;
            UnityEngine.Object.Destroy(cockpit.tacScreen.gameObject);
            cockpit.tacScreen = null;
            cockpit.enabled = false;
        }
    }

    private static void InstallLocalAircraftUi(Aircraft target, FlightHud flightHud)
    {
        InstallCockpitScreen(target);
        AircraftParameters parms = target.GetAircraftParameters();
        if (parms == null) return;

        if (parms.StatusDisplay != null)
        {
            GameObject statusObj = UnityEngine.Object.Instantiate(parms.StatusDisplay, Vector3.zero, Quaternion.identity);
            if (statusObj != null && statusObj.TryGetComponent(out StatusDisplay display) && display != null)
            {
                target.statusDisplay = display;
                display.Initialize(target);
            }
        }

        if (parms.HUDExtras != null && flightHud != null)
        {
            Transform hudCenter = flightHud.GetHUDCenter();
            if (hudCenter != null)
            {
                GameObject extras = UnityEngine.Object.Instantiate(parms.HUDExtras, hudCenter);
                if (extras != null)
                {
                    HUDAppManager appMgr = extras.GetComponentInChildren<HUDAppManager>(true);
                    if (appMgr != null) appMgr.SetupSingleton();
                }
            }
        }

        GameObject physPrefab = parms.physicalHUDExtras;
        if (physPrefab == null && !string.IsNullOrEmpty(parms.aircraftName))
        {
            physPrefab = Resources.Load<GameObject>(parms.aircraftName + "_PhysicalHUDExtras");
            if (physPrefab == null)
                physPrefab = Resources.Load<GameObject>("PhysicalHUDExtras/" + parms.aircraftName + "_PhysicalHUDExtras");
        }

        PhysicalHUDRoot physRoot = SceneSingleton<PhysicalHUDRoot>.i;
        if (physPrefab != null && physRoot != null && physRoot.HUDCenter != null)
        {
            GameObject physObj = UnityEngine.Object.Instantiate(physPrefab, physRoot.HUDCenter);
            if (physObj != null)
            {
                physObj.transform.localPosition = Vector3.zero;
                physObj.transform.localRotation = Quaternion.identity;
                if (physObj.TryGetComponent(out PhysicalHUDAppManager physApps) && physApps != null)
                {
                    physApps.Initialize(target);
                    physApps.SetupSingleton();
                }
            }
        }
    }

    private static void TeardownAircraftLocalUi(Aircraft oldAc)
    {
        if (oldAc == null) return;
        RemoveCockpitScreen(oldAc);

        // Unsubscribe StatusDisplay.StatusDisplay_OnDisable before Destroy (vanilla never unsubscribes!)
        if (oldAc.statusDisplay != null)
        {
            try { oldAc.onDisableUnit -= oldAc.statusDisplay.StatusDisplay_OnDisable; }
            catch (Exception ex) { ModLog.WarnOnce("UnitControl.UnsubStatusDisplay", ex); }
            UnityEngine.Object.Destroy(oldAc.statusDisplay.gameObject);
            oldAc.statusDisplay = null;
        }

        AircraftParameters parms = oldAc.GetAircraftParameters();
        if (parms == null) return;

        FlightHud flightHud = SceneSingleton<FlightHud>.i;
        if (flightHud != null && parms.HUDExtras != null)
            DestroyCloneByPrefab(flightHud.GetHUDCenter(), parms.HUDExtras);

        PhysicalHUDRoot physRoot = SceneSingleton<PhysicalHUDRoot>.i;
        if (physRoot != null && physRoot.HUDCenter != null)
        {
            if (parms.physicalHUDExtras != null)
                DestroyCloneByPrefab(physRoot.HUDCenter, parms.physicalHUDExtras);
            else if (!string.IsNullOrEmpty(parms.aircraftName))
                DestroyCloneByName(physRoot.HUDCenter, parms.aircraftName + "_PhysicalHUDExtras(Clone)");
        }
    }

    private static void DestroyCloneByPrefab(Transform parent, GameObject prefab)
    {
        if (parent == null || prefab == null) return;
        DestroyCloneByName(parent, prefab.name + "(Clone)");
    }

    private static void DestroyCloneByName(Transform parent, string cloneName)
    {
        if (parent == null || string.IsNullOrEmpty(cloneName)) return;
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform child = parent.GetChild(i);
            if (child != null && child.name == cloneName)
            {
                UnityEngine.Object.Destroy(child.gameObject);
                return;
            }
        }
    }
}
