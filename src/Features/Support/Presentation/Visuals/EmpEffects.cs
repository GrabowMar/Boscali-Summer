using System.Collections.Generic;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Support.Runtime;
using BoscaliSummer.Core.Math;
using NuclearOption.Networking;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Support.Visuals;

[DefaultExecutionOrder(100)]
internal sealed class EmpVisualEffect : MonoBehaviour
{
    private const int MaxVictims = 24, FlickerLights = 6, Folds = 4, RaysPerFold = 7, Rays = Folds * RaysPerFold;
    private const float Shell = 25000f, Life = SupportEffectPolicy.EmpDuration + 15f;

    private static readonly Vector3 FieldUp = new Vector3(0f, 0.866f, -0.5f);
    private static readonly Color Green = new Color(0.3f, 1f, 0.5f), Crimson = new Color(1f, 0.12f, 0.2f);
    private static readonly List<EmpVisualEffect> active = new List<EmpVisualEffect>(2);
    private static readonly Stack<EmpVisualEffect> free = new Stack<EmpVisualEffect>(2);
    private static AudioClip crack, hum;
    private static Material skyMaterial, skyOverMaterial;

    private ParticleSystem arcs, sparks, wisps;
    private Light flash;
    private readonly Light[] flickers = new Light[FlickerLights];
    private readonly float[] flickerUntil = new float[FlickerLights];
    private AudioSource crackSource, humSource;
    private readonly GlobalPosition[] victims = new GlobalPosition[MaxVictims];
    private readonly float[] victimAt = new float[MaxVictims];
    private int victimCount, flickerCursor;
    private GlobalPosition burst;
    private float born, radius, fireball;
    private readonly GlobalPosition[] rayFoot = new GlobalPosition[Rays];
    private readonly Vector4[] rayShape = new Vector4[Rays];
    private readonly float[] rayPhase = new float[Rays];

    private GameObject skyObject;
    private Mesh sky;
    private readonly List<Vector3> verts = new List<Vector3>(256);
    private readonly List<Color> colours = new List<Color>(256);
    private readonly List<Vector2> uvs = new List<Vector2>(256);
    private readonly List<int> tris = new List<int>(512), trisOver = new List<int>(24);
    private Vector3 camPos, camRight, camUp;

    public static void Trigger(Vector3 point, float radiusMeters)
    {
        if (GameManager.IsHeadless || active.Count >= 2) return;
        SupportParticles.Rent(active, free, "BoscaliSummer.EMP").Begin(point, Mathf.Clamp(radiusMeters, 1000f, SupportEffectPolicy.MaxEmpRadius));
    }

    public static void Reset()
    {
        SupportParticles.DestroyPool(active, free);
        if (skyMaterial != null) Destroy(skyMaterial);
        if (skyOverMaterial != null && skyOverMaterial != skyMaterial) Destroy(skyOverMaterial);
        skyMaterial = skyOverMaterial = null;
    }

