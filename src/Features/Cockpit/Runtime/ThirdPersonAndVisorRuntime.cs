using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Patches;
using BoscaliSummer.Features.Cockpit.Presentation;
using NuclearOption.PhysicalHUD;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine.UI;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class ThirdPersonAirbaseProjection
{
    public static void Refresh(AirbaseOverlay overlay, Aircraft aircraft, Camera camera)
    {
        if (overlay == null || !overlay.isActiveAndEnabled || aircraft == null || camera == null) return;
        bool landing = overlay.landing;
        Airbase.Runway.RunwayUsage? usage = overlay.runwayUsage;
        RefreshMarker(overlay, aircraft, camera, landing, usage);

        if (landing && usage.HasValue && usage.Value.Runway != null)
            overlay.DrawRunwayBorders(usage.Value.Runway);
        Image glide = overlay.glideslope;
        Image aim = overlay.glideslopeAimPoint;
        if (glide == null || aim == null) return;

        bool show = usage.HasValue && usage.Value.Runway != null && aircraft.gearDeployed &&
            overlay.DrawGlideslope(aircraft, usage.Value);
        glide.enabled = aim.enabled = show;
    }

    private static void RefreshMarker(AirbaseOverlay overlay, Aircraft aircraft, Camera camera,
        bool landing, Airbase.Runway.RunwayUsage? usage)
    {
        Image marker = overlay.airbaseMarker;
        Graphic label = overlay.airbaseLabel;
        if (marker == null || label == null) return;
        Airbase nearest = overlay.nearestAirbase;
        bool taxiing = overlay.taxiingToRunway;
        bool show = nearest != null && nearest.center != null && !landing &&
            (aircraft.radarAlt >= 1f || taxiing);
        Vector3 world = show ? nearest.center.position : Vector3.zero;
        if (show && aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null &&
            aircraft.pilots[0].flightInfo != null && !aircraft.pilots[0].flightInfo.HasTakenOff)
        {
            bool reached = overlay.reachedRunway;
            Transform start = usage.HasValue && usage.Value.Runway != null ? usage.Value.GetStart() : null;
            show = taxiing && !reached && start != null;
            if (show) world = start.position;
        }
        show &= Vector3.Dot(world - camera.transform.position, camera.transform.forward) >= 0f;
        marker.enabled = label.enabled = show;
        if (!show) return;
        bool pinned = HUDFunctions.PinToScreenEdge(world, out Vector3 point, out _);
        marker.transform.position = point;
        label.transform.position = point - (pinned ? point.normalized * 50f : Vector3.up * 20f);
    }
}

/// <summary>
/// Re-aims the game's HUD at the outside camera each frame, so unit markers, velocity vector, captions and objectives sit
/// in the right place in third person.
/// </summary>
internal static class ThirdPersonHudCenter
{
    private static Func<Aircraft> own;
    private static Func<bool> external;
    private static bool installed;
    private static int markersFrame = -1;
    private static int visibilityCursor;
    private static Canvas lastCanvas;
    private static AllyInfo allyInfo;
    private static AirbaseOverlay airbaseOverlay;
    private static bool activeExternal;
    private static CombatHUD droveCombatHud;
    private static FlightHud droveFlightHud;
    private static bool droveDesignator;
    private static Color savedDesignatorColor;
    private static Vector3 savedDesignatorScale;

    public static bool OwnsMarkers
    {
        get
        {
            if (!HudLayer.InNativeMarkers || !HudLayer.Enabled) return false;
            int last = Time.frameCount - 1;
            return markersFrame == last && HudLayer.RepairOkFrame == last;
        }
    }

    public static bool ShouldBridgeTargetSelect(CombatHUD combat)
    {
        if (combat == null) return false;
        bool ownThirdPerson = ExternalHudEnabler.IsOwnAircraftExternalView(out Aircraft thirdPersonAc) &&
            thirdPersonAc == combat.aircraft;
        return ExternalHudBridgeRules.ShouldBridgeTargetSelect(
            activeExternal,
            droveCombatHud == combat,
            ownThirdPerson,
            combat.drawUnitMarkers);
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
        RestoreExternalLegacy();
        if (!installed) return;
        HudLayer.Repair -= RefreshProjection;
        installed = false;
        own = null;
        external = null;
        markersFrame = -1;
        visibilityCursor = 0;
        lastCanvas = null;
        allyInfo = null;
        airbaseOverlay = null;
        MarkerInk.Watch(null);
    }

