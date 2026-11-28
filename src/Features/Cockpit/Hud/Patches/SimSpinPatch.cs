#if !PUBLIC_RELEASE
using System;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Diagnostics;

namespace BoscaliSummer.Features.Hud.Patches
{
    internal static class SimSpinPatch
    {
        public static float YawDegS, RollDeg, Zoom;
        public static bool Active;

        private const float YawHz = 0.5f, RollHz = 0.37f, ZoomHz = 0.23f;
        private static float startedAt, fovDelta;
        private static bool installed;

        public static void Start(float yawDegS, float rollDeg, float zoom)
        {
            YawDegS = yawDegS;
            RollDeg = rollDeg;
            Zoom = zoom;
            startedAt = Time.time;
            Active = yawDegS != 0f || rollDeg != 0f || zoom != 0f;
            if (installed) return;
            installed = true;

            new Harmony("boscali.sim.spin").Patch(AccessTools.Method(typeof(CameraCockpitState), "UpdateState"),
                postfix: new HarmonyMethod(typeof(SimSpinPatch), nameof(Postfix)) { after = new[] { "com.marci.boscalisummer.module.immersion" } });
        }

        public static void Stop() => Active = false;

        private static void Postfix(CameraStateManager cam)
        {
            try
            {
                if (cam == null || cam.currentState != cam.cockpitState) return;
                float t = Time.time - startedAt;
                float yaw = Active ? YawDegS / (2f * Mathf.PI * YawHz) * Mathf.Sin(2f * Mathf.PI * YawHz * t) : 0f;
                float roll = Active ? RollDeg * Mathf.Sin(2f * Mathf.PI * RollHz * t) : 0f;
                if (yaw != 0f || roll != 0f) cam.transform.localRotation *= Quaternion.Euler(0f, yaw, roll);

                Camera main = cam.mainCamera;
                float delta = Active && Zoom != 0f ? main.fieldOfView * Zoom * Mathf.Sin(2f * Mathf.PI * ZoomHz * t) : 0f;
                if (delta != fovDelta || delta != 0f)
                {
                    main.fieldOfView += delta - fovDelta;
                    if (cam.cockpitCamRender != null) cam.cockpitCamRender.fieldOfView = main.fieldOfView;
                    fovDelta = delta;
                }
            }
            catch (Exception e)
            {
                PatchGuard.Report("Hud.SimSpin", e);
            }
        }
    }
}
#endif
