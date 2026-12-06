using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects;

namespace BoscaliSummer.Features.Support.Visuals;

internal static class AreaFx
{
    internal const int MaxActive = 4;
    private static readonly List<AreaFxEffect> active = new List<AreaFxEffect>(MaxActive);
    private static readonly Stack<AreaFxEffect> free = new Stack<AreaFxEffect>(MaxActive);
    private static readonly Vector3[] pingScratch = new Vector3[AreaFxEffect.MaxPings];

    public static readonly Color ReconTint = new Color(0.25f, 0.85f, 1.3f);
    public static readonly Color OpticalTint = new Color(1.3f, 1.1f, 0.65f);
    public static readonly Color ElintGreen = new Color(0.3f, 1.4f, 0.45f);
    public static readonly Color ElintAmber = new Color(1.5f, 0.85f, 0.18f);
    public static readonly Color BlindTint = new Color(1.5f, 0.8f, 0.15f);
    public static readonly Color SamTint = new Color(1.5f, 0.3f, 0.3f);
    public static readonly Color TeamTint = new Color(0.45f, 1.4f, 0.55f);

    public static void Sweep(Vector3 centre, float radius, float seconds, Color tint, FactionHQ owner, bool pingEmittersOnly = false) =>
        Start(AreaFxKind.Sweep, centre, radius, seconds, tint, owner, pingEmittersOnly);

    public static void Pulse(Vector3 centre, float radius, FactionHQ owner) =>
        Start(AreaFxKind.Pulse, centre, radius, 3.8f, ElintGreen, owner, true);

    public static void Jam(Vector3 centre, float radius, float seconds, Color tint, FactionHQ owner) =>
        Start(AreaFxKind.Jam, centre, radius, seconds, tint, owner, true);

    public static Vector3 At(GlobalPosition target) =>
        Runtime.SupportTargeting.TryMapPoint(target, out Vector3 p) ? p : target.ToLocalPosition();

    private static void Start(AreaFxKind kind, Vector3 centre, float radius, float seconds, Color tint, FactionHQ owner, bool emitters)
    {
        if (GameManager.IsHeadless || radius < 50f || active.Count >= MaxActive) return;
        AreaFxEffect e = SupportParticles.Rent(active, free, "BoscaliSummer.AreaFx");
        e.transform.position = centre;
        int pings = CollectPings(owner, centre, radius, emitters, kind == AreaFxKind.Jam ? 8 : AreaFxEffect.MaxPings);
        e.Begin(kind, radius, Mathf.Clamp(seconds, 2f, 600f), tint, pingScratch, pings);
    }

    internal static void Release(AreaFxEffect e) => SupportParticles.Recycle(active, free, e);

    public static void Reset() => SupportParticles.DestroyPool(active, free);

    private static int CollectPings(FactionHQ owner, Vector3 centre, float radius, bool emitters, int cap)
    {
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) return 0;
        int n = 0;
        float sq = radius * radius;
        for (int i = 0; i < units.Count && n < cap; i++)
        {
            Unit u = units[i];
            if (u == null || u.disabled || u is Aircraft) continue;
            FactionHQ hq = u.NetworkHQ;
            if (hq == null || hq == owner) continue;
            if (emitters && !(u.radar is Radar r && r != null && r.activated)) continue;
            Vector3 d = u.transform.position - centre;
            if (d.x * d.x + d.z * d.z > sq) continue;
            pingScratch[n++] = d;
        }
        return n;
    }
}

internal enum AreaFxKind : byte { Sweep, Pulse, Jam }

internal sealed class AreaFxEffect : MonoBehaviour
{
    internal const int MaxPings = 16;
    private const int Arcs = 4, ArcPoints = 8;

    private readonly Vector3[] pings = new Vector3[MaxPings];
    private readonly bool[] pinged = new bool[MaxPings];
    private readonly float[] pingAt = new float[MaxPings];
    private readonly Vector3[] arcPoints = new Vector3[ArcPoints];
    private readonly LineRenderer[] arcs = new LineRenderer[Arcs];
    private readonly float[] arcUntil = new float[Arcs];
    private readonly Light[] lights = new Light[Arcs];
    private readonly float[] lightNext = new float[Arcs];
    private ParticleSystem glints, sparks;
    private AreaFxKind kind;
    private float seconds, born, nextBurst, camDist;
    private int pingCount, arcCursor;
    private Color tint;

