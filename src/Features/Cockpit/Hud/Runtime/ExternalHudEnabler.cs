using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class ExternalHudEnabler
    {
        private static readonly FieldInfo CanvasField = AccessTools.Field(typeof(FlightHud), "canvas");

        private GameObject forcedHud, forcedMap;
        private CameraStateManager cameraOwner;
        private CameraBaseState cameraState;
        private Unit followingUnit;

        public static bool IsOwnAircraftExternalView(out Aircraft aircraft)
        {
            aircraft = null;
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            Aircraft candidate = hud != null ? hud.aircraft : null;
            if (cam == null || candidate == null || candidate.disabled || candidate.HasEjected() ||
                candidate.Player == null || !candidate.Player.IsLocalPlayer ||
                cam.followingUnit != candidate || candidate.cockpit == null || candidate.cockpit.IsDetached() ||
                (cam.currentState != cam.orbitState && cam.currentState != cam.chaseState))
                return false;
            aircraft = candidate;
            return true;
        }

        public static bool CanShowExternalHud(bool viewingOwnExternally) =>
            viewingOwnExternally && BoscaliSummer.Core.Game.CockpitOverlayGate.NotSuppressed();

        public void Tick(bool viewingOwnExternally)
        {
            if (!CanShowExternalHud(viewingOwnExternally))
            {
                Release();
                return;
            }

            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cameraOwner != cam || cameraState != cam.currentState || followingUnit != cam.followingUnit)
            {
                Release();
                cameraOwner = cam;
                cameraState = cam.currentState;
                followingUnit = cam.followingUnit;
            }

            FlightHud flightHud = SceneSingleton<FlightHud>.i;
            Canvas canvas = flightHud != null ? CanvasField?.GetValue(flightHud) as Canvas : null;
            if (canvas != null)
            {
                GameObject hudObject = canvas.gameObject;
                if (!hudObject.activeSelf)
                {
                    forcedHud = hudObject;
                    FlightHud.EnableCanvas(true);
                }
            }

            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null)
            {
                GameObject mapObject = map.gameObject;
                if (!mapObject.activeSelf)
                {
                    forcedMap = mapObject;
                    DynamicMap.EnableCanvas(true);
                }
            }
        }

        public void Release()
        {
            bool sameNativeView = cameraOwner == null ||
                (cameraOwner == SceneSingleton<CameraStateManager>.i &&
                 cameraOwner.currentState == cameraState && cameraOwner.followingUnit == followingUnit);
            if (sameNativeView)
            {
                if (forcedHud != null) forcedHud.SetActive(false);
                if (forcedMap != null && !DynamicMap.mapMaximized) forcedMap.SetActive(false);
            }
            forcedHud = forcedMap = null;
            cameraOwner = null;
            cameraState = null;
            followingUnit = null;
        }
    }
}
