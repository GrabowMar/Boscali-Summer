using System;
using BepInEx.Logging;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// Presentation coordinator for direct ground/naval/emplacement/aircraft unit possession.
    /// Owns the vanilla-integrated <see cref="UnitControlCameraState"/> (with its
    /// satellite unit switch), procedural <see cref="UnitSwitchAudio"/>, ultra-vanilla
    /// <see cref="UnitControlHud"/>, and tactical map <see cref="UnitControlMapOverlay"/>.
    /// </summary>
    [DefaultExecutionOrder(60)]
    internal sealed class UnitControlPresenter : MonoBehaviour, ISceneService
    {
        public static UnitControlPresenter Instance { get; private set; }

        private UnitControlSettings settings;
        private ManualLogSource logger;
        private UnitSwitchAudio switchAudio;
        private UnitControlCameraState cameraState;
        private UnitControlHud hud;
        private readonly UnitControlHud beastHud = new UnitControlHud();
        private BeastHud beast;
        private HomeAircraftStatus beastHome;
        private UnitCockpitInstruments instruments;
        private UnitControlMapOverlay mapOverlay;

        private UnitHudSnapshot latestSnapshot;
        private float localHitmarkerTimer;
        private bool localHitmarkerIsKill;
        private int transitionCompletedFrame = -1;

        // The last shot state of the selected weapon, to feel each round leave and a slow gun come ready again.
        private uint shotUnit;
        private int shotSlot = -1, shotAmmo;
        private float shotLoad = 1f, shotLoadingSince;

        /// <summary>Radial of the controlled unit: the service opens, steers and reads it, the presenter draws it.</summary>
        public UnitRadialMenu Menu { get; } = new UnitRadialMenu();

        public bool IsTransitioning => cameraState != null && cameraState.IsTransitioning;
        public SurfaceCameraMode ActiveCameraMode => cameraState != null ? cameraState.ActiveMode : SurfaceCameraMode.Orbit;
        public bool WantsManualAim => cameraState != null && cameraState.WantsManualAim;

        private void Awake()
        {
            Instance = this;
            EnsureSubsystems();
        }

        private void EnsureSubsystems()
        {
            if (switchAudio == null) switchAudio = new UnitSwitchAudio();
            if (cameraState == null) cameraState = new UnitControlCameraState(this, switchAudio);
            if (hud == null) hud = new UnitControlHud();
            if (instruments == null) instruments = new UnitCockpitInstruments();
            if (mapOverlay == null) mapOverlay = new UnitControlMapOverlay();
            if (settings != null) cameraState.Configure(settings);
        }

        public void Configure(UnitControlSettings settings, ManualLogSource logger)
        {
            this.settings = settings;
            this.logger = logger;
            EnsureSubsystems();
            cameraState.Configure(settings);
        }

        public void ResetForScene()
        {
            try
            {
                localHitmarkerTimer = 0f;
                localHitmarkerIsKill = false;
                transitionCompletedFrame = -1;
                latestSnapshot = null;
                beast = null;
                beastHud.Dispose();

                UnitControlState.SetTransitioning(false);
                UnitControlState.SetFireControlMapActive(false);

                if (cameraState != null)
                    cameraState.Cleanup(SceneSingleton<CameraStateManager>.i);

                if (hud != null) hud.Dispose();
                if (instruments != null) instruments.Dispose();
                Menu.Dispose();
                if (mapOverlay != null) mapOverlay.Dispose();
                if (switchAudio != null) switchAudio.ResetForScene();
            }
            catch (Exception ex)
            {
                LogWarning("ResetForScene", ex);
            }
        }

        public void Teardown()
        {
            try
            {
                ResetForScene();
                if (switchAudio != null) switchAudio.Dispose();
            }
            catch (Exception ex)
            {
                LogWarning("Teardown", ex);
            }
            finally
            {
                if (ReferenceEquals(Instance, this))
                    Instance = null;
            }
        }

        public void BeginTransition(
            Unit fromUnit,
            Unit toUnit,
            bool fromTacticalMap,
            string targetCallsign,
            SurfaceUnitKind targetKind,
            Action onTouchdown,
            Action onCancelled)
        {
            EnsureSubsystems();

            if (toUnit == null || toUnit.disabled)
            {
                CancelTransition();
                onCancelled?.Invoke();
                return;
            }

            if (fromTacticalMap && DynamicMap.mapMaximized)
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map != null) map.Minimize();
            }

            bool animate = settings == null || settings.SwitchTransitionAnimation.Value;
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (!animate || cam == null || cam.mainCamera == null)
            {
                UnitControlState.SetTransitioning(false);
                onTouchdown?.Invoke();
                return;
            }

            cameraState.BeginTransition(
                cam,
                fromUnit,
                toUnit,
                targetCallsign,
                targetKind,
                () =>
                {
                    transitionCompletedFrame = Time.frameCount;
                    onTouchdown?.Invoke();
                },
                onCancelled);
        }

        public void CancelTransition()
        {
            if (cameraState != null)
                cameraState.CancelTransition(invokeCallback: false);
            else
                UnitControlState.SetTransitioning(false);
        }

        public void AttachSurfaceUnit(Unit unit, SurfaceUnitKind kind, Transform preferredOpticMount, bool enterImmediately)
        {
            EnsureSubsystems();

            bool preserveOrientation =
                cameraState.IsTransitioning ||
                transitionCompletedFrame == Time.frameCount;

            cameraState.AttachUnit(unit, kind, preferredOpticMount, preserveOrientation);
            // The views ask where the trees are; a no-op once another feature has indexed this scene.
            if (kind != SurfaceUnitKind.Ship) StartCoroutine(ForestIndex.EnsureShared(32f));

            if (!enterImmediately || unit == null || unit.disabled) return;

            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cam == null) return;

            try
            {
                if (cam.followingUnit != unit)
                {
                    cam.SetFollowingUnit(unit);
                }

                if (cam.currentState != cameraState)
                {
                    cam.SwitchState(cameraState);
                }

                // Apply exact surface pose immediately so there is zero single-frame orbit snap
                cameraState.UpdateState(cam);
            }
            catch (Exception ex)
            {
                LogWarning("AttachSurfaceUnit", ex);
            }
        }

        public void DetachSurfaceUnit(Unit returnToUnit, bool animateBack, Action onComplete)
        {
            EnsureSubsystems();

            UnitControlState.SetFireControlMapActive(false);
            Unit previousUnit = cameraState.ControlledUnit;
            latestSnapshot = null;

            // A lost unit's wreck is still a fine place to rise from.
            bool shouldAnimate =
                animateBack &&
                returnToUnit != null &&
                !returnToUnit.disabled &&
                previousUnit != null &&
                previousUnit != returnToUnit &&
                (settings == null || settings.SwitchTransitionAnimation.Value);

            if (shouldAnimate)
            {
                SurfaceUnitKind returnKind = ResolveUnitKind(returnToUnit);
                string callsign = !string.IsNullOrEmpty(returnToUnit.unitName) ? returnToUnit.unitName : "AIRCRAFT";
                BeginTransition(
                    previousUnit,
                    returnToUnit,
                    fromTacticalMap: false,
                    targetCallsign: callsign,
                    targetKind: returnKind,
                    onTouchdown: () => FinishDetach(returnToUnit, onComplete),
                    onCancelled: () => FinishDetach(returnToUnit, onComplete));
                return;
            }

            FinishDetach(returnToUnit, onComplete);
        }

        public void CycleCameraMode()
        {
            EnsureSubsystems();
            cameraState.CycleCameraMode();
        }

        /// <summary>One view directly; the in-game checks step through them with this.</summary>
        public void SetCameraMode(SurfaceCameraMode mode)
        {
            EnsureSubsystems();
            cameraState.SetCameraMode(mode);
        }

        /// <summary>The sight on, or back to the view it was taken from.</summary>
        public void ToggleSight()
        {
            EnsureSubsystems();
            cameraState.ToggleSight();
        }

        public void ToggleBinoculars()
        {
            EnsureSubsystems();
            cameraState.ToggleBinoculars();
        }

        public void SetPreferredOpticMount(Transform opticMount)
        {
            if (cameraState != null)
                cameraState.SetPreferredOpticMount(opticMount);
        }

        public void TriggerHitmarker(bool isKill)
        {
            localHitmarkerIsKill = isKill;
            localHitmarkerTimer = isKill ? 0.36f : 0.24f;
        }

        /// <summary>A blast or boom near the unit shakes the view; the game itself only shakes the cockpit.</summary>
        public void Shake(float strength)
        {
            if (cameraState != null && cameraState.ControlledUnit != null) cameraState.Kick(strength, ownGun: false);
        }

        /// <summary>Keeps the view on a lost unit for a moment before the camera leaves it; false when the view is elsewhere.</summary>
        public bool HoldWreck(Unit unit)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cameraState == null || cam == null || cam.currentState != cameraState || cameraState.IsTransitioning || cameraState.ControlledUnit != unit)
                return false;
            latestSnapshot = null;
            Menu.Cancel();
            UnitControlState.SetFireControlMapActive(false);
            cameraState.BeginWreck();
            return true;
        }

        public bool HasCamera(CameraStateManager cam) => cameraState != null && cam.currentState == cameraState;

        /// <summary>From another view back to the driven unit's own, as it was left.</summary>
        public bool ReturnToUnit(CameraStateManager cam, Unit unit)
        {
            if (cameraState == null || cameraState.ControlledUnit != unit) return false;
            cam.SetFollowingUnit(unit);
            cam.SwitchState(cameraState);
            return true;
        }

        public bool TryGetAimQuery(
            out Vector3 rayOrigin,
            out Vector3 rayDirection,
            out Vector3 aimWorldPoint,
            out bool hasWorldHit,
            out Unit aimedUnit)
        {
            EnsureSubsystems();
            return cameraState.TryGetAimQuery(
                out rayOrigin,
                out rayDirection,
                out aimWorldPoint,
                out hasWorldHit,
                out aimedUnit);
        }

        /// <summary>The same HUD for a beast that is no unit of the game; null takes it away.</summary>
        public void ShowBeast(BeastHud shown, HomeAircraftStatus home)
        {
            beast = shown;
            beastHome = home;
        }

        public void UpdateSnapshot(UnitHudSnapshot snapshot, WeaponInfo weapon)
        {
            latestSnapshot = snapshot;
            if (hud != null) hud.WeaponIcon = weapon != null ? weapon.weaponIcon : null;
            bool fcActive = snapshot != null && snapshot.Active && snapshot.FireControlMap.Active;
            UnitControlState.SetFireControlMapActive(fcActive);
            if (snapshot != null) FeelShots(snapshot, weapon);
        }

        // Each round that leaves kicks the view by its weight, and a slow gun gives a soft tick once it is loaded again.
        private void FeelShots(UnitHudSnapshot s, WeaponInfo weapon)
        {
            int slot = s.SelectedGroupIndex;
            if (slot < 0 || slot >= s.WeaponSlotCount || weapon == null)
            {
                shotSlot = -1;
                return;
            }
            ref WeaponGroupHudSlot now = ref s.WeaponSlots[slot];
            float time = Time.unscaledTime;
            if (s.UnitPersistentId == shotUnit && slot == shotSlot)
            {
                if (now.Ammo < shotAmmo && !weapon.energy && cameraState != null)
                    cameraState.Kick(weapon.missile ? 0.35f : UnitCameraFraming.ShotKick(weapon.massPerRound, weapon.muzzleVelocity), ownGun: true);
                if (shotLoad < 0.99f && now.Reload01 >= 0.99f && time - shotLoadingSince > 1.5f) VisorSound.Play(VisorClip.Ready);
            }
            if (now.Reload01 < 0.99f && (shotLoad >= 0.99f || slot != shotSlot)) shotLoadingSince = time;
            shotUnit = s.UnitPersistentId;
            shotSlot = slot;
            shotAmmo = now.Ammo;
            shotLoad = now.Reload01;
        }

        public void UpdateCameraTelemetry(out UnitCameraTelemetry telemetry)
        {
            EnsureSubsystems();
            cameraState.FillTelemetry(out telemetry);
        }

        private void LateUpdate()
        {
            if (localHitmarkerTimer > 0f)
            {
                localHitmarkerTimer = Mathf.Max(0f, localHitmarkerTimer - Time.unscaledDeltaTime);
                if (localHitmarkerTimer <= 0f) localHitmarkerIsKill = false;
            }

            if (beast != null) beastHud.RenderBeast(transform, beast, beastHome, settings);
            else beastHud.Hide();

            if (cameraState == null) return;

            // Safety guard: if another system forced CameraStateManager out of our state mid-transition, clear flag cleanly.
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (cameraState.IsTransitioning && cam != null && cam.currentState != cameraState)
            {
                if (cameraState.CanResume(cam) && !UnitControlState.GameMaster) cam.SwitchState(cameraState);
                else cameraState.CancelTransition(invokeCallback: true);
            }

            if (hud != null)
            {
                hud.Render(
                    transform,
                    latestSnapshot,
                    settings,
                    cameraState,
                    localHitmarkerTimer,
                    localHitmarkerIsKill,
                    Menu.IsOpen);
            }
            if (instruments != null) instruments.Render(cameraState.Interior, latestSnapshot);
            Menu.Render(transform, Time.unscaledDeltaTime);

            if (mapOverlay != null)
            {
                mapOverlay.UpdateOverlay(latestSnapshot, cameraState.ControlledUnit, settings);
            }
        }

        private void OnDisable()
        {
            if (hud != null) hud.Hide();
            beastHud.Hide();
            Menu.Dispose();
            if (mapOverlay != null) mapOverlay.HideAll();
        }

        private void OnDestroy()
        {
            Teardown();
        }

        private void FinishDetach(Unit returnToUnit, Action onComplete)
        {
            try
            {
                cameraState.CancelTransition(invokeCallback: false);
                cameraState.DetachUnit();
                latestSnapshot = null;
                UnitControlState.SetFireControlMapActive(false);

                if (hud != null) hud.Hide();
                Menu.Cancel();
                if (mapOverlay != null) mapOverlay.HideAll();

                CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
                if (cam != null)
                {
                    if (onComplete == null)
                    {
                        if (returnToUnit != null && !returnToUnit.disabled)
                        {
                            bool wasMapOpen = DynamicMap.mapMaximized;
                            cam.SetFollowingUnit(returnToUnit);
                            if (returnToUnit is Aircraft ac && !ac.HasEjected() && GameManager.IsLocalAircraft(ac))
                                cam.SwitchState(cam.cockpitState);
                            else
                                cam.SwitchState(cam.orbitState);

                            if (wasMapOpen && !DynamicMap.mapMaximized)
                            {
                                DynamicMap map = SceneSingleton<DynamicMap>.i;
                                if (map != null) map.Maximize();
                            }
                        }
                        else if (cam.currentState == cameraState && cam.freeState != null)
                        {
                            cam.SwitchState(cam.freeState);
                        }
                    }
                    else if (cam.currentState == cameraState && cam.freeState != null)
                    {
                        // Leave our custom CameraBaseState cleanly so nearClipPlane / renderers restore
                        // right before caller's onComplete callback restores cockpit / airbase / map camera.
                        cam.SwitchState(cam.freeState);
                    }
                }
            }
            catch (Exception ex)
            {
                LogWarning("FinishDetach", ex);
            }

            onComplete?.Invoke();
        }

        internal static SurfaceUnitKind ResolveUnitKind(Unit unit)
        {
            if (unit == null) return SurfaceUnitKind.None;
            if (unit is Aircraft) return SurfaceUnitKind.Aircraft;
            if (unit is Ship) return SurfaceUnitKind.Ship;
            if (unit is GroundVehicle) return SurfaceUnitKind.GroundVehicle;
            return SurfaceUnitKind.Emplacement;
        }

        private void LogWarning(string context, Exception ex)
        {
            ModLog.WarnOnce("UnitControlPresenter." + context, ex);
            if (logger != null)
                logger.LogWarning("UnitControlPresenter." + context + ": " + ex.Message);
        }
    }
}
