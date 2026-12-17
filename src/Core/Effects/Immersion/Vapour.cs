using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class Vapour
{
    private const float Reach = 3500f, ConeLife = .09f, TipLife = 1.1f;
    private const int MaxTracked = 8;

    private sealed class Craft
    {
        public ParticleSystem Cone;
        public ParticleSystem[] Tips = new ParticleSystem[2];
        public int Seen;
        public Transform[] TipPart = new Transform[2];
        public Vector3[] TipLocal = new Vector3[2];
    }

    private readonly Dictionary<Aircraft, Craft> crafts = new Dictionary<Aircraft, Craft>();
    private readonly List<Aircraft> gone = new List<Aircraft>();
    private GameObject sheetRoot;
    private ParticleSystem sheetSystem;
    private uint sheetNoise = 0x6C8E9CF5u;
    private int frame;

    internal int Tracked => crafts.Count;
    internal float PeakCone { get; private set; }
    internal float PeakTip { get; private set; }

    internal static float ConeStrength(float mach) =>
        mach < .93f || mach > 1.06f ? 0f : Mathf.Sin(Mathf.PI * (mach - .93f) / .13f);

    internal static float TipStrength(float g) => Mathf.InverseLerp(3f, 6f, g);

    internal static float SheetStrength(float g, float speed) =>
        Mathf.InverseLerp(3.5f, 6.5f, g) * Mathf.InverseLerp(75f, 160f, speed);

    internal void Tick(Vector3 eye, bool enabled, float humidity, float light)
    {
        frame++;
        PeakCone = PeakTip = 0f;
        if (enabled && humidity > .05f && Datum.origin != null)
        {
            List<Aircraft> all = UnitRegistry.allAircraft;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Aircraft a = all[i];
                if (a == null || a.disabled || (a.transform.position - eye).sqrMagnitude > Reach * Reach) continue;
                float altitude = a.transform.position.GlobalY();
                float thin = Mathf.InverseLerp(12000f, 3000f, altitude);
                float sound = LevelInfo.GetSpeedOfSound(altitude);
                float cone = sound > 1f ? ConeStrength(a.speed / sound) : 0f;
                Pilot pilot = a.pilots != null && a.pilots.Length > 0 ? a.pilots[0] : null;
                float g = pilot != null ? pilot.gForce + a.transform.up.y : 1f;
                float tips = TipStrength(g) * Mathf.InverseLerp(60f, 120f, a.speed);
                float sheet = SheetStrength(g, a.speed);
                float wet = humidity * Mathf.Lerp(.35f, 1f, thin);
                PeakCone = Mathf.Max(PeakCone, cone * wet);
                PeakTip = Mathf.Max(PeakTip, tips * wet);
                if (cone * wet < .03f && tips * wet < .03f && sheet * wet < .04f) continue;
                if (!crafts.TryGetValue(a, out Craft c))
                {
                    if (crafts.Count >= MaxTracked) continue;
                    crafts[a] = c = Make(a);
                    if (c == null) { crafts.Remove(a); continue; }
                }
                c.Seen = frame;
                Feed(a, c, cone * wet, tips * wet, light);
                if (sheet * wet >= .04f) EmitSheet(a, sheet * wet, light);
            }
        }
        gone.Clear();
        foreach (var kv in crafts)
        {
            if (kv.Key != null && kv.Value.Seen == frame) continue;
            Stop(kv.Value.Cone);
            if (kv.Key == null || Empty(kv.Value.Cone) && Empty(kv.Value.Tips[0]) && Empty(kv.Value.Tips[1])) gone.Add(kv.Key);
        }
        foreach (Aircraft a in gone) { Free(crafts[a]); crafts.Remove(a); }
        if (sheetRoot != null && sheetRoot.activeSelf && sheetSystem.particleCount == 0 && !enabled) sheetRoot.SetActive(false);
    }

    private void EmitSheet(Aircraft a, float strength, float light)
    {
        if (!EnsureSheet() || a.rb == null) return;
        if (!sheetRoot.activeSelf) sheetRoot.SetActive(true);
        float half = a.definition != null && a.definition.width > 2f ? a.definition.width * .5f : a.maxRadius * .8f;
        Transform t = a.transform, datum = Datum.origin;
        Vector3 vel = a.rb.linearVelocity * .84f;
        var tint = new Color(light, light, Mathf.Min(1f, light * 1.03f), .18f * Mathf.Clamp01(strength * 1.6f));
        int count = strength > .5f ? 4 : 2;
        for (int n = 0; n < count; n++)
        {
            float side = (n & 1) == 0 ? -1f : 1f;
            float span = NextSheet(.16f, .56f) * half;
            float aft = NextSheet(-.8f, 1.4f);
            Vector3 p = t.position + t.right * (side * span) - t.forward * aft + t.up * NextSheet(.25f, .65f);
            sheetSystem.Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(p),
                velocity = datum.InverseTransformDirection(vel),
                startSize = NextSheet(1.3f, 2.6f) * (.75f + .45f * strength),
                startLifetime = NextSheet(.09f, .16f),
                rotation = NextSheet(0f, 360f),
                startColor = tint,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private float NextSheet(float min, float max)
    {
        sheetNoise ^= sheetNoise << 13; sheetNoise ^= sheetNoise >> 17; sheetNoise ^= sheetNoise << 5;
        return min + (max - min) * (sheetNoise & 0xFFFFFFu) / 16777216f;
    }

    private bool EnsureSheet()
    {
        if (sheetSystem != null) return true;
        Material puff = SmokeFx.Puff;
        if (puff == null || Datum.origin == null) return false;
        sheetRoot = new GameObject("BoscaliWingSheetVapour") { hideFlags = HideFlags.DontSave };
        sheetSystem = sheetRoot.AddComponent<ParticleSystem>();
        sheetSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = sheetSystem.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = 240;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.startSpeed = 0f;
        var emission = sheetSystem.emission;
        emission.rateOverTime = 0f;
        var shape = sheetSystem.shape;
        shape.enabled = false;
        var fade = sheetSystem.colorOverLifetime;
        fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .25f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;
        var grow = sheetSystem.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, .7f, 1f, 1.8f));
        Quiet(sheetRoot.GetComponent<ParticleSystemRenderer>(), puff, false);
        sheetSystem.Play();
        return true;
    }

    private static void Feed(Aircraft a, Craft c, float cone, float tips, float light)
    {
        var emission = c.Cone.emission;
        emission.rateOverTime = cone > .03f ? 1600f + 2400f * cone : 0f;
        var main = c.Cone.main;
        main.startColor = new Color(light, light, light, .32f * Mathf.Clamp01(cone * 2.2f));
        if (tips <= .03f) return;
        float half = a.definition != null && a.definition.width > 2f ? a.definition.width * .5f : a.maxRadius * .8f;
        Transform t = a.transform, datum = Datum.origin;
        var colour = new Color(light, light, light, .85f * Mathf.Clamp01(tips * 2f));

        for (int i = 0; i < 2; i++)
        {
            Transform part = c.TipPart[i];
            Vector3 at = part != null && part.IsChildOf(t)
                ? part.TransformPoint(c.TipLocal[i])
                : t.position + t.right * ((i == 0 ? -1 : 1) * half * .97f) - t.forward * 1.5f;
            c.Tips[i].Emit(new ParticleSystem.EmitParams
            {
                position = datum.InverseTransformPoint(at),
                startColor = colour, startSize = .45f, startLifetime = TipLife, applyShapeToPosition = false,
            }, 1);
        }
    }

    private static void FindTips(Aircraft a, Craft c)
    {
        Transform root = a.transform;
        float[] best = { .5f, .5f };
        foreach (AeroPart wing in a.GetComponentsInChildren<AeroPart>(true))
        {
            if (wing.WingArea <= 0f) continue;
            foreach (MeshFilter mf in wing.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = mf.sharedMesh;
                if (mesh == null || mf.GetComponentInParent<UnitPart>() != wing) continue;
                Transform mt = mf.transform;
                for (int i = 0; i < 2; i++)
                {
                    float side = i == 0 ? -1f : 1f;
                    if (!Outer(mesh, mt, root, side, out Vector3 tip, out float reach) || reach <= best[i]) continue;
                    best[i] = reach;
                    c.TipPart[i] = wing.transform;
                    c.TipLocal[i] = wing.transform.InverseTransformPoint(mt.TransformPoint(tip));
                }
            }
        }
    }

    private static bool Outer(Mesh mesh, Transform mt, Transform root, float side, out Vector3 tip, out float reach)
    {
        tip = Vector3.zero;
        reach = 0f;
        Vector3[] pts;
        if (mesh.isReadable) pts = mesh.vertices;
        else
        {
            Bounds b = mesh.bounds;
            pts = new Vector3[8];
            for (int k = 0; k < 8; k++)
                pts[k] = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
        }
        if (pts.Length == 0) return false;
        Matrix4x4 m = root.worldToLocalMatrix * mt.localToWorldMatrix;
        float max = float.MinValue;
        for (int k = 0; k < pts.Length; k++) max = Mathf.Max(max, m.MultiplyPoint3x4(pts[k]).x * side);
        float aft = float.MaxValue;
        for (int k = 0; k < pts.Length; k++)
        {
            Vector3 p = m.MultiplyPoint3x4(pts[k]);
            if (p.x * side < max - .25f || p.z >= aft) continue;
            aft = p.z;
            tip = pts[k];
        }
        reach = max;
        return true;
    }

    private static Craft Make(Aircraft a)
    {
        Material puff = SmokeFx.Puff;
        if (puff == null || Datum.origin == null) return null;
        float r = Mathf.Max(3f, a.maxRadius * .55f);

        var coneGo = new GameObject("BoscaliVapourCone") { hideFlags = HideFlags.DontSave };
        coneGo.transform.SetParent(a.transform, false);
        coneGo.transform.localRotation = Quaternion.LookRotation(Vector3.back);
        ParticleSystem cone = coneGo.AddComponent<ParticleSystem>();
        cone.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = cone.main;
        main.playOnAwake = false;
        main.loop = true;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.startLifetime = ConeLife;
        main.startSpeed = r * .9f / ConeLife;
        main.startSize = new ParticleSystem.MinMaxCurve(r * .7f, r * 1.1f);
        main.maxParticles = 1200;
        var shape = cone.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 66f;
        shape.radius = r * .45f;
        shape.radiusThickness = 0f;
        var emission = cone.emission;
        emission.rateOverTime = 0f;
        var fade = cone.colorOverLifetime;
        fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .25f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;
        Quiet(coneGo.GetComponent<ParticleSystemRenderer>(), puff, false);
        cone.Play();

        var craft = new Craft { Cone = cone, Tips = { [0] = Tip(puff), [1] = Tip(puff) } };
        FindTips(a, craft);
        return craft;
    }

    private static ParticleSystem Tip(Material puff)
    {
        var tipGo = new GameObject("BoscaliWingtipVapour") { hideFlags = HideFlags.DontSave };
        ParticleSystem tips = tipGo.AddComponent<ParticleSystem>();
        tips.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var tm = tips.main;
        tm.playOnAwake = false;
        tm.loop = true;
        tm.simulationSpace = ParticleSystemSimulationSpace.Custom;
        tm.customSimulationSpace = Datum.origin;
        tm.startSpeed = 0f;
        tm.maxParticles = 200;
        var te = tips.emission;
        te.rateOverTime = 0f;
        var ts = tips.shape;
        ts.enabled = false;
        var grow = tips.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(.3f, 1.8f), new Keyframe(1f, 4f)));
        var tf = tips.colorOverLifetime;
        tf.enabled = true;
        var tg = new Gradient();
        tg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.5f, .4f), new GradientAlphaKey(0f, 1f) });
        tf.color = tg;
        var trails = tips.trails;
        trails.enabled = true;
        trails.mode = ParticleSystemTrailMode.Ribbon;
        trails.ribbonCount = 1;
        trails.sizeAffectsWidth = true;
        trails.inheritParticleColor = true;
        trails.dieWithParticles = true;
        trails.worldSpace = false;
        Material trail = Contrails.Material();
        Quiet(tipGo.GetComponent<ParticleSystemRenderer>(), trail != null ? trail : puff, true);
        tips.Play();
        return tips;
    }

    private static bool Empty(ParticleSystem ps) => ps == null || ps.particleCount == 0;

    private static void Quiet(ParticleSystemRenderer r, Material m, bool ribbon)
    {
        if (ribbon) { r.renderMode = ParticleSystemRenderMode.None; r.trailMaterial = m; }
        else r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private static void Stop(ParticleSystem ps)
    {
        if (ps == null) return;
        var e = ps.emission;
        e.rateOverTime = 0f;
    }

    private static void Free(Craft c)
    {
        if (c.Cone != null) Object.Destroy(c.Cone.gameObject);
        foreach (ParticleSystem tip in c.Tips) if (tip != null) Object.Destroy(tip.gameObject);
    }

    internal void Reset()
    {
        foreach (Craft c in crafts.Values) Free(c);
        crafts.Clear();
        if (sheetRoot != null) Object.Destroy(sheetRoot);
        sheetRoot = null;
        sheetSystem = null;
    }
}
