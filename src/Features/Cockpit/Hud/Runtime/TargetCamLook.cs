using UnityEngine;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class TargetCamLook
    {
        public static void SetOverlay(TargetCam cam, bool shown)
        {
            if (cam == null) return;
            TargetScreenUI ui = cam.targetScreenUI;
            Canvas canvas = ui != null ? ui.displayCanvas : null;
            if (canvas != null && canvas.enabled != shown) canvas.enabled = shown;
        }
    }
}