    public void Begin(AreaFxKind k, float radius, float duration, Color color, Vector3[] offsets, int count)
    {
        kind = k; seconds = k == AreaFxKind.Jam ? duration : 3.5f; tint = color; born = Time.time; nextBurst = 0.2f; arcCursor = 0;
        Build();
        pingCount = Mathf.Min(count, MaxPings);
        for (int i = 0; i < pingCount; i++)
        {
            pings[i] = offsets[i]; pinged[i] = false;
            pingAt[i] = new Vector2(offsets[i].x, offsets[i].z).magnitude / radius * 1.8f;
        }
        glints.Clear(); sparks.Clear(); glints.Play(); sparks.Play();
        for (int i = 0; i < Arcs; i++) { arcs[i].enabled = false; lights[i].enabled = false; lightNext[i] = 0f; }
    }

    private void Build()
    {
        if (glints != null) return;
        glints = SupportParticles.Layer(transform, "Contact glint", true, 32, 1.1f, 22f, Color.white);
        sparks = SupportParticles.Layer(transform, "Arc sparks", true, 96, 0.7f, 2.2f, Color.white, 1.4f);
        for (int i = 0; i < Arcs; i++)
        {
            var go = new GameObject("Arc");
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = SupportParticles.Lightning;
            line.useWorldSpace = false; line.positionCount = ArcPoints;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.alignment = LineAlignment.View;
            line.enabled = false;
            arcs[i] = line;
            var l = new GameObject("Flicker").AddComponent<Light>();
            l.transform.SetParent(transform, false);
            l.type = LightType.Point; l.range = 45f; l.shadows = LightShadows.None;
            l.color = new Color(1f, 0.82f, 0.55f); l.enabled = false;
            lights[i] = l;
        }
    }

    private void Update()
    {
        float age = Time.time - born;
        if (age >= seconds) { AreaFx.Release(this); return; }
        var csm = SceneSingleton<CameraStateManager>.i;
        Camera cam = csm != null ? csm.mainCamera : Camera.main;
        camDist = cam != null ? Vector3.Distance(cam.transform.position, transform.position) : 1000f;
        for (int i = 0; i < pingCount; i++)
        {
            if (pinged[i] || age < pingAt[i]) continue;
            pinged[i] = true;
            if (kind == AreaFxKind.Jam) continue;
            Color c = kind == AreaFxKind.Pulse ? AreaFx.ElintAmber : tint;
            c.a = 0.55f;
            glints.Emit(new ParticleSystem.EmitParams { position = pings[i] + Vector3.up * 3f, startColor = c, startSize = Mathf.Clamp(camDist * 0.004f, 18f, 90f) }, 1);
        }
        if (kind != AreaFxKind.Jam || pingCount == 0) return;

        float thin = Mathf.Lerp(1f, 2.6f, age / seconds);
        for (int i = 0; i < Arcs; i++)
        {
            if (arcs[i].enabled && age > arcUntil[i]) arcs[i].enabled = false;
            if (i >= pingCount) continue;
            if (age >= lightNext[i])
            {
                lightNext[i] = age + Random.Range(0.05f, 0.4f) * thin;
                bool on = Random.value < 0.45f / thin;
                lights[i].enabled = on;
                if (on) { lights[i].transform.localPosition = pings[i] + Vector3.up * 6f; lights[i].intensity = Random.Range(1.5f, 4f); lights[i].range = 45f; }
            }
        }
        if (age < nextBurst) return;
        nextBurst = age + Random.Range(0.25f, 0.9f) * thin;
        Vector3 at = pings[Random.Range(0, pingCount)] + Vector3.up * Random.Range(2f, 6f);
        for (int s = 0; s < 7; s++)
            sparks.Emit(new ParticleSystem.EmitParams
            {
                position = at, velocity = Random.onUnitSphere * Random.Range(4f, 12f) + Vector3.up * 5f,
                startColor = new Color(3f, 1.8f, 0.7f, 1f), startSize = Mathf.Clamp(camDist * 0.0007f, 0.6f, 4f)
            }, 1);
        int a = arcCursor++ % Arcs;
        Vector3 end = at + Random.onUnitSphere * Random.Range(4f, 9f);
        float w = Mathf.Clamp(camDist * 0.0008f, 0.25f, 3f);
        for (int j = 0; j < ArcPoints; j++)
            arcPoints[j] = Vector3.Lerp(at, end, j / (float)(ArcPoints - 1)) + (j == 0 || j == ArcPoints - 1 ? Vector3.zero : Random.insideUnitSphere * 1.1f);
        arcs[a].SetPositions(arcPoints);
        arcs[a].startWidth = w; arcs[a].endWidth = w * 0.4f;
        arcs[a].startColor = new Color(2.2f, 2.6f, 3.2f, 1f); arcs[a].endColor = new Color(0.6f, 0.9f, 2f, 0f);
        arcs[a].enabled = true; arcUntil[a] = age + Random.Range(0.06f, 0.16f);
    }
}

