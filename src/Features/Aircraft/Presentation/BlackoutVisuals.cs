using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Shows the CBU-94 Blackout cloud on each player's machine: graphite strands, haze, sparks and a crack, plus one HUD
/// notice to the owner and to anyone inside when it appears.
/// </summary>
internal sealed class BlackoutVisuals : MonoBehaviour
{
    private const string Channel = "vg.blackout";
    private static readonly Dictionary<uint, BlackoutVisuals> Active = new Dictionary<uint, BlackoutVisuals>();
    private static Material filamentMaterial;
    private static Mesh filamentMesh;

    private uint id;
    private float expiresAt;
    private ParticleSystem filaments;
    private ParticleSystem haze;
    private ParticleSystem sparks;

    internal static void ResetScene()
    {
        foreach (BlackoutVisuals fx in Active.Values)
            if (fx != null) Destroy(fx.gameObject);
        Active.Clear();
    }

    internal static void ShowCloud(uint id, uint ownerId, GlobalPosition at, float radius, float remainingS)
    {
        if (GameManager.IsHeadless || Datum.origin == null) return;
        if (Active.TryGetValue(id, out BlackoutVisuals existing) && existing != null)
        {
            existing.expiresAt = Time.time + remainingS;
            return;
        }

        var go = new GameObject("Vanguard / Blackout Cloud " + id);
        go.transform.SetParent(Datum.origin, false);
        go.transform.position = at.ToLocalPosition();
        var fx = go.AddComponent<BlackoutVisuals>();
        fx.id = id;
        fx.expiresAt = Time.time + remainingS;
        fx.BuildParticles(radius);
        Active[id] = fx;

        AudioClip clip = SfxClips.Get("emp-crack");
        if (clip != null) AudioSource.PlayClipAtPoint(clip, go.transform.position, 0.75f);

        if (HudBus.Bound && GameManager.GetLocalAircraft(out Aircraft local) && local != null && !local.disabled)
        {
            bool mine = ownerId != 0u && local.persistentID.Id == ownerId;
            bool inside = BlackoutRules.InCloud(at.AsVector3(), local.GlobalPosition().AsVector3());
            if (mine || inside)
            {
                VanguardHudFeeds.DeclareChannel(Channel, "BLACKOUT");
                HudBus.Notice(Channel, inside ? HudTone.Warning : HudTone.Info,
                    inside ? "GRAPHITE SHORT. ELECTRONICS JAMMED" : "BLACKOUT CLOUD DEPLOYED",
                    inside ? "EXIT 350 M FILAMENT ZONE" : "350 M FILAMENT SHORT · 30 S");
            }
        }
    }