    public static void RestoreExternalLegacy()
    {
        markersFrame = -1;
        visibilityCursor = 0;
        if (!activeExternal) return;
        activeExternal = false;

        bool physical3D = IsPhysical3D();
        CombatHUD combat = droveCombatHud != null ? droveCombatHud : SceneSingleton<CombatHUD>.i;
        FlightHud flight = droveFlightHud != null ? droveFlightHud : SceneSingleton<FlightHud>.i;
        ExternalHudRestorePlan plan = ExternalHudBridgeRules.EvaluateRestore(
            physical3D,
            combat != null && combat.drawUnitMarkers,
            flight != null && flight.LegacyHUDVisible,
            droveDesignator);

        if (combat != null)
        {
            if (plan.HideLegacyMarkers)
                combat.SetLegacyMarkersVisible(false);

            if (plan.HideTargetCaptions)
            {
                if ((combat.targetArrow != null && combat.targetArrow.enabled) ||
                    (combat.targetText != null && combat.targetText.enabled))
                    combat.SetTargetArrow(false, Vector3.zero, Vector3.zero);
                if (combat.targetInfo != null && combat.targetInfo.enabled)
                    combat.targetInfo.enabled = false;
            }

            if (plan.HideDesignator)
                RestoreDesignator(combat, hide: true);
        }

        if (flight != null && plan.HideVelocityVector &&
            flight.velocityVector != null && flight.velocityVector.gameObject.activeSelf)
        {
            flight.velocityVector.gameObject.SetActive(false);
        }

        droveDesignator = false;
        droveCombatHud = null;
        droveFlightHud = null;
    }

    private static bool IsPhysical3D()
    {
        HUDModeManager modes = SceneSingleton<HUDModeManager>.i;
        return modes != null && modes.IsPhysical3D;
    }

    private static void RestoreDesignator(CombatHUD combat, bool hide)
    {
        if (!droveDesignator) return;
        droveDesignator = false;
        if (combat == null || combat.targetDesignator == null) return;
        Image designator = combat.targetDesignator;
        if (hide && designator.enabled) designator.enabled = false;
        designator.color = savedDesignatorColor;
        designator.transform.localScale = savedDesignatorScale;
    }

    private static void SyncExternalDesignator(CombatHUD combatHud, in ExternalHudBridgePlan plan, bool physical3D)
    {
        if (!physical3D)
        {
            droveDesignator = false;
            return;
        }
        if (plan.DriveDesignator)
        {
            Image designator = combatHud.targetDesignator;
            if (designator == null) return;
            if (!droveDesignator)
            {
                savedDesignatorColor = designator.color;
                savedDesignatorScale = designator.transform.localScale;
                droveDesignator = true;
            }
            if (designator.transform.localScale != Vector3.one)
                designator.transform.localScale = Vector3.one;
            if (ThemeManager.Active != null)
            {
                Color ink = ThemeManager.Active.ColorTheme.AllClear;
                if (designator.color != ink) designator.color = ink;
            }
            if (!designator.enabled) designator.enabled = true;
            return;
        }
        if (plan.RestoreDesignator)
            RestoreDesignator(combatHud, hide: true);
    }

