using UnityEngine;

namespace BoscaliSummer.Core.Game;

internal static class NativeCamera
{
    public static Camera ReadCamera(TargetCam source) => source != null ? source.cam : null;
    public static TargetCam.CamMode ReadMode(TargetCam source) => source != null ? source.currentMode : default;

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

/// <summary>
/// The camera the player looks through, for world effects: distance from it to an explosion and a camera shake that fades
/// with that distance.
/// </summary>
internal static class WorldEffectCamera
{
    internal static Camera Main
    {
        get
        {
            CameraStateManager manager = SceneSingleton<CameraStateManager>.i;
            Camera stock = manager != null ? manager.mainCamera : null;
            if (stock != null && stock.isActiveAndEnabled) return stock;
            Camera active = Camera.main;
            return active != null ? active : stock;
        }
    }

    internal static float DistanceTo(Vector3 world)
    {
        Camera camera = Main;
        return camera != null ? Vector3.Distance(camera.transform.position, world) : 2000f;
    }

    internal static void Shake(Vector3 world, float reach, float strength)
    {
        CameraStateManager manager = SceneSingleton<CameraStateManager>.i;
        if (manager == null) return;
        float falloff = Mathf.Clamp01(1f - DistanceTo(world) / reach);
        if (falloff > 0.02f)
            manager.ShakeCamera(Mathf.Lerp(0.2f, 3.4f, falloff * falloff) * strength,
                Mathf.Lerp(0.3f, 4.2f, falloff) * strength);
    }
}