    private void BuildParticles(float radius)
    {
        float scale = Mathf.Clamp(FxBus.Scales.Particles, 0.4f, 1.5f);

        // 1. Tumbling carbon-graphite filament strands (folded thin 3D ribbon mesh, never opaque black billboard squares).
        if (EnsureFilamentAssets())
        {
            int maxFilaments = Mathf.Clamp(Mathf.RoundToInt(220f * scale), 100, 280);
            filaments = VfxBuild.CreateParticles("BlackoutFilaments", transform, filamentMaterial, maxFilaments,
                ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: 0.045f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Mesh,
                minParticleSize: 0f);
            ParticleSystem.MainModule main = filaments.main;
            main.customSimulationSpace = Datum.origin;
            main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 13f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 14f);
            main.startSize = new ParticleSystem.MinMaxCurve(2.4f, 5.2f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.12f, 0.15f, 0.20f, 0.96f),
                new Color(0.42f, 0.48f, 0.58f, 0.95f));
            ParticleSystem.EmissionModule emission = filaments.emission;
            emission.rateOverTime = Mathf.Max(12f, 26f * scale);
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Min(110, maxFilaments / 2)) });
            ParticleSystem.ShapeModule shape = filaments.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius * 0.44f;
            shape.scale = new Vector3(1f, 0.50f, 1f);
            ParticleSystem.RotationOverLifetimeModule rot = filaments.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f);
            rot.y = new ParticleSystem.MinMaxCurve(-2.5f, 2.5f);
            rot.z = new ParticleSystem.MinMaxCurve(-1.8f, 1.8f);
            ParticleSystem.NoiseModule noise = filaments.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.Low;
            noise.strength = 2.8f;
            noise.frequency = 0.22f;
            noise.scrollSpeed = 0.25f;
            VeilCloudFx.ConfigureSmokeCurves(filaments, 0.7f, 1.05f, peakAlpha: 0.96f);

            ParticleSystemRenderer pr = filaments.GetComponent<ParticleSystemRenderer>();
            pr.mesh = filamentMesh;
            pr.alignment = ParticleSystemRenderSpace.World;
            pr.sortMode = ParticleSystemSortMode.Distance;
            pr.lightProbeUsage = LightProbeUsage.BlendProbes;
            filaments.gameObject.SetActive(true);
            filaments.Play();
        }

        // 2. Dark metallic-charcoal graphite canopy haze so the 350 m hazard volume reads clearly without harsh square edges.
        Material smokeMat = SmokeFx.Puff;
        if (smokeMat != null)
        {
            int maxHaze = Mathf.Clamp(Mathf.RoundToInt(96f * scale), 42, 120);
            haze = VfxBuild.CreateParticles("BlackoutHaze", transform, smokeMat, maxHaze,
                ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: 0.02f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.78f, minParticleSize: 0f);
            ParticleSystem.MainModule hm = haze.main;
            hm.customSimulationSpace = Datum.origin;
            hm.startLifetime = new ParticleSystem.MinMaxCurve(8f, 13f);
            hm.startSpeed = new ParticleSystem.MinMaxCurve(3f, 12f);
            hm.startSize = new ParticleSystem.MinMaxCurve(radius * 0.26f, radius * 0.44f);
            hm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            hm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.09f, 0.11f, 0.15f, 0.88f),
                new Color(0.19f, 0.22f, 0.29f, 0.78f));
            ParticleSystem.EmissionModule he = haze.emission;
            he.rateOverTime = Mathf.Max(6f, 11f * scale);
            he.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Min(48, maxHaze / 2)) });
            ParticleSystem.ShapeModule hs = haze.shape;
            hs.shapeType = ParticleSystemShapeType.Sphere;
            hs.radius = radius * 0.42f;
            hs.scale = new Vector3(1f, 0.45f, 1f);
            VeilCloudFx.ConfigureSmokeCurves(haze, 0.58f, 1.55f, peakAlpha: 0.96f);
            haze.gameObject.SetActive(true);
            haze.Play();
        }

        // 3. Crisp stretched electric corona discharges + canister airburst flash (soft GlowFx.Glow, zero untextured quads).
        Material glowMat = GlowFx.Glow;
        if (glowMat != null)
        {
            int maxSparks = Mathf.Clamp(Mathf.RoundToInt(96f * scale), 40, 120);
            sparks = VfxBuild.CreateParticles("BlackoutSparks", transform, glowMat, maxSparks,
                ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: 0.05f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Stretch,
                maxParticleSize: 0.34f, minParticleSize: 0f);
            ParticleSystem.MainModule sm = sparks.main;
            sm.customSimulationSpace = Datum.origin;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(22f, 54f);
            sm.startSize = new ParticleSystem.MinMaxCurve(2.2f, 5.2f);
            sm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.42f, 0.92f, 1f, 1f),
                new Color(1f, 0.84f, 0.34f, 0.96f));
            ParticleSystem.EmissionModule se = sparks.emission;
            se.rateOverTime = Mathf.Max(12f, 28f * scale);
            se.SetBursts(new[] { new ParticleSystem.Burst(0f, 34) });
            ParticleSystem.ShapeModule ss = sparks.shape;
            ss.shapeType = ParticleSystemShapeType.Sphere;
            ss.radius = radius * 0.46f;
            ss.scale = new Vector3(1f, 0.50f, 1f);
            ParticleSystemRenderer sr = sparks.GetComponent<ParticleSystemRenderer>();
            sr.lengthScale = 6.5f;
            sr.velocityScale = 0.16f;
            VeilCloudFx.ConfigureFadeOut(sparks, 1f, 0.25f);
            sparks.gameObject.SetActive(true);
            sparks.Play();

            ParticleSystem pop = VfxBuild.CreateParticles("BlackoutPop", transform, glowMat, 20,
                ParticleSystemSimulationSpace.Local, loop: false, playOnAwake: false, gravity: 0f,
                emissionEnabled: true, shapeEnabled: true,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.45f, minParticleSize: 0f);
            ParticleSystem.MainModule pm = pop.main;
            pm.duration = 0.5f;
            pm.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.38f);
            pm.startSpeed = new ParticleSystem.MinMaxCurve(25f, 70f);
            pm.startSize = new ParticleSystem.MinMaxCurve(22f, 48f);
            pm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.65f, 0.92f, 1f, 0.95f),
                new Color(1f, 0.86f, 0.45f, 0.85f));
            ParticleSystem.EmissionModule pe = pop.emission;
            pe.rateOverTime = 0f;
            pe.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
            ParticleSystem.ShapeModule psShape = pop.shape;
            psShape.shapeType = ParticleSystemShapeType.Sphere;
            psShape.radius = 6f;
            VeilCloudFx.ConfigureFadeOut(pop, 0.8f, 2.2f);
            pop.gameObject.SetActive(true);
            pop.Play();
        }
    }

    private static bool EnsureFilamentAssets()
    {
        if (filamentMaterial != null && filamentMesh != null) return true;
        if (filamentMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = VfxBuild.FindUnlitShader();
            if (shader == null) return false;
            filamentMaterial = new Material(shader)
            {
                name = "BlackoutFilamentsMat",
                renderQueue = (int)RenderQueue.Transparent,
            };
            Color baseCol = new Color(0.17f, 0.19f, 0.24f, 0.96f);
            filamentMaterial.color = baseCol;
            if (filamentMaterial.HasProperty(ShaderIds.BaseColor)) filamentMaterial.SetColor(ShaderIds.BaseColor, baseCol);
            if (filamentMaterial.HasProperty(ShaderIds.Metallic)) filamentMaterial.SetFloat(ShaderIds.Metallic, 0.68f);
            if (filamentMaterial.HasProperty(ShaderIds.Smoothness)) filamentMaterial.SetFloat(ShaderIds.Smoothness, 0.62f);
            if (filamentMaterial.HasProperty(ShaderIds.Surface)) filamentMaterial.SetFloat(ShaderIds.Surface, 1f);
            if (filamentMaterial.HasProperty(ShaderIds.Blend)) filamentMaterial.SetFloat(ShaderIds.Blend, 0f);
            if (filamentMaterial.HasProperty(ShaderIds.SrcBlend)) filamentMaterial.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
            if (filamentMaterial.HasProperty(ShaderIds.DstBlend)) filamentMaterial.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
            if (filamentMaterial.HasProperty(ShaderIds.ZWrite)) filamentMaterial.SetFloat(ShaderIds.ZWrite, 0f);
            if (filamentMaterial.HasProperty(ShaderIds.Cull)) filamentMaterial.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
            filamentMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            filamentMaterial.SetOverrideTag("RenderType", "Transparent");
        }
        if (filamentMesh == null)
        {
            // Elongated folded carbon-fiber ribbon cluster (renders as crisp tumbling strands, never square quads).
            filamentMesh = new Mesh { name = "BlackoutCarbonStrand" };
            filamentMesh.vertices = new[]
            {
                new Vector3(-0.08f, -1.25f, 0f), new Vector3(0f, -1.25f, 0.04f), new Vector3(0.08f, -1.25f, 0f),
                new Vector3(-0.08f,  1.25f, 0f), new Vector3(0f,  1.25f, 0.04f), new Vector3(0.08f,  1.25f, 0f),
            };
            filamentMesh.uv = new[]
            {
                Vector2.zero, new Vector2(0.5f, 0f), Vector2.right,
                Vector2.up, new Vector2(0.5f, 1f), Vector2.one,
            };
            filamentMesh.triangles = new[] { 0, 3, 1, 1, 3, 4, 1, 4, 2, 2, 4, 5 };
            filamentMesh.RecalculateNormals();
            filamentMesh.RecalculateBounds();
        }
        return true;
    }

    private void Update()
    {
        if (Time.time < expiresAt) return;
        if (filaments != null) filaments.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (haze != null) haze.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (sparks != null) sparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Active.Remove(id);
        Destroy(gameObject, 6f);
        enabled = false;
    }

    private void OnDestroy() => Active.Remove(id);
}