    private void Build()
    {
        if (sparks != null) return;
        arcs = CineFx.Layer(transform, "Arc flash", CineFx.Glow, 48);
        CineFx.Tint(arcs, CineFx.Fade(0.02f, 0.25f));
        sparks = CineFx.Layer(transform, "Dying electronics", CineFx.Glow, 160, ParticleSystemRenderMode.Stretch, false, 2f, 0.05f);
        var gs = sparks.main; gs.gravityModifier = 1.2f;
        CineFx.Tint(sparks, CineFx.Ramp(new Color(0.85f, 0.95f, 1f, 1f), 0f, new Color(1f, 0.8f, 0.45f, 1f), 0.25f, new Color(1f, 0.45f, 0.15f, 0.6f), 0.7f, new Color(0.3f, 0.1f, 0.05f, 0f), 1f));
        wisps = CineFx.Layer(transform, "Burnt-out wisp", CineFx.Smoke, 40, ParticleSystemRenderMode.Billboard, true);
        CineFx.Grow(wisps, 0.4f, 1.8f); CineFx.Spin(wisps, 20f); CineFx.Turbulence(wisps, 2f, 0.1f);
        CineFx.Tint(wisps, CineFx.Ramp(new Color(1f, 1f, 1f, 0f), 0f, new Color(0.3f, 0.3f, 0.3f, 0.35f), 0.12f, new Color(0.28f, 0.28f, 0.28f, 0.22f), 0.6f, new Color(0.3f, 0.3f, 0.3f, 0f), 1f));

        var fl = new GameObject("Flash light"); fl.transform.SetParent(transform, false);
        flash = fl.AddComponent<Light>();
        flash.type = LightType.Directional; flash.shadows = LightShadows.None; flash.enabled = false;
        for (int i = 0; i < FlickerLights; i++)
        {
            var go = new GameObject("Dying light"); go.transform.SetParent(transform, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point; l.range = 55f; l.color = new Color(0.75f, 0.88f, 1f); l.shadows = LightShadows.None; l.enabled = false;
            flickers[i] = l;
        }

        if (crack == null) crack = SfxClips.Get("emp-crack");
        if (hum == null) hum = SfxClips.Get("emp-grid-die");
        crackSource = Voice(crack);
        humSource = Voice(hum);
        skyObject = new GameObject("BoscaliSummer.EMP sky");
        sky = new Mesh { name = "EmpSky" };
        sky.MarkDynamic();
        skyObject.AddComponent<MeshFilter>().sharedMesh = sky;
        var r = skyObject.AddComponent<MeshRenderer>();
        SkyMaterials();
        r.sharedMaterials = new[] { skyOverMaterial, skyMaterial };
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    private AudioSource Voice(AudioClip clip)
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.clip = clip; s.spatialBlend = 0f; s.playOnAwake = false;
        return s;
    }

    private static void SkyMaterials()
    {
        if (skyMaterial != null) return;
        Texture glow = CineFx.Glow.GetTexture(ShaderIds.BaseMap);
        Shader baseShader = Shader.Find("Boscali/SkyGlow");
        Shader overShader = Shader.Find("Boscali/SkyGlowOver");
        if (baseShader == null || overShader == null)
        {
            foreach (Shader s in Resources.FindObjectsOfTypeAll<Shader>())
            {
                if (s == null) continue;
                if (baseShader == null && s.name == "Boscali/SkyGlow") baseShader = s;
                else if (overShader == null && s.name == "Boscali/SkyGlowOver") overShader = s;
                if (baseShader != null && overShader != null) break;
            }
        }
        skyMaterial = Sky(baseShader, glow, "BoscaliEmpSky");
        skyOverMaterial = overShader != null ? Sky(overShader, glow, "BoscaliEmpSkyOver") : skyMaterial;
    }

    private static Material Sky(Shader shader, Texture glow, string name)
    {
        Material m;
        if (shader != null)
        {
            m = new Material(shader) { name = name };
            m.SetTexture(ShaderIds.MainTex, glow);
            m.SetFloat("_Intensity", 1f);
        }
        else m = new Material(CineFx.Glow) { name = name };
        m.renderQueue = 2996;
        return m;
    }

    private void Begin(Vector3 point, float range)
    {
        Build();
        radius = range; born = Time.time; flickerCursor = 0;
        burst = point.ToGlobalPosition();

        fireball = Mathf.Clamp(2600f * Mathf.Pow(range / 12000f, 0.33f), 1800f, 5200f);
        Vector3 ground = point;
        if (Physics.Raycast(point, Vector3.down, out RaycastHit hit, 60000f, PhysicsLayers.StaticsMask)) ground = hit.point; else ground.y = Datum.LocalSeaY;
        arcs.Clear(); arcs.Play();
        sparks.Clear(); sparks.Play();
        wisps.Clear(); wisps.Play();
        for (int i = 0; i < FlickerLights; i++) { flickers[i].enabled = false; flickerUntil[i] = 0f; }
        transform.localPosition = Vector3.zero;
        flash.enabled = true;
        skyObject.SetActive(true);

        GlobalPosition groundGlobal = ground.ToGlobalPosition();
        for (int f = 0; f < Folds; f++)
        {
            float z = -range * (0.1f + 0.28f * f) + Random.Range(-0.08f, 0.08f) * range;
            float wiggle = Random.Range(0f, 6.283f);
            for (int j = 0; j < RaysPerFold; j++)
            {
                int i = f * RaysPerFold + j;
                float u = (j + Random.Range(-0.3f, 0.3f)) / (RaysPerFold - 1) * 2f - 1f;
                float x = u * range * Mathf.Lerp(0.9f, 1.4f, f / (Folds - 1f));
                float foot = Random.Range(50000f, 62000f), top = Random.Range(95000f, 130000f);
                rayFoot[i] = groundGlobal + new Vector3(x, foot - groundGlobal.y, z + Mathf.Sin(u * 2.4f + wiggle) * range * 0.12f);
                rayShape[i] = new Vector4((top - foot) / FieldUp.y, Random.Range(1200f, 3200f), Random.Range(2.5f, 9f) + f * 0.8f, Random.Range(0.5f, 1.8f));
                rayPhase[i] = Random.Range(0f, 6.283f);
            }
        }

        victimCount = 0;
        List<Unit> units = UnitRegistry.allUnits;
        if (units != null)
        {
            float sq = radius * radius;
            for (int i = 0; i < units.Count && victimCount < MaxVictims; i++)
            {
                Unit u = units[i];
                if (u == null || u.disabled || u is Aircraft || u is Missile) continue;
                Vector3 d = u.transform.position - ground;
                if (d.x * d.x + d.z * d.z > sq) continue;
                float field = SupportEffectPolicy.EmpField(d.x, d.z, radius);
                float at = Random.value < 0.35f + 0.6f * field ? Random.Range(0f, 0.12f) : Random.value < 0.5f ? Random.Range(1.2f, 7f) : -1f;
                if (at < 0f) continue;
                victims[victimCount] = u.transform.position.ToGlobalPosition();
                victimAt[victimCount++] = at;
            }
        }

        Camera cam = WorldEffectCamera.Main;
        float heard = 0f;
        if (cam != null)
        {
            Vector3 off = cam.transform.position - ground;
            float across = new Vector2(off.x, off.z).magnitude;
            heard = Mathf.Max(SupportEffectPolicy.EmpField(off.x, off.z, radius), 0.2f * Mathf.Clamp01(1f - (across - radius) / (radius * 0.6f)));
        }
        if (heard > 0.02f)
        {
            crackSource.volume = 0.9f * heard; CineFx.Play(crackSource);
            humSource.volume = 0.6f * heard; CineFx.Play(humSource, 0.15f);
        }
    }

    private void LateUpdate()
    {
        float age = Time.time - born;
        if (age >= Life)
        {
            flash.enabled = false;
            if (skyObject != null) skyObject.SetActive(false);
            SupportParticles.Recycle(active, free, this);
            return;
        }
        for (int i = 0; i < victimCount; i++)
        {
            if (victimAt[i] < 0f || age < victimAt[i]) continue;
            victimAt[i] = -1f;
            Kill(victims[i].ToLocalPosition(), age);
        }
        for (int i = 0; i < FlickerLights; i++)
        {
            if (!flickers[i].enabled) continue;
            if (age > flickerUntil[i]) flickers[i].enabled = false;
            else flickers[i].intensity = Random.value > 0.35f ? Random.Range(2f, 6f) : 0f;
        }
        Camera cam = WorldEffectCamera.Main;
        if (cam == null) return;
        Vector3 b = burst.ToLocalPosition();
        float fade = 1f - Scalar.SmoothStep(Life - 12f, Life, age);

        float white = 5f * Mathf.Exp(-age / 0.09f) + 0.6f * Mathf.Exp(-age / 0.8f), red = 0.12f * Scalar.SmoothStep(0.5f, 6f, age) * fade * (1f - Daylight());
        flash.transform.rotation = Quaternion.LookRotation(cam.transform.position - b);
        flash.intensity = white + red;
        flash.color = Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.85f, 0.9f, 1f), white / Mathf.Max(1e-4f, white + red));
        DrawSky(cam, b, age, fade);
    }

    private void DrawSky(Camera cam, Vector3 b, float age, float fade)
    {
        camPos = cam.transform.position; camRight = cam.transform.right; camUp = cam.transform.up;
        verts.Clear(); colours.Clear(); uvs.Clear(); tris.Clear(); trisOver.Clear();
        float dist = Mathf.Max(1000f, Vector3.Distance(camPos, b));

        float day = Daylight(), airlight = Mathf.Lerp(1f, 0.2f, day);

        Glow(b, dist * 0.07f, Color.white * (40f * Mathf.Exp(-age / 0.12f)));
        Glow(b, dist * 0.4f, new Color(0.75f, 0.85f, 1f) * (5f * Mathf.Exp(-age / 0.35f)));
        Glow(b, dist * 2.5f, new Color(0.6f, 0.72f, 1f) * (1.2f * Mathf.Exp(-age / 0.25f)));

        float grow = 1f - Mathf.Exp(-age / 0.45f);
        float r = fireball * (0.15f + 0.85f * Mathf.Sqrt(grow)) * (1f + age * 0.012f);
        Vector3 c = b + Vector3.up * (1800f * (1f - Mathf.Exp(-age / 14f)));
        Color heat = Heat(age) * fade;
        float stretch = Scalar.SmoothStep(1f, 10f, age);
        Color core = heat * 0.55f;
        core.a = 0.92f * Scalar.SmoothStep(0.1f, 0.6f, age) * fade;
        Glow(c, r * 2.4f, core, true);
        Glow(c, r * 4f, heat * Mathf.Lerp(0.5f, 0.18f, day));
        Glow(c + FieldUp * (r * (0.9f + 1.6f * stretch)), r * (2.6f + 1.4f * stretch), heat * 0.45f);
        Glow(c - FieldUp * (r * (0.9f + 1.6f * stretch)), r * (2.6f + 1.4f * stretch), heat * 0.45f);

        float green = Scalar.SmoothStep(0.2f, 1.2f, age) * Mathf.Exp(-Mathf.Max(0f, age - 1.2f) / 2.5f);
        Glow(b + Vector3.up * 12000f, radius * 2.2f, Green * (0.55f * green * airlight));
        float glow = Scalar.SmoothStep(1.5f, 9f, age) * fade * airlight;
        Glow(b + Vector3.up * 30000f, radius * 3.2f, Crimson * (0.35f * glow));
        Glow(b + Vector3.up * 55000f, radius * 5f, new Color(0.9f, 0.08f, 0.22f) * (0.22f * glow));

        for (int i = 0; i < Rays; i++)
        {
            Vector4 s = rayShape[i];
            float on = Scalar.SmoothStep(s.z, s.z + 3f, age) * fade;
            if (on <= 0.001f) continue;
            float shimmer = 0.55f + 0.45f * Mathf.Sin(age * s.w + rayPhase[i]) * Mathf.Sin(age * s.w * 0.37f + rayPhase[i] * 1.7f);
            Vector3 foot = rayFoot[i].ToLocalPosition();
            float k = on * shimmer * airlight;
            Ray(foot, foot + FieldUp * s.x, s.y, Green * (0.38f * k), Color.Lerp(Green, Crimson, 0.85f) * (0.32f * k), Color.clear);
        }

        sky.Clear();
        sky.SetVertices(verts);
        sky.SetColors(colours);
        sky.SetUVs(0, uvs);
        sky.subMeshCount = 2;
        sky.SetTriangles(trisOver, 0, false);
        sky.SetTriangles(tris, 1, false);
        sky.bounds = new Bounds(camPos, Vector3.one * (Shell * 4f));
    }

    private static Color Heat(float age)
    {
        Color white = new Color(1f, 0.96f, 0.9f), yellow = new Color(1f, 0.82f, 0.45f), orange = new Color(1f, 0.45f, 0.12f),
            red = new Color(0.85f, 0.12f, 0.05f), ember = new Color(0.4f, 0.03f, 0.05f);
        Color tint = age < 1.5f ? Color.Lerp(white, yellow, age / 1.5f)
            : age < 5f ? Color.Lerp(yellow, orange, (age - 1.5f) / 3.5f)
            : age < 14f ? Color.Lerp(orange, red, (age - 5f) / 9f)
            : Color.Lerp(red, ember, (age - 14f) / 16f);
        return tint * (14f * Mathf.Exp(-age / 0.3f) + 3.5f * Mathf.Exp(-age / 3f) + 0.9f * Mathf.Exp(-age / 14f));
    }

    private Vector3 OnShell(Vector3 world, out float k)
    {
        Vector3 d = world - camPos;
        float dist = d.magnitude;
        k = dist > Shell ? Shell / dist : 1f;
        return camPos + d * k;
    }

    private void Glow(Vector3 world, float size, Color c, bool over = false)
    {
        if (c.r + c.g + c.b <= 0.003f || size <= 0f || (over && c.a <= 0.001f)) return;
        Vector3 p = OnShell(world, out float k);
        float h = size * k * 0.5f;
        Vector3 x = camRight * h, y = camUp * h;
        int i = verts.Count;
        verts.Add(p - x - y); verts.Add(p + x - y); verts.Add(p + x + y); verts.Add(p - x + y);
        uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(1f, 1f)); uvs.Add(new Vector2(0f, 1f));
        if (!over) c.a = 1f;
        for (int n = 0; n < 4; n++) colours.Add(c);
        List<int> into = over ? trisOver : tris;
        into.Add(i); into.Add(i + 1); into.Add(i + 2); into.Add(i); into.Add(i + 2); into.Add(i + 3);
    }

    private static readonly float[] RayRows = { 0f, 0.12f, 0.5f, 1f };

    private void Ray(Vector3 a, Vector3 b, float width, Color ca, Color cm, Color cb)
    {
        Vector3 pa = OnShell(a, out float ka), pb = OnShell(b, out float kb);
        Vector3 side = Vector3.Cross(pb - pa, (pa + pb) * 0.5f - camPos).normalized;
        if (side.sqrMagnitude < 0.5f) return;
        int i = verts.Count;
        for (int n = 0; n < RayRows.Length; n++)
        {
            float f = RayRows[n];
            Vector3 p = Vector3.Lerp(pa, pb, f);
            float w = width * Mathf.Lerp(ka, kb, f) * 0.5f;
            Color c = n == 0 ? Color.clear : n == 1 ? ca : n == 2 ? cm : cb;
            c.a = 1f;
            verts.Add(p - side * w); verts.Add(p + side * w);
            uvs.Add(new Vector2(0f, 0.5f)); uvs.Add(new Vector2(1f, 0.5f));
            colours.Add(c); colours.Add(c);
        }
        for (int s = 0; s < RayRows.Length - 1; s++)
        {
            int o = i + s * 2;
            tris.Add(o); tris.Add(o + 1); tris.Add(o + 3); tris.Add(o); tris.Add(o + 3); tris.Add(o + 2);
        }
    }

    private void Kill(Vector3 at, float age)
    {
        Vector3 p = at + Vector3.up * 3f;
        arcs.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(p), startSize = Random.Range(6f, 12f), startLifetime = Random.Range(0.12f, 0.25f), startColor = new Color(0.7f, 0.85f, 1f, 1f) }, 1);
        for (int i = 0; i < 8; i++)
            sparks.Emit(new ParticleSystem.EmitParams
            {
                position = CineFx.ToSim(p), velocity = Random.onUnitSphere * Random.Range(3f, 12f) + Vector3.up * Random.Range(3f, 8f),
                startSize = Random.Range(0.25f, 0.7f), startLifetime = Random.Range(0.4f, 1.1f)
            }, 1);
        wisps.Emit(new ParticleSystem.EmitParams { position = CineFx.ToSim(p), velocity = Vector3.up * 1.5f + CineFx.Wind() * 0.3f, startSize = 2.5f, startLifetime = Random.Range(3f, 5f), rotation = Random.Range(0f, 360f) }, 1);
        int idx = flickerCursor++ % FlickerLights;
        Light l = flickers[idx];
        l.transform.position = p + Vector3.up * 2f;
        l.enabled = true; flickerUntil[idx] = age + Random.Range(0.3f, 0.8f);
    }

    private static float Daylight()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return Scalar.SmoothStep(-0.05f, 0.15f, level != null && level.sun != null ? -level.sun.transform.forward.y : 1f);
    }

    private void OnDestroy()
    {
        active.Remove(this);
        if (skyObject != null) Destroy(skyObject);
        if (sky != null) Destroy(sky);
    }
}

