using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class ThirdPersonHudCenter
    {
        private static readonly AccessTools.FieldRef<CombatHUD, List<HUDUnitMarker>> Markers = FieldRefs.OrNull<CombatHUD, List<HUDUnitMarker>>("markers");
        private static readonly AccessTools.FieldRef<FlightHud, Canvas> HudCanvas = FieldRefs.OrNull<FlightHud, Canvas>("canvas");
        private static readonly AccessTools.FieldRef<CombatHUD, ObjectiveOverlayManager> ObjectiveOverlayRef = FieldRefs.OrNull<CombatHUD, ObjectiveOverlayManager>("objectiveOverlay");
        private static readonly AccessTools.FieldRef<ObjectiveOverlayManager, Aircraft> ObjectiveAircraft = FieldRefs.OrNull<ObjectiveOverlayManager, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<ObjectiveOverlayManager, List<ObjectiveOverlay>> ObjectiveItems = FieldRefs.OrNull<ObjectiveOverlayManager, List<ObjectiveOverlay>>("overlays");
        private static readonly AccessTools.FieldRef<ObjectiveOverlayManager, List<MissionPosition.PositionResult>> ObjectiveResults = FieldRefs.OrNull<ObjectiveOverlayManager, List<MissionPosition.PositionResult>>("resultCache");
        private static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> TargetInfo = FieldRefs.OrNull<CombatHUD, TextMeshProUGUI>("targetInfo");
        private static readonly AccessTools.FieldRef<CombatHUD, TextMeshProUGUI> TargetText = FieldRefs.OrNull<CombatHUD, TextMeshProUGUI>("targetText");
        private static readonly AccessTools.FieldRef<CombatHUD, Transform> TargetArrowTail = FieldRefs.OrNull<CombatHUD, Transform>("targetArrowTail");
        private static readonly AccessTools.FieldRef<AllyInfo, TextMeshProUGUI> AllyInfoText = FieldRefs.OrNull<AllyInfo, TextMeshProUGUI>("hoveredAllyInfo");
        private static readonly AccessTools.FieldRef<AllyInfo, HUDUnitMarker> AllyInfoMarker = FieldRefs.OrNull<AllyInfo, HUDUnitMarker>("hoveredAllyMarker");
        private static readonly Action<CombatHUD> UpdateHitMarkers = AccessTools.MethodDelegate<Action<CombatHUD>>(
            AccessTools.Method(typeof(CombatHUD), "UpdateHitMarkers"));
        private static readonly Func<CombatHUD, bool> ShowTargetInfo = AccessTools.MethodDelegate<Func<CombatHUD, bool>>(
            AccessTools.Method(typeof(CombatHUD), "ShowTargetInfo"));

        private static readonly Action<FlightHud> FlightHudUpdate = AccessTools.MethodDelegate<Action<FlightHud>>(
            AccessTools.Method(typeof(FlightHud), "Update"));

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
            else if (hud.isActiveAndEnabled) FlightHudUpdate(hud);

            if (combatHud == null || combatHud.aircraft != aircraft) return;
            Canvas canvas = NativeRefs.Get(HudCanvas, hud);
            if (lastCanvas != canvas)
            {
                allyInfo = canvas != null ? canvas.GetComponentInChildren<AllyInfo>(true) : null;
                airbaseOverlay = canvas != null ? canvas.GetComponentInChildren<AirbaseOverlay>(true) : null;
                lastCanvas = canvas;
            }

            List<HUDUnitMarker> markers = NativeRefs.Get(Markers, combatHud);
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

            UpdateHitMarkers(combatHud);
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
            TextMeshProUGUI info = NativeRefs.Get(AllyInfoText, allyInfo);
            HUDUnitMarker marker = NativeRefs.Get(AllyInfoMarker, allyInfo);
            if (info != null && info.enabled && marker != null && marker.image != null)
                info.transform.localPosition = marker.image.transform.localPosition;
        }

        private static void RefreshTargetCaptions(CombatHUD combatHud)
        {
            TextMeshProUGUI info = NativeRefs.Get(TargetInfo, combatHud);

            if (info != null) info.enabled = ShowTargetInfo(combatHud);
            TextMeshProUGUI text = NativeRefs.Get(TargetText, combatHud);
            Transform tail = NativeRefs.Get(TargetArrowTail, combatHud);
            if (text != null && text.enabled && tail != null) text.transform.position = tail.position;
        }

        private static void RefreshObjectives(CombatHUD combatHud, Aircraft aircraft)
        {
            ObjectiveOverlayManager manager = NativeRefs.Get(ObjectiveOverlayRef, combatHud);
            if (manager == null || !manager.isActiveAndEnabled || NativeRefs.Get(ObjectiveAircraft, manager) != aircraft) return;
            List<ObjectiveOverlay> overlays = NativeRefs.Get(ObjectiveItems, manager);
            List<MissionPosition.PositionResult> results = NativeRefs.Get(ObjectiveResults, manager);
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
