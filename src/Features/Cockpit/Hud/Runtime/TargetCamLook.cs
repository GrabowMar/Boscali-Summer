using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class TargetCamLook
    {
        private static readonly AccessTools.FieldRef<TargetCam, Volume> VolumeRef = FieldRefs.OrNull<TargetCam, Volume>("screenVolume");
        private static TargetCam styled;

        public static void Apply(TargetCam cam)
        {
            if (cam == null || ReferenceEquals(cam, styled) || VolumeRef == null) return;
            Volume volume = VolumeRef(cam);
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

        private static readonly AccessTools.FieldRef<TargetCam, TargetScreenUI> ScreenUiRef = FieldRefs.OrNull<TargetCam, TargetScreenUI>("targetScreenUI");
        private static readonly AccessTools.FieldRef<TargetScreenUI, Canvas> CanvasRef = FieldRefs.OrNull<TargetScreenUI, Canvas>("displayCanvas");

        public static void SetOverlay(TargetCam cam, bool shown)
        {
            if (cam == null || ScreenUiRef == null || CanvasRef == null) return;
            TargetScreenUI ui = ScreenUiRef(cam);
            Canvas canvas = ui != null ? CanvasRef(ui) : null;
            if (canvas != null && canvas.enabled != shown) canvas.enabled = shown;
        }
    }
}