    private static void RefreshProjection(HudView view)
    {
        Aircraft aircraft = own?.Invoke();
        if (aircraft == null || aircraft.cockpit == null)
        {
            RestoreExternalLegacy();
            return;
        }
        FlightHud hud = SceneSingleton<FlightHud>.i;
        CombatHUD combatHud = SceneSingleton<CombatHUD>.i;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        Camera camera = view.Cam;
        if (hud == null || cam == null || camera == null)
        {
            RestoreExternalLegacy();
            return;
        }

        if (droveCombatHud != null && droveCombatHud != combatHud)
            RestoreExternalLegacy();

        activeExternal = true;
        droveFlightHud = hud;

        if (external != null && external()) LevelCentre(hud, aircraft, cam, camera);
        else if (hud.isActiveAndEnabled) hud.Update();

        if (combatHud == null || combatHud.aircraft != aircraft)
        {
            RestoreExternalLegacy();
            return;
        }
        droveCombatHud = combatHud;

        bool physical3D = IsPhysical3D();
        bool ownThirdPerson = ExternalHudEnabler.IsOwnAircraftExternalView(out Aircraft thirdPersonAc) &&
            thirdPersonAc == aircraft;
        ExternalHudBridgePlan plan = ExternalHudBridgeRules.EvaluateActive(
            physical3D,
            combatHud.drawUnitMarkers,
            ownThirdPerson,
            combatHud.landingMode,
            droveDesignator);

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
        {
            if (plan.StepMarkerVisibility && markers.Count > 0 && hq != null)
            {
                if (visibilityCursor >= markers.Count) visibilityCursor = 0;
                HUDUnitMarker vis = markers[visibilityCursor++];
                if (vis != null && vis.unit != null) vis.UpdateVisibility(hq, viewPosition);
            }

            for (int i = 0; i < markers.Count; i++)
            {
                HUDUnitMarker marker = markers[i];
                if (marker == null || marker.image == null) continue;
                marker.UpdatePosition(hq, viewPosition, forward);
                MarkerInk.Apply(marker, hq, viewPosition, jam);
                if (jam > 0f) marker.JammingDistortion(jam);
            }
        }
        markersFrame = view.Frame;

        SyncExternalDesignator(combatHud, plan, physical3D);

        combatHud.UpdateHitMarkers();
        RefreshTargetCaptions(combatHud);
        ThirdPersonWeaponProjection.Refresh(combatHud, aircraft, camera);
        if (plan.RefreshLegacyOverlays)
        {
            RefreshAllyCaption();
            ThirdPersonAirbaseProjection.Refresh(airbaseOverlay, aircraft, camera);
            RefreshObjectives(combatHud, aircraft);
        }
    }

