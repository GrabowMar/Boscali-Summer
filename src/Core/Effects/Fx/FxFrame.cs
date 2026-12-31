using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Frame-idempotent camera, frustum, distance-LOD and point-light budget helper shared across Core FX,
/// aircraft/combat visuals, world environment visuals, and vanilla CPU optimization patches.
/// Zero per-frame allocations; refreshes camera state at most once per <see cref="Time.frameCount"/>.
/// </summary>
internal static class FxFrame
{
    private static int cachedFrame = -1;
    private static bool hasCamera;
    private static Vector3 eyePosition;
    private static Vector3 eyeForward = Vector3.forward;
    private static float cosHalfFov = 0.25f;
    private static Unit followingUnit;

    private static int lightFrame = -1;
    private static int lightClaims;

    public static void ResetForScene()
    {
        cachedFrame = -1;
        hasCamera = false;
        eyePosition = Vector3.zero;
        eyeForward = Vector3.forward;
        cosHalfFov = 0.25f;
        followingUnit = null;
        lightFrame = -1;
        lightClaims = 0;
    }

    /// <summary>Returns the current frame's cached main camera position, forward vector and conservative cone cosine.</summary>
    public static bool TryGetCamera(out Vector3 position, out Vector3 forward, out float coneCos)
    {
        RefreshCamera();
        position = eyePosition;
        forward = eyeForward;
        coneCos = cosHalfFov;
        return hasCamera;
    }

    /// <summary>Returns the camera's currently followed unit cached for this frame (may be null).</summary>
    public static Unit FollowingUnit
    {
        get
        {
            RefreshCamera();
            return followingUnit;
        }
    }

    /// <summary>Returns squared distance from the cached camera to <paramref name="worldPos"/>, or 0 if no camera is active.</summary>
    public static float SqrDistanceToCamera(Vector3 worldPos)
    {
        RefreshCamera();
        return hasCamera ? (worldPos - eyePosition).sqrMagnitude : 0f;
    }

    /// <summary>
    /// Fast distance + behind-camera cull check. Returns true when <paramref name="worldPos"/> should be skipped.
    /// When <paramref name="maxDistM"/> &lt;= 0, distance culling is disabled.
    /// </summary>
    public static bool ShouldCull(Vector3 worldPos, float maxDistM, bool checkBehind = true, float behindMarginM = 250f)
    {
        RefreshCamera();
        if (!hasCamera) return false;
        Vector3 delta = worldPos - eyePosition;
        float distSq = delta.sqrMagnitude;
        if (maxDistM > 0f && distSq > maxDistM * maxDistM) return true;
        if (checkBehind && distSq > behindMarginM * behindMarginM && Vector3.Dot(delta, eyeForward) < 0f)
            return true;
        return false;
    }

    /// <summary>
    /// Fast distance + forward-cone check returning both visibility and squared distance for zero duplicate math.
    /// </summary>
    public static bool IsVisible(Vector3 worldPos, float maxDistM, out float distSq, bool checkBehind = true, float behindMarginM = 250f)
    {
        RefreshCamera();
        if (!hasCamera)
        {
            distSq = 0f;
            return true;
        }
        Vector3 delta = worldPos - eyePosition;
        distSq = delta.sqrMagnitude;
        if (maxDistM > 0f && distSq > maxDistM * maxDistM) return false;
        if (checkBehind && distSq > behindMarginM * behindMarginM && Vector3.Dot(delta, eyeForward) < 0f)
            return false;
        return true;
    }

    /// <summary>Smooth distance LOD factor in [0, 1]: 1 inside <paramref name="lodStartM"/>, 0 at/past <paramref name="cullM"/>.</summary>
    public static float DistanceLod(float distSq, float lodStartM, float cullM)
    {
        if (cullM <= 0f) return 1f;
        float cullSq = cullM * cullM;
        if (distSq >= cullSq) return 0f;
        if (lodStartM <= 0f || distSq <= lodStartM * lodStartM) return 1f;
        float dist = Mathf.Sqrt(distSq);
        float span = cullM - lodStartM;
        if (span <= 1f) return 0f;
        float t = Mathf.Clamp01((dist - lodStartM) / span);
        return 1f - t * t;
    }

    /// <summary>
    /// Claims one dynamic FX point-light slot for the current frame against <see cref="VisualProfile.MaxFxPointLights"/>
    /// and <see cref="VisualProfile.FxLightCullM"/>. Prevents URP Forward+ light explosions during flare/fire/explosion salvos.
    /// </summary>
    public static bool TryClaimPointLight(Vector3 worldPos, bool priority = false)
    {
        ref readonly VisualProfile profile = ref FxBus.Profile;
        int cap = profile.MaxFxPointLights;
        if (cap <= 0) return false;
        float cullM = profile.FxLightCullM;
        if (cullM > 0f && !IsVisible(worldPos, cullM, out _, checkBehind: !priority, behindMarginM: 120f))
            return false;
        int frame = Time.frameCount;
        if (lightFrame != frame)
        {
            lightFrame = frame;
            lightClaims = 0;
        }
        int effectiveCap = priority ? cap + 2 : cap;
        if (lightClaims >= effectiveCap) return false;
        lightClaims++;
        return true;
    }

    /// <summary>Claims a point-light slot when squared distance is already known.</summary>
    public static bool TryClaimPointLight(float distSq, bool priority = false)
    {
        ref readonly VisualProfile profile = ref FxBus.Profile;
        int cap = profile.MaxFxPointLights;
        if (cap <= 0) return false;
        float cullM = profile.FxLightCullM;
        if (cullM > 0f && distSq > cullM * cullM) return false;
        int frame = Time.frameCount;
        if (lightFrame != frame)
        {
            lightFrame = frame;
            lightClaims = 0;
        }
        int effectiveCap = priority ? cap + 2 : cap;
        if (lightClaims >= effectiveCap) return false;
        lightClaims++;
        return true;
    }

    private static void RefreshCamera()
    {
        int frame = Time.frameCount;
        if (cachedFrame == frame) return;
        cachedFrame = frame;
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera cam = cams != null ? cams.mainCamera : null;
        if (cam == null)
        {
            hasCamera = false;
            followingUnit = null;
            return;
        }
        hasCamera = true;
        Transform t = cam.transform;
        eyePosition = t.position;
        eyeForward = t.forward;
        followingUnit = cams.followingUnit;
        float halfRad = Mathf.Clamp(cam.fieldOfView * 0.55f + 12f, 20f, 88f) * Mathf.Deg2Rad;
        cosHalfFov = Mathf.Cos(halfRad);
    }
}
