using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Draws light phenomena in the sky: halo and sundogs under thin high cloud, rainbows in showers, a glory above a cloud
/// deck and meteors on clear nights. Textures and quads are lazily built per phenomenon only when first visible
/// (zero startup hitch and zero unused VRAM on clear days).
/// </summary>
internal sealed class SkyOptics
{
    private const float Range = 1500f;

    private sealed class Glyph
    {
        public GameObject Go;
        public Material Mat;
        public MeshRenderer Renderer;
        public float Level;
        public Color Tint = Color.white;
    }

    // Lazily baked once per session only when each specific phenomenon first activates.
    private static Texture2D haloTex, dogTex, bowTex, gloryTex, meteorTex;
    private Glyph halo, dogLeft, dogRight, bow, glory, meteor;
    private float nextMeteor = 20f, meteorAge = -1f;
    private Vector3 meteorDir, meteorMotion;

    internal string Showing =>
        (halo != null && halo.Level > .02f ? "halo " : "") +
        (dogLeft != null && dogLeft.Level > .02f ? "sundogs " : "") +
        (bow != null && bow.Level > .02f ? "rainbow " : "") +
        (glory != null && glory.Level > .02f ? "glory " : "") +
        (meteorAge >= 0f ? "meteor" : "");

    internal void Tick(Camera cam, bool enabled, bool haveSky, WeatherViewSample sky, float rainAhead, float cameraAltitude, float lightThrough, float dt, LevelInfo level)
    {
        byte tier = FxBus.Profile.SkyOpticsTier;
        Light sun = level != null && level.sun != null ? level.sun : RenderSettings.sun;
        if (!enabled || tier == 0 || cam == null || sun == null) { Fade(0f, dt); return; }

        Vector3 eye = cam.cameraToWorldMatrix.MultiplyPoint3x4(Vector3.zero), toSun = -sun.transform.forward;
        float elevation = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
        bool day = elevation > 2f;
        SunDiscMath.Transmission(elevation, cameraAltitude, out float sunR, out float sunG, out float sunB);
        float baseLight = .2126f * sunR + .7152f * sunG + .0722f * sunB;
        float through = Mathf.Clamp01(lightThrough);
        float sunlight = baseLight * through;
        float cover = haveSky ? sky.Cover : Mathf.Clamp01(1f - through);

        // Tier >= 2 unlocks 22-deg ice halo, sundogs, and cloud-top glory
        if (tier >= 2)
        {
            float ice = haveSky ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4500f, 7000f, sky.CloudBase)) : 0f;
            float belowIce = haveSky ? Mathf.InverseLerp(sky.CloudBase, sky.CloudBase - 400f, cameraAltitude) : 0f;
            float thin = day ? Bell(cover, .15f, .45f, .8f) * ice * belowIce * sunlight : 0f;
            float haloTarget = thin * .32f;
            if (halo != null || haloTarget > .01f)
            {
                if (EnsureHalo())
                {
                    Ease(halo, haloTarget, dt);
                    Place(halo, eye, toSun, 25f, 1f);
                }
            }

            float dogs = thin * Mathf.InverseLerp(30f, 8f, elevation);
            float dogTarget = dogs * .55f;
            if (dogLeft != null || dogTarget > .01f)
            {
                if (EnsureSundogs())
                {
                    Ease(dogLeft, dogTarget, dt);
                    Ease(dogRight, dogTarget, dt);
                    Vector3 flat = new Vector3(toSun.x, 0f, toSun.z).normalized;
                    float spread = 22f / Mathf.Max(.35f, Mathf.Cos(elevation * Mathf.Deg2Rad));
                    Vector3 up = Vector3.up * toSun.y;
                    Place(dogLeft, eye, (Quaternion.AngleAxis(-spread, Vector3.up) * flat * Mathf.Sqrt(1f - toSun.y * toSun.y) + up).normalized, 6f, -1f);
                    Place(dogRight, eye, (Quaternion.AngleAxis(spread, Vector3.up) * flat * Mathf.Sqrt(1f - toSun.y * toSun.y) + up).normalized, 6f, 1f);
                }
            }