internal sealed class CockpitEmpDisruption : MonoBehaviour
{
    private const string VoiceId = "cockpit-emp";
    private const float E1Window = 0.3f;
    private const float E2Window = 2.6f;
    private static AudioClip staticAudioClip;

    public static void TriggerForPlayer(Aircraft aircraft, float severity)
    {
        if (aircraft == null || GameManager.IsHeadless) return;

        if (!GameManager.GetLocalPlayer<Player>(out Player local) || local == null || local.Aircraft != aircraft) return;

        if (!aircraft.gameObject.TryGetComponent<CockpitEmpDisruption>(out var disruption)) disruption = aircraft.gameObject.AddComponent<CockpitEmpDisruption>();
        disruption.Disrupt(severity);
    }

    public static void CheckLocalDisruption(Vector3 burstPoint, float radius, FactionHQ owner = null)
    {
        if (GameManager.IsHeadless) return;
        if (GameManager.GetLocalPlayer<Player>(out Player localPlayer) && localPlayer != null && localPlayer.Aircraft != null)
        {
            if (owner != null && localPlayer.HQ == owner) return;
            Vector3 delta = localPlayer.Aircraft.transform.position - burstPoint;
            float dist = new Vector2(delta.x, delta.z).magnitude;
            if (dist <= radius && localPlayer.Aircraft.transform.position.y <= Datum.LocalSeaY + 25000f)
                TriggerForPlayer(localPlayer.Aircraft, Mathf.Lerp(0.5f, 1.5f, Runtime.SupportEffectPolicy.EmpField(delta.x, delta.z, radius)));
        }
    }

