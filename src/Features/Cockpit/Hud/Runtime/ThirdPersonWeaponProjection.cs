using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class ThirdPersonWeaponProjection
    {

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
            line.transform.localPosition = (from + to) * .5f;
            line.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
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
                Vector3 lower = ScreenPoint(camera, position + Vector3.up * height * .9f);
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
}