    private static void LevelCentre(FlightHud hud, Aircraft aircraft, CameraStateManager cam, Camera camera)
    {
        Transform hudCenter = hud.GetHUDCenter();
        if (hudCenter == null) return;
        Transform cockpit = aircraft.cockpit.transform;
        Vector3 aimPoint = cockpit.position + cockpit.forward * 4000f;
        Vector3 screenPoint = camera.WorldToScreenPoint(aimPoint);
        if (Vector3.Dot(cam.transform.forward, aimPoint - cam.transform.position) > 0f) screenPoint.z = 0f;
        hudCenter.SetPositionAndRotation(screenPoint, Quaternion.identity);
        Image velocityVector = hud.velocityVector;
        Rigidbody rb = aircraft.CockpitRB();
        if (velocityVector == null || rb == null) return;
        bool show = rb.linearVelocity.magnitude > 10f;
        if (velocityVector.gameObject.activeSelf != show) velocityVector.gameObject.SetActive(show);
        if (!show) return;
        if (!hud.LegacyHUDVisible && ThemeManager.Active != null)
        {
            Color ink = ThemeManager.Active.ColorTheme.AllClear;
            if (velocityVector.color != ink) velocityVector.color = ink;
        }
        Vector3 velocityScreen = camera.WorldToScreenPoint(cockpit.position + rb.linearVelocity * 1000f);
        if (Vector3.Dot(cam.transform.forward, rb.linearVelocity) > 0f) velocityScreen.z = 0f;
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

/// <summary>Places the gun boresight and lead marker, turret crosshairs and bomb impact point (CCIP pipper) correctly for the third-person camera.</summary>
internal static class ThirdPersonWeaponProjection
{
    /// <summary>The active weapon state's hint ("OUT OF RANGE", "SHOOT"...), or null.</summary>
    public static TextMeshProUGUI Hint(CombatHUD hud) => hud == null ? null : hud.weaponState switch
    {
        HUDBoresightState s => s.hint,
        HUDMissileState s => s.hint,
        HUDLaserGuidedState s => s.hint,
        HUDTurretState s => s.hint,
        _ => null
    };

    public static void Refresh(CombatHUD hud, Aircraft aircraft, Camera camera)
    {
        HUDWeaponState state = hud.weaponState;
        if (state is HUDBoresightState gun) RefreshGun(gun, hud, aircraft, camera);
        else if (state is HUDTurretState turret)
        {
            if (turret.crosshairs is HUDTurretCrosshair[] crosshairs)
                foreach (HUDTurretCrosshair crosshair in crosshairs)
                    if (crosshair != null) crosshair.Refresh(camera, out _);
        }
        else if (state is HUDBombingState bomb) RefreshBomb(bomb, aircraft, camera);
    }

    private static Vector3 ScreenPoint(Camera camera, Vector3 point)
    {
        Vector3 screen = camera.WorldToScreenPoint(point);
        screen.z = 0f;
        return screen;
    }

    private static void RefreshGun(HUDBoresightState state, CombatHUD hud, Aircraft aircraft, Camera camera)
    {
        Image boresight = state.boresight;
        if (boresight == null) return;
        Vector3 relativeDirection = state.gunDirectionRelative;
        Vector3 direction = aircraft.transform.TransformDirection(relativeDirection);
        boresight.transform.position = ScreenPoint(camera, aircraft.transform.position + direction * 3000f);
        boresight.enabled = !aircraft.gearDeployed && Vector3.Dot(camera.transform.forward, direction) > 0f;

        Image lead = state.projectedPosition;
        Image target = state.targetPosition;
        Image line = state.line;
        var targets = hud.GetTargetList();
        if (lead == null || !lead.enabled || target == null || line == null ||
            targets == null || targets.Count == 0 || targets[0] == null) return;
        ControlsFilter controls = state.controlsFilter;
        if (controls == null || controls.aimAssist == null || !(controls.aimAssist.accurateAimpoint is GlobalPosition aimPoint)) return;

        target.transform.position = ScreenPoint(camera, targets[0].transform.position);
        Vector3 aim = ScreenPoint(camera, aimPoint.ToLocalPosition());
        lead.transform.position = PlayerSettings.lagPip
            ? boresight.transform.position - aim + target.transform.position : aim;
        Vector3 from = PlayerSettings.lagPip ? Vector3.zero : target.transform.localPosition;
        Vector3 to = lead.transform.localPosition;
        Vector3 delta = from - to;
        line.transform.SetLocalPositionAndRotation((from + to) * .5f, Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg));
        line.enabled = delta.magnitude > 14f;
        line.transform.localScale = new Vector3(Mathf.Max(0f, delta.magnitude - 14f), 1f, 1f);
    }

    private static void RefreshBomb(HUDBombingState state, Aircraft aircraft, Camera camera)
    {
        Image alignment = state.alignmentBar;
        if (alignment != null && alignment.gameObject.activeSelf)
        {
            GlobalPosition target = state.averageTargetPosition;
            Vector3 delta = target - aircraft.GlobalPosition();
            Vector3 horizontal = delta;
            horizontal.y = 0f;
            float height = -delta.y + Vector3.Project(horizontal, aircraft.transform.forward).y;
            Vector3 position = target.ToLocalPosition();
            alignment.transform.position = ScreenPoint(camera, position + Vector3.up * height);
            Vector3 lower = ScreenPoint(camera, position + .9f * height * Vector3.up);
            Vector3 screenDelta = lower - alignment.transform.position;
            alignment.transform.eulerAngles = new Vector3(0f, 0f, -Mathf.Atan2(screenDelta.x, screenDelta.y) * Mathf.Rad2Deg + 180f);
        }

        Image pipper = state.ccipPipper;
        Image line = state.ccipLine;
        TextMeshProUGUI fallTime = state.ccipFallTime;
        if (pipper == null || line == null || fallTime == null) return;
        Vector3 impact = state.ccipImpactPointSmoothed;

        if (!fallTime.enabled) { pipper.enabled = line.enabled = false; return; }

        Vector3 positionWorld = impact + Datum.origin.position;
        if (Vector3.Dot((positionWorld - camera.transform.position).normalized, camera.transform.forward) < .5f)
        {
            pipper.enabled = line.enabled = false;
            return;
        }
        Vector3 point = ScreenPoint(camera, positionWorld);
        pipper.enabled = true;
        pipper.transform.position = point;
        Vector3 velocity = SceneSingleton<FlightHud>.i.velocityVector.transform.position;
        velocity.z = 0f;
        float scale = 1080f / Screen.height;
        Vector3 deltaScreen = velocity - point;
        line.transform.position = point + deltaScreen.normalized * 22f / scale;
        velocity -= deltaScreen.normalized * 8f / scale;
        line.enabled = Vector3.Dot(deltaScreen, velocity - line.transform.position) >= 0f;
        line.transform.eulerAngles = new Vector3(0f, 0f, -Mathf.Atan2(deltaScreen.x, deltaScreen.y) * Mathf.Rad2Deg);
        line.transform.localScale = new Vector3(1f, (line.transform.position - velocity).magnitude * scale, 1f);
    }
}

internal sealed class VisorSwayDriver
{
    private VisorSway sway;
    private Quaternion last;
    private bool have;

    public float X => sway.X;
    public float Y => sway.Y;