internal static class StagedBlastFx
{
    private const int Max = 3;
    private static readonly List<StagedBlastEffect> active = new List<StagedBlastEffect>(Max);
    private static readonly Stack<StagedBlastEffect> free = new Stack<StagedBlastEffect>(Max);

    public static void Play(Vector3 point, float footprint)
    {
        if (GameManager.IsHeadless || active.Count >= Max) return;
        StagedBlastEffect e = SupportParticles.Rent(active, free, "BoscaliSummer.StagedBlast");
        e.transform.position = point;
        e.Begin(Mathf.Clamp(footprint, 6f, 40f));
    }

    internal static void DownAnchors(FactionHQ owner, GlobalPosition target, List<Unit> into)
    {
        Each(owner, target, (u, _) => into.Add(u), into, false);
    }

    internal static void PlayOnNewlyDown(FactionHQ owner, GlobalPosition target, List<Unit> before)
    {
        Unit best = null; float bestSq = float.MaxValue;
        Each(owner, target, (u, sq) => { if (sq < bestSq) { bestSq = sq; best = u; } }, before, true);
        if (best != null) Play(best.transform.position, 14f);
    }

    private static void Each(FactionHQ owner, GlobalPosition target, System.Action<Unit, float> visit, List<Unit> known, bool skipKnown)
    {
        List<Unit> units = UnitRegistry.allUnits;
        if (units == null) return;
        Vector3 c = target.ToLocalPosition();
        for (int i = 0; i < units.Count; i++)
        {
            Unit u = units[i];
            if (u == null || u is Aircraft || u.NetworkHQ == null || u.NetworkHQ == owner) continue;
            Vector3 d = u.transform.position - c;
            float sq = d.x * d.x + d.z * d.z;
            if (sq > 1100f * 1100f) continue;
            if (skipKnown && known.Contains(u)) continue;
            if (!Runtime.UplinkSpawner.Down(u, u.NetworkHQ)) continue;
            visit(u, sq);
        }
    }

    internal static void Release(StagedBlastEffect e) => SupportParticles.Recycle(active, free, e);

    public static void Reset() => SupportParticles.DestroyPool(active, free);
}

internal sealed class StagedBlastEffect : MonoBehaviour
{
    private static readonly float[] Delays = { 0f, 0.85f, 1.8f };
    private const float SmokeSeconds = 26f;
    private ParticleSystem flash, fire, smoke, debris, dust, flames;
    private Light light;
    private float born, footprint, lightBoost;
    private int next;
    private float nextSmoke;
    private readonly Vector3[] spots = new Vector3[3];

