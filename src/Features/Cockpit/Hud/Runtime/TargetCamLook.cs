using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class TargetCamLook
    {
        private static readonly AccessTools.FieldRef<TargetCam, Volume> VolumeRef = Ref();
        private static TargetCam styled;

        private static AccessTools.FieldRef<TargetCam, Volume> Ref()
        {
            try { return AccessTools.FieldRefAccess<TargetCam, Volume>("screenVolume"); }
            catch (System.Exception) { return null; }
        }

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

        private static readonly AccessTools.FieldRef<TargetCam, TargetScreenUI> ScreenUiRef = Field<TargetCam, TargetScreenUI>("targetScreenUI");
        private static readonly AccessTools.FieldRef<TargetScreenUI, Canvas> CanvasRef = Field<TargetScreenUI, Canvas>("displayCanvas");

        private static AccessTools.FieldRef<TOwner, T> Field<TOwner, T>(string name) where TOwner : class
        {
            try { return AccessTools.FieldRefAccess<TOwner, T>(name); }
            catch (System.Exception) { return null; }
        }

        public static void SetOverlay(TargetCam cam, bool shown)
        {
            if (cam == null || ScreenUiRef == null || CanvasRef == null) return;
            TargetScreenUI ui = ScreenUiRef(cam);
            Canvas canvas = ui != null ? CanvasRef(ui) : null;
            if (canvas != null && canvas.enabled != shown) canvas.enabled = shown;
        }
    }
}
