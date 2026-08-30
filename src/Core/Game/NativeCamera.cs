using UnityEngine;

namespace BoscaliSummer.Core.Game
{
    internal static class NativeCamera
    {
        public static bool Available => true;
        public static Camera ReadCamera(TargetCam source) => source != null ? source.cam : null;
        public static TargetCam.CamMode ReadMode(TargetCam source) => source.currentMode;

        public static bool TryGet(Aircraft aircraft, out Camera camera, out string mode)
        {
            camera = null;
            mode = "CAMERA";
            if (aircraft == null || aircraft.targetCam == null ||
                !aircraft.targetCam.isActiveAndEnabled) return false;
            camera = ReadCamera(aircraft.targetCam);
            if (camera == null || !camera.isActiveAndEnabled || camera.targetTexture == null ||
                !camera.targetTexture.IsCreated()) return false;
            TargetCam.CamMode value = ReadMode(aircraft.targetCam);
            mode = value == TargetCam.CamMode.landingMode ? "LANDING" :
                value == TargetCam.CamMode.targetRear ? "REAR" : "FORWARD";
            return true;
        }
    }
}
