using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneFans : MonoBehaviour
    {
        private const float BigRate = 420f, SmallRate = 640f, Idle = .22f, SpoolUp = .12f, SpoolDown = .08f;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color GlowTint = new Color(1f, .42f, .12f, 1f);
        private Aircraft aircraft;
        private MegaplaneReactor reactor;
        private Transform[] fans;
        private Quaternion[] rest, blurRest;
        private AeroPart[] engines;
        private Renderer[] blurRenderers, glowRenderers;
        private MaterialPropertyBlock propBlock;
        private float[] rate, angle, rotorSpeed;

        internal float Spool { get; private set; }
        internal int Count => fans?.Length ?? 0;

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            reactor = GetComponent<MegaplaneReactor>();
            fans = GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Fan_Pod_")).ToArray();
            engines = fans.Select(t => t.GetComponentInParent<AeroPart>(true)).ToArray();
            rest = fans.Select(t => t.localRotation).ToArray();
            rate = fans.Select(t => t.name.EndsWith("1") || t.name.EndsWith("2") ? BigRate : SmallRate).ToArray();
            angle = new float[fans.Length];
            rotorSpeed = new float[fans.Length];
            propBlock = new MaterialPropertyBlock();

            var allRenderers = GetComponentsInChildren<Renderer>(true);
            blurRenderers = new Renderer[fans.Length];
            blurRest = new Quaternion[fans.Length];
            glowRenderers = new Renderer[fans.Length];
            for (int i = 0; i < fans.Length; i++)
            {
                string key = fans[i].name.Substring("Fan_Pod_".Length);
                string blurName = "Detail_FanBlur_Pod_" + key;
                string glowName = "Detail_NozzleGlow_Pod_" + key;
                for (int r = 0; r < allRenderers.Length; r++)
                {
                    Renderer cand = allRenderers[r];
                    if (cand == null) continue;
                    if (blurRenderers[i] == null && cand.name == blurName)
                    {
                        blurRenderers[i] = cand;
                        blurRest[i] = cand.transform.localRotation;
                        cand.enabled = false;
                    }
                    else if (glowRenderers[i] == null && cand.name == glowName)
                    {
                        glowRenderers[i] = cand;
                        cand.enabled = false;
                    }
                }
            }
        }

        private void Update()
        {
            if (aircraft == null || fans.Length == 0) return;
            float throttle = aircraft.disabled ? 0f : Mathf.Lerp(Idle, 1f, Mathf.Clamp01(aircraft.GetInputs().throttle));
            if (reactor != null) throttle *= reactor.AvailablePower;
            float sum = 0f;
            for (int i = 0; i < fans.Length; i++)
            {
                Transform f = fans[i];
                if (f == null) continue;
                float target = f.IsChildOf(transform) ? throttle * MegaplaneFlight.PodHealth(engines[i]) : 0f;
                float change = target > rotorSpeed[i] ? SpoolUp : f.IsChildOf(transform) ? SpoolDown : .6f; // a torn-off fan stops fast
                rotorSpeed[i] = Mathf.MoveTowards(rotorSpeed[i], target, change * Time.deltaTime);
                sum += rotorSpeed[i];
                angle[i] = Mathf.Repeat(angle[i] + rate[i] * rotorSpeed[i] * Time.deltaTime, 360f);

                f.localRotation = rest[i] * Quaternion.AngleAxis(angle[i], Vector3.forward);

                Renderer blur = blurRenderers[i];
                if (blur != null)
                {
                    float alpha = Mathf.Clamp01((rotorSpeed[i] - .14f) / .55f) * .65f;
                    bool show = alpha > .01f;
                    if (blur.enabled != show) blur.enabled = show;
                    if (show)
                    {
                        blur.transform.localRotation = blurRest[i] * Quaternion.AngleAxis(angle[i] * .35f, Vector3.forward);
                        propBlock.Clear();
                        propBlock.SetColor(BaseColorId, new Color(1f, 1f, 1f, alpha));
                        blur.SetPropertyBlock(propBlock);
                    }
                }

                Renderer glow = glowRenderers[i];
                if (glow != null)
                {
                    float heat = Mathf.Clamp01((rotorSpeed[i] - .24f) / .70f);
                    float intensity = heat * heat * 3.0f;
                    bool show = intensity > .01f;
                    if (glow.enabled != show) glow.enabled = show;
                    if (show)
                    {
                        propBlock.Clear();
                        propBlock.SetColor(EmissionColorId, GlowTint * intensity);
                        glow.SetPropertyBlock(propBlock);
                    }
                }
            }
            Spool = sum / fans.Length;
        }
    }
}
