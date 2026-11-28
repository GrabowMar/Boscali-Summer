using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Config;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.Scenario;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Ares.Domain;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Ares.Runtime
{
    internal sealed partial class AresHost : MonoBehaviour, ISceneService
    {
        internal const string PickOwner = "boscali.ares";
        internal static AresHost Active { get; private set; }

        private ModConfiguration settings;
        private ManualLogSource log;

        public string Result { get; private set; } = "Select a unit, then PLACE and right-click the map.";

        public void Configure(ModConfiguration config, ManualLogSource logger)
        {
            settings = config;
            log = logger;
        }

        private void OnEnable() => Active = this;

        private string Say(string line)
        {
            Result = line ?? "";
            return Result;
        }

        private static bool Host(out string refusal)
        {
            refusal = null;

            if (!GameAccess.IsServer()) refusal = "HOST ONLY: ARES runs on the host.";
            else if (NetworkSceneSingleton<Spawner>.i == null) refusal = "No mission is running.";
            return refusal == null;
        }

        public void ResetForScene()
        {
            StopAllCoroutines();
            Disarm();
            batches.Clear();
            protectedUnits.Clear();
            frozen.Clear();
            followers.Clear();
            catalogs.Clear();
            munitions = null;
            ResetCheats();
        }

        private void OnDestroy()
        {
            ResetForScene();
            if (Active == this) Active = null;
        }

        private void Update()
        {
            TickPick();
            TickCheats();
        }

        private void FixedUpdate() => FixedCheats();

        private Action<GlobalPosition, float> onPick;
        private bool pickRepeat, pickDown;
        private int armedFrame;
        private Vector2 downScreen;
        private GlobalPosition downWorld;
        private float lastHeading;
        public string PickLabel { get; private set; }

        public bool Armed => onPick != null;

        private string Arm(string label, string prompt, bool repeat, Action<GlobalPosition, float> pick)
        {
            if (!Host(out string refusal)) return Say(refusal);
            var map = SceneSingleton<DynamicMap>.i;
            if (map == null) return Say("No map.");
            if (!MapPicker.TryArm(PickOwner, MapPicker.GestureRight, prompt)) return Say("The map is busy with another pick. Finish or cancel it first.");
            if (!DynamicMap.mapMaximized) map.Maximize();
            onPick = pick;
            pickRepeat = repeat;
            pickDown = false;
            armedFrame = Time.frameCount;
            PickLabel = label;
            return Say(prompt);
        }

        public void Disarm()
        {
            onPick = null;
            pickDown = false;
            PickLabel = null;
            MapPicker.Disarm(PickOwner);
        }

        private void TickPick()
        {
            if (onPick == null) return;
            var map = SceneSingleton<DynamicMap>.i;
            if (map == null || !DynamicMap.mapMaximized || !MapPicker.IsOwner(PickOwner))
            {
                Disarm();
                return;
            }
            if (MapTool.CancelPressed())
            {
                Disarm();
                Say("Stopped.");
                return;
            }
            if (Time.frameCount <= armedFrame + 1) return;
            if (Input.GetMouseButtonDown(MapTool.Button) && map.TryGetCursorCoordinates(out GlobalPosition at))
            {
                pickDown = true;
                downScreen = Input.mousePosition;
                downWorld = at;
            }
            if (!Input.GetMouseButtonUp(MapTool.Button) || !pickDown) return;
            pickDown = false;
            float heading = lastHeading;
            if (!MapTool.IsClick(downScreen, Input.mousePosition) && map.TryGetCursorCoordinates(out GlobalPosition up))
                heading = AresMath.HeadingFromDrag(up.x - downWorld.x, up.z - downWorld.z, lastHeading);
            lastHeading = heading;
            Action<GlobalPosition, float> pick = onPick;
            if (!pickRepeat) Disarm();
            try { pick(downWorld, heading); }
            catch (Exception error)
            {
                Say("Failed: " + error.Message);
                log?.LogWarning("[Ares] pick action failed: " + error);
            }
        }

        internal static Vector3 Ground(GlobalPosition at, out bool water)
        {
            Vector3 local = at.ToLocalPosition();
            var origin = new Vector3(local.x, Mathf.Max(local.y, Datum.LocalSeaY) + 9000f, local.z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 18000f, PhysicsLayers.StaticsMask) && hit.point.y > Datum.LocalSeaY + 0.5f)
            {
                water = false;
                return hit.point;
            }
            water = true;
            return new Vector3(local.x, Datum.LocalSeaY, local.z);
        }

        internal static float GroundY(Vector3 local) => Ground(local.ToGlobalPosition(), out _).y;

        internal static FactionHQ SideHq(int side)
        {
            switch (side)
            {
                case 0:
                case 1:
                    foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                        if (PortraitFactions.Of(hq) == side) return hq;
                    return null;
                case 2: return FactionRegistry.HqFromName(SideNames.Pmc);
                case 3: return FactionRegistry.HqFromName(SideNames.Pirates);
                default: return null;
            }
        }

        internal static bool LocalAircraft(out Aircraft aircraft) => GameManager.GetLocalAircraft(out aircraft) && aircraft != null;

        private readonly List<Unit> selection = new List<Unit>();

        public List<Unit> Selection()
        {
            selection.Clear();
            var map = SceneSingleton<DynamicMap>.i;
            if (map == null) return selection;
            foreach (MapIcon icon in map.selectedIcons)
                if (icon is UnitMapIcon unitIcon && unitIcon.unit != null && !GameManager.IsLocalAircraft(unitIcon.unit))
                    selection.Add(unitIcon.unit);
            return selection;
        }

        internal static void Remove(Unit unit)
        {
            if (unit == null || unit.Identity == null) return;
            if (unit is Aircraft aircraft && aircraft.pilots != null)
                foreach (Pilot pilot in aircraft.pilots)
                    if (pilot != null) pilot.SwitchState(null);
            Mirage.ServerObjectManager objects = GameAccess.NetworkManagerOrNull?.ServerObjectManager;
            if (objects != null) objects.Destroy(unit.Identity, !unit.Identity.IsSceneObject);
            else Destroy(unit.gameObject);
        }
    }
}
