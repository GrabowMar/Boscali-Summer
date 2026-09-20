using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class TargetCamLook
    {
        private static TargetCam styled;

        public static void Apply(TargetCam cam)
        {
            if (cam == null || ReferenceEquals(cam, styled)) return;
            Volume volume = cam.screenVolume;
            if (volume == null) return;
            styled = cam;
            VolumeProfile profile = volume.profile;
            if (profile == null) return;
            if (profile.TryGet(out FilmGrain grain)) grain.active = false;
            if (profile.TryGet(out Vignette vig)) vig.active = false;
            if (profile.TryGet(out Bloom bloom)) bloom.active = false;
            if (profile.TryGet(out ChromaticAberration ca)) ca.active = false;
        }

        public static bool IsIr(TargetCam cam) => cam != null && cam.UsingIR();

        public static void SetOverlay(TargetCam cam, bool shown)
        {
            if (cam == null) return;
            TargetScreenUI ui = cam.targetScreenUI;
            Canvas canvas = ui != null ? ui.displayCanvas : null;
            if (canvas != null && canvas.enabled != shown) canvas.enabled = shown;
        }
    }
}