    public void Begin(float size)
    {
        footprint = size; born = Time.time; next = 0; nextSmoke = 0f; lightBoost = 0f;
        if (flash == null)
        {
            flash = SupportParticles.Layer(transform, "Charge flash", true, 12, 0.45f, 38f, new Color(4f, 2.6f, 1.3f));
            fire = SupportParticles.Layer(transform, "Charge fireball", true, 60, 1.5f, 16f, new Color(1.6f, 0.55f, 0.1f));
            debris = SupportParticles.Layer(transform, "Charge debris", true, 72, 2.2f, 1.6f, new Color(3f, 1.2f, 0.25f), 2.2f);
            smoke = SupportParticles.Layer(transform, "Charge smoke", false, 160, 14f, 17f, new Color(0.07f, 0.065f, 0.06f, 0.92f), -0.04f);
            dust = SupportParticles.Layer(transform, "Charge dust skirt", false, 96, 5f, 22f, new Color(0.5f, 0.42f, 0.33f, 0.55f));
            flames = SupportParticles.Layer(transform, "Wreck fire", true, 48, 1.3f, 9f, new Color(1.5f, 0.5f, 0.1f));
            var l = new GameObject("Charge light");
            l.transform.SetParent(transform, false);
            l.transform.localPosition = Vector3.up * 8f;
            light = l.AddComponent<Light>();
            light.type = LightType.Point; light.range = 160f; light.shadows = LightShadows.None;
            light.color = new Color(1f, 0.6f, 0.25f);
        }
        flash.Clear(); fire.Clear(); debris.Clear(); smoke.Clear(); dust.Clear(); flames.Clear();
        flash.Play(); fire.Play(); debris.Play(); smoke.Play(); dust.Play(); flames.Play();
        for (int i = 0; i < spots.Length; i++)
        {
            Vector2 c = Random.insideUnitCircle * footprint;
            spots[i] = new Vector3(c.x, 2f, c.y);
        }
        light.intensity = 0f;
    }

    private void Update()
    {
        float age = Time.time - born;
        if (age > SmokeSeconds + 12f) { StagedBlastFx.Release(this); return; }
        while (next < Delays.Length && age >= Delays[next]) Charge(spots[next++], next == Delays.Length);
        if (age < SmokeSeconds && age >= nextSmoke)
        {
            nextSmoke = age + 0.14f;
            float fade = 1f - age / SmokeSeconds;
            Vector3 s = spots[Random.Range(0, spots.Length)];
            if (age > 1f)
                flames.Emit(new ParticleSystem.EmitParams
                {
                    position = s + Random.insideUnitSphere * 2.5f + Vector3.up * 1.5f,
                    velocity = new Vector3(Random.Range(-1f, 1f), Random.Range(3f, 7f), Random.Range(-1f, 1f)) * (0.4f + fade * 0.6f),
                    startSize = Random.Range(5f, 10f) * (0.5f + fade * 0.5f)
                }, 1);
            smoke.Emit(new ParticleSystem.EmitParams
            {
                position = s + Vector3.up * 3f,
                velocity = new Vector3(Random.Range(-2f, 2f), Random.Range(9f, 15f) * (0.5f + fade * 0.5f), Random.Range(-2f, 2f)),
                rotation = Random.Range(0f, 360f)
            }, 1);
        }
        lightBoost = Mathf.Max(0f, lightBoost - Time.deltaTime * 5f);
        light.intensity = lightBoost * 14f;
    }

    private void Charge(Vector3 at, bool last)
    {
        float k = last ? 1.5f : 1f;
        flash.Emit(new ParticleSystem.EmitParams { position = at + Vector3.up * 4f }, 1);
        for (int i = 0; i < 10; i++)
            fire.Emit(new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * 3f + Vector3.up * 2f,
                velocity = (Random.insideUnitSphere * 9f + Vector3.up * 11f) * k,
                rotation = Random.Range(0f, 360f)
            }, 1);
        for (int i = 0; i < 14; i++)
            debris.Emit(new ParticleSystem.EmitParams
            {
                position = at + Vector3.up * 2f,
                velocity = (Random.insideUnitSphere * 18f + Vector3.up * 24f) * k
            }, 1);
        for (int i = 0; i < 6; i++)
            smoke.Emit(new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * 4f,
                velocity = Random.insideUnitSphere * 7f + Vector3.up * 8f,
                rotation = Random.Range(0f, 360f)
            }, 1);
        for (int i = 0; i < 24; i++)
        {
            float a = i * Mathf.PI * 2f / 24f;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            dust.Emit(new ParticleSystem.EmitParams { position = at + dir * 4f, velocity = k * Random.Range(16f, 26f) * dir + Vector3.up * 1.5f, rotation = Random.Range(0f, 360f) }, 1);
        }
        lightBoost = 1f;
    }
}

