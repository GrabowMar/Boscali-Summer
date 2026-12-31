using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// Vanilla-integrated <see cref="CameraBaseState"/> handling:
    /// 1) Satellite-style unit-switch transitions that hold the world origin still while high up (<see cref="SwitchTransitionMath"/>),
    /// 2) Role-tailored surface &amp; naval camera modes: Orbit (3rd-person with terrain/hull avoidance),
    ///    the crew member's seat inside the vehicle (<see cref="UnitCockpitView"/>),
    ///    Gunner Optic (stabilized multi-step optical zoom with close-mesh culling),
    ///    Ship Bridge &amp; Carrier Flight Deck (curated + auto-discovered viewpoints with 0.2m near clip),
    ///    and Commander Binoculars (independent zoom state).
    /// </summary>
    internal sealed class UnitControlCameraState : CameraBaseState
    {
        private const float DefaultNearClipFallback = 1.0f;
        private const float DefaultShadowDistance = 2000f;
        private const float AimMaxDistanceMeters = 45000f;
        private const float BridgeNearClip = 0.20f;
        private const float OpticNearClip = 0.25f;
        // Trees are drawn as groves some 50 m across: one whose middle is this near the line of sight may fill the view.
        private const float GroveRadius = 25f;

        private static readonly float[] GroundSightPowers = { 2f, 4f, 8f, 12f };
        private static readonly float[] ShipSightPowers = { 2f, 4f, 8f, 16f };

        // The view's answer to shots and blasts: a damped spring in degrees, x to the right and y up.
        private const float KickSpeedDeg = 26f, KickStiffness = 90f, KickDamping = 14f, BlendSeconds = 0.18f, MinOrbitFactor = 0.45f;

        /// <summary>How long the view stays on a lost unit before it moves on.</summary>
        public const float WreckSeconds = 2.2f;

        private struct BridgeStation
        {
            public string Label;
            public bool IsFlightDeck;
            public Transform Mount;
            public Vector3 LocalOffset;
            public float DefaultYawOffsetDeg;
            public float DefaultPitchDeg;
        }

        private readonly UnitControlPresenter owner;
        private readonly UnitSwitchAudio switchAudio;
        private UnitControlSettings settings;

        // Pre-allocated physics scratch buffers (zero GC in Update/LateUpdate)
        private struct CachedUnitRenderer
        {
            public Renderer Renderer;
            public Bounds LocalBounds;
            public bool HasLocalBounds;
        }

        private readonly RaycastHit[] sphereHits = new RaycastHit[16];
        private readonly RaycastHit[] aimHitBuffer = new RaycastHit[16];
        private readonly float[] trees = new float[96 * 3];
        private readonly List<Renderer> scratchRenderers = new List<Renderer>(64);
        private readonly List<CachedUnitRenderer> unitRenderers = new List<CachedUnitRenderer>(64);
        private readonly List<CachedUnitRenderer> hiddenRenderers = new List<CachedUnitRenderer>(32);
        private readonly List<BridgeStation> bridgeStations = new List<BridgeStation>(4);
        private readonly UnitCockpitView interior = new UnitCockpitView();

        // Attached surface unit & discovered mounts
        private Unit controlledUnit;
        private SurfaceUnitKind controlledKind;
        private Transform preferredOpticMount;
        private Transform discoveredOpticMount;
        private float unitRadius = 6f;
        private float unitHeight = 3.5f;
        private float unitLength = 8f;
        private float unitRideHeight = 1.2f;
        private bool isCarrierShip, trails;

        // Camera mode & per-mode independent zoom/orientation state
        private SurfaceCameraMode activeMode = SurfaceCameraMode.Orbit;
        private SurfaceCameraMode modeBeforeBinoculars = SurfaceCameraMode.Orbit;
        private SurfaceCameraMode modeBeforeOptic = SurfaceCameraMode.Orbit;
        private int bridgeStationIndex;

        // Shared yaw/pitch convention: yawDeg in [0, 360), pitchDeg positive = UP, negative = DOWN
        private float lookYawDeg;
        private float lookPitchDeg = -14f;
        private float smoothedYawDeg;
        private float smoothedPitchDeg = -14f;
        private float smoothedShipRollDeg;
        private Vector3 smoothedPivotWorld;
        private bool pivotInitialized;
        private uint lastEx3UnitId;
        private uint lastEx3ShakeSeq;
        private float smoothedEx3PivotOffset;
        private float smoothedEx3FovKick;

        // Independent per-mode zoom values (prevents PlayableVehicles binocular zoom overwrite bug)
        private float orbitDistanceFactor = 1.0f;
        private float orbitZoomVelocity;
        private int opticZoomIndex;
        private float opticFovCurrent = 45f;
        private float bridgeFovCurrent = 64f;
        private float binocularFov = 14f;
        private float binocularFovCurrent = 14f;
        private float activeFovCurrent = 60f;
        private float defaultExternalFov = 60f;

        // Saved vanilla camera/render state (always restored in LeaveState / Cleanup)
        private bool hasSavedRenderState;
        private float savedNearClip = DefaultNearClipFallback;
        private float savedShadowDistance = DefaultShadowDistance;
        private bool stateEntered;

        private Vector2 kick, kickSpeed;

        // Aim follows the steady view; the mode blend and the kick only move what is seen.
        private Vector3 aimPosition, blendOffset;
        private Quaternion aimRotation = Quaternion.identity, blendRotation = Quaternion.identity;
        private float aimSkip, blendFov, blendLeft, wreckSince;
        private float groveLift;
        private bool hasAim, wreck;

        // The running unit switch
        private readonly SatelliteLook satellite = new SatelliteLook();
        private SwitchTransitionState transitionState;
        private SwitchTransitionSample transit;
        private Unit transitionFromUnit, transitionToUnit;
        private GlobalPosition transitionSource;
        private SwitchView startView;
        private Vector3 startOffset;
        private Quaternion startRotation = Quaternion.identity;
        private bool startsOutside, holdsOrigin;
        private string transitionCallsign = string.Empty;
        private SurfaceUnitKind transitionTargetKind;
        private Action transitionOnTouchdown, transitionOnCancelled;
        private float hudRevealAlpha = 1f;

        public UnitControlCameraState(UnitControlPresenter presenter, UnitSwitchAudio audio)
        {
            owner = presenter;
            switchAudio = audio;
        }

        public void Configure(UnitControlSettings unitSettings)
        {
            settings = unitSettings;
        }

        public bool IsTransitioning => transitionState.IsRunning;
        public SurfaceCameraMode ActiveMode => activeMode;
        public Unit ControlledUnit => controlledUnit;
        public SurfaceUnitKind ControlledKind => controlledKind;

        /// <summary>The interior the player sits in, for its displays and controls; null in every other view.</summary>
        public UnitCockpit Interior => interior.Current;

        public float HudRevealAlpha => hudRevealAlpha;

        /// <summary>The latest frame of the running switch; its overhead share is 0 outside one.</summary>
        public ref readonly SwitchTransitionSample Transit => ref transit;
        public string TransitCallsign => transitionCallsign;
        public Unit TransitTarget => transitionToUnit;

        /// <summary>A switch whose old unit was lost under way: the game threw the camera into its free view, but the new unit still waits.</summary>
        public bool CanResume(CameraStateManager cam) =>
            IsTransitioning && cam.currentState == cam.freeState && transitionToUnit != null && !transitionToUnit.disabled &&
            (transitionFromUnit == null || transitionFromUnit.disabled);

        public bool IsCarrierShip => isCarrierShip;
        public bool InWreck => wreck;
        public float WreckSince => wreckSince;

        public bool IsCarrierFlightDeck =>
            activeMode == SurfaceCameraMode.Bridge &&
            bridgeStationIndex >= 0 &&
            bridgeStationIndex < bridgeStations.Count &&
            bridgeStations[bridgeStationIndex].IsFlightDeck;

        public bool WantsManualAim
        {
            get
            {
                if (IsTransitioning) return false;
                if (controlledUnit == null || controlledUnit.disabled) return false;
                if (DynamicMap.mapMaximized) return false;
                if (Cursor.visible) return false;
                return true;
            }
        }

        /// <summary>Throws the view: the own gun lifts it, a blast nearby pushes it any way. Strength 1 is a heavy gun.</summary>
        public void Kick(float strength, bool ownGun)
        {
            Vector2 way = ownGun ? new Vector2(UnityEngine.Random.Range(-0.25f, 0.25f), 1f) : UnityEngine.Random.insideUnitCircle.normalized;
            kickSpeed += way * (KickSpeedDeg * Mathf.Clamp01(strength));
        }

        /// <summary>Keeps the view on the lost unit, outside it, drifting back.</summary>
        public void BeginWreck()
        {
            if (controlledUnit == null) return;
            SetCameraMode(SurfaceCameraMode.Orbit);
            interior.Detach();
            wreck = true;
            wreckSince = Time.unscaledTime;
        }

        public void SetPreferredOpticMount(Transform opticMount)
        {
            preferredOpticMount = opticMount;
            if (controlledUnit != null)
                discoveredOpticMount = DiscoverOpticMount(controlledUnit, opticMount);
        }

        public void AttachUnit(Unit unit, SurfaceUnitKind kind, Transform opticMount, bool preserveOrientation)
        {
            RestoreHiddenRenderers();
            unitRenderers.Clear();
            interior.Attach(unit);

            controlledUnit = unit;
            controlledKind = kind;
            preferredOpticMount = opticMount;
            discoveredOpticMount = null;
            bridgeStations.Clear();
            bridgeStationIndex = 0;
            isCarrierShip = false;
            pivotInitialized = false;
            smoothedShipRollDeg = 0f;
            lastEx3UnitId = 0u;
            lastEx3ShakeSeq = 0u;
            smoothedEx3PivotOffset = 0f;
            smoothedEx3FovKick = 0f;
            if (unit != null && unit.persistentID.IsValid &&
                Ex3ControlState.TryGetTelemetry(unit.persistentID.Id, out Ex3Telemetry initExo) && initExo.Valid)
            {
                lastEx3UnitId = unit.persistentID.Id;
                lastEx3ShakeSeq = initExo.ShakeSeq;
            }
            wreck = false;
            blendLeft = 0f;
            CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
            if (preserveOrientation && unit != null && mgr != null && mgr.mainCamera != null)
                BlendFrom(mgr, unit);

            if (unit == null)
            {
                activeMode = SurfaceCameraMode.Orbit;
                return;
            }

            CacheUnitRenderers(unit);
            ComputeUnitDimensions(unit, kind, out unitRadius, out unitHeight, out unitLength, out unitRideHeight);
            trails = UnitCameraFraming.Trails(kind, unitLength, unit.maxRadius);
            discoveredOpticMount = DiscoverOpticMount(unit, opticMount);

            if (UnitCameraFraming.SupportsBridgeView(kind, unitLength, unitHeight) && !interior.Available)
                DiscoverShipBridgeStations(unit);

            defaultExternalFov = ClampExternalFov(PlayerSettings.defaultExternalFoV);
            orbitDistanceFactor = 1.0f;
            orbitZoomVelocity = 0f;
            opticZoomIndex = 0;
            opticFovCurrent = OpticFov();
            bridgeFovCurrent = 64f;
            binocularFovCurrent = binocularFov;

            if (!preserveOrientation)
            {
                Vector3 fwd = unit.transform.forward;
                float unitHeading = (fwd.x * fwd.x + fwd.z * fwd.z > 1e-4f)
                    ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg
                    : 0f;
                lookYawDeg = Scalar.Wrap360(unitHeading);
                lookPitchDeg = UnitCameraFraming.DefaultOrbitPitchDeg(kind, unitRadius);
                smoothedYawDeg = lookYawDeg;
                smoothedPitchDeg = lookPitchDeg;
                activeFovCurrent = defaultExternalFov;
            }
            else
            {
                smoothedYawDeg = lookYawDeg;
                smoothedPitchDeg = lookPitchDeg;
            }

            activeMode = SurfaceCameraMode.Orbit;
            modeBeforeBinoculars = SurfaceCameraMode.Orbit;
            modeBeforeOptic = SurfaceCameraMode.Orbit;
            hudRevealAlpha = IsTransitioning ? hudRevealAlpha : 1f;
        }

        public void DetachUnit()
        {
            RestoreHiddenRenderers();
            unitRenderers.Clear();
            interior.Detach();
            controlledUnit = null;
            controlledKind = SurfaceUnitKind.None;
            preferredOpticMount = null;
            discoveredOpticMount = null;
            bridgeStations.Clear();
            bridgeStationIndex = 0;
            isCarrierShip = false;
            pivotInitialized = false;
            lastEx3UnitId = 0u;
            lastEx3ShakeSeq = 0u;
            smoothedEx3PivotOffset = 0f;
            smoothedEx3FovKick = 0f;
            wreck = false;
            blendLeft = 0f;
            activeMode = SurfaceCameraMode.Orbit;
            modeBeforeBinoculars = SurfaceCameraMode.Orbit;
            modeBeforeOptic = SurfaceCameraMode.Orbit;
        }

        public void BeginTransition(
            CameraStateManager cam,
            Unit fromUnit,
            Unit toUnit,
            string targetCallsign,
            SurfaceUnitKind targetKind,
            Action onTouchdown,
            Action onCancelled)
        {
            if (toUnit == null || toUnit.disabled || cam == null || cam.mainCamera == null)
            {
                CancelTransition(invokeCallback: false);
                onCancelled?.Invoke();
                return;
            }

            // Picking another unit from high up goes on from there instead of dropping back to the unit just left.
            bool canRise = fromUnit != null && !(IsTransitioning && transit.Overhead01 > 0.5f);
            transitionFromUnit = canRise ? fromUnit : null;
            transitionToUnit = toUnit;
            transitionCallsign = !string.IsNullOrEmpty(targetCallsign)
                ? targetCallsign
                : (toUnit.unitName ?? "UNIT");
            transitionTargetKind = targetKind;
            transitionOnTouchdown = onTouchdown;
            transitionOnCancelled = onCancelled;
            wreck = false;

            Vector3 from = fromUnit != null ? fromUnit.transform.position : cam.transform.position;
            transitionSource = from.ToGlobalPosition();
            startView = canRise ? FrameUnit(fromUnit, UnitControlPresenter.ResolveUnitKind(fromUnit)) : default;
            startsOutside = canRise && TakeStartView(cam, from);

            SwitchView end = FrameUnit(toUnit, targetKind);
            Vector3 delta = toUnit.transform.position - from;
            transitionState = SwitchTransitionMath.Begin(canRise, Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z), startView.Radius, end.Radius,
                settings != null ? settings.SwitchTransitionSpeed.Value : 1f);
            transit = default;
            hudRevealAlpha = 0f;
            UnitControlState.SetTransitioning(true);

            interior.Leave();
            // Switch camera manager into our state cleanly without moving cam.transform to a stale pivot.
            if (cam.currentState != this)
                cam.SwitchState(this);
            else
                RestoreHiddenRenderers();
        }

        // An outside view of the unit is where the switch starts from. Out of a seat, a sight or a far camera it cuts behind the
        // unit first: the way out of those goes through the hull or across the country.
        private bool TakeStartView(CameraStateManager cam, Vector3 anchor)
        {
            if (cam.currentState == this && (IsTransitioning || activeMode != SurfaceCameraMode.Orbit)) return false;
            Transform eye = cam.transform;
            Vector3 focus = anchor + Vector3.up * startView.FocusHeight;
            float distance = Vector3.Distance(eye.position, focus);
            if (distance < startView.Radius * 0.9f || distance > Mathf.Max(startView.Radius * 12f, 60f)) return false;

            Vector3 look = eye.forward;
            float yaw = look.x * look.x + look.z * look.z > 1e-5f ? Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg : startView.YawDeg;
            startOffset = eye.position - anchor;
            startRotation = eye.rotation;
            startView = new SwitchView(startView.Anchor, startView.FocusHeight, distance, Scalar.Wrap360(yaw),
                Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg, ClampExternalFov(cam.mainCamera.fieldOfView), startView.Radius);
            return true;
        }

        public void CancelTransition(bool invokeCallback)
        {
            bool wasRunning = transitionState.IsRunning;
            Action cancelled = transitionOnCancelled;
            EndTransition();
            hudRevealAlpha = controlledUnit != null ? 1f : 0f;
            if (wasRunning && invokeCallback && cancelled != null)
                cancelled();
        }

        private void EndTransition()
        {
            transitionState = default;
            transit = default;
            transitionFromUnit = transitionToUnit = null;
            transitionOnTouchdown = transitionOnCancelled = null;
            transitionCallsign = string.Empty;
            satellite.Release();
            HoldOrigin(false);
            UnitControlState.SetTransitioning(false);
        }

        // Moving the origin moves every object in the scene. Following a camera that jumps kilometres, it would do so nearly
        // every frame; a map that is loading holds it too and keeps its hold.
        private void HoldOrigin(bool on)
        {
            if (on == holdsOrigin || (on && FloatingOrigin.LockOrigin)) return;
            FloatingOrigin.LockOrigin = holdsOrigin = on;
        }

        public void CycleCameraMode()
        {
            if (IsTransitioning || controlledUnit == null) return;

            if (activeMode == SurfaceCameraMode.Binoculars)
            {
                SetCameraMode(modeBeforeBinoculars);
                return;
            }

            if (activeMode == SurfaceCameraMode.Bridge && bridgeStationIndex + 1 < bridgeStations.Count)
            {
                bridgeStationIndex++;
                ResetBridgeLookOrientation();
                return;
            }
            bridgeStationIndex = 0;

            SurfaceCameraMode next = UnitCockpitMath.NextView(activeMode, interior.Available, bridgeStations.Count > 0);
            if (next == SurfaceCameraMode.Cockpit)
            {
                RestoreHiddenRenderers(); // the first look inside measures the seat from the parts that are drawn
                if (!interior.Enter()) next = SurfaceCameraMode.Optic;
            }
            SetCameraMode(next);
        }

        public void SetCameraMode(SurfaceCameraMode mode) => SwitchView(mode, back: false);

        /// <summary>The sight on, or off again: back to the view it was taken from.</summary>
        public void ToggleSight()
        {
            if (IsTransitioning || controlledUnit == null) return;
            if (activeMode == SurfaceCameraMode.Optic) SwitchView(modeBeforeOptic, back: true);
            else SetCameraMode(SurfaceCameraMode.Optic);
        }

        // back: the view was left for the sight and keeps the sight's aim, on a bridge too.
        private void SwitchView(SurfaceCameraMode mode, bool back)
        {
            if (controlledUnit == null) return;

            if ((mode == SurfaceCameraMode.Bridge && bridgeStations.Count == 0) ||
                (mode == SurfaceCameraMode.Cockpit && !interior.Enter()))
            {
                mode = SurfaceCameraMode.Orbit;
            }

            if (activeMode == mode) return;

            if (mode == SurfaceCameraMode.Binoculars)
                modeBeforeBinoculars = activeMode;
            else if (mode == SurfaceCameraMode.Optic && !(activeMode == SurfaceCameraMode.Binoculars && modeBeforeBinoculars == SurfaceCameraMode.Optic))
                modeBeforeOptic = activeMode == SurfaceCameraMode.Binoculars ? modeBeforeBinoculars : activeMode;

            // The new view looks at the spot the old one aimed at, and the eye glides there instead of cutting. In and out of a
            // seat it cuts: the way goes through the hull, and an interior is not to be seen from outside.
            bool aimed = TryGetAimQuery(out _, out _, out Vector3 aimAt, out bool onSomething, out _) && onSomething;
            CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
            if (activeMode == SurfaceCameraMode.Cockpit && mode != SurfaceCameraMode.Cockpit)
                RestoreHiddenRenderers();
            if (activeMode == SurfaceCameraMode.Cockpit || mode == SurfaceCameraMode.Cockpit) blendLeft = 0f;
            else if (mgr != null && mgr.mainCamera != null && !IsTransitioning)
            {
                BlendFrom(mgr, controlledUnit);
            }
            activeMode = mode;
            orbitZoomVelocity = 0f;

            if (activeMode == SurfaceCameraMode.Bridge && !back)
            {
                bridgeStationIndex = Mathf.Clamp(bridgeStationIndex, 0, Math.Max(0, bridgeStations.Count - 1));
                ResetBridgeLookOrientation();
            }
            else
            {
                if (activeMode == SurfaceCameraMode.Optic)
                {
                    opticZoomIndex = Mathf.Clamp(opticZoomIndex, 0, SightPowers.Length - 1);
                    opticFovCurrent = OpticFov();
                }
                else if (activeMode == SurfaceCameraMode.Binoculars)
                {
                    binocularFovCurrent = binocularFov;
                }

                Vector3 look = aimAt - EyeFor(activeMode);
                if (aimed && look.sqrMagnitude > 1f)
                {
                    bool orbit = activeMode == SurfaceCameraMode.Orbit;
                    lookYawDeg = smoothedYawDeg = Scalar.Wrap360(Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                    lookPitchDeg = smoothedPitchDeg = Mathf.Clamp(Mathf.Asin(look.normalized.y) * Mathf.Rad2Deg, orbit ? -80f : -45f, orbit ? 65f : 82f);
                }
                if (activeMode == SurfaceCameraMode.Cockpit)
                {
                    interior.LookAhead(ref lookYawDeg, ref lookPitchDeg);
                    smoothedYawDeg = lookYawDeg;
                    smoothedPitchDeg = lookPitchDeg;
                }
            }

            ApplyNearClipForActiveMode(SceneSingleton<CameraStateManager>.i);
        }

        public void ToggleBinoculars()
        {
            if (IsTransitioning || controlledUnit == null) return;
            if (activeMode == SurfaceCameraMode.Binoculars)
                SetCameraMode(modeBeforeBinoculars);
            else
                SetCameraMode(SurfaceCameraMode.Binoculars);
        }

        public void FillTelemetry(out UnitCameraTelemetry telemetry)
        {
            float baseFov = defaultExternalFov > 1f ? defaultExternalFov : 60f;
            float curFov = activeFovCurrent > 1f ? activeFovCurrent : baseFov;
            float mag = Mathf.Tan(baseFov * 0.5f * Mathf.Deg2Rad) /
                        Mathf.Max(0.001f, Mathf.Tan(curFov * 0.5f * Mathf.Deg2Rad));

            string stationLabel;
            if (activeMode == SurfaceCameraMode.Bridge &&
                bridgeStationIndex >= 0 && bridgeStationIndex < bridgeStations.Count)
            {
                stationLabel = bridgeStations[bridgeStationIndex].Label;
            }
            else if (activeMode == SurfaceCameraMode.Cockpit && !string.IsNullOrEmpty(interior.Station))
            {
                stationLabel = interior.Station;
            }
            else
            {
                stationLabel = UnitHudSnapshot.FormatCameraStationLabel(activeMode, IsCarrierFlightDeck);
            }

            telemetry = new UnitCameraTelemetry
            {
                Mode = activeMode,
                ZoomFovDeg = curFov,
                DefaultFovDeg = baseFov,
                ZoomMagnification = Mathf.Max(0.5f, mag),
                StationLabel = stationLabel,
                CameraYawDeg = Scalar.Wrap360(smoothedYawDeg),
                CameraPitchDeg = smoothedPitchDeg,
                Stabilized = activeMode == SurfaceCameraMode.Optic || activeMode == SurfaceCameraMode.Binoculars,
                NightVisionActive = GameAccess.TryGetNightVisionState(out _, out bool nightVision) && nightVision,
            };
        }

        public bool TryGetAimQuery(
            out Vector3 rayOrigin,
            out Vector3 rayDirection,
            out Vector3 aimWorldPoint,
            out bool hasWorldHit,
            out Unit aimedUnit)
        {
            rayOrigin = Vector3.zero;
            rayDirection = Vector3.forward;
            aimWorldPoint = Vector3.zero;
            hasWorldHit = false;
            aimedUnit = null;

            CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
            Camera mainCam = camMgr != null ? camMgr.mainCamera : null;
            if (mainCam == null) return false;

            // From the outside view the ray starts at the pivot above the roof, so nothing between the eye and the unit is aimed at.
            Transform camT = mainCam.transform;
            rayDirection = hasAim ? aimRotation * Vector3.forward : camT.forward;
            rayOrigin = (hasAim ? aimPosition : camT.position) + rayDirection * aimSkip;

            int mask = PhysicsLayers.AllTangible | PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask | PhysicsLayers.DefaultMask;
            Transform selfRoot = controlledUnit != null ? controlledUnit.transform : null;
            Vector3 from = rayOrigin;
            float left = AimMaxDistanceMeters;
            // Nearest hit that is not part of the own hull (RaycastNonAlloc results are unsorted).
            int hitCount = Physics.RaycastNonAlloc(from, rayDirection, aimHitBuffer, left, mask, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            RaycastHit bestHit = default;
            bool found = false;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = aimHitBuffer[i];
                if (hit.collider == null) continue;
                if (selfRoot != null && IsDescendantOf(hit.collider.transform, selfRoot)) continue;
                if (hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    bestHit = hit;
                    found = true;
                }
            }
            if (found)
            {
                aimWorldPoint = bestHit.point;
                hasWorldHit = true;
                aimedUnit = ResolveHitUnit(bestHit.collider, controlledUnit);
                return true;
            }

            // Naval / low-elevation sea-plane fallback so surface gunfire aims cleanly over open water
            float seaY = Datum.LocalSeaY;
            if (rayDirection.y < -0.002f && rayOrigin.y > seaY)
            {
                float t = (seaY - rayOrigin.y) / rayDirection.y;
                if (t > 1f && t <= AimMaxDistanceMeters)
                {
                    aimWorldPoint = rayOrigin + rayDirection * t;
                    hasWorldHit = true;
                    return true;
                }
            }

            aimWorldPoint = rayOrigin + rayDirection * AimMaxDistanceMeters;
            hasWorldHit = false;
            return true;
        }

        // ---- CameraBaseState overrides ----

        public override void EnterState(CameraStateManager cam)
        {
            if (cam == null) return;
            stateEntered = true;

            if (!hasSavedRenderState)
            {
                if (cam.mainCamera != null)
                    savedNearClip = Mathf.Max(cam.mainCamera.nearClipPlane, DefaultNearClipFallback); // a cockpit's 0.2 m is too near for outside
                if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
                    savedShadowDistance = urp.shadowDistance;
                hasSavedRenderState = true;
            }

            if (cam.cameraPivot != null) cam.cameraPivot.SetParent(null);
            cam.transform.SetParent(null);

            FlightHud.EnableCanvas(false);
            CameraStateManager.cameraMode = CameraMode.orbit;

            if (cam.followingUnit != null)
                cam.followingUnit.SetDoppler(false);

            UpdateShadowDistance(cam);
            ApplyNearClipForActiveMode(cam);
        }

        public override void LeaveState(CameraStateManager cam)
        {
            stateEntered = false;
            RestoreHiddenRenderers();
            interior.Leave();

            if (cam != null)
            {
                if (cam.cameraPivot != null) cam.cameraPivot.SetParent(null);
                cam.transform.SetParent(null);
                cam.cameraVelocity = Vector3.zero;

                if (hasSavedRenderState)
                {
                    if (cam.mainCamera != null)
                        cam.mainCamera.nearClipPlane = savedNearClip > 0.05f ? savedNearClip : DefaultNearClipFallback;
                    if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
                        urp.shadowDistance = savedShadowDistance > 100f ? savedShadowDistance : DefaultShadowDistance;
                }

                if (cam.followingUnit != null)
                    cam.followingUnit.SetDoppler(true);
            }

            hasSavedRenderState = false;
        }

        public override void UpdateState(CameraStateManager cam)
        {
            if (cam == null || cam.mainCamera == null) return;

            float dt = Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime; // a recording runs on its own clock
            if (dt <= 0f) dt = 0.016f;
            if (dt > 0.1f) dt = 0.1f;

            for (float left = dt; left > 1e-4f; left -= 1f / 120f)
            {
                float step = Mathf.Min(left, 1f / 120f);
                kickSpeed -= (kick * KickStiffness + kickSpeed * KickDamping) * step;
                kick += kickSpeed * step;
            }
            hasAim = false;
            aimSkip = 0f;

            if (transitionState.IsRunning)
            {
                UpdateTransition(cam, dt);
                return;
            }

            if (controlledUnit == null || (controlledUnit.disabled && !wreck))
            {
                RestoreHiddenRenderers();
                interior.Leave();
                cam.cameraVelocity = Vector3.zero;
                return;
            }

            if (activeMode == SurfaceCameraMode.Cockpit)
                interior.Follow(dt, ref lookYawDeg, ref lookPitchDeg, ref smoothedYawDeg, ref smoothedPitchDeg);
            PollEx3Shake();
            UpdateLookAndZoomInputs(cam, dt);

            switch (activeMode)
            {
                case SurfaceCameraMode.Cockpit:
                    UpdateCockpitCamera(cam, dt);
                    break;
                case SurfaceCameraMode.Optic:
                    UpdateOpticCamera(cam, dt);
                    break;
                case SurfaceCameraMode.Bridge:
                    UpdateBridgeCamera(cam, dt);
                    break;
                case SurfaceCameraMode.Binoculars:
                    UpdateBinocularsCamera(cam, dt);
                    break;
                default:
                    UpdateOrbitCamera(cam, dt);
                    break;
            }
            if (activeMode != SurfaceCameraMode.Cockpit) interior.Leave();
        }

        public override void FixedUpdateState(CameraStateManager cam)
        {
            if (cam == null) return;
            if (transitionState.IsRunning)
            {
                // Suppress Mach-5 wind roar during high-altitude aerial swoops.
                cam.cameraVelocity = Vector3.zero;
                return;
            }

            if (controlledUnit != null && controlledUnit.rb != null)
                cam.cameraVelocity = controlledUnit.rb.linearVelocity * Time.timeScale;
            else
                cam.cameraVelocity = Vector3.zero;
        }

        public override void ChangeState(CameraStateManager cam)
        {
            // Intentionally handled on button-down by UnitControlService (CycleViewKey / Switch View)
            // so vanilla CameraStateManager.LateUpdate neither jumps to TVState nor double-cycles modes.
        }

        public void Cleanup(CameraStateManager cam)
        {
            CancelTransition(invokeCallback: false);
            DetachUnit();

            if (cam != null && cam.currentState == this)
            {
                LeaveState(cam);
                if (cam.freeState != null)
                    cam.SwitchState(cam.freeState);
            }
            else if (stateEntered)
            {
                LeaveState(cam);
            }
        }

        // ---- Unit switch ----

        private void UpdateTransition(CameraStateManager cam, float dt)
        {
            if (transitionToUnit == null || transitionToUnit.disabled)
            {
                CancelTransition(invokeCallback: true);
                return;
            }

            // Read anew each frame, so a move of the world origin cannot be seen.
            if (transitionFromUnit != null) transitionSource = transitionFromUnit.GlobalPosition();
            Vector3 anchor = transitionSource.ToLocalPosition();
            SwitchView source = new SwitchView(ToVec3(anchor), startView.FocusHeight, startView.Distance, startView.YawDeg,
                startView.PitchDeg, startView.FovDeg, startView.Radius);
            SwitchView target = FrameUnit(transitionToUnit, transitionTargetKind);
            bool opens = transitionState.ElapsedSeconds <= 0f && !startsOutside;
            transit = SwitchTransitionMath.Step(ref transitionState, dt, source, target);
            hudRevealAlpha = transit.HudReveal01;
            HoldOrigin(!transit.OriginMayMove);
            satellite.Apply(transit.Overhead01, transit.Flash01);

            // What the picture remembers of the last frame belongs to another place.
            if ((transit.Cut || opens) && cam.mainCamera.TryGetComponent(out UniversalAdditionalCameraData data)) data.resetHistory = true;
            if (transit.Cut && owner != null)
                switchAudio?.PlayBeat(owner.transform, transit.Phase, transitionState.Cuts - 1,
                    transitionState.Steps + (transitionState.Mode == SwitchTransitionMode.DropIn ? 1 : transitionState.Steps));

            Quaternion rot = Quaternion.Euler(-transit.PitchDeg, transit.YawDeg, 0f);
            Vector3 pos = ToVector3(transit.CameraPosition);
            if (transitionState.Mode != SwitchTransitionMode.ShortHop && transit.Overhead01 < 1f)
                pos = ClearOfGround(pos, rot, transit.Phase == SwitchTransitionPhase.Ascent ? transitionFromUnit : transitionToUnit);
            if (startsOutside && transit.LeadIn01 < 1f)
            {
                pos = Vector3.Lerp(anchor + startOffset, pos, transit.LeadIn01);
                rot = Quaternion.Slerp(startRotation, rot, transit.LeadIn01);
            }
            pos.y = Mathf.Max(pos.y, Datum.LocalSeaY + 1.4f);

            if (cam.cameraPivot != null) cam.cameraPivot.SetParent(null);
            cam.transform.SetParent(null);
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.mainCamera.fieldOfView = cam.desiredFOV = activeFovCurrent = transit.FovDeg;
            cam.mainCamera.nearClipPlane = Mathf.Clamp(transit.ViewDistance * 0.02f, DefaultNearClipFallback, 40f);
            cam.cameraVelocity = Vector3.zero;

            // The orbit view takes over with the angles the switch ends on.
            lookYawDeg = smoothedYawDeg = transit.YawDeg;
            lookPitchDeg = smoothedPitchDeg = transit.PitchDeg;

            if (!transit.Completed) return;
            if (owner != null) switchAudio?.PlayTouchdown(owner.transform);
            Action touchdown = transitionOnTouchdown;
            EndTransition();
            touchdown?.Invoke();
        }

        // Tilting between overhead and behind, the lens stays on the unit's side of hills and walls; straight overhead it is free.
        private Vector3 ClearOfGround(Vector3 pos, Quaternion rot, Unit unit)
        {
            if (unit == null) return pos;
            Vector3 back = -(rot * Vector3.forward);
            float clear = ResolveOrbitCollisionDistance(pos - back * transit.ViewDistance, back, transit.ViewDistance, unit.transform);
            return pos - back * ((transit.ViewDistance - clear) * (1f - transit.Overhead01));
        }

        /// <summary>The outside view a unit is left from and arrived at: the one the orbit view opens with.</summary>
        private static SwitchView FrameUnit(Unit unit, SurfaceUnitKind kind)
        {
            Vector3 fwd = unit.transform.forward;
            float yaw = fwd.x * fwd.x + fwd.z * fwd.z > 1e-4f ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg : 0f;
            ComputeUnitDimensions(unit, kind, out float r, out float h, out float len, out float rideH);
            bool flies = kind == SurfaceUnitKind.Aircraft;
            return new SwitchView(
                ToVec3(unit.transform.position),
                flies ? Mathf.Max(2.2f, h * 0.55f) : UnitCameraFraming.BaseOrbitPivotHeight(kind, h, rideH, len),
                flies ? Mathf.Max(14f, r * 2.4f) : UnitCameraFraming.BaseOrbitDistance(kind, r),
                Scalar.Wrap360(yaw),
                flies ? -8f : UnitCameraFraming.DefaultOrbitPitchDeg(kind, r),
                ClampExternalFov(PlayerSettings.defaultExternalFoV),
                r);
        }

        // ---- Input & Mode Updates ----

        private void UpdateLookAndZoomInputs(CameraStateManager cam, float dt)
        {
            if (DynamicMap.mapMaximized ||
                GameplayUI.GameIsPaused ||
                Time.timeScale <= 0f ||
                NuclearOption.MissionEditorScripts.InputFieldChecker.InsideInputField ||
                RadialMenuMain.IsInUse() ||
                (UnitControlPresenter.Instance != null && UnitControlPresenter.Instance.Menu.IsOpen))
            {
                return;
            }

            bool canLook = !Cursor.visible && GameManager.playerInput != null;

            float userSens = settings != null ? settings.CameraSensitivity.Value : 1.0f;
            float baseSens = Mathf.Max(0.15f, PlayerSettings.viewSensitivity) * userSens;
            float invertSign = PlayerSettings.viewInvertPitch ? -1f : 1f;

            // True optical tan(fov/2) sensitivity scaling for Optic & Binoculars; gentle scaling for Orbit/Bridge
            float refFov = defaultExternalFov > 1f ? defaultExternalFov : 60f;
            float fovScale;
            if (activeMode == SurfaceCameraMode.Optic || activeMode == SurfaceCameraMode.Binoculars)
            {
                fovScale = Mathf.Tan(Mathf.Clamp(activeFovCurrent, 2f, 100f) * 0.5f * Mathf.Deg2Rad) /
                           Mathf.Tan(refFov * 0.5f * Mathf.Deg2Rad);
            }
            else
            {
                fovScale = Mathf.Min(activeFovCurrent / 40f, 1.15f);
            }

            if (canLook)
            {
                float panAxis = GameManager.playerInput.GetAxis("Pan View");
                float tiltAxis = GameManager.playerInput.GetAxis("Tilt View");

                float degPerUnit = 95f * baseSens * fovScale * dt;
                lookYawDeg = Scalar.Wrap360(lookYawDeg + panAxis * degPerUnit);
                // As in every vanilla camera, a positive Tilt View axis looks down.
                lookPitchDeg -= tiltAxis * degPerUnit * invertSign;

                // In a seat the neck sets the limits, measured from the seat (UpdateCockpitCamera).
                bool seated = activeMode == SurfaceCameraMode.Cockpit;
                float minPitch = activeMode == SurfaceCameraMode.Orbit ? -80f : seated ? -85f : -45f;
                float maxPitch = activeMode == SurfaceCameraMode.Orbit ? 65f : seated ? 85f : 82f;
                lookPitchDeg = Mathf.Clamp(lookPitchDeg, minPitch, maxPitch);

                float zoomAxis = GameManager.playerInput.GetAxis("Zoom View");
                float scrollWheel = Input.mouseScrollDelta.y;

                // Rolling in past the closest outside view goes into the sight; rolling out of its widest step comes back.
                if (activeMode == SurfaceCameraMode.Orbit && scrollWheel > 0.15f && orbitDistanceFactor <= MinOrbitFactor + 0.01f && !wreck)
                {
                    opticZoomIndex = 0;
                    SetCameraMode(SurfaceCameraMode.Optic);
                }
                else if (activeMode == SurfaceCameraMode.Orbit)
                {
                    float zoomInput = zoomAxis + scrollWheel * 0.35f;
                    orbitZoomVelocity = Mathf.Lerp(orbitZoomVelocity, -zoomInput * 2.8f, 1f - Mathf.Exp(-10f * dt));
                    orbitDistanceFactor = Mathf.Clamp(orbitDistanceFactor + orbitZoomVelocity * dt, MinOrbitFactor, 2.85f);
                }
                else if (activeMode == SurfaceCameraMode.Optic)
                {
                    if (scrollWheel > 0.15f || (zoomAxis > 0.5f && Time.frameCount % 12 == 0))
                        StepOpticZoom(+1);
                    else if (scrollWheel < -0.15f && opticZoomIndex == 0)
                        ToggleSight();
                    else if (scrollWheel < -0.15f || (zoomAxis < -0.5f && Time.frameCount % 12 == 0))
                        StepOpticZoom(-1);
                }
                else if (activeMode == SurfaceCameraMode.Binoculars)
                {
                    float binoDelta = (zoomAxis * 18f + scrollWheel * 4.5f) * dt * 12f;
                    if (Mathf.Abs(scrollWheel) > 0.01f)
                        binocularFov = Mathf.Clamp(binocularFov * (scrollWheel > 0f ? 0.84f : 1.19f), 3.5f, 28f);
                    else if (Mathf.Abs(zoomAxis) > 0.05f)
                        binocularFov = Mathf.Clamp(binocularFov - binoDelta * 0.25f, 3.5f, 28f);
                }
                else if (activeMode == SurfaceCameraMode.Cockpit)
                {
                    if (interior.Zoom(scrollWheel, zoomAxis, dt))
                    {
                        opticZoomIndex = 0;
                        SetCameraMode(SurfaceCameraMode.Optic);
                    }
                }
                else if (activeMode == SurfaceCameraMode.Bridge)
                {
                    if (Mathf.Abs(scrollWheel) > 0.01f)
                        bridgeFovCurrent = Mathf.Clamp(bridgeFovCurrent - scrollWheel * 4f, 32f, 84f);
                    else if (Mathf.Abs(zoomAxis) > 0.05f)
                        bridgeFovCurrent = Mathf.Clamp(bridgeFovCurrent - zoomAxis * 28f * dt, 32f, 84f);
                }
            }

            float smoothT = 1f - Mathf.Exp(-24f * dt);
            float yawErr = Scalar.Wrap180(lookYawDeg - smoothedYawDeg);
            smoothedYawDeg = Scalar.Wrap360(smoothedYawDeg + yawErr * smoothT);
            smoothedPitchDeg = Mathf.Lerp(smoothedPitchDeg, lookPitchDeg, smoothT);
        }

        private void UpdateOrbitCamera(CameraStateManager cam, float dt)
        {
            if (blendLeft <= 0f) RestoreHiddenRenderers();
            if (wreck) orbitDistanceFactor = Mathf.Min(orbitDistanceFactor + dt * 0.35f, 2.85f);

            Transform u = controlledUnit.transform;
            uint unitId = controlledUnit.persistentID.IsValid ? controlledUnit.persistentID.Id : 0u;
            Ex3Telemetry exo = default;
            bool hasEx3 = unitId != 0u && Ex3ControlState.TryGetTelemetry(unitId, out exo) && exo.Valid;
            float targetEx3Lift = 0f;
            float targetEx3FovKick = 0f;
            float pivotRateXZ = 18f;
            float pivotRateY = 18f;
            if (hasEx3)
            {
                float overrideLift = Ex3ControlState.TryGetDriveOverride(unitId, out Ex3DriveOverride ex3Ov)
                    ? ex3Ov.PivotHeightOffsetM
                    : 0f;
                targetEx3Lift = Ex3HudMath.PivotLiftOffset(exo.Grounded, overrideLift);
                targetEx3FovKick = Ex3HudMath.ClampFovKick(exo.FovKickDeg);
                if (!exo.Grounded) pivotRateY = 11f;
                if (exo.Mode == Ex3FlightMode.Dash) pivotRateXZ = 24f;
            }
            float ex3SmoothT = 1f - Mathf.Exp(-10f * dt);
            smoothedEx3PivotOffset = Mathf.Lerp(smoothedEx3PivotOffset, targetEx3Lift, ex3SmoothT);
            smoothedEx3FovKick = Mathf.Lerp(smoothedEx3FovKick, targetEx3FovKick, ex3SmoothT);

            Vector3 desiredPivot = EyeFor(SurfaceCameraMode.Orbit) + Vector3.up * smoothedEx3PivotOffset;
            if (!pivotInitialized || (desiredPivot - smoothedPivotWorld).sqrMagnitude > 2500f)
            {
                smoothedPivotWorld = desiredPivot;
                pivotInitialized = true;
            }
            else if (hasEx3)
            {
                float tXZ = 1f - Mathf.Exp(-pivotRateXZ * dt);
                float tY = 1f - Mathf.Exp(-pivotRateY * dt);
                smoothedPivotWorld.x = Mathf.Lerp(smoothedPivotWorld.x, desiredPivot.x, tXZ);
                smoothedPivotWorld.y = Mathf.Lerp(smoothedPivotWorld.y, desiredPivot.y, tY);
                smoothedPivotWorld.z = Mathf.Lerp(smoothedPivotWorld.z, desiredPivot.z, tXZ);
            }
            else
            {
                float pivotT = 1f - Mathf.Exp(-18f * dt);
                smoothedPivotWorld = Vector3.Lerp(smoothedPivotWorld, desiredPivot, pivotT);
            }

            // Subtle damped ship roll coupling (~18%) for authentic naval presence without nausea
            float targetRoll = 0f;
            if (controlledKind == SurfaceUnitKind.Ship)
            {
                float rightY = u.right.y;
                targetRoll = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(rightY, -1f, 1f)) * Mathf.Rad2Deg * 0.18f, -4.5f, 4.5f);
            }
            smoothedShipRollDeg = Mathf.Lerp(smoothedShipRollDeg, targetRoll, 1f - Mathf.Exp(-5f * dt));

            Quaternion rot = Quaternion.Euler(-smoothedPitchDeg, smoothedYawDeg, smoothedShipRollDeg);
            Vector3 backDir = -(rot * Vector3.forward);
            float desiredDist = UnitCameraFraming.BaseOrbitDistance(controlledKind, unitRadius) * orbitDistanceFactor;

            // Terrain & obstacle collision avoidance (ignoring own unit colliders!)
            float safeDist = ResolveOrbitCollisionDistance(smoothedPivotWorld, backDir, desiredDist, u);
            // Looking up from behind, the lens would sink into the cars that trail under the boom.
            if (trails) safeDist = OwnRoofDistance(smoothedPivotWorld, backDir, safeDist, u);
            Vector3 camPos = smoothedPivotWorld + backDir * safeDist;
            aimSkip = safeDist;
            bool grove = GroveInTheWay(camPos, smoothedPivotWorld);
            float lift = grove ? UnitCameraFraming.GroveLift(safeDist) : 0f;
            // Not through a bridge or a roof.
            if (lift > 0f && Physics.Raycast(camPos, Vector3.up, out RaycastHit roof, lift + 1f,
                    PhysicsLayers.StaticsMask | PhysicsLayers.DefaultMask, QueryTriggerInteraction.Ignore))
                lift = Mathf.Max(0f, roof.distance - 1f);
            groveLift = Mathf.Lerp(groveLift, lift, 1f - Mathf.Exp(-3f * dt));
            camPos.y += groveLift;

            camPos.y = UnitCameraFraming.ClearOfSea(camPos.y, Datum.LocalSeaY, u.position.y);

            // Subtle dynamic speed FOV breath (+ EX-3 dash/flight FOV kick)
            float speed = controlledUnit.rb != null ? controlledUnit.rb.linearVelocity.magnitude : 0f;
            float speedFovBoost = Mathf.Clamp(speed * 0.12f, 0f, 4.0f);
            float targetFov = Mathf.Clamp(defaultExternalFov + speedFovBoost + smoothedEx3FovKick, 35f, 108f);
            activeFovCurrent = Mathf.Lerp(activeFovCurrent, targetFov, 1f - Mathf.Exp(-8f * dt));

            SeeThroughTrees(cam, camPos, safeDist, grove);
            ApplyCameraTransform(cam, camPos, rot, activeFovCurrent);
        }

        /// <summary>
        /// Trees have no colliders, so the boom cannot dodge them: where a grove stands between the lens and the vehicle, what
        /// is right in front of the lens is not drawn, or the view goes black among the crowns.
        /// </summary>
        private void SeeThroughTrees(CameraStateManager cam, Vector3 camPos, float boom, bool grove)
        {
            if (cam.mainCamera == null) return;
            float near = savedNearClip > 0.05f ? savedNearClip : DefaultNearClipFallback;
            if (grove && Physics.Raycast(camPos, Vector3.down, out RaycastHit ground, 40f,
                    PhysicsLayers.StaticsMask | PhysicsLayers.DefaultMask, QueryTriggerInteraction.Ignore))
                near = Mathf.Max(near, UnitCameraFraming.WoodlandNearClip(boom, trails ? unitLength : unitLength * 0.5f, ground.distance,
                    -smoothedPitchDeg, activeFovCurrent * 0.5f));
            cam.mainCamera.nearClipPlane = near;
        }

        // The same for the sight and the binoculars, whose eye sits among the crowns: cut the leaves, never anything solid.
        private void SeeThroughTreesFromEye(CameraStateManager cam, Vector3 eye, Quaternion rot, float plainNear)
        {
            if (cam.mainCamera == null) return;
            float near = plainNear;
            if (GroveInTheWay(eye, eye + rot * Vector3.forward * UnitCameraFraming.SightCutMetres))
            {
                float half = activeFovCurrent * 0.5f;
                near = Mathf.Max(near, UnitCameraFraming.SightNearClip(SolidAlong(eye, rot * Vector3.forward),
                    SolidAlong(eye, rot * Quaternion.Euler(half, 0f, 0f) * Vector3.forward), half));
            }
            cam.mainCamera.nearClipPlane = near;
        }

        // Metres to the nearest solid thing that is not the unit itself, within the deepest cut.
        private float SolidAlong(Vector3 eye, Vector3 dir)
        {
            float best = UnitCameraFraming.SightCutMetres * 2f;
            int hits = Physics.RaycastNonAlloc(eye, dir, sphereHits, best,
                PhysicsLayers.StaticsMask | PhysicsLayers.DefaultMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = sphereHits[i].collider;
                if (col != null && !IsDescendantOf(col.transform, controlledUnit.transform) && sphereHits[i].distance < best)
                    best = sphereHits[i].distance;
            }
            return best;
        }

        private bool GroveInTheWay(Vector3 eye, Vector3 pivot)
        {
            if (!ForestIndex.SharedCurrent) return false;
            GlobalPosition a = eye.ToGlobalPosition(), b = pivot.ToGlobalPosition();
            float dx = b.x - a.x, dz = b.z - a.z, length2 = Mathf.Max(dx * dx + dz * dz, 0.01f);
            int count = ForestIndex.Shared.CopyNear((a.x + b.x) * 0.5f, (a.z + b.z) * 0.5f, Mathf.Sqrt(length2) * 0.5f + GroveRadius, trees);
            for (int i = 0; i < count; i++)
            {
                float tx = trees[i * 3] - a.x, tz = trees[i * 3 + 2] - a.z;
                float t = Mathf.Clamp01((tx * dx + tz * dz) / length2);
                float ox = tx - dx * t, oz = tz - dz * t;
                if (ox * ox + oz * oz < GroveRadius * GroveRadius) return true;
            }
            return false;
        }

        private void UpdateOpticCamera(CameraStateManager cam, float dt)
        {
            Vector3 opticPos = EyeFor(SurfaceCameraMode.Optic);
            HideTooCloseRenderers(opticPos, UnitCameraFraming.OpticCullRadius(controlledKind, unitRadius));

            opticFovCurrent = Mathf.Lerp(opticFovCurrent, OpticFov(), 1f - Mathf.Exp(-14f * dt));
            activeFovCurrent = opticFovCurrent;

            Quaternion rot = Quaternion.Euler(-smoothedPitchDeg, smoothedYawDeg, 0f);
            SeeThroughTreesFromEye(cam, opticPos, rot, OpticNearClip);
            ApplyCameraTransform(cam, opticPos, rot, activeFovCurrent);
        }

        private void UpdateBridgeCamera(CameraStateManager cam, float dt)
        {
            if (bridgeStations.Count == 0)
            {
                UpdateOrbitCamera(cam, dt);
                return;
            }

            if (blendLeft <= 0f) RestoreHiddenRenderers();
            Vector3 eyePos = EyeFor(SurfaceCameraMode.Bridge);

            // Subtle stabilized ship pitch/roll presence on the bridge
            float shipRoll = Mathf.Asin(Mathf.Clamp(controlledUnit.transform.right.y, -1f, 1f)) * Mathf.Rad2Deg * 0.35f;
            smoothedShipRollDeg = Mathf.Lerp(smoothedShipRollDeg, Mathf.Clamp(shipRoll, -7f, 7f), 1f - Mathf.Exp(-6f * dt));

            activeFovCurrent = Mathf.Lerp(activeFovCurrent, bridgeFovCurrent, 1f - Mathf.Exp(-12f * dt));
            Quaternion rot = Quaternion.Euler(-smoothedPitchDeg, smoothedYawDeg, smoothedShipRollDeg);
            ApplyCameraTransform(cam, eyePos, rot, activeFovCurrent);
        }

        private void UpdateCockpitCamera(CameraStateManager cam, float dt)
        {
            if (!interior.Enter())
            {
                RestoreHiddenRenderers();
                SetCameraMode(SurfaceCameraMode.Orbit);
                UpdateOrbitCamera(cam, dt);
                return;
            }

            interior.Limit(ref lookYawDeg, ref lookPitchDeg);
            interior.Limit(ref smoothedYawDeg, ref smoothedPitchDeg);
            interior.Pose(smoothedYawDeg, smoothedPitchDeg, dt, out Vector3 eyePos, out Quaternion rot);
            UnitCockpit cab = interior.Current;
            if (cab != null && Ex3HudMath.ShouldCullCockpitExterior(cab.Scale, cab.Ride))
                HideTooCloseRenderers(eyePos, Ex3HudMath.CockpitExteriorCullRadiusM);
            else
                RestoreHiddenRenderers();
            activeFovCurrent = Mathf.Lerp(activeFovCurrent, interior.Fov, 1f - Mathf.Exp(-12f * dt));
            cam.mainCamera.nearClipPlane = interior.NearClip;
            ApplyCameraTransform(cam, eyePos, rot, activeFovCurrent);
        }

        private void UpdateBinocularsCamera(CameraStateManager cam, float dt)
        {
            if (blendLeft <= 0f) RestoreHiddenRenderers();
            Vector3 eyePos = EyeFor(SurfaceCameraMode.Binoculars);

            binocularFovCurrent = Mathf.Lerp(binocularFovCurrent, binocularFov, 1f - Mathf.Exp(-14f * dt));
            activeFovCurrent = binocularFovCurrent;

            Quaternion rot = Quaternion.Euler(-smoothedPitchDeg, smoothedYawDeg, 0f);
            SeeThroughTreesFromEye(cam, eyePos, rot, savedNearClip > 0.05f ? savedNearClip : DefaultNearClipFallback);
            ApplyCameraTransform(cam, eyePos, rot, activeFovCurrent);
        }

        private void BlendFrom(CameraStateManager cam, Unit unit)
        {
            blendOffset = cam.transform.position - unit.transform.position;
            blendRotation = cam.transform.rotation;
            blendFov = cam.mainCamera.fieldOfView;
            blendLeft = BlendSeconds;
        }

        private void PollEx3Shake()
        {
            uint unitId = controlledUnit != null && controlledUnit.persistentID.IsValid ? controlledUnit.persistentID.Id : 0u;
            if (unitId == 0u || !Ex3ControlState.TryGetTelemetry(unitId, out Ex3Telemetry exo) || !exo.Valid)
            {
                lastEx3UnitId = 0u;
                lastEx3ShakeSeq = 0u;
                return;
            }

            if (unitId != lastEx3UnitId)
            {
                lastEx3UnitId = unitId;
                lastEx3ShakeSeq = exo.ShakeSeq;
                return;
            }

            if (exo.ShakeSeq != lastEx3ShakeSeq)
            {
                lastEx3ShakeSeq = exo.ShakeSeq;
                if (exo.ShakeStrength > 0.001f)
                    Kick(exo.ShakeStrength, ownGun: false);
            }
        }

        private void ApplyCameraTransform(CameraStateManager cam, Vector3 pos, Quaternion rot, float fov)
        {
            aimPosition = pos;
            aimRotation = rot;
            hasAim = true;
            if (blendLeft > 0f)
            {
                blendLeft -= Time.unscaledDeltaTime;
                float k = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Max(blendLeft, 0f) / BlendSeconds);
                pos = Vector3.Lerp(controlledUnit.transform.position + blendOffset, pos, k);
                rot = Quaternion.Slerp(blendRotation, rot, k);
                fov = Mathf.Lerp(blendFov, fov, k);
            }
            // Scaled with the view, a kick looks the same size through a sight as outside.
            float sightScale = fov / Mathf.Max(defaultExternalFov, 1f);
            rot *= Quaternion.Euler(-kick.y * sightScale, kick.x * sightScale, 0f);

            if (cam.cameraPivot != null) cam.cameraPivot.SetParent(null);
            cam.transform.SetParent(null);
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.mainCamera.fieldOfView = fov;
            cam.desiredFOV = fov;
        }

        // ---- Discovery & Helpers ----

        private void ResetBridgeLookOrientation()
        {
            if (controlledUnit == null || bridgeStations.Count == 0) return;
            BridgeStation st = bridgeStations[Mathf.Clamp(bridgeStationIndex, 0, bridgeStations.Count - 1)];
            Vector3 fwd = controlledUnit.transform.forward;
            float shipHeading = (fwd.x * fwd.x + fwd.z * fwd.z > 1e-4f)
                ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg
                : 0f;
            lookYawDeg = Scalar.Wrap360(shipHeading + st.DefaultYawOffsetDeg);
            lookPitchDeg = st.DefaultPitchDeg;
            smoothedYawDeg = lookYawDeg;
            smoothedPitchDeg = lookPitchDeg;
        }

        private void StepOpticZoom(int delta) => opticZoomIndex = Mathf.Clamp(opticZoomIndex + delta, 0, SightPowers.Length - 1);

        private float[] SightPowers => controlledKind == SurfaceUnitKind.Ship ? ShipSightPowers : GroundSightPowers;

        private float OpticFov() => UnitCameraFraming.ZoomedFov(defaultExternalFov, SightPowers[Mathf.Clamp(opticZoomIndex, 0, SightPowers.Length - 1)]);

        /// <summary>Where each view looks from: the pivot above the roof for the outside view, the sight, a seat, or the commander's head.</summary>
        private Vector3 EyeFor(SurfaceCameraMode mode)
        {
            Vector3 root = controlledUnit.transform.position;
            if (mode == SurfaceCameraMode.Optic)
            {
                Transform mount = preferredOpticMount != null ? preferredOpticMount : discoveredOpticMount;
                return mount != null ? mount.position + Vector3.up * 0.25f : root + Vector3.up * Mathf.Max(2.0f, unitHeight * 0.90f);
            }
            if (mode == SurfaceCameraMode.Cockpit) return interior.Eye;
            if (mode == SurfaceCameraMode.Bridge && bridgeStations.Count > 0)
            {
                BridgeStation station = bridgeStations[Mathf.Clamp(bridgeStationIndex, 0, bridgeStations.Count - 1)];
                return (station.Mount != null ? station.Mount : controlledUnit.transform).TransformPoint(station.LocalOffset);
            }
            if (mode == SurfaceCameraMode.Binoculars)
                return root + Vector3.up * UnitCameraFraming.BinocularsEyeOffset(controlledKind, unitHeight, unitRideHeight);
            return root + Vector3.up * UnitCameraFraming.BaseOrbitPivotHeight(controlledKind, unitHeight, unitRideHeight, unitLength);
        }

        private float ResolveOrbitCollisionDistance(Vector3 pivot, Vector3 dir, float desiredDist, Transform selfRoot)
        {
            int mask = PhysicsLayers.StaticsMask | PhysicsLayers.DefaultMask;
            int hits = Physics.SphereCastNonAlloc(
                pivot,
                0.45f,
                dir,
                sphereHits,
                desiredDist,
                mask,
                QueryTriggerInteraction.Ignore);

            float best = desiredDist;
            for (int i = 0; i < hits; i++)
            {
                Collider col = sphereHits[i].collider;
                if (col == null) continue;
                if (selfRoot != null && IsDescendantOf(col.transform, selfRoot)) continue;
                float candidate = Mathf.Max(2.2f, sphereHits[i].distance - 0.35f);
                if (candidate < best) best = candidate;
            }
            return best;
        }

        // Metres along the boom to the unit's own hit boxes.
        private float OwnRoofDistance(Vector3 pivot, Vector3 dir, float boom, Transform self)
        {
            int hits = Physics.SphereCastNonAlloc(pivot, 0.9f, dir, sphereHits, boom, ~(int)PhysicsLayers.ExclusionZonesMask,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider col = sphereHits[i].collider;
                if (col != null && IsDescendantOf(col.transform, self)) boom = Mathf.Min(boom, Mathf.Max(2.2f, sphereHits[i].distance));
            }
            return boom;
        }

        private void CacheUnitRenderers(Unit unit)
        {
            unitRenderers.Clear();
            scratchRenderers.Clear();
            if (unit == null) return;

            unit.GetComponentsInChildren<Renderer>(false, scratchRenderers);
            for (int i = 0; i < scratchRenderers.Count; i++)
            {
                Renderer r = scratchRenderers[i];
                if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer || IsBeam(r))
                    continue;

                Bounds lb = r.localBounds;
                bool hasLocal = lb.size.sqrMagnitude > 1e-6f;
                unitRenderers.Add(new CachedUnitRenderer
                {
                    Renderer = r,
                    LocalBounds = lb,
                    HasLocalBounds = hasLocal,
                });
            }
            scratchRenderers.Clear();
        }

        // The laser itself switches its beam on and off; the sight must not.
        private static bool IsBeam(Renderer r)
        {
            Laser laser = r.GetComponentInParent<Laser>(true);
            return laser != null && laser.beamRenderer == r;
        }

        private static Vector3 ClosestPointOnRendererWorld(in CachedUnitRenderer entry, Vector3 eyePos)
        {
            Renderer r = entry.Renderer;
            if (r.enabled)
                return r.bounds.ClosestPoint(eyePos);

            // Unity returns empty Bounds(0, 0) for disabled renderers, so evaluate cached localBounds in live transform space.
            Transform t = r.transform;
            if (entry.HasLocalBounds)
            {
                Vector3 localEye = t.InverseTransformPoint(eyePos);
                return t.TransformPoint(entry.LocalBounds.ClosestPoint(localEye));
            }
            return t.position;
        }

        private void HideTooCloseRenderers(Vector3 eyePos, float radius)
        {
            if (controlledUnit == null)
            {
                RestoreHiddenRenderers();
                return;
            }

            float radiusSq = radius * radius;
            float unhideRadiusSq = (radius * 1.15f) * (radius * 1.15f);

            // Re-enable only renderers that moved cleanly outside the hysteresis shell (zero per-frame thrash).
            for (int i = hiddenRenderers.Count - 1; i >= 0; i--)
            {
                CachedUnitRenderer entry = hiddenRenderers[i];
                if (entry.Renderer == null)
                {
                    hiddenRenderers.RemoveAt(i);
                    continue;
                }

                Vector3 closest = ClosestPointOnRendererWorld(in entry, eyePos);
                if ((closest - eyePos).sqrMagnitude > unhideRadiusSq)
                {
                    entry.Renderer.enabled = true;
                    hiddenRenderers.RemoveAt(i);
                }
            }

            // Hide any enabled cached unit renderer overlapping the eye position (never hiding the active interior cab itself).
            Transform cabRoot = interior.Current != null && interior.Current.Root != null ? interior.Current.Root.transform : null;
            for (int i = 0; i < unitRenderers.Count; i++)
            {
                CachedUnitRenderer entry = unitRenderers[i];
                if (entry.Renderer == null || !entry.Renderer.enabled) continue;
                if (cabRoot != null && IsDescendantOf(entry.Renderer.transform, cabRoot)) continue;

                Vector3 closest = ClosestPointOnRendererWorld(in entry, eyePos);
                if ((closest - eyePos).sqrMagnitude <= radiusSq)
                {
                    entry.Renderer.enabled = false;
                    hiddenRenderers.Add(entry);
                }
            }
        }

        private void RestoreHiddenRenderers()
        {
            for (int i = 0; i < hiddenRenderers.Count; i++)
            {
                Renderer r = hiddenRenderers[i].Renderer;
                if (r != null) r.enabled = true;
            }
            hiddenRenderers.Clear();
        }

        private void ApplyNearClipForActiveMode(CameraStateManager cam)
        {
            if (cam == null || cam.mainCamera == null) return;
            if (activeMode == SurfaceCameraMode.Bridge)
                cam.mainCamera.nearClipPlane = BridgeNearClip;
            else if (activeMode == SurfaceCameraMode.Optic)
                cam.mainCamera.nearClipPlane = OpticNearClip;
            else if (activeMode == SurfaceCameraMode.Cockpit)
                cam.mainCamera.nearClipPlane = interior.NearClip;
            else
                cam.mainCamera.nearClipPlane = savedNearClip > 0.05f ? savedNearClip : DefaultNearClipFallback;
        }

        private void UpdateShadowDistance(CameraStateManager cam)
        {
            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
            float r = controlledUnit != null ? Mathf.Max(controlledUnit.maxRadius, unitRadius) : 15f;
            urp.shadowDistance = Mathf.Max(DefaultShadowDistance, DefaultShadowDistance * r * 2f / 30f);
        }

        private static Transform DiscoverOpticMount(Unit unit, Transform preferred)
        {
            if (preferred != null) return preferred;
            if (unit == null) return null;

            TargetDetector[] detectors = unit.GetComponentsInChildren<TargetDetector>(true);
            for (int i = 0; i < detectors.Length; i++)
            {
                TargetDetector det = detectors[i];
                if (det == null) continue;
                Transform scan = det.GetScanPoint();
                if (scan != null) return scan;
            }

            Turret[] turrets = unit.GetComponentsInChildren<Turret>(true);
            for (int i = 0; i < turrets.Length; i++)
            {
                if (turrets[i] != null) return turrets[i].transform;
            }

            return null;
        }

        private void DiscoverShipBridgeStations(Unit ship)
        {
            bridgeStations.Clear();
            if (ship == null) return;

            string key = ship.definition != null && !string.IsNullOrEmpty(ship.definition.jsonKey)
                ? ship.definition.jsonKey
                : (ship.unitName ?? string.Empty);

            bool looksLikeCarrier =
                ContainsIgnoreCase(key, "carrier") ||
                ContainsIgnoreCase(key, "lhd") ||
                ContainsIgnoreCase(key, "lha") ||
                ContainsIgnoreCase(key, "hyperion") ||
                ContainsIgnoreCase(key, "annex");
            isCarrierShip = looksLikeCarrier;

            Transform foundBridge = null;
            Transform foundDeck = null;

            // One-time child transform scan on attach (never in Update!)
            Transform[] children = ship.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                Transform t = children[i];
                if (t == null || t == ship.transform) continue;
                string n = t.name;
                if (string.IsNullOrEmpty(n)) continue;

                if (foundBridge == null &&
                    (ContainsIgnoreCase(n, "bridge") ||
                     ContainsIgnoreCase(n, "wheelhouse") ||
                     ContainsIgnoreCase(n, "helm") ||
                     ContainsIgnoreCase(n, "pilothouse") ||
                     ContainsIgnoreCase(n, "island")))
                {
                    foundBridge = t;
                }
                else if (looksLikeCarrier && foundDeck == null &&
                         (ContainsIgnoreCase(n, "flightdeck") ||
                          ContainsIgnoreCase(n, "flight_deck") ||
                          ContainsIgnoreCase(n, "runway") ||
                          ContainsIgnoreCase(n, "catapult") ||
                          ContainsIgnoreCase(n, "airboss") ||
                          ContainsIgnoreCase(n, "pri_fly")))
                {
                    foundDeck = t;
                }
            }

            // 1. Primary Bridge / Island viewpoint
            if (foundBridge != null)
            {
                bridgeStations.Add(new BridgeStation
                {
                    Label = looksLikeCarrier ? "ISLAND BRIDGE" : "BRIDGE",
                    IsFlightDeck = false,
                    Mount = foundBridge,
                    LocalOffset = new Vector3(0f, 1.8f, 1.2f),
                    DefaultYawOffsetDeg = 0f,
                    DefaultPitchDeg = -5f,
                });
            }
            else
            {
                Vector3 bridgeFallback = ComputeCuratedShipBridgeOffset(key, unitLength, unitHeight, looksLikeCarrier);
                bridgeStations.Add(new BridgeStation
                {
                    Label = looksLikeCarrier ? "ISLAND BRIDGE" : "BRIDGE",
                    IsFlightDeck = false,
                    Mount = null,
                    LocalOffset = bridgeFallback,
                    DefaultYawOffsetDeg = 0f,
                    DefaultPitchDeg = -5f,
                });
            }

            // 2. Carrier Flight Deck / Pri-Fly viewpoint
            if (looksLikeCarrier)
            {
                if (foundDeck != null)
                {
                    bridgeStations.Add(new BridgeStation
                    {
                        Label = "FLIGHT DECK",
                        IsFlightDeck = true,
                        Mount = foundDeck,
                        LocalOffset = new Vector3(0f, 5.5f, -unitLength * 0.12f),
                        DefaultYawOffsetDeg = 0f,
                        DefaultPitchDeg = -8f,
                    });
                }
                else
                {
                    float width = ship.definition != null && ship.definition.width > 5f ? ship.definition.width : unitRadius * 0.45f;
                    bridgeStations.Add(new BridgeStation
                    {
                        Label = "FLIGHT DECK",
                        IsFlightDeck = true,
                        Mount = null,
                        LocalOffset = new Vector3(width * 0.34f, Mathf.Max(14f, unitHeight * 0.68f), -unitLength * 0.24f),
                        DefaultYawOffsetDeg = -8f,
                        DefaultPitchDeg = -10f,
                    });
                }
            }
        }

        private static Vector3 ComputeCuratedShipBridgeOffset(string key, float length, float height, bool isCarrier)
        {
            if (isCarrier)
            {
                // Starboard island overlooking flight deck
                return new Vector3(Mathf.Max(9f, length * 0.08f), Mathf.Max(18f, height * 0.78f), length * 0.08f);
            }
            if (ContainsIgnoreCase(key, "kolos"))
            {
                // Land cruiser bridge roof overlooking forward railgun deck (art y ~ 11.6 m -> ~9.0 m above ride root)
                return new Vector3(0f, Mathf.Max(8.8f, height * 0.60f), length * 0.14f);
            }
            if (ContainsIgnoreCase(key, "destroyer") || ContainsIgnoreCase(key, "cruiser") || ContainsIgnoreCase(key, "shard") || ContainsIgnoreCase(key, "dynamo"))
            {
                return new Vector3(0f, Mathf.Max(11f, height * 0.66f), length * 0.16f);
            }
            if (ContainsIgnoreCase(key, "corvette") || ContainsIgnoreCase(key, "frigate") || ContainsIgnoreCase(key, "gunboat") || ContainsIgnoreCase(key, "patrol"))
            {
                return new Vector3(0f, Mathf.Max(6.5f, height * 0.64f), length * 0.14f);
            }
            return new Vector3(0f, Mathf.Max(5.5f, height * 0.65f), length * 0.15f);
        }

        private static void ComputeUnitDimensions(Unit unit, SurfaceUnitKind kind, out float radius, out float height, out float length, out float rideHeight)
        {
            UnitDefinition def = unit != null ? unit.definition : null;
            float maxR = unit != null ? unit.maxRadius : 6f;
            float defLen = def != null ? def.length : 0f;
            float defWid = def != null ? def.width : 0f;
            float defH = def != null ? def.height : 0f;
            rideHeight = def != null ? def.spawnOffset.y : 0f;

            UnitCameraFraming.ComputeDimensions(kind, maxR, defLen, defWid, defH, out radius, out height, out length);
        }

        private static float ClampExternalFov(float fov)
        {
            if (float.IsNaN(fov) || fov < 30f || fov > 110f) return 60f;
            return fov;
        }

        private static bool IsDescendantOf(Transform candidate, Transform root)
        {
            for (Transform t = candidate; t != null; t = t.parent)
            {
                if (t == root) return true;
            }
            return false;
        }

        private static Unit ResolveHitUnit(Collider col, Unit ignoreUnit)
        {
            if (col == null) return null;
            UnitPart part = col.GetComponentInParent<UnitPart>();
            Unit u = part != null ? part.parentUnit : col.GetComponentInParent<Unit>();
            if (u == null || u == ignoreUnit || u.disabled) return null;
            return u;
        }

        private static bool ContainsIgnoreCase(string source, string value) =>
            !string.IsNullOrEmpty(source) &&
            source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;

        private static Vec3 ToVec3(Vector3 v) => new Vec3(v.x, v.y, v.z);
        private static Vector3 ToVector3(Vec3 v) => new Vector3(v.X, v.Y, v.Z);
    }
}
