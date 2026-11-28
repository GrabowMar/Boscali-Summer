using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Immersion.Visuals
{
    internal sealed class SkyOptics
    {
        private const float Range = 1500f;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), ColorId = Shader.PropertyToID("_Color");

        private sealed class Glyph
        {
            public GameObject Go;
            public Material Mat;
            public MeshRenderer Renderer;
            public float Level;
        }

        private Glyph halo, dogLeft, dogRight, bow, glory, meteor;
        private float nextMeteor = 20f, meteorAge = -1f;
        private Vector3 meteorDir, meteorMotion;

        internal string Showing =>
            (halo?.Level > .02f ? "halo " : "") + (dogLeft?.Level > .02f ? "sundogs " : "") + (bow?.Level > .02f ? "rainbow " : "") +
            (glory?.Level > .02f ? "glory " : "") + (meteorAge >= 0f ? "meteor" : "");

        internal void Tick(Camera cam, bool enabled, bool haveSky, WeatherViewSample sky, float rainAhead, float cameraAltitude, float dt)
        {
            Light sun = RenderSettings.sun;
            if (!enabled || cam == null || sun == null || !haveSky) { Fade(0f, dt); return; }
            if (halo == null && !Build()) return;
            Vector3 eye = cam.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero), toSun = -sun.transform.forward;
            float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
            bool day = elevation > 2f;
            SunDiscMath.Transmission(elevation, cameraAltitude, out float sunR, out float sunG, out float sunB);
            float sunlight = .2126f * sunR + .7152f * sunG + .0722f * sunB;

            float ice = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4500f, 7000f, sky.CloudBase));
            float belowIce = Mathf.InverseLerp(sky.CloudBase, sky.CloudBase - 400f, cameraAltitude);
            float thin = day ? Bell(sky.Cover, .15f, .45f, .8f) * ice * belowIce * sunlight : 0f;
            Ease(halo, thin * .32f, dt);
            Place(halo, eye, toSun, 25f, 1f);
            float dogs = thin * Mathf.InverseLerp(30f, 8f, elevation);
            Ease(dogLeft, dogs * .55f, dt);
            Ease(dogRight, dogs * .55f, dt);
            Vector3 flat = new Vector3(toSun.x, 0f, toSun.z).normalized;
            float spread = 22f / Mathf.Max(.35f, Mathf.Cos(elevation * Mathf.Deg2Rad));
            Vector3 up = Vector3.up * toSun.y;
            Place(dogLeft, eye, (Quaternion.AngleAxis(-spread, Vector3.up) * flat * Mathf.Sqrt(1f - toSun.y * toSun.y) + up).normalized, 6f, -1f);
            Place(dogRight, eye, (Quaternion.AngleAxis(spread, Vector3.up) * flat * Mathf.Sqrt(1f - toSun.y * toSun.y) + up).normalized, 6f, 1f);

            float lowAir = Mathf.InverseLerp(12000f, 7000f, cameraAltitude);
            float rainbow = day && elevation < 42f ? Mathf.Clamp01(rainAhead * 4f) * Mathf.InverseLerp(.9f, .55f, sky.Cover) * lowAir : 0f;
            Ease(bow, rainbow * .5f * sunlight, dt);
            Place(bow, eye, -toSun, 55f, 1f);

            float above = cameraAltitude - sky.CloudTop;
            float glow = day && elevation < 60f && sky.Cover > .45f && above > 30f && above < 3000f ? Mathf.InverseLerp(3000f, 600f, above) : 0f;
            Ease(glory, glow * .55f * sunlight, dt);
            Place(glory, eye, -toSun, 7f, 1f);

            Meteor(eye, !day && elevation < -10f && sky.Cover < .35f && cameraAltitude < 18000f, dt);
        }

        private void Meteor(Vector3 eye, bool clearNight, float dt)
        {
            if (meteorAge >= 0f)
            {
                meteorAge += dt;
                const float Life = .7f;
                float a = meteorAge < .12f ? meteorAge / .12f : Mathf.InverseLerp(Life, .25f, meteorAge);
                Vector3 dir = (meteorDir + meteorMotion * (meteorAge * .35f)).normalized;
                meteor.Go.transform.position = eye + dir * Range;
                meteor.Go.transform.rotation = Quaternion.LookRotation(dir, Vector3.Cross(dir, meteorMotion));
                meteor.Go.transform.localScale = new Vector3(Range * .09f, Range * .004f, 1f);
                SetLevel(meteor, a * .9f);
                if (meteorAge > Life) { meteorAge = -1f; SetLevel(meteor, 0f); }
                return;
            }
            nextMeteor -= dt;
            if (!clearNight || nextMeteor > 0f) return;
            nextMeteor = Random.Range(25f, 70f);

            float az = Random.Range(0f, 360f), el = Random.Range(25f, 70f);
            meteorDir = Quaternion.Euler(-el, az, 0f) * Vector3.forward;
            meteorMotion = Vector3.ProjectOnPlane(Quaternion.Euler(0f, Random.Range(-60f, 60f), 0f) * Vector3.down, meteorDir).normalized;
            meteorAge = 0f;
        }

        private static float Bell(float x, float lo, float mid, float hi) =>
            x < mid ? Mathf.InverseLerp(lo, mid, x) : Mathf.InverseLerp(hi, mid, x);

        private static void Ease(Glyph g, float target, float dt)
        {
            g.Level = Mathf.MoveTowards(g.Level, target, dt * .25f);
            SetLevel(g, g.Level);
        }

        private static void SetLevel(Glyph g, float level)
        {
            bool on = level > .01f;
            if (g.Renderer.enabled != on) g.Renderer.enabled = on;
            if (!on) return;
            var c = new Color(level, level, level, level);
            if (g.Mat.HasProperty(BaseColor)) g.Mat.SetColor(BaseColor, c);
            if (g.Mat.HasProperty(ColorId)) g.Mat.SetColor(ColorId, c);
        }

        private static void Place(Glyph g, Vector3 eye, Vector3 dir, float halfAngle, float mirror)
        {
            if (!g.Renderer.enabled) return;
            g.Go.transform.position = eye + dir * Range;
            g.Go.transform.rotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > .98f ? Vector3.forward : Vector3.up);
            float size = 2f * Range * Mathf.Tan(halfAngle * Mathf.Deg2Rad);
            g.Go.transform.localScale = new Vector3(size * mirror, size, 1f);
        }

        private void Fade(float target, float dt)
        {
            if (halo == null) return;
            Ease(halo, target, dt); Ease(dogLeft, target, dt); Ease(dogRight, target, dt); Ease(bow, target, dt); Ease(glory, target, dt);
            if (meteorAge >= 0f) { meteorAge = -1f; SetLevel(meteor, 0f); }
        }

        private bool Build()
        {
            Material puff = SmokeFx.Puff;
            if (puff == null) return false;
            const float Tan25 = .4663f;
            halo = Make(puff, "Halo", 256, (u, v) => Ring(u, v, Mathf.Tan(22f * Mathf.Deg2Rad) / Tan25, .035f, true, .75f));
            Texture2D dog = Bake("Sundog", 128, Sundog);
            dogLeft = Make(puff, "SundogL", dog);
            dogRight = Make(puff, "SundogR", dog);
            float tan55 = Mathf.Tan(55f * Mathf.Deg2Rad);
            bow = Make(puff, "Rainbow", 512, (u, v) =>
                Add(Ring(u, v, Mathf.Tan(42f * Mathf.Deg2Rad) / tan55, .03f, false, .9f),
                    Ring(u, v, Mathf.Tan(51f * Mathf.Deg2Rad) / tan55, .045f, true, .3f),
                    Inside(u, v, Mathf.Tan(40f * Mathf.Deg2Rad) / tan55, .07f)));
            glory = Make(puff, "Glory", 128, (u, v) =>
                Add(Ring(u, v, .42f, .07f, true, .7f), Ring(u, v, .72f, .07f, true, .45f), Inside(u, v, .2f, .25f)));
            meteor = Make(puff, "Meteor", Bake("Meteor", 64, (u, v) =>
            {
                float across = Mathf.Exp(-v * v * 30f), along = Mathf.Clamp01((u + 1f) * .5f);
                float a = across * along * along * (u > .9f ? Mathf.InverseLerp(1f, .9f, u) : 1f);
                return new Color(1f, .97f, .9f, a);
            }));
            return true;
        }

        private static Glyph Make(Material puff, string name, int size, System.Func<float, float, Color> pixel) =>
            Make(puff, name, Bake(name, size, pixel));

        private static Glyph Make(Material puff, string name, Texture2D tex)
        {
            var mat = new Material(puff) { name = "BoscaliSky" + name, hideFlags = HideFlags.HideAndDontSave };
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "BoscaliSky" + name;
            go.hideFlags = HideFlags.DontSave;
            Object.Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.enabled = false;
            return new Glyph { Go = go, Mat = mat, Renderer = r };
        }

        private static Texture2D Bake(string name, int size, System.Func<float, float, Color> pixel)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { name = "BoscaliSky" + name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = pixel((x + .5f) / size * 2f - 1f, (y + .5f) / size * 2f - 1f);
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private static Color Spectrum(float x) => Color.HSVToRGB(Mathf.Lerp(0f, .78f, Mathf.Clamp01(x)), .7f, 1f);

        private static Color Ring(float u, float v, float r0, float width, bool redInside, float strength)
        {
            float t = (Mathf.Sqrt(u * u + v * v) - r0) / width;
            if (t <= -1f || t >= 1f) return Color.clear;
            Color c = Spectrum(redInside ? (t + 1f) * .5f : (1f - t) * .5f);
            c.a = (1f - t * t) * (1f - t * t) * strength;
            return c;
        }

        private static Color Inside(float u, float v, float r0, float strength)
        {
            float r = Mathf.Sqrt(u * u + v * v);
            return r >= r0 ? Color.clear : new Color(1f, 1f, 1f, strength * (1f - r / r0));
        }

        private static Color Add(params Color[] layers)
        {
            Color sum = Color.clear;
            float a = 0f;
            foreach (Color c in layers) { sum += c * c.a; a += c.a; }
            return a <= 0f ? Color.clear : new Color(sum.r / a, sum.g / a, sum.b / a, Mathf.Clamp01(a));
        }

        private static Color Sundog(float u, float v)
        {
            float a = Mathf.Exp(-(u * u * 9f + v * v * 3.5f)) + .25f * Mathf.Exp(-(u - .45f) * (u - .45f) * 6f - v * v * 30f);
            Color c = Spectrum(Mathf.InverseLerp(-.5f, .5f, u) * .6f);
            c = Color.Lerp(c, Color.white, Mathf.InverseLerp(.1f, .8f, u));
            c.a = Mathf.Clamp01(a);
            return c;
        }

        internal void Reset()
        {
            nextMeteor = 20f;
            meteorAge = -1f;
            var textures = new System.Collections.Generic.HashSet<Texture>();
            foreach (Glyph g in new[] { halo, dogLeft, dogRight, bow, glory, meteor })
            {
                if (g == null) continue;
                if (g.Go != null) Object.Destroy(g.Go);
                if (g.Mat == null) continue;
                if (g.Mat.mainTexture != null) textures.Add(g.Mat.mainTexture);
                Object.Destroy(g.Mat);
            }
            foreach (Texture t in textures) Object.Destroy(t);
            halo = dogLeft = dogRight = bow = glory = meteor = null;
        }
    }
}