internal static class LaseFx
{
    private const int Max = 4;
    private static readonly List<LaseEffect> active = new List<LaseEffect>(Max);
    private static readonly Stack<LaseEffect> free = new Stack<LaseEffect>(Max);

    public static void Play(Unit target, FactionHQ owner, float seconds)
    {
        if (GameManager.IsHeadless || target == null || active.Count >= Max) return;
        SupportParticles.Rent(active, free, "BoscaliSummer.Lase").Begin(target, owner, Mathf.Clamp(seconds, 2f, 300f));
    }

    internal static void Release(LaseEffect e) => SupportParticles.Recycle(active, free, e);

    public static void Reset() => SupportParticles.DestroyPool(active, free);
}

[DefaultExecutionOrder(200)]
internal sealed class LaseEffect : MonoBehaviour
{
    private static readonly Color Laser = new Color(1.8f, 0.2f, 0.25f);
    private readonly Vector3[] beamPoints = new Vector3[2];
    private readonly Vector3[] ringPoints = new Vector3[24];
    private LineRenderer beam, ring;
    private ParticleSystem spark;
    private Unit target;
    private FactionHQ owner;
    private float born, seconds, nextCheck, nextSpark, bearing;

    public void Begin(Unit unit, FactionHQ faction, float duration)
    {
        target = unit; owner = faction; seconds = duration; born = Time.time; nextCheck = 0.5f; nextSpark = 0f;
        bearing = (unit.persistentID.Id % 360u) * Mathf.Deg2Rad;
        if (beam == null)
        {
            beam = Make("Beam", 2, false);
            ring = Make("Spot ring", ringPoints.Length, true);
            spark = SupportParticles.Layer(transform, "Spot sparkle", true, 24, 0.35f, 5f, Laser);
        }
        spark.Clear(); spark.Play();
        Place();
    }

    private LineRenderer Make(string name, int points, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = SupportParticles.Lightning;
        line.useWorldSpace = true; line.positionCount = points; line.loop = loop;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.alignment = LineAlignment.View;
        return line;
    }

    private void LateUpdate()
    {
        float age = Time.time - born;
        if (target == null || target.disabled || age >= seconds) { LaseFx.Release(this); return; }
        if (age >= nextCheck)
        {
            nextCheck = age + 0.5f;
            if (owner != null && !owner.IsTargetLased(target)) { LaseFx.Release(this); return; }
        }
        Place();
        var csm = SceneSingleton<CameraStateManager>.i;
        Camera cam = csm != null ? csm.mainCamera : Camera.main;
        Vector3 spot = target.transform.position;
        float range = cam != null ? Vector3.Distance(cam.transform.position, spot) : 500f;
        float w = Mathf.Clamp(range * 0.0012f, 0.35f, 8f);
        float flicker = 0.7f + 0.3f * Mathf.Sin(age * 38f) * (Random.value > 0.85f ? 0.5f : 1f);
        float fade = Mathf.Clamp01(age / 0.3f) * Mathf.Clamp01((seconds - age) / 0.6f);
        Color c = Laser; c.a = 0.55f * flicker * fade;
        beam.startColor = c; beam.endColor = c; beam.startWidth = w * 0.6f; beam.endWidth = w;
        Color rc = Laser; rc.a = 0.8f * fade * (0.6f + 0.4f * Mathf.Sin(age * 9f));
        ring.startColor = rc; ring.endColor = rc; ring.startWidth = w * 1.6f; ring.endWidth = w * 1.6f;
        if (age >= nextSpark)
        {
            nextSpark = age + 0.06f;
            spark.Emit(new ParticleSystem.EmitParams
            {
                position = transform.InverseTransformPoint(spot + Vector3.up * 1.5f + Random.insideUnitSphere * 1.2f),
                velocity = Random.insideUnitSphere * 3f,
                startSize = Mathf.Clamp(range * 0.006f, 3f, 24f)
            }, 1);
        }
    }