    public void Tick(float dt, bool on)
    {
        CameraStateManager state = on ? SceneSingleton<CameraStateManager>.i : null;
        Camera camera = state != null && state.currentState == state.cockpitState ? state.mainCamera : null;
        if (camera == null) { Reset(); return; }
        Quaternion now = camera.transform.localRotation;
        if (!have) { have = true; last = now; sway.Reset(); return; }
        Quaternion turn = Quaternion.Inverse(last) * now;
        last = now;

        float s = (turn.w < 0f ? -2f : 2f) * Mathf.Rad2Deg;
        sway.Step(dt, turn.y * s, -turn.x * s);
    }

    public void Reset()
    {
        have = false;
        sway.Reset();
    }
}

/// <summary>
/// Moves the smoothed chase camera behind your own aircraft in the external view: looks into turns, recentres after free
/// look and stays out of the ground.
/// </summary>
internal sealed class WingviewCameraState
{
    private Aircraft ownship;
    private CameraBaseState state;

    private bool hasEye;
    private Vec3 smoothedEye;
    private bool hasRotation;
    private Quaternion smoothedRotation;

    private bool hasPrevYaw;
    private float prevYawDeg;
    private float smoothedYawRate;
    private bool hasTerrainFraction;
    private float smoothedTerrainFraction = 1f;

    private const float DistanceScale = 1.7f;
    private const float VanillaRestTilt = 20f;
    private float idleTimer;
    private bool hasLastView;
    private float lastPan, lastTilt;

    public void Reset()
    {
        ownship = null;
        state = null;
        hasEye = false;
        hasRotation = false;
        hasPrevYaw = false;
        smoothedYawRate = 0f;
        hasTerrainFraction = false;
        smoothedTerrainFraction = 1f;
        idleTimer = 0f;
        hasLastView = false;
        hasRelative = false;
    }

    private static bool TryGetEligibleAircraft(CameraStateManager cam, out Aircraft aircraft)
    {
        aircraft = null;
        if (!(cam.followingUnit is Aircraft candidate)) return false;
        if (candidate.disabled || candidate.HasEjected()) return false;
        if (candidate.Player == null || !candidate.Player.IsLocalPlayer) return false;
        if (candidate.cockpit == null || candidate.cockpit.IsDetached()) return false;
        aircraft = candidate;
        return true;
    }

    private static bool GlobalGateOpen() =>
        !Application.isBatchMode && !DynamicMap.mapMaximized &&
        !GameplayUI.GameIsPaused && !PlayerSettings.cinematicMode &&
        !UnitControlState.ShouldSuppressWingviewAndRadial;

    public void Tick(CameraStateManager cam, ref float panView, ref float tiltView, float viewDistAdjust, float lookAtTargetLerp)
    {
        if (!GlobalGateOpen() || !TryGetEligibleAircraft(cam, out Aircraft aircraft))
        {
            Reset();
            return;
        }

        if (ownship != aircraft || state != cam.currentState)
        {
            Reset();
            ownship = aircraft;
            state = cam.currentState;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (dt <= 0f) return;

        bool freeLooking = hasLastView &&
            (Mathf.Abs(Mathf.DeltaAngle(lastPan, panView)) > 0.05f || Mathf.Abs(tiltView - lastTilt) > 0.05f);
        if (freeLooking) idleTimer = 0f;
        else idleTimer += dt;

        if (idleTimer >= WingviewMath.RecentreIdleSeconds)
        {
            float recentreAlpha = WingviewMath.SmoothingAlpha(1f / WingviewMath.RecentreTau, dt);
            panView = Mathf.LerpAngle(panView, 0f, recentreAlpha);
            tiltView = Mathf.Lerp(tiltView, VanillaRestTilt, recentreAlpha);
        }
        RememberView(panView, tiltView);

        Vector3 vanillaPosition = cam.transform.position;
        Quaternion vanillaRotation = cam.transform.rotation;
        float followDistance = ApplyPose(cam, aircraft, viewDistAdjust, dt,
            Mathf.DeltaAngle(0f, panView), tiltView - VanillaRestTilt);

        if (lookAtTargetLerp > 0f)
        {
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lookAtTargetLerp));
            cam.transform.SetPositionAndRotation(
                Vector3.Lerp(cam.transform.position, vanillaPosition, t),
                Quaternion.Slerp(cam.transform.rotation, vanillaRotation, t));
        }

        WatchForJump(cam, aircraft, followDistance);
    }

    private Vector3 lastRelative;
    private bool hasRelative;
    private float nextJumpLog;