    private float endTime;
    private float disruptionDuration;
    private float currentSeverity;
    private AudioSource staticSource;
    private bool loopActive;
    private Light cockpitSparkLight;
    private VirtualMFD virtualMfd;
    private Coroutine disruptionRoutine;

    private void Disrupt(float severity)
    {
        if (disruptionRoutine != null) return;
        currentSeverity = severity;
        disruptionDuration = Mathf.Clamp(severity * 5.5f, 4f, 10f);
        endTime = Time.time + disruptionDuration;
        BoscaliSummer.Core.Game.VisorEvents.EmpUntil = endTime;
        virtualMfd = GetComponentInChildren<VirtualMFD>();

        EnsureAudio();

        if (cockpitSparkLight == null)
        {
            var sparkObj = new GameObject("CockpitSparkLight");
            sparkObj.transform.SetParent(transform, false);
            sparkObj.transform.localPosition = new Vector3(0f, 0.45f, 0.7f);
            cockpitSparkLight = sparkObj.AddComponent<Light>();
            cockpitSparkLight.type = LightType.Point;
            cockpitSparkLight.color = new Color(0.6f, 0.85f, 1.0f);
            cockpitSparkLight.range = 3.5f;
            cockpitSparkLight.intensity = 0f;
            cockpitSparkLight.shadows = LightShadows.None;
        }

        if (staticSource == null)
        {
            staticSource = gameObject.AddComponent<AudioSource>();
            staticSource.clip = staticAudioClip;
            staticSource.spatialBlend = 0f;
            staticSource.playOnAwake = false;
            staticSource.volume = 0.85f;
            staticSource.loop = true;
        }

        var mixer = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
        if (staticAudioClip != null && mixer != null && !staticSource.isPlaying && FxVoiceBus.TryStartLoop(VoiceId))
        {
            staticSource.outputAudioMixerGroup = mixer;
            loopActive = true;
            staticSource.Play();
        }

        var csm = SceneSingleton<CameraStateManager>.i;
        if (csm != null)
        {
            csm.ShakeCamera(0.9f * severity, 1.8f * severity);
        }

        if (disruptionRoutine == null)
        {
            disruptionRoutine = StartCoroutine(DisruptionRoutine());
        }
    }

