using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects.PostFx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The picture of the satellite during a unit switch: near grey, dark edges, a little grain, a flash on each cut, and no
    /// weather in the way. One post-processing volume that goes away with the switch, so it costs nothing in flight.
    /// </summary>
    internal sealed class SatelliteLook
    {
        private const float Priority = 0.95f, FlashEv = 1.1f, ReducedFlashEv = 0.15f, Lift = 0.1f;
        // The sky has left the picture by then, so the clouds are not seen to go.
        private const float ThroughWeather = 0.9f;

        private GameObject holder;
        private VolumeProfile profile;
        private Volume volume;
        private ColorAdjustments colour;

        public void Apply(float strength, float flash)
        {
            WeatherState.SeesThrough = strength > ThroughWeather;
            // Goggles have a look of their own.
            bool goggles = GameAccess.TryGetNightVisionState(out _, out bool on) && on;
            LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
            if (strength <= 0.001f || goggles || level == null || level.PostProcessing == null)
            {
                DestroyVolume();
                return;
            }
            if (holder == null) Build(level.PostProcessing.gameObject.layer);
            bool reduced = WeatherState.ReducedFlashes != null && WeatherState.ReducedFlashes();
            volume.weight = strength;
            colour.postExposure.Override(CinematicPost.Exposure() + Lift + flash * (reduced ? ReducedFlashEv : FlashEv));
        }

        public void Release()
        {
            WeatherState.SeesThrough = false;
            DestroyVolume();
        }

        private void DestroyVolume()
        {
            if (holder != null) Object.Destroy(holder);
            if (profile != null) Object.Destroy(profile);
            holder = null;
            profile = null;
        }

        private void Build(int layer)
        {
            DestroyVolume();
            holder = new GameObject("BoscaliSummer.SatelliteLook") { hideFlags = HideFlags.DontSave, layer = layer };
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;

            colour = profile.Add<ColorAdjustments>();
            colour.saturation.Override(-78f);
            colour.contrast.Override(14f);
            colour.colorFilter.Override(new Color(0.88f, 0.98f, 1f));
            Vignette edge = profile.Add<Vignette>();
            edge.intensity.Override(0.42f);
            edge.smoothness.Override(0.5f);
            FilmGrain grain = profile.Add<FilmGrain>();
            grain.type.Override(FilmGrainLookup.Custom);
            grain.texture.Override(FeedCamera.Noise());
            grain.intensity.Override(0.18f);
            grain.response.Override(0.6f);

            volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = Priority;
            volume.sharedProfile = profile;
        }
    }
}