    private void Place()
    {
        Vector3 spot = target.transform.position + Vector3.up * 1.5f;
        Vector3 source = spot + new Vector3(Mathf.Cos(bearing), 0f, Mathf.Sin(bearing)) * 900f;
        source.y = spot.y + 25f;
        beamPoints[0] = source; beamPoints[1] = spot;
        beam.SetPositions(beamPoints);
        float r = 7f + Mathf.Sin((Time.time - born) * 9f) * 1.5f;
        for (int i = 0; i < ringPoints.Length; i++)
        {
            float a = i * Mathf.PI * 2f / ringPoints.Length;
            ringPoints[i] = spot + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
        }
        ring.SetPositions(ringPoints);
    }
}

internal static class FlareFx
{
    private static readonly List<FlareTrailFx> active = new List<FlareTrailFx>(2);
    internal static readonly Stack<FlareTrailFx> Free = new Stack<FlareTrailFx>(2);

    public static FlareTrailFx Begin(Vector3 point)
    {
        if (GameManager.IsHeadless || active.Count >= 2) return null;
        FlareTrailFx fx = SupportParticles.Rent(active, Free, "BoscaliSummer.FlareFx");
        fx.Launch(point);
        return fx;
    }

    internal static void Release(FlareTrailFx fx) => SupportParticles.Recycle(active, Free, fx);

    public static void Reset() => SupportParticles.DestroyPool(active, Free);
}

[DefaultExecutionOrder(200)]
internal sealed class FlareTrailFx : MonoBehaviour
{
    private const int MaxFlares = 96, TrailCap = 3200;
    private readonly Transform[] flares = new Transform[MaxFlares];
    private readonly float[] until = new float[MaxFlares];
    private readonly Vector3[] last = new Vector3[MaxFlares];
    private readonly float[] nextTrail = new float[MaxFlares];
    private int count;
    private ParticleSystem pop, heads, sparks, trail, popSmoke;
    private Light glow;
    private float finishedAt = -1f;