    private IEnumerator DisruptionRoutine()
    {
        float mfdGlitchTimer = 0.1f;
        var csm = SceneSingleton<CameraStateManager>.i;
        Image blackout = csm != null ? csm.GetBlackoutImage() : null;
        Color originalBlackout = blackout != null ? blackout.color : Color.clear;

        try
        {
            while (Time.time < endTime)
            {
                float remaining = endTime - Time.time;
                float elapsed = disruptionDuration - remaining;
                float decay = Mathf.Clamp01(remaining / disruptionDuration);
                float prompt = Mathf.Clamp01(1f - elapsed / E1Window);
                float intermediate = elapsed < E2Window
                    ? Mathf.Clamp01(1f - (elapsed - E1Window) / (E2Window - E1Window))
                    : 0f;
                float late = Mathf.Clamp01(1f - (elapsed - E2Window) /
                    Mathf.Max(0.1f, disruptionDuration - E2Window));

                if (blackout != null)
                {
                    float flicker = 0.5f + Mathf.Sin(Time.time * 50f) * 0.5f;
                    float pulse = prompt * 0.55f + intermediate * 0.3f * flicker + late * 0.08f;
                    blackout.color = new Color(0.25f, 0.65f, 1f, pulse);
                }

                var combatHud = SceneSingleton<CombatHUD>.i;
                if (combatHud != null)
                {
                    float strength = currentSeverity * (prompt * 5f + intermediate * 2.6f + late * 0.8f);
                    combatHud.jamAccumulation = Mathf.Max(combatHud.jamAccumulation, strength);
                }

                if (elapsed < E2Window && virtualMfd != null)
                {
                    mfdGlitchTimer -= Time.deltaTime;
                    if (mfdGlitchTimer <= 0f)
                    {
                        mfdGlitchTimer = UnityEngine.Random.Range(0.08f, 0.28f);
                        bool screenPowerOff = UnityEngine.Random.value > 0.4f;
                        if (virtualMfd.gameObject.activeSelf == screenPowerOff)
                        {
                            virtualMfd.gameObject.SetActive(!screenPowerOff);
                        }
                    }
                }
                else if (virtualMfd != null && !virtualMfd.gameObject.activeSelf)
                {
                    virtualMfd.gameObject.SetActive(true);
                }

                if (cockpitSparkLight != null)
                {
                    float sparkChance = prompt > 0f ? 0.2f : intermediate > 0.3f ? 0.55f : 0.8f;
                    if (elapsed < E2Window + 1.5f && UnityEngine.Random.value > sparkChance)
                    {
                        cockpitSparkLight.enabled = true;
                        cockpitSparkLight.intensity = UnityEngine.Random.Range(1.8f, 5.0f) *
                            (0.4f + 0.6f * decay);
                    }
                    else
                    {
                        cockpitSparkLight.enabled = false;
                    }
                }

                if (csm != null)
                {
                    float jitter = prompt * 0.9f + intermediate * 0.35f + late * 0.08f;
                    if (jitter > 0.02f)
                    {
                        csm.ShakeCamera(jitter * currentSeverity, jitter * 1.4f * currentSeverity);
                    }
                }

                if (staticSource != null)
                {
                    staticSource.volume = 0.85f * (0.35f + 0.65f * Mathf.Max(prompt, intermediate));
                }

                yield return null;
            }
        }
        finally
        {
            if (blackout != null)
            {
                blackout.color = originalBlackout;
            }

            if (virtualMfd != null && !virtualMfd.gameObject.activeSelf)
            {
                virtualMfd.gameObject.SetActive(true);
            }
        }

        StopAudio();

        if (cockpitSparkLight != null)
        {
            cockpitSparkLight.enabled = false;
        }
        disruptionRoutine = null;
    }

    private static void EnsureAudio()
    {
        if (staticAudioClip == null) staticAudioClip = SfxClips.Get("emp-cockpit-static");
    }

    private void StopAudio()
    {
        if (staticSource != null) staticSource.Stop();
        if (loopActive) FxVoiceBus.EndLoop(VoiceId);
        loopActive = false;
    }

    private void OnDisable() => StopAudio();

    private void OnDestroy()
    {
        StopAudio();
        if (cockpitSparkLight != null) Destroy(cockpitSparkLight.gameObject);
    }
}
