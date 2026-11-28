using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class ThirdPersonHudCenter
    {
        private static Func<Aircraft> own;
        private static Func<bool> external;
        private static bool installed;
        private static int markersFrame = -1;
        private static Canvas lastCanvas;
        private static AllyInfo allyInfo;
        private static AirbaseOverlay airbaseOverlay;

        public static bool OwnsMarkers
        {
            get
            {
                if (!HudLayer.InNativeMarkers || !HudLayer.Enabled) return false;
                int last = Time.frameCount - 1;
                return markersFrame == last && HudLayer.RepairOkFrame == last;
            }
        }

        public static void Install(Func<Aircraft> ownAircraft, Func<bool> externalView)
        {
            own = ownAircraft;
            external = externalView;
            if (installed) return;
            HudLayer.Repair += RefreshProjection;
            installed = true;
        }

        public static void Uninstall()
        {
            if (!installed) return;
            HudLayer.Repair -= RefreshProjection;
            installed = false;
            own = null;
            external = null;
            markersFrame = -1;
            lastCanvas = null;
            allyInfo = null;
            airbaseOverlay = null;
            MarkerInk.Watch(null);
        }

        private static void RefreshProjection(HudView view)
        {
            Aircraft aircraft = own?.Invoke();
            if (aircraft == null || aircraft.cockpit == null) return;
            FlightHud hud = SceneSingleton<FlightHud>.i;
            CombatHUD combatHud = SceneSingleton<CombatHUD>.i;
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            Camera camera = view.Cam;
            if (hud == null || cam == null || camera == null) return;

            if (external != null && external()) LevelCentre(hud, aircraft, cam, camera);
            else if (hud.isActiveAndEnabled) hud.Update();

            if (combatHud == null || combatHud.aircraft != aircraft) return;
            Canvas canvas = hud.canvas;
            if (lastCanvas != canvas)
            {
                allyInfo = canvas != null ? canvas.GetComponentInChildren<AllyInfo>(true) : null;
                airbaseOverlay = canvas != null ? canvas.GetComponentInChildren<AirbaseOverlay>(true) : null;
                lastCanvas = canvas;
            }

            List<HUDUnitMarker> markers = combatHud.markers;
            float jam = combatHud.jamAccumulation;
            GlobalPosition viewPosition = cam.transform.GlobalPosition();
            Vector3 forward = cam.transform.forward;
            FactionHQ hq = aircraft.NetworkHQ;
            MarkerInk.Watch(aircraft);
            if (markers != null)
                for (int i = 0; i < markers.Count; i++)
                {
                    HUDUnitMarker marker = markers[i];
                    if (marker == null || marker.image == null) continue;
                    marker.UpdatePosition(hq, viewPosition, forward);
                    MarkerInk.Apply(marker, hq, viewPosition, jam);
                    if (jam > 0f) marker.JammingDistortion(jam);
                }
            markersFrame = view.Frame;

            combatHud.UpdateHitMarkers();
            RefreshTargetCaptions(combatHud);
            RefreshAllyCaption();
            ThirdPersonWeaponProjection.Refresh(combatHud, aircraft, camera);
            ThirdPersonAirbaseProjection.Refresh(airbaseOverlay, aircraft, camera);
            RefreshObjectives(combatHud, aircraft);
        }

        private static void LevelCentre(FlightHud hud, Aircraft aircraft, CameraStateManager cam, Camera camera)
        {
            Transform hudCenter = hud.GetHUDCenter();
            if (hudCenter == null) return;
            Transform cockpit = aircraft.cockpit.transform;
            Vector3 aimPoint = cockpit.position + cockpit.forward * 4000f;
            Vector3 screenPoint = camera.WorldToScreenPoint(aimPoint);
            if (Vector3.Dot(cam.transform.forward, aimPoint - cam.transform.position) > 0f) screenPoint.z = 0f;
            hudCenter.position = screenPoint;
            hudCenter.rotation = Quaternion.identity;

            Image velocityVector = hud.velocityVector;
            Rigidbody rb = aircraft.CockpitRB();
            if (velocityVector == null || rb == null) return;
            bool show = rb.velocity.magnitude > 10f;
            if (velocityVector.gameObject.activeSelf != show) velocityVector.gameObject.SetActive(show);
            if (!show) return;
            Vector3 velocityScreen = camera.WorldToScreenPoint(cockpit.position + rb.velocity * 1000f);
            if (Vector3.Dot(cam.transform.forward, rb.velocity) > 0f) velocityScreen.z = 0f;
            velocityVector.transform.position = velocityScreen;
        }

        private static void RefreshAllyCaption()
        {
            if (allyInfo == null || !allyInfo.isActiveAndEnabled) return;
            TextMeshProUGUI info = allyInfo.hoveredAllyInfo;
            HUDUnitMarker marker = allyInfo.hoveredAllyMarker;
            if (info != null && info.enabled && marker != null && marker.image != null)
                info.transform.localPosition = marker.image.transform.localPosition;
        }

        private static void RefreshTargetCaptions(CombatHUD combatHud)
        {
            TextMeshProUGUI info = combatHud.targetInfo;

            if (info != null) info.enabled = combatHud.ShowTargetInfo();
            TextMeshProUGUI text = combatHud.targetText;
            Transform tail = combatHud.targetArrowTail;
            if (text != null && text.enabled && tail != null) text.transform.position = tail.position;
        }

        private static void RefreshObjectives(CombatHUD combatHud, Aircraft aircraft)
        {
            ObjectiveOverlayManager manager = combatHud.objectiveOverlay;
            if (manager == null || !manager.isActiveAndEnabled || manager.aircraft != aircraft) return;
            List<ObjectiveOverlay> overlays = manager.overlays;
            List<MissionPosition.PositionResult> results = manager.resultCache;
            if (overlays == null || results == null) return;
            for (int i = 0; i < overlays.Count && i < results.Count; i++)
            {
                ObjectiveOverlay overlay = overlays[i];
                if (overlay == null) continue;
                TextNoOverlap text = overlay.TextNoOverlap;
                if (text == null || text.Text == null) continue;
                Vector2 previousTarget = text.TargetPosition;
                Vector3 previousText = text.Text.transform.position;

                overlay.UpdateOverlay(results[i]);
                Vector2 delta = text.TargetPosition - previousTarget;
                text.PreviousPosition += delta;
                text.Text.transform.position = previousText + (Vector3)delta;
            }
        }
    }
}