    public void Launch(Vector3 at)
    {
        BoscaliSummer.Core.Effects.Fx.ParticleFx.Spawn("fx-flare-burst", at, Quaternion.identity);
        if (heads == null)
        {
            pop = CineFx.Layer(transform, "Mortar pop", CineFx.Glow, 16);
            CineFx.Tint(pop, CineFx.Fade(0.03f, 0.25f));
            popSmoke = CineFx.Layer(transform, "Mortar smoke", CineFx.Smoke, 60, ParticleSystemRenderMode.Billboard, true);
            CineFx.Drag(popSmoke, 0.03f); CineFx.Grow(popSmoke, 0.5f, 2.6f); CineFx.Spin(popSmoke, 20f);
            CineFx.Tint(popSmoke, CineFx.Ramp(new Color(1f, 0.9f, 0.7f, 0f), 0f, new Color(0.95f, 0.95f, 0.95f, 0.7f), 0.08f, new Color(0.9f, 0.9f, 0.92f, 0.45f), 0.6f, new Color(0.9f, 0.9f, 0.92f, 0f), 1f));
            heads = CineFx.Layer(transform, "Flare heads", CineFx.Glow, 220);
            CineFx.Tint(heads, CineFx.Fade(0.15f, 0.6f));
            sparks = CineFx.Layer(transform, "Sputter", CineFx.Glow, 320, ParticleSystemRenderMode.Stretch, false, 1.5f, 0.04f);
            var gs = sparks.main; gs.gravityModifier = 0.8f;
            CineFx.Tint(sparks, CineFx.Ramp(new Color(1f, 1f, 0.95f, 1f), 0f, new Color(1f, 0.85f, 0.5f, 1f), 0.3f, new Color(1f, 0.5f, 0.15f, 0.6f), 0.7f, new Color(0.4f, 0.1f, 0.05f, 0f), 1f));
            trail = CineFx.Layer(transform, "Flare smoke", CineFx.Smoke, TrailCap, ParticleSystemRenderMode.Billboard, true);
            CineFx.Grow(trail, 0.4f, 3.4f, 0.6f); CineFx.Spin(trail, 18f); CineFx.Turbulence(trail, 1.8f, 0.12f);
            CineFx.Tint(trail, CineFx.Ramp(new Color(1f, 0.85f, 0.6f, 0f), 0f, new Color(0.96f, 0.96f, 0.96f, 0.62f), 0.04f, new Color(0.9f, 0.91f, 0.93f, 0.4f), 0.55f, new Color(0.88f, 0.9f, 0.93f, 0f), 1f));
            var g = new GameObject("Cluster glow"); g.transform.SetParent(transform, false);
            glow = g.AddComponent<Light>();
            glow.type = LightType.Point; glow.color = new Color(1f, 0.9f, 0.7f); glow.range = 800f; glow.shadows = LightShadows.None;
        }
        foreach (var ps in new[] { pop, popSmoke, heads, sparks, trail }) { ps.Clear(); ps.Play(); }
        count = 0; finishedAt = -1f; glow.enabled = false;
        CineFx.Drift(trail, CineFx.Wind() * 0.5f); CineFx.Drift(popSmoke, CineFx.Wind() * 0.3f);

        float day = Mathf.Lerp(0.55f, 1f, CineFx.Day01());
        pop.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(at), startSize = 140f, startLifetime = 0.35f, startColor = new Color(1f, 0.95f, 0.8f, 1f) }, 1);
        for (int i = 0; i < 8; i++)
            popSmoke.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(at), velocity = Random.onUnitSphere * Random.Range(10f, 30f), startSize = Random.Range(14f, 26f), startLifetime = Random.Range(5f, 9f), rotation = Random.Range(0f, 360f), startColor = new Color(day, day, day, 1f) }, 1);
        for (int i = 0; i < 40; i++)
            sparks.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(at), velocity = Random.onUnitSphere * Random.Range(20f, 90f), startSize = Random.Range(0.6f, 1.6f), startLifetime = Random.Range(0.6f, 1.6f) }, 1);
    }

    public void Track(Transform flare, float burnSeconds)
    {
        if (flare == null || count >= MaxFlares) return;
        flares[count] = flare; until[count] = Time.time + burnSeconds; last[count] = flare.position; nextTrail[count] = 0f;
        count++;
    }

    public void Finish() { if (finishedAt < 0f) finishedAt = Time.time; }

    private void LateUpdate()
    {
        float now = Time.time, shade = Mathf.Lerp(0.55f, 1f, CineFx.Day01());
        Vector3 centroid = Vector3.zero;
        int live = 0;
        for (int i = count - 1; i >= 0; i--)
        {
            Transform t = flares[i];
            if (t == null || now > until[i])
            {
                count--; flares[i] = flares[count]; until[i] = until[count]; last[i] = last[count]; nextTrail[i] = nextTrail[count]; flares[count] = null;
                continue;
            }
            Vector3 p = t.position;
            centroid += p; live++;
            if (Random.value > 0.12f)
                heads.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(p), startSize = Random.Range(5f, 10f), startLifetime = 0.05f, startColor = new Color(1f, Random.Range(0.85f, 1f), Random.Range(0.6f, 0.9f), 1f) }, 1);
            if (Random.value < 0.45f)
                sparks.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(p), velocity = Random.onUnitSphere * Random.Range(4f, 13f), startSize = Random.Range(0.3f, 0.8f), startLifetime = Random.Range(0.25f, 0.6f) }, 1);
            if (now >= nextTrail[i] && trail.particleCount < TrailCap - 8)
            {
                nextTrail[i] = now + 0.11f;
                Vector3 a = last[i];
                for (int k = 0; k < 2; k++)
                    trail.Emit(new ParticleSystem.EmitParams
                    {
                        position = CineFx.ToSim(Vector3.Lerp(a, p, (k + 1) * 0.5f)), velocity = Random.insideUnitSphere * 1.2f,
                        startSize = Random.Range(2.4f, 4f), startLifetime = Random.Range(9f, 13f), rotation = Random.Range(0f, 360f),
                        startColor = new Color(shade, shade, shade, 1f)
                    }, 1);
                last[i] = p;
            }
        }
        if (live > 0)
        {
            glow.enabled = true;
            glow.transform.position = centroid / live;
            glow.intensity = Mathf.Min(34f, live * 0.9f) * Random.Range(0.85f, 1f);
        }
        else glow.enabled = false;
        if (finishedAt >= 0f && live == 0 && now - finishedAt > 14f) FlareFx.Release(this);
    }
}