    private void WatchForJump(CameraStateManager cam, Aircraft aircraft, float followDistance)
    {
        Vector3 relative = cam.transform.position - aircraft.transform.position;
        float delta = (relative - lastRelative).magnitude;
        float threshold = WingviewMath.JumpWarningThreshold(followDistance);
        if (hasRelative && delta > threshold && Time.unscaledTime >= nextJumpLog)
        {
            nextJumpLog = Time.unscaledTime + 1f;
            Plugin.Logger?.LogWarning("[Wingview] camera jumped " + delta.ToString("0.0") + " m relative to the aircraft in one frame");
        }
        lastRelative = relative;
        hasRelative = true;
    }

    private float ApplyPose(CameraStateManager cam, Aircraft aircraft, float viewDistAdjust,
        float dt, float panOffsetDeg, float tiltOffsetDeg)
    {
        Transform nose = aircraft.transform;
        Rigidbody rb = cam.followingRB;
        bool hasVelocity = rb != null;
        Vec3 noseDir = FromUnity(nose.forward);
        Vec3 velocity = hasVelocity ? FromUnity(rb.linearVelocity) : Vec3.Zero;
        Vec3 dir = WingviewMath.BlendDirection(noseDir, velocity, hasVelocity);

        float yawDeg = nose.eulerAngles.y;
        float rawRate = hasPrevYaw ? Mathf.DeltaAngle(prevYawDeg, yawDeg) / dt : 0f;
        prevYawDeg = yawDeg;
        hasPrevYaw = true;
        smoothedYawRate = WingviewMath.ExpSmooth(smoothedYawRate, rawRate, WingviewMath.YawRateSmoothingRate, dt);
        float lead = WingviewMath.LookAheadYaw(smoothedYawRate);
        dir = WingviewMath.ApplyYawOffset(dir, lead);

        dir = WingviewMath.ApplyYawOffset(dir, panOffsetDeg);
        dir = WingviewMath.ApplyPitchOffset(dir, -tiltOffsetDeg);

        float distance = WingviewMath.FollowDistance(aircraft.maxRadius, viewDistAdjust) * DistanceScale;
        WingviewMath.Pose pose = WingviewMath.ComputePose(FromUnity(nose.position), dir, Vec3.Up, distance);

        Vec3 target = FromUnity(nose.position);
        Vec3 offset = pose.Eye - target;
        smoothedEye = hasEye
            ? WingviewMath.ExpSmooth(smoothedEye, offset, WingviewMath.PositionSmoothingRate, dt)
            : offset;
        hasEye = true;

        Vector3 eye = ToUnity(target + smoothedEye);
        Vector3 look = ToUnity(pose.LookTarget);

        Vector3 origin = nose.position;
        Vector3 ray = eye - origin;
        float rayLen = ray.magnitude;
        float desiredFraction = 1f;
        if (rayLen > 1e-3f && Physics.Linecast(origin, eye, out RaycastHit hit, PhysicsLayers.StaticsMask))
        {
            float clip = cam.mainCamera != null ? cam.mainCamera.nearClipPlane + 0.1f : 1.1f;
            float clearance = Mathf.Max(1.1f, clip);
            float safeDist = Mathf.Max(0f, hit.distance - clearance);
            desiredFraction = Mathf.Clamp01(safeDist / rayLen);
        }
        smoothedTerrainFraction = hasTerrainFraction
            ? WingviewMath.SmoothTerrainFraction(smoothedTerrainFraction, desiredFraction, dt)
            : desiredFraction;
        hasTerrainFraction = true;
        if (smoothedTerrainFraction < 0.999f)
            eye = origin + ray * smoothedTerrainFraction;

        Vector3 aim = look - eye;
        if (aim.sqrMagnitude < 1e-6f) return distance;
        Quaternion targetRotation = Quaternion.LookRotation(aim, Vector3.up);
        smoothedRotation = hasRotation
            ? Quaternion.Slerp(smoothedRotation, targetRotation, WingviewMath.SmoothingAlpha(WingviewMath.RotationSmoothingRate, dt))
            : targetRotation;
        hasRotation = true;

        cam.transform.SetPositionAndRotation(eye, smoothedRotation);
        return distance;
    }

    private void RememberView(float pan, float tilt) { lastPan = pan; lastTilt = tilt; hasLastView = true; }

    private static Vec3 FromUnity(Vector3 v) => new Vec3(v.x, v.y, v.z);
    private static Vector3 ToUnity(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
}