internal sealed class BlackoutWingVisuals : MonoBehaviour
{
    private const float DeployStart = 0.25f;
    private const float DeployEnd = 0.85f;
    internal const float SwingDeg = 75f;

    private Missile missile;
    private RigJoint wingL, wingR;

    internal static void Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Blackout) return;
        if (missile.GetComponent<BlackoutWingVisuals>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        Transform left = StoreArt.Joint(visual, "WingL");
        Transform right = StoreArt.Joint(visual, "WingR");
        if (left == null || right == null) return;
        var rig = missile.gameObject.AddComponent<BlackoutWingVisuals>();
        rig.missile = missile;
        rig.wingL = RigJoint.Of(left, missile.transform.up);
        rig.wingR = RigJoint.Of(right, missile.transform.up);
        rig.Apply();
    }

    private void Update()
    {
        if (missile == null || missile.disabled || !wingL.Valid || !wingR.Valid)
        {
            enabled = false;
            return;
        }
        if (missile.timeSinceSpawn >= DeployStart) Apply();
    }

    private void Apply()
    {
        float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(DeployStart, DeployEnd, missile.timeSinceSpawn));
        float fold = SwingDeg * (1f - open);
        wingL.Turn(-fold);
        wingR.Turn(fold);
        if (open >= 1f) enabled = false;
    }
}

internal sealed class MantaBayVisuals : MonoBehaviour
{
    private const float OpenAngleDeg = 85f;
    private const float SlewDegPerSec = 180f;

    private Missile missile;
    private RigJoint doorL, doorR;
    private float angle;

    internal static void Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || missile.definition.jsonKey != VanguardKeys.Manta) return;
        if (missile.GetComponent<MantaBayVisuals>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        Transform left = StoreArt.Joint(visual, "BayDoorL");
        Transform right = StoreArt.Joint(visual, "BayDoorR");
        if (left == null || right == null) return;
        var rig = missile.gameObject.AddComponent<MantaBayVisuals>();
        rig.missile = missile;
        rig.doorL = RigJoint.Of(left, missile.transform.forward);
        rig.doorR = RigJoint.Of(right, missile.transform.forward);
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled || !doorL.Valid || !doorR.Valid)
        {
            enabled = false;
            return;
        }
        bool open = RemoraBoard.Views.TryGetValue(missile.persistentID.Id, out RemoraView view) && view.BayOpen;
        float target = open ? OpenAngleDeg : 0f;
        if (Mathf.Approximately(angle, target)) return;
        angle = Mathf.MoveTowards(angle, target, SlewDegPerSec * Time.deltaTime);
        doorL.Turn(-angle);
        doorR.Turn(angle);
    }
}
