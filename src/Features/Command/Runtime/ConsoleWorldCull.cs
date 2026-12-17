using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime;

/// <summary>
/// While the opaque map console covers the screen, the main camera and its overlay stack draw nothing: the hidden
/// world cost ~2.4 ms CPU and ~4 ms GPU a frame (7-10k draw calls). The culling mask is emptied only between
/// begin- and endCameraRendering, so no other code ever reads the empty mask.
/// </summary>
internal static class ConsoleWorldCull
{
    private static Camera culled;
    private static int savedMask;

    internal static void Enable(bool on)
    {
        RenderPipelineManager.beginCameraRendering -= Begin;
        RenderPipelineManager.endCameraRendering -= End;
        Release();
        if (!on) return;
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
    }

    private static void Begin(ScriptableRenderContext context, Camera camera)
    {
        Release();
        if (camera == null || camera.targetTexture != null || !DynamicMap.mapMaximized || !MfdRailPatch.IsApplied ||
            !MfdTerrainRelief.IsDrawing) return;
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera main = cams != null ? cams.mainCamera : null;
        if (main == null || (camera != main && camera.transform.parent != main.transform)) return;
        culled = camera;
        savedMask = camera.cullingMask;
        camera.cullingMask = 0;
    }

    private static void End(ScriptableRenderContext context, Camera camera)
    {
        if (camera == culled) Release();
    }

    // Also runs at the next Begin, so a render that never reached End cannot leave a camera blind.
    private static void Release()
    {
        if (culled != null) culled.cullingMask = savedMask;
        culled = null;
    }
}