            float above = haveSky ? cameraAltitude - sky.CloudTop : -1f;
            float glow = haveSky && day && elevation < 60f && cover > .45f && above > 30f && above < 3000f ? Mathf.InverseLerp(3000f, 600f, above) : 0f;
            float gloryLight = baseLight * Mathf.Lerp(through, 1f, Mathf.Clamp01((above - 30f) / 100f));
            float gloryTarget = glow * .55f * gloryLight;
            if (glory != null || gloryTarget > .01f)
            {
                if (EnsureGlory())
                {
                    Ease(glory, gloryTarget, dt);
                    Place(glory, eye, -toSun, 7f, 1f);
                }
            }
        }
        else
        {
            if (halo != null) Ease(halo, 0f, dt);
            if (dogLeft != null) Ease(dogLeft, 0f, dt);
            if (dogRight != null) Ease(dogRight, 0f, dt);
            if (glory != null) Ease(glory, 0f, dt);
        }

        // Tier >= 1: rainbows in sunlit showers + clear-night meteors
        float lowAir = Mathf.InverseLerp(12000f, 7000f, cameraAltitude);
        float rainbow = day && elevation < 42f ? Mathf.Clamp01(rainAhead * 4f) * Mathf.InverseLerp(.9f, .55f, cover) * lowAir : 0f;
        float bowTarget = rainbow * .52f * sunlight;
        if (bow != null || bowTarget > .01f)
        {
            if (EnsureRainbow())
            {
                Ease(bow, bowTarget, dt);
                Place(bow, eye, -toSun, 55f, 1f);
            }
        }

        Meteor(eye, !day && elevation < -10f && cover < .35f && cameraAltitude < 18000f, dt);
    }

    private void Meteor(Vector3 eye, bool clearNight, float dt)
    {
        if (meteorAge >= 0f)
        {
            if (!EnsureMeteor()) { meteorAge = -1f; return; }
            meteorAge += dt;
            const float Life = .72f;
            float a = meteorAge < .10f ? meteorAge / .10f : Mathf.InverseLerp(Life, .22f, meteorAge);
            Vector3 dir = (meteorDir + meteorMotion * (meteorAge * .35f)).normalized;
            meteor.Go.transform.SetPositionAndRotation(eye + dir * Range, Quaternion.LookRotation(dir, Vector3.Cross(dir, meteorMotion)));
            meteor.Go.transform.localScale = new Vector3(Range * .095f, Range * .0042f, 1f);
            SetLevel(meteor, a * .95f);
            if (meteorAge > Life) { meteorAge = -1f; SetLevel(meteor, 0f); }
            return;
        }
        if (!clearNight) return;
        nextMeteor -= dt;
        if (nextMeteor > 0f) return;
        nextMeteor = Random.Range(25f, 70f);
        if (!EnsureMeteor()) return;

        float az = Random.Range(0f, 360f), el = Random.Range(25f, 70f);
        meteorDir = Quaternion.Euler(-el, az, 0f) * Vector3.forward;
        meteorMotion = Vector3.ProjectOnPlane(Quaternion.Euler(0f, Random.Range(-60f, 60f), 0f) * Vector3.down, meteorDir).normalized;
        // Subtle natural meteor spectral variance (magnesium cyan-white vs sodium warm-amber)
        float tintRoll = Random.value;
        meteor.Tint = tintRoll < 0.35f ? new Color(0.82f, 0.98f, 1.0f, 1f)
            : tintRoll < 0.65f ? new Color(1.0f, 0.96f, 0.88f, 1f)
            : new Color(1.0f, 0.88f, 0.72f, 1f);
        meteorAge = 0f;
    }

    private static float Bell(float x, float lo, float mid, float hi) =>
        x < mid ? Mathf.InverseLerp(lo, mid, x) : Mathf.InverseLerp(hi, mid, x);

    private static void Ease(Glyph g, float target, float dt)
    {
        if (g == null) return;
        g.Level = Mathf.MoveTowards(g.Level, target, dt * .25f);
        SetLevel(g, g.Level);
    }

    private static void SetLevel(Glyph g, float level)
    {
        if (g == null) return;
        bool on = level > .01f;
        if (g.Renderer.enabled != on) g.Renderer.enabled = on;
        if (!on) return;
        var c = new Color(g.Tint.r * level, g.Tint.g * level, g.Tint.b * level, level);
        if (g.Mat.HasProperty(ShaderIds.BaseColor)) g.Mat.SetColor(ShaderIds.BaseColor, c);
        if (g.Mat.HasProperty(ShaderIds.Color)) g.Mat.SetColor(ShaderIds.Color, c);
    }

    private static void Place(Glyph g, Vector3 eye, Vector3 dir, float halfAngle, float mirror)
    {
        if (g == null || !g.Renderer.enabled) return;
        g.Go.transform.SetPositionAndRotation(eye + dir * Range, Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > .98f ? Vector3.forward : Vector3.up));
        float size = 2f * Range * Mathf.Tan(halfAngle * Mathf.Deg2Rad);
        g.Go.transform.localScale = new Vector3(size * mirror, size, 1f);
    }

    private void Fade(float target, float dt)
    {
        if (halo != null) Ease(halo, target, dt);
        if (dogLeft != null) Ease(dogLeft, target, dt);
        if (dogRight != null) Ease(dogRight, target, dt);
        if (bow != null) Ease(bow, target, dt);
        if (glory != null) Ease(glory, target, dt);
        if (meteorAge >= 0f) { meteorAge = -1f; SetLevel(meteor, 0f); }
    }

    private bool EnsureHalo()
    {
        if (halo != null) return true;
        Material glow = GlowFx.Glow;
        if (glow == null) return false;
        if (haloTex == null)
        {
            float halo22 = Mathf.Tan(22f * Mathf.Deg2Rad) / .4663f;
            haloTex = Bake("Halo", 256, (u, v) => Ring(u, v, halo22, .035f, true, .75f));
        }
        halo = Make(glow, "Halo", haloTex);
        return true;
    }

    private bool EnsureSundogs()
    {
        if (dogLeft != null) return true;
        Material glow = GlowFx.Glow;
        if (glow == null) return false;
        if (dogTex == null) dogTex = Bake("Sundog", 128, Sundog);
        dogLeft = Make(glow, "SundogL", dogTex);
        dogRight = Make(glow, "SundogR", dogTex);
        return true;
    }

    private bool EnsureRainbow()
    {
        if (bow != null) return true;
        Material glow = GlowFx.Glow;
        if (glow == null) return false;
        if (bowTex == null)
        {
            float tan55 = Mathf.Tan(55f * Mathf.Deg2Rad);
            float bow40 = Mathf.Tan(40f * Mathf.Deg2Rad) / tan55;
            float bow42 = Mathf.Tan(42f * Mathf.Deg2Rad) / tan55;
            float bow51 = Mathf.Tan(51f * Mathf.Deg2Rad) / tan55;
            bowTex = Bake("Rainbow", 384, (u, v) =>
            {
                Color c = Add(Ring(u, v, bow42, .03f, false, .9f), Ring(u, v, bow51, .045f, true, .3f), Inside(u, v, bow40, .07f));
                // Soften lower horizon cut so rainbow dissolves smoothly into surface mist
                c.a *= Scalar.SmoothStep(-0.35f, 0.12f, v);
                return c;
            });
        }
        bow = Make(glow, "Rainbow", bowTex);
        return true;
    }

    private bool EnsureGlory()
    {
        if (glory != null) return true;
        Material glow = GlowFx.Glow;
        if (glow == null) return false;
        if (gloryTex == null)
            gloryTex = Bake("Glory", 128, (u, v) =>
                Add(Ring(u, v, .42f, .07f, true, .7f), Ring(u, v, .72f, .07f, true, .45f), Inside(u, v, .2f, .25f)));
        glory = Make(glow, "Glory", gloryTex);
        return true;
    }

    private bool EnsureMeteor()
    {
        if (meteor != null) return true;
        Material glow = GlowFx.Glow;
        if (glow == null) return false;
        if (meteorTex == null)
        {
            meteorTex = Bake("Meteor", 64, (u, v) =>
            {
                float across = Mathf.Exp(-v * v * 30f), along = Mathf.Clamp01((u + 1f) * .5f);
                float head = Mathf.Exp(-((u - 0.85f) * (u - 0.85f) * 90f + v * v * 14f)) * 0.65f;
                float a = Mathf.Clamp01(across * along * along * (u > .9f ? Mathf.InverseLerp(1f, .9f, u) : 1f) + head);
                return new Color(1f, .98f, .93f, a);
            });
        }
        meteor = Make(glow, "Meteor", meteorTex);
        return true;
    }

    private static Glyph Make(Material glow, string name, Texture2D tex)
    {
        var mat = new Material(glow) { name = "BoscaliSky" + name, hideFlags = HideFlags.HideAndDontSave };
        if (mat.HasProperty(ShaderIds.Blend)) mat.SetFloat(ShaderIds.Blend, 2f);
        if (mat.HasProperty(ShaderIds.DstBlend)) mat.SetFloat(ShaderIds.DstBlend, (float)BlendMode.One);
        if (mat.HasProperty(ShaderIds.BaseMap)) mat.SetTexture(ShaderIds.BaseMap, tex);
        if (mat.HasProperty(ShaderIds.MainTex)) mat.SetTexture(ShaderIds.MainTex, tex);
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

    private static Texture2D Bake(string name, int size, System.Func<float, float, Color> pixel) =>
        TextureBake.Make("BoscaliSky" + name, size, size, (x, y) => pixel((x + .5f) / size * 2f - 1f, (y + .5f) / size * 2f - 1f));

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

    private static Color Add(Color a0, Color a1, Color a2)
    {
        Color sum = a0 * a0.a + a1 * a1.a + a2 * a2.a;
        float a = a0.a + a1.a + a2.a;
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
        ReleaseGlyph(halo);
        ReleaseGlyph(dogLeft);
        ReleaseGlyph(dogRight);
        ReleaseGlyph(bow);
        ReleaseGlyph(glory);
        ReleaseGlyph(meteor);
        halo = dogLeft = dogRight = bow = glory = meteor = null;
    }

    private static void ReleaseGlyph(Glyph g)
    {
        if (g == null) return;
        if (g.Go != null) Object.Destroy(g.Go);
        if (g.Mat != null) Object.Destroy(g.Mat);
    }
}
