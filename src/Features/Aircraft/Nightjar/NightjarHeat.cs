using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarHeat : MonoBehaviour
    {
        private const float Onset = .90f * NightjarTemplate.UnboostedTopSpeed;
        private const float FullHeat = .99f * NightjarTemplate.UnboostedTopSpeed;
        private const float SampleInterval = .10f;
        private const int Levels = 48;
        private static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly Vector4 PeakEmission = new Vector4(.60f, .10f, .028f, 0f);

        // Unity remaps these child renderers when cloning the inactive template.
        [SerializeField] private Renderer[] surfaces;
        private Aircraft aircraft;
        private MaterialPropertyBlock block;
        private float sampledAt;
        private float heat;
        private int level;

        internal static bool ApplyMask(Material material, Texture2D mask)
        {
            if (!material.HasProperty(EmissionMap) || !material.HasProperty(EmissionColor)) return false;
            material.SetTexture(EmissionMap, mask);
            material.SetColor(EmissionColor, Color.black);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return true;
        }

        internal static void Install(GameObject airframe, Renderer[] surfaces) =>
            airframe.AddComponent<NightjarHeat>().surfaces = surfaces;

        private void Awake() => aircraft = GetComponent<Aircraft>();

        private void OnEnable() => sampledAt = Time.time;

        private void Update()
        {
            float now = Time.time;
            float dt = now - sampledAt;
            if (dt < SampleInterval) return;
            sampledAt = now;
            float speed = aircraft != null ? aircraft.speed : 0f;
            if (!(speed > Onset) && heat == 0f) return;

            float target = speed > Onset ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Onset, FullHeat, speed)) : 0f;
            float timeConstant = target > heat ? .85f : 1.8f;
            heat = Mathf.LerpUnclamped(heat, target, 1f - Mathf.Exp(-dt / timeConstant));
            int next = Mathf.RoundToInt(heat * Levels);
            if (next != level) SetLevel(next);
            if (target == 0f && next == 0) heat = 0f;
        }

        private void OnDisable()
        {
            heat = 0f;
            if (level != 0) SetLevel(0);
        }

        private void SetLevel(int next)
        {
            if (block == null) block = new MaterialPropertyBlock();
            Vector4 emission = PeakEmission * (next / (float)Levels);
            foreach (Renderer surface in surfaces)
            {
                if (surface == null) continue;
                surface.GetPropertyBlock(block);
                // The authored values are linear shader values already.
                block.SetVector(EmissionColor, emission);
                surface.SetPropertyBlock(block);
            }
            level = next;
        }
    }
}
