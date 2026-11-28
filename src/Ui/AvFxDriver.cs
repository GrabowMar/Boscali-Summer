using System;
using UnityEngine;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Ui
{
    public static class AvFxDriver
    {
        private static readonly int NowId = Shader.PropertyToID("_NOA_Now");
        private static readonly int GlitchId = Shader.PropertyToID("_NOA_Glitch");
        private static readonly int TierId = Shader.PropertyToID("_NOA_FxTier");
        private static readonly int NoiseId = Shader.PropertyToID("_NoiseTex");
        private static Material fx, glass;
        private static Updater updater;

        public static AvFxTier Tier { get; private set; } = AvFxTier.Full;
        public static bool ReducedMotion { get; private set; }
        public static Func<float> GlitchSource { get; set; }
        public static int Revision { get; private set; }
        public static float Now => Time.unscaledTime * AvFxPacking.AnimationSpeed;
        internal static event Action Changed;

        public static void Configure(AvFxTier tier, bool reducedMotion)
        {
            if (Tier == tier && ReducedMotion == reducedMotion) return;
            Tier = tier;
            ReducedMotion = reducedMotion;
            AvReveal.Snap = reducedMotion || tier == AvFxTier.Off;
            Shader.SetGlobalFloat(TierId, (float)tier);
            Revision++;
            Changed?.Invoke();
        }

        public static Material FxMaterial
        {
            get
            {
                if (Tier == AvFxTier.Off) return null;
                if (fx != null && !Usable(fx.shader)) fx = null;
                if (fx == null)
                {
                    Shader s = AvBundle.Shader("NOA/UI/Fx");
                    if (s == null) return null;
                    fx = new Material(s) { name = "NOA UI Fx (shared)" };
                    if (AvBundle.Noise != null) fx.SetTexture(NoiseId, AvBundle.Noise);
                }
                return fx;
            }
        }

        private static bool Usable(Shader s) => s != null && s.isSupported && s.name != "Hidden/InternalErrorShader";

        public static Material GlassMaterial
        {
            get
            {
                if (glass != null && !Usable(glass.shader)) glass = null;
                if (glass == null)
                {
                    Shader s = AvBundle.Shader("NOA/UI/Glass2");
                    if (s == null) s = AvBundle.Shader("NOA/UI/Glass");
                    if (s == null) return null;
                    glass = new Material(s) { name = "NOA UI Glass (shared)" };
                    if (AvBundle.Noise != null) glass.SetTexture(NoiseId, AvBundle.Noise);
                }
                return glass;
            }
        }

        private static float kick;

        public static void Kick(float strength)
        {
            kick = Mathf.Max(kick, Mathf.Clamp01(strength));
            EnsureRunning();
        }

        public static void EnsureRunning()
        {
            if (updater != null) return;
            var go = new GameObject("NOA Fx Driver") { hideFlags = HideFlags.HideAndDontSave };
            if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(go);
            updater = go.AddComponent<Updater>();
            Shader.SetGlobalFloat(TierId, (float)Tier);
        }

        private sealed class Updater : MonoBehaviour
        {
            private float glitch, sentGlitch = -1f;

            private void Update()
            {
                AvConsole.ParkHidden();
                float now = Now;
                bool panelEffects = AvFx.TickActive(now);
                bool liveDisplay = AvDisplayGlass.HasLiveDisplay;
                if (panelEffects || liveDisplay) Shader.SetGlobalFloat(NowId, now);
                float target = 0f;
                if (liveDisplay && GlitchSource != null)
                {
                    try { target = Mathf.Clamp01(GlitchSource()); } catch (Exception) { GlitchSource = null; }
                }
                float delta = Time.unscaledDeltaTime * AvFxPacking.AnimationSpeed;
                glitch = Mathf.MoveTowards(glitch, target, delta * 3f);
                kick = liveDisplay ? Mathf.MoveTowards(kick, 0f, delta * 2f) : 0f;
                float signal = liveDisplay ? Mathf.Max(glitch, kick) : 0f;
                if (!Mathf.Approximately(sentGlitch, signal)) { Shader.SetGlobalFloat(GlitchId, signal); sentGlitch = signal; }
                AvDisplayGlass.SetGlitchVisible(signal > .001f);
            }
        }
    }
}
