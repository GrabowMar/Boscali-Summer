using System.Collections.Generic;
using System;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Unfolds the wings of a Bait decoy, Orca torpedo, Remora or Manta drone shortly after release, and folds the wing panels
/// of drone models for carriage.
/// </summary>
internal sealed class WeaponArticulation : MonoBehaviour
{
    private const float DeployStart = 0.3f;
    private const float DeployEnd = 0.8f;
    private const float OrcaLatchStart = 0.05f;
    private const float OrcaLatchEnd = 0.28f;
    private const float OrcaLatchTravel = 0.025f;
    private const float MantaFold = 180f;
    private Missile missile;
    private RigJoint left, right;
    private RigJoint[] pleats;
    private Transform wingLatches;
    private Vector3 latchRest;
    private Vector3 latchTravel;
    private float swing;
    private float sign = 1f;

    private static readonly string[] MantaPanels = { "Fold1L", "Fold1R", "Fold2L", "Fold2R", "Fold3L", "Fold3R" };

    // Resolve the complete chain in its rest pose before turning any parent.
    // Older store bundles and Remora have only the two original wing joints.
    internal static RigJoint[] CompactPanels(Transform[] parts, Vector3 axis)
    {
        RigJoint[] hinges = new RigJoint[MantaPanels.Length];
        string missing = null;
        for (int i = 0; i < hinges.Length; i++)
        {
            hinges[i] = RigJoint.Find(parts, MantaPanels[i], axis, ref missing);
            if (!hinges[i].Valid) return null;
        }
        return hinges;
    }

    internal static void TurnPanels(RigJoint[] hinges, float degrees)
    {
        if (hinges == null) return;
        for (int i = 0; i < hinges.Length; i += 2)
        {
            float angle = (i / 2) % 2 == 0 ? -degrees : degrees;
            hinges[i].Turn(angle);
            hinges[i + 1].Turn(-angle);
        }
    }

    public static void Attach(Missile missile)
    {
        VanguardRole role = VanguardKeys.RoleOf(missile.definition.jsonKey);

        if (role != VanguardRole.Decoy && role != VanguardRole.Torpedo && role != VanguardRole.Drone) return;
        if (missile.GetComponent<WeaponArticulation>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        Transform leftPart = null, rightPart = null;
        Transform[] parts = visual.GetComponentsInChildren<Transform>(true);
        foreach (Transform joint in parts)
        {
            if (joint.name == "WingL") leftPart = joint;
            else if (joint.name == "WingR") rightPart = joint;
        }
        if (leftPart == null || rightPart == null) return;
        var animation = missile.gameObject.AddComponent<WeaponArticulation>();
        animation.missile = missile;

        if (role == VanguardRole.Torpedo)
        {
            animation.wingLatches = visual.Find("WingKit/Dark.001");
            if (animation.wingLatches != null)
            {
                animation.latchRest = animation.wingLatches.localPosition;
                animation.latchTravel = animation.wingLatches.parent.InverseTransformVector(-missile.transform.up * OrcaLatchTravel);
            }
        }

        string key = missile.definition.jsonKey;
        bool manta = key == VanguardKeys.Manta && StoreArt.Prefab(StoreArt.Manta) != null;
        if (manta || key == VanguardKeys.Remora && StoreArt.Prefab(StoreArt.Remora) != null)
        {
            // Bundle art is exported deployed, outer panels hinged streamwise: Manta folds under, Remora over the top.
            if (manta) animation.pleats = CompactPanels(parts, missile.transform.forward);
            animation.swing = MantaFold;
            animation.sign = manta ? -1f : 1f;
            animation.left = RigJoint.Of(leftPart, missile.transform.forward);
            animation.right = RigJoint.Of(rightPart, missile.transform.forward);
            animation.Apply();
            return;
        }
        animation.swing = role == VanguardRole.Drone ? 68f : 90f;
        float restOffset = role != VanguardRole.Decoy ? animation.swing : 0f;
        animation.left = RigJoint.Of(leftPart, missile.transform.up, restOffset);
        animation.right = RigJoint.Of(rightPart, missile.transform.up, -restOffset);
        animation.Apply();
    }

    private void Update()
    {
        if (missile == null || missile.disabled || !left.Valid || !right.Valid)
        {
            enabled = false;
            return;
        }
        if (wingLatches != null || missile.timeSinceSpawn >= DeployStart) Apply();
    }

    private void Apply()
    {
        float age = missile.timeSinceSpawn;
        if (wingLatches != null)
        {
            float retracted = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(OrcaLatchStart, OrcaLatchEnd, age));
            wingLatches.localPosition = latchRest + latchTravel * retracted;
        }
        float deployment = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(DeployStart, DeployEnd, age));

        float fold = swing * (1f - deployment);
        left.Turn(-fold * sign);
        right.Turn(fold * sign);
        TurnPanels(pleats, fold);
        if (deployment >= 1f) enabled = false;
    }

    public static void FoldManta(Transform model, Transform frame, float degrees)
    {
        Transform[] parts = model.GetComponentsInChildren<Transform>(true);
        RigJoint[] panels = CompactPanels(parts, frame.forward);
        foreach (Transform joint in parts)
        {
            if (joint.name != "WingL" && joint.name != "WingR") continue;
            RigJoint.Of(joint, frame.forward).Turn(joint.name == "WingL" ? degrees : -degrees);
        }
        TurnPanels(panels, degrees);
    }
}

/// <summary>
/// Shared makers of particle systems, glowing lines, additive materials and loose falling debris, used by Vanguard weapon
/// effects in place of repeated Unity set-up.
/// </summary>
internal static class VfxBuild
{
    public static Shader FindUnlitShader()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        return shader != null ? shader : Shader.Find("Sprites/Default");
    }

    public static Material CreateAdditiveMaterial(Color? color = null)
    {
        Shader shader = FindUnlitShader();
        if (shader == null) return null;
        Material mat = color.HasValue ? new Material(shader) { color = color.Value } : new Material(shader);
        LanceFxPlayer.MakeAdditive(mat);
        return mat;
    }

    public static LineRenderer CreateLine(string name, Transform parent, Material material, int positions, bool worldSpace,
        float width = 0f, int caps = 0, bool enabled = true, bool loop = false)
    {
        var go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.positionCount = positions;
        line.loop = loop;
        line.useWorldSpace = worldSpace;
        if (width > 0f) line.widthMultiplier = width;
        if (caps > 0) line.numCapVertices = caps;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.enabled = enabled;
        return line;
    }

    public static void DetachDebris(Transform part, float mass, float drag, float angularDrag,
        Vector3 velocity, Vector3 angularVelocity, float lifetime, bool checkLodGroup = true)
    {
        part.SetParent(Datum.origin, true);
        if (!checkLodGroup || !part.TryGetComponent<LODGroup>(out _))
            foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
                if (r.name.EndsWith("_LOD1") || r.name.EndsWith("_LOD2")) r.enabled = false;
        var body = part.gameObject.AddComponent<Rigidbody>();
        body.mass = mass;
        body.linearDamping = drag;
        body.angularDamping = angularDrag;
        body.linearVelocity = velocity;
        body.angularVelocity = angularVelocity;
        UnityEngine.Object.Destroy(part.gameObject, lifetime);
    }

    public static void SetPropertyColor(Renderer[] renderers, MaterialPropertyBlock block, int propertyId, Color color)
    {
        if (renderers == null || block == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null) continue;
            renderer.GetPropertyBlock(block);
            block.SetColor(propertyId, color);
            renderer.SetPropertyBlock(block);
        }
    }

    public static ParticleSystem CreateParticles(string name, Transform parent, Material material, int maxParticles,
        ParticleSystemSimulationSpace space, bool loop, bool playOnAwake, float gravity, bool emissionEnabled, bool shapeEnabled,
        ParticleSystemCullingMode? culling = null, ParticleSystemRenderMode? renderMode = null, float? maxParticleSize = null,
        float? minParticleSize = null)
    {
        var go = new GameObject(name);
        go.SetActive(false);
        if (parent != null) go.transform.SetParent(parent, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = playOnAwake;
        main.loop = loop;
        main.startSpeed = 0f;
        main.gravityModifier = gravity;
        main.maxParticles = maxParticles;
        main.simulationSpace = space;
        if (culling.HasValue) main.cullingMode = culling.Value;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = emissionEnabled;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = shapeEnabled;
        ParticleSystemRenderer pr = ps.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(pr, material);
        if (renderMode.HasValue) pr.renderMode = renderMode.Value;
        if (maxParticleSize.HasValue) pr.maxParticleSize = maxParticleSize.Value;
        if (minParticleSize.HasValue) pr.minParticleSize = minParticleSize.Value;
        pr.shadowCastingMode = ShadowCastingMode.Off;
        pr.receiveShadows = false;
        return ps;
    }
}

internal struct RigJoint
{
    public Transform Part;
    private Quaternion rest;
    private Vector3 axis;
    private float shown;

    public bool Valid => Part != null;

    public static RigJoint Of(Transform part, Vector3 worldAxis, float restOffsetDegrees = 0f)
    {
        if (part == null || part.parent == null) return default;
        Vector3 localAxis = part.parent.InverseTransformDirection(worldAxis);
        Quaternion baseRest = restOffsetDegrees != 0f ? Quaternion.AngleAxis(restOffsetDegrees, localAxis) * part.localRotation : part.localRotation;
        return new RigJoint { Part = part, rest = baseRest, axis = localAxis, shown = float.NaN };
    }

    public static RigJoint Find(Transform[] parts, string name, Vector3 worldAxis, ref string missing)
    {
        foreach (Transform part in parts)
            if (part.name == name && part.parent != null)
                return new RigJoint { Part = part, rest = part.localRotation, axis = part.parent.InverseTransformDirection(worldAxis) };
        missing = missing == null ? name : missing + ", " + name;
        return default;
    }

    public void Turn(float degrees)
    {
        if (degrees == shown || Part == null) return;
        shown = degrees;
        Part.localRotation = Quaternion.AngleAxis(degrees, axis) * rest;
    }

    public void Rotate(float degrees)
    {
        if (Part != null) Part.localRotation = Quaternion.AngleAxis(degrees, axis) * rest;
    }
}

internal struct AegisHinge
{
    public Transform Joint;
    public Quaternion Rest;
    public Vector3 Axis;
    public float Angle;

    public static AegisHinge Of(Transform joint, Vector3 worldAxis, float angle) => new AegisHinge
    {
        Joint = joint,
        Rest = joint.localRotation,

        Axis = joint.parent != null ? joint.parent.InverseTransformDirection(worldAxis) : worldAxis,
        Angle = angle,
    };

    public void Apply(float amount)
    {
        if (Joint != null) Joint.localRotation = Quaternion.AngleAxis(Angle * amount, Axis) * Rest;
    }

    public static Vector3 Tip(Transform joint)
    {
        MeshFilter mesh = joint.GetComponentInChildren<MeshFilter>(true);
        return mesh != null && mesh.sharedMesh != null
            ? mesh.transform.TransformPoint(mesh.sharedMesh.bounds.center) - joint.position
            : Vector3.zero;
    }
}

/// <summary>
/// Swings open the cell doors of the Aegis anti-missile pod when an interceptor leaves, and colours its status light for
/// ready, cycling or empty.
/// </summary>
internal sealed class AegisDoors : MonoBehaviour
{
    private static readonly Color Standby = new Color(0.39f, 0.66f, 0.52f);
    private static readonly Color Empty = new Color(0.38f, 0.15f, 0.10f);
    private static readonly Color Cycling = new Color(0.95f, 0.60f, 0.18f);
    private static readonly int BaseColor = ShaderIds.BaseColor;
    private static readonly int Smoothness = ShaderIds.Smoothness;

    private MountedMissile[] cells;
    private AegisHinge[] doors;
    private float[] openedAt;
    private SkywellGlow status;
    private bool hasAmmo;

    public static void AttachPod(Transform pod)
    {
        if (pod == null || pod.GetComponent<AegisDoors>() != null) return;
        Transform visual = pod.Find("VanguardVisual");
        if (visual == null) visual = pod;
        MountedMissile[] cells = pod.GetComponentsInChildren<MountedMissile>(true);
        if (cells.Length == 0) return;
        var rig = pod.gameObject.AddComponent<AegisDoors>();
        rig.enabled = false;
        rig.cells = cells;
        rig.doors = new AegisHinge[cells.Length];
        rig.openedAt = new float[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            rig.openedAt[i] = float.NegativeInfinity;
            Transform door = StoreArt.Joint(visual, "Door" + CellIndex(cells[i], i));
            if (door == null) continue;
            Transform cell = cells[i].transform;
            float lateral = Vector3.Dot(AegisHinge.Tip(door), cell.right);
            rig.doors[i] = AegisHinge.Of(door, cell.forward, AegisSnap.DoorSwing(lateral));
        }
        rig.status = new SkywellGlow(visual);
        TintGlass(visual.Find("Glass"));
    }

    public static void ShowAmmo(Transform pod, int ammo)
    {
        if (pod == null || !pod.TryGetComponent<AegisDoors>(out var rig)) return;
        rig.hasAmmo = ammo > 0;
        if (!rig.enabled) rig.ShowRest();
    }

    public static void Open(MountedMissile cell)
    {
        if (cell == null || cell.transform.parent == null) return;
        if (!cell.transform.parent.TryGetComponent<AegisDoors>(out var rig)) return;
        int index = Array.IndexOf(rig.cells, cell);
        if (index < 0) return;
        rig.openedAt[index] = Time.time;
        rig.status.Set(Cycling, 0.22f);
        rig.enabled = true;
    }

    private static void TintGlass(Transform glass)
    {
        if (glass == null) return;
        var block = new MaterialPropertyBlock();
        foreach (Renderer renderer in glass.GetComponentsInChildren<Renderer>(true))
        {
            renderer.GetPropertyBlock(block);
            block.SetColor(BaseColor, new Color(0.075f, 0.13f, 0.16f));
            block.SetFloat(Smoothness, 0.78f);
            renderer.SetPropertyBlock(block);
        }
    }

    private static int CellIndex(MountedMissile cell, int fallback)
    {
        string n = cell.name;
        return n.Length > 0 && char.IsDigit(n[n.Length - 1]) ? n[n.Length - 1] - '0' : fallback;
    }

    private void Update()
    {
        float now = Time.time;
        bool moving = false;
        for (int i = 0; i < doors.Length; i++)
        {
            if (float.IsNegativeInfinity(openedAt[i])) continue;
            float age = now - openedAt[i];
            doors[i].Apply(AegisSnap.Door(age));
            if (age < AegisSnap.DoorHold + AegisSnap.DoorClose) moving = true;
            else openedAt[i] = float.NegativeInfinity;
        }
        if (moving) return;
        ShowRest();
        enabled = false;
    }

    private void ShowRest() => status.Set(hasAmmo ? Standby : Empty, hasAmmo ? 0.12f : 0f);
}

/// <summary>
/// Folds out the fins of an AIM-14 Aegis interceptor missile after launch, and draws its rocket flame and smoke trail until
/// the motor burns out.
/// </summary>
internal sealed class AegisFins : MonoBehaviour
{
    private static readonly string[] Names = { "FinA", "FinB", "FinC", "FinD" };
    private Missile missile;
    private AegisHinge[] fins;
    private ParticleSystem flame;
    private ParticleSystem trail;
    private float burnSeconds;
    private bool finsDone;
    private bool burnoutDone;

    public static void Attach(Missile missile)
    {
        if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Interceptor ||
            missile.GetComponent<AegisFins>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        Transform body = missile.transform;
        var fins = new AegisHinge[Names.Length];
        int found = 0;
        for (int i = 0; i < Names.Length; i++)
        {
            Transform fin = StoreArt.Joint(visual, Names[i]);
            if (fin == null) continue;
            float angle = AegisSnap.FinSwing(AegisHinge.Tip(fin), fin.position - body.position, body.forward, out Vector3 axis);
            if (angle <= 0f) continue;
            fins[i] = AegisHinge.Of(fin, axis, angle);
            found++;
        }
        var c = missile.gameObject.AddComponent<AegisFins>();
        c.missile = missile;
        c.fins = found > 0 ? fins : System.Array.Empty<AegisHinge>();
        c.finsDone = found == 0;
        c.burnSeconds = missile.motors != null && missile.motors.Length > 0 && missile.motors[0].burnTime > 0f
            ? missile.motors[0].burnTime : 3.5f;
        if (!Application.isBatchMode) c.BuildPlume();
    }

    private void BuildPlume()
    {
        if (Datum.origin == null) return;
        Vector3 tail = new Vector3(0f, 0f, -0.75f);
        if (GlowFx.Glow != null)
        {
            flame = VfxBuild.CreateParticles("AegisFlame", transform, GlowFx.Glow, 24,
                ParticleSystemSimulationSpace.Local, loop: true, playOnAwake: false, gravity: 0f,
                emissionEnabled: true, shapeEnabled: false,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.10f, minParticleSize: 0f);
            flame.transform.localPosition = tail;
            ParticleSystem.MainModule fm = flame.main;
            fm.startLifetime = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
            fm.startSpeed = new ParticleSystem.MinMaxCurve(-8f, -14f);
            fm.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            fm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.92f, 0.72f, 1f),
                new Color(1f, 0.56f, 0.18f, 0.9f));
            ParticleSystem.EmissionModule fe = flame.emission;
            fe.rateOverTime = 60f;
            VeilCloudFx.ConfigureFadeOut(flame, 1f, 0.35f);
            flame.gameObject.SetActive(true);
            flame.Play();
        }
        if (SmokeFx.Puff != null)
        {
            trail = VfxBuild.CreateParticles("AegisTrail", transform, SmokeFx.Puff, 160,
                ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: -0.02f,
                emissionEnabled: true, shapeEnabled: false,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.25f, minParticleSize: 0f);
            trail.transform.localPosition = tail;
            ParticleSystem.MainModule tm = trail.main;
            tm.customSimulationSpace = Datum.origin;
            tm.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
            tm.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2f);
            tm.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.4f);
            tm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            tm.startColor = new Color(0.86f, 0.88f, 0.90f, 0.42f);
            ParticleSystem.EmissionModule te = trail.emission;
            te.rateOverTime = 0f;
            te.rateOverDistance = 0.28f;
            VeilCloudFx.ConfigureSmokeCurves(trail, 0.55f, 2.8f, peakAlpha: 0.85f);
            trail.gameObject.SetActive(true);
            trail.Play();
        }
    }

    private void StopPlume()
    {
        burnoutDone = true;
        if (flame != null) flame.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (trail != null)
        {
            if (Datum.origin != null) trail.transform.SetParent(Datum.origin, true);
            trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Destroy(trail.gameObject, 4.2f);
            trail = null;
        }
    }

    private void Update()
    {
        if (missile == null || missile.disabled)
        {
            StopPlume();
            enabled = false;
            return;
        }
        float age = missile.timeSinceSpawn;
        if (!finsDone)
        {
            float open = AegisSnap.Fins(age);
            for (int i = 0; i < fins.Length; i++) fins[i].Apply(open);
            if (open >= 1f) finsDone = true;
        }
        if (!burnoutDone && age >= burnSeconds) StopPlume();
        if (finsDone && burnoutDone) enabled = false;
    }

    private void OnDestroy() => StopPlume();
}

internal sealed class AlexPodRig : MonoBehaviour
{
    private RigJoint cone;
    private float openedAt;

    public static AlexPodRig Attach(Transform pod)
    {
        Transform visual = pod.Find("VanguardVisual");
        if (visual == null) return null;
        string missing = null;
        RigJoint cone = RigJoint.Find(visual.GetComponentsInChildren<Transform>(true), "TailCone", pod.right, ref missing);
        if (cone.Part == null) return null;
        var rig = visual.gameObject.AddComponent<AlexPodRig>();
        rig.cone = cone;
        rig.enabled = false;
        return rig;
    }

    internal void Open()
    {
        openedAt = Time.time;
        enabled = true;
    }

    private void LateUpdate()
    {
        float age = Time.time - openedAt;
        cone.Turn(70f * AegisSnap.Door(age));
        if (age >= AegisSnap.DoorHold + AegisSnap.DoorClose) enabled = false;
    }
}

internal static class AlexFlareVisuals
{
    internal static Light Ignite(Transform cartridge)
    {
        var emitter = new GameObject("ALE-X flare");
        emitter.SetActive(false);
        emitter.transform.SetParent(cartridge, false);
        var light = emitter.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.58f, 0.23f);
        light.range = 22f;
        light.intensity = 4f;
        light.shadows = LightShadows.None;
        Material glow = GlowFx.Glow;
        if (glow != null)
        {
            ParticleSystem flame = emitter.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = flame.main;
            main.startColor = new Color(1f, 0.66f, 0.30f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.7f, 3f);
            main.startSpeed = 0f;
            main.startLifetime = 0.15f;
            main.maxParticles = 24;
            ParticleSystem.EmissionModule emission = flame.emission;
            emission.rateOverTime = 25f;
            ParticleSystem.ShapeModule shape = flame.shape;
            shape.enabled = false;
            ParticleSystemRenderer renderer = flame.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = glow;
            renderer.maxParticleSize = 0.1f;
        }
        emitter.SetActive(true);
        return light;
    }
}

internal static class MaldxChaff
{
    private static readonly ChaffVisuals Visuals = new ChaffVisuals();

    public static void Clear() => Visuals.Clear();

    public static void Attach(Missile missile)
    {
        if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Decoy || Datum.origin == null) return;

        var go = new GameObject("Vanguard / Bait Chaff");
        go.SetActive(false);
        go.transform.SetParent(missile.transform, false);
        ParticleSystem particles = go.AddComponent<ParticleSystem>();
        if (!Visuals.Configure(particles, Datum.origin, MaldxRules.ChaffSeconds, ribbon: true))
        {
            UnityEngine.Object.Destroy(go);
            return;
        }
        go.SetActive(true);

        missile.onDisableUnit += _ =>
        {
            if (go == null) return;
            go.transform.SetParent(Datum.origin, true);
            ParticleSystem.EmissionModule stop = particles.emission;
            stop.enabled = false;
            UnityEngine.Object.Destroy(go, particles.main.startLifetime.constantMax);
        };
    }
}

/// <summary>
/// Effects of the AGT-80 Orca torpedo entering the sea: sheds the wing kit, stops the motor's trail and sound, spins the
/// propeller and leaves a trail of foam on the surface.
/// </summary>
[DefaultExecutionOrder(1000)]
internal sealed class OrcaVisuals : MonoBehaviour
{
    private const float SampleSeconds = 0.25f;
    private const float KitLife = 6f;
    private const float FoamLife = 5f;
    private static Material foamMaterial;
    private static bool noFoamShader;

    private Missile missile;
    private readonly List<Transform> kit = new List<Transform>();
    private RigJoint rotor;
    private float rotorAngle;
    private GlobalPosition samplePos;
    private float sampleAt = -1f;
    private Vector3 velocity;
    private bool splashed, foamed;
    private ParticleSystem foam;

    public static void Attach(Missile missile)
    {
        if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Torpedo || missile.GetComponent<OrcaVisuals>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        var view = missile.gameObject.AddComponent<OrcaVisuals>();
        view.missile = missile;
        Transform wingKit = null, left = null, right = null, rotorPart = null;
        foreach (Transform joint in visual.GetComponentsInChildren<Transform>(true))
            switch (joint.name)
            {
                case "WingKit": wingKit = joint; break;
                case "WingL": left = joint; break;
                case "WingR": right = joint; break;
                case "Rotor": rotorPart = joint; break;
            }

        if (wingKit != null) view.kit.Add(wingKit);
        else
        {
            if (left != null) view.kit.Add(left);
            if (right != null) view.kit.Add(right);
        }
        view.rotor = RigJoint.Of(rotorPart, missile.transform.forward);
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            StopFoam();
            enabled = false;
            return;
        }
        GlobalPosition here = missile.GlobalPosition();
        float now = Time.time;
        if (sampleAt < 0f || now - sampleAt >= SampleSeconds)
        {
            if (sampleAt >= 0f) velocity = (here - samplePos) / (now - sampleAt);
            samplePos = here;
            sampleAt = now;
        }
        float speed = velocity.magnitude;
        if (!splashed && here.y <= 0f && missile.timeSinceSpawn > 1f) Splash();
        if (rotor.Valid && here.y < 0f) Spin(OrcaSleeper.RotorDegPerSec(speed));
        Foam(OrcaSleeper.Bubbles(here.y, speed));
    }

    private void OnDestroy() => StopFoam();

    private void Splash()
    {
        splashed = true;
        foreach (Transform part in kit)
        {
            if (part == null) continue;
            Vector3 side = part.position - missile.transform.position;
            VfxBuild.DetachDebris(part, 20f, 0.6f, 0.4f,
                velocity * 0.3f + Vector3.up * 9f + Vector3.ProjectOnPlane(side, Vector3.up).normalized * 3f,
                UnityEngine.Random.insideUnitSphere * 6f, KitLife, checkLodGroup: false);
        }
        kit.Clear();

        foreach (TrailEmitter trail in missile.GetComponentsInChildren<TrailEmitter>(true)) trail.StopTrail();
        foreach (ParticleSystem ps in missile.GetComponentsInChildren<ParticleSystem>(true)) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (Light light in missile.GetComponentsInChildren<Light>(true)) light.enabled = false;
        foreach (AudioSource source in missile.GetComponentsInChildren<AudioSource>(true)) source.Stop();
    }

    private void Spin(float degPerSec)
    {
        if (degPerSec <= 0f) return;
        rotorAngle = Mathf.Repeat(rotorAngle + degPerSec * Time.deltaTime, 360f);
        rotor.Rotate(rotorAngle);
    }

    private void Foam(bool on)
    {
        if (!on)
        {
            if (foam != null && foam.isEmitting) foam.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            return;
        }
        if (foam == null && (foam = MakeFoam()) == null) return;
        Vector3 p = missile.transform.position;
        foam.transform.position = new Vector3(p.x, Datum.LocalSeaY + 0.3f, p.z);
        if (foam.isEmitting) return;
        foam.Play();
        if (foamed) return;
        foamed = true;
    }

    private void StopFoam()
    {
        if (foam == null) return;
        foam.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        Destroy(foam.gameObject, FoamLife + 0.5f);
        foam = null;
    }

    private static ParticleSystem MakeFoam()
    {
        if (Datum.origin == null || noFoamShader) return null;
        if (foamMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            noFoamShader = shader == null;
            if (noFoamShader) return null;
            foamMaterial = new Material(shader) { name = "ORCA foam", mainTexture = SoftDot() };
        }
        ParticleSystem ps = VfxBuild.CreateParticles("ORCA bubble trail", Datum.origin, foamMaterial, 300,
            ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: 0f,
            emissionEnabled: true, shapeEnabled: true, renderMode: ParticleSystemRenderMode.HorizontalBillboard);
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = FoamLife;
        main.startSize = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.283185f);
        main.startColor = new Color(0.86f, 0.93f, 0.95f, 1f);
        main.customSimulationSpace = Datum.origin;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0.6f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.8f;
        ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 2.4f)));
        ParticleSystem.ColorOverLifetimeModule colour = ps.colorOverLifetime;
        colour.enabled = true;
        var fade = new Gradient();
        fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.08f), new GradientAlphaKey(0f, 1f) });
        colour.color = fade;
        ps.gameObject.SetActive(true);
        return ps;
    }

    private static Texture2D SoftDot()
    {
        const int n = 32;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "ORCA foam dot", wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                float a = Mathf.Clamp01(1f - d);
                pixels[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
            }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }
}

/// <summary>
/// Shows what a flying Remora or Manta escort drone does: moving elevons, missiles gone from the rails, flare bursts and
/// gun tracers, and puts the Remora model on its weapon rack.
/// </summary>
internal sealed class RemoraVisuals : MonoBehaviour
{
    private Missile missile;
    private Transform missileL, missileR;
    private RigJoint elevonL, elevonR;
    private float bank, rollRate;
    private ParticleSystem flares;
    private int seenFlares = -1;
    private bool manta;
    private Gun gun;
    private BulletSim bullets;
    private Transform gunAim;
    private int seenShots = -1;

    public static void Attach(Missile missile)
    {
        if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Drone || missile.GetComponent<RemoraVisuals>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        var v = missile.gameObject.AddComponent<RemoraVisuals>();
        v.missile = missile;
        v.manta = missile.definition.jsonKey == VanguardKeys.Manta;
        Transform leftPart = null, rightPart = null;
        foreach (Transform joint in visual.GetComponentsInChildren<Transform>(true))
            switch (joint.name)
            {
                case "MissileL": v.missileL = joint; break;
                case "MissileR": v.missileR = joint; break;
                case "ElevonL": leftPart = joint; break;
                case "ElevonR": rightPart = joint; break;
            }

        // Remora bundle elevons carry their swept hinge as the joint's own X axis.
        bool ownHinge = !v.manta && StoreArt.Prefab(StoreArt.Remora) != null;
        v.elevonL = RigJoint.Of(leftPart, ownHinge && leftPart != null ? leftPart.right : missile.transform.right);
        v.elevonR = RigJoint.Of(rightPart, ownHinge && rightPart != null ? rightPart.right : missile.transform.right);
        v.bank = Bank(missile.transform);
        v.flares = FlareParticles(missile.transform);
        if (!v.manta && (v.gun = missile.GetComponentInChildren<Gun>(true)) != null)
        {
            v.gunAim = new GameObject("RemoraTracerAim").transform;
            v.gunAim.SetParent(missile.transform, false);
        }
    }

    public static Transform Pylon(Missile missile, int pylon)
    {
        var v = missile.GetComponent<RemoraVisuals>();
        return v == null ? null : pylon == 0 ? v.missileL : v.missileR;
    }

    private static readonly HashSet<WeaponMount> RackFitted = new HashSet<WeaponMount>();

    // Racks carry the content-pack Remora: hang the bundle art there, outer panels folded over the top, at the same
    // origin the flight art spawns at, so launch shows no jump. Edits a template copy, never the bundle's own prefab,
    // and waits until the Manta/Apogee stores have cloned this mount as their donor (they align to its old art).
    internal static void FitMountedModel(WeaponMount mount)
    {
        if (mount == null || mount.prefab == null || mount.info == null || mount.info.name != "WI_VG_Remora" ||
            StoreArt.Prefab(StoreArt.Remora) == null || !RuntimeStores.DonorSettled(mount.jsonKey) || !RackFitted.Add(mount)) return;
        if (!mount.prefab.scene.IsValid()) mount.prefab = RuntimeStores.Template(mount.prefab, mount.prefab.name);
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            Transform old = station.transform.Find("VanguardVisual");
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            GameObject art = StoreArt.Spawn(StoreArt.Remora, station.transform);
            if (art == null) continue;
            art.name = "VanguardVisual";
            WeaponArticulation.FoldManta(art.transform, station.transform, 180f);
            // Seat the MountedMissile station so the flattened dorsal spine/V-tails clear the wing underside
            // (<= -0.08 m in mount frame) while keeping launch origin identical to racked art (zero launch jump).
            Transform mountRoot = mount.prefab.transform;
            if (StoreArt.Bounds(mountRoot, art.transform, out Bounds inMount) && inMount.max.y > -0.06f)
            {
                float drop = Mathf.Clamp(-0.08f - inMount.max.y, -0.12f, 0f);
                station.transform.localPosition += Vector3.up * drop;
            }
        }
        AirframePrefabBank.SanitizeColorableMounts(mount.prefab);
        StationFitGate.Invalidate(mount);
    }

    private static float Bank(Transform t) => Mathf.Asin(Mathf.Clamp(-t.right.y, -1f, 1f)) * Mathf.Rad2Deg;

    private static ParticleSystem FlareParticles(Transform parent)
    {
        if (GlowFx.Glow == null) return null;
        ParticleSystem particles = VfxBuild.CreateParticles("RemoraFlares", parent, GlowFx.Glow, 96,
            ParticleSystemSimulationSpace.World, loop: false, playOnAwake: false, gravity: 0.35f,
            emissionEnabled: false, shapeEnabled: false,
            culling: ParticleSystemCullingMode.AlwaysSimulate, minParticleSize: 0f);
        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.3f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(2.2f, 1.3f, 0.55f, 1f), new Color(2.4f, 1.8f, 1.1f, 1f));
        ParticleSystem.ColorOverLifetimeModule fade = particles.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.55f, 0.2f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;
        particles.gameObject.SetActive(true);
        return particles;
    }

    private void Burst()
    {
        if (flares == null || missile == null) return;
        Transform t = missile.transform;
        for (int i = 0; i < 18; i++)
        {
            Vector3 velocity = -t.forward * UnityEngine.Random.Range(6f, 16f) + t.right * UnityEngine.Random.Range(-4f, 4f) + t.up * UnityEngine.Random.Range(-3f, 0f)
                + (missile.rb != null ? missile.rb.linearVelocity : Vector3.zero);
            flares.Emit(new ParticleSystem.EmitParams
            {
                position = t.position,
                velocity = velocity,
                startSize = UnityEngine.Random.Range(0.6f, 1.3f) * (manta ? MantaRules.Scale : 1f),
                startLifetime = UnityEngine.Random.Range(0.8f, 1.5f),
                startColor = new Color(2.2f, 1.3f, 0.55f, 1f),
            }, 1);
        }
    }

    private void Update()
    {
        if (missile == null || missile.disabled)
        {
            enabled = false;
            return;
        }
        if (RemoraBoard.Views.TryGetValue(missile.persistentID.Id, out RemoraView view))
        {
            // The two internal Remora slots have no visible wing meshes.
            int visible = manta ? MantaRules.Rounds : RemoraArcher.ExternalRounds;
            Hide(missileL, DroneRounds.RailSpent(view.Fired, 0, visible));
            Hide(missileR, DroneRounds.RailSpent(view.Fired, 1, visible));
            if (seenFlares >= 0 && view.Flares < seenFlares) Burst();
            seenFlares = view.Flares;
            if (gun != null && !missile.IsServer && seenShots >= 0 && view.Shots != seenShots)
            {
                int fired = Mathf.Min((byte)(view.Shots - seenShots), 4);
                gunAim.SetPositionAndRotation(gun.transform.position, Quaternion.LookRotation(missile.transform.forward, missile.transform.up));
                for (int i = 0; i < fired; i++) VanguardFlight.FireGun(gun, ref bullets, gunAim, missile, null, i == 0);
            }
            seenShots = view.Shots;
        }
        float dt = Time.deltaTime;
        if (dt <= 0f || (!elevonL.Valid && !elevonR.Valid)) return;
        float now = Bank(missile.transform);
        rollRate = Mathf.Lerp(rollRate, Mathf.DeltaAngle(bank, now) / dt, 1f - Mathf.Exp(-6f * dt));
        bank = now;
        RemoraArcher.Elevons(bank, rollRate, out float left, out float right);
        elevonL.Turn(left);
        elevonR.Turn(right);
    }

    private static void Hide(Transform rail, bool fired)
    {
        if (rail != null && fired && rail.gameObject.activeSelf) rail.gameObject.SetActive(false);
    }
}

/// <summary>
/// Animates the HGV-20 Hawc glide weapon: booster flame and separation, glowing plasma sheath and body flaps, plus the
/// owner's HUD line for boost, skip, GLIDE / RETASK and dive.
/// </summary>
[DefaultExecutionOrder(1000)]
internal sealed class HawcxVisuals : MonoBehaviour
{
    private const string Owner = "vanguard.hawcx";
    private const string Channel = "vg.hawcx";
    private const string InternalPairMount = VanguardKeys.HawcX + "_BallisticMissile1_internalx2";
    private const float InternalPairHalfSpacing = 0.475f;
    private const float BoosterLife = 20f;
    private const float FlapSlewDegPerSec = 25f;
    private static readonly int EmissionColor = ShaderIds.EmissionColor;
    private static readonly Color Hot = new Color(1f, 0.42f, 0.12f) * 6f;
    private static readonly string[] SkipText = { "PLASMA", "SKIP 1", "SKIP 2", "SKIP 3" };
    private static readonly string RetaskReach = "WITHIN " + (GlideProfile.NudgeReach / 1000f).ToString("0") + " km";

    private Missile missile;
    private Transform booster;
    private RigJoint flapL, flapR;
    private Renderer[] sheath = System.Array.Empty<Renderer>();
    private MaterialPropertyBlock block;
    private ParticleSystem boostFlame, boostSmoke;
    private bool separated, glow, terminal, sheathOn, hasAim;
    private float flap;
    private uint targetId;
    private GlobalPosition lastAim;
    private HudLineHandle line;

    internal static void FitMountedPair(WeaponMount mount)
    {
        if (mount == null || mount.jsonKey != InternalPairMount || mount.prefab == null) return;
        Transform root = mount.prefab.transform;
        foreach (Transform visual in root.GetComponentsInChildren<Transform>(true))
        {
            if (visual.name != "VanguardVisual") continue;
            Vector3 position = root.InverseTransformPoint(visual.position);
            if (Mathf.Abs(position.x) < 0.01f) continue;
            position.x = Mathf.Sign(position.x) * InternalPairHalfSpacing;
            visual.position = root.TransformPoint(position);
        }
    }

    public static void Attach(Missile missile)
    {
        if (VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Glider || missile.GetComponent<HawcxVisuals>() != null) return;
        Transform visual = missile.transform.Find("VanguardVisual");
        if (visual == null) return;
        var view = missile.gameObject.AddComponent<HawcxVisuals>();
        view.missile = missile;
        Transform leftPart = null, rightPart = null;
        foreach (Transform joint in visual.GetComponentsInChildren<Transform>(true))
            switch (joint.name)
            {
                case "Booster": view.booster = joint; break;
                case "Sheath": view.sheath = joint.GetComponentsInChildren<Renderer>(true); break;
                case "BodyFlapL": leftPart = joint; break;
                case "BodyFlapR": rightPart = joint; break;
            }
        foreach (Renderer r in view.sheath) r.enabled = false;
        view.flapL = RigJoint.Of(leftPart, missile.transform.right);
        view.flapR = RigJoint.Of(rightPart, missile.transform.right);
        if (!Application.isBatchMode) view.BuildBoostPlume();
        if (view.booster == null || view.sheath.Length == 0)
            Debug.Log("[Vanguard] HAWC-X model has no Booster/Sheath rig - separation/glow visuals off");
    }

    private void BuildBoostPlume()
    {
        if (Datum.origin == null) return;
        Vector3 tail = new Vector3(0f, 0.04f, -4.125f); // between the lips of the booster's two nozzles
        if (GlowFx.Glow != null)
        {
            boostFlame = VfxBuild.CreateParticles("HawcxBoostFlame", transform, GlowFx.Glow, 32,
                ParticleSystemSimulationSpace.Local, loop: true, playOnAwake: false, gravity: 0f,
                emissionEnabled: true, shapeEnabled: false,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.16f, minParticleSize: 0f);
            boostFlame.transform.localPosition = tail;
            ParticleSystem.MainModule fm = boostFlame.main;
            fm.startLifetime = new ParticleSystem.MinMaxCurve(0.06f, 0.12f);
            fm.startSpeed = new ParticleSystem.MinMaxCurve(-22f, -38f);
            fm.startSize = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
            fm.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.94f, 0.78f, 1f),
                new Color(1f, 0.56f, 0.16f, 0.92f));
            ParticleSystem.EmissionModule fe = boostFlame.emission;
            fe.rateOverTime = 55f;
            VeilCloudFx.ConfigureFadeOut(boostFlame, 1f, 0.4f);
            boostFlame.gameObject.SetActive(true);
            boostFlame.Play();
        }
        if (SmokeFx.Puff != null)
        {
            boostSmoke = VfxBuild.CreateParticles("HawcxBoostSmoke", transform, SmokeFx.Puff, 200,
                ParticleSystemSimulationSpace.Custom, loop: true, playOnAwake: false, gravity: -0.02f,
                emissionEnabled: true, shapeEnabled: false,
                culling: ParticleSystemCullingMode.AlwaysSimulate, renderMode: ParticleSystemRenderMode.Billboard,
                maxParticleSize: 0.36f, minParticleSize: 0f);
            boostSmoke.transform.localPosition = tail;
            ParticleSystem.MainModule sm = boostSmoke.main;
            sm.customSimulationSpace = Datum.origin;
            sm.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 7.5f);
            sm.startSpeed = new ParticleSystem.MinMaxCurve(1f, 4f);
            sm.startSize = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
            sm.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            sm.startColor = new Color(0.84f, 0.85f, 0.87f, 0.48f);
            ParticleSystem.EmissionModule se = boostSmoke.emission;
            se.rateOverTime = 0f;
            se.rateOverDistance = 0.16f;
            VeilCloudFx.ConfigureSmokeCurves(boostSmoke, 0.6f, 3.0f, peakAlpha: 0.85f);
            boostSmoke.gameObject.SetActive(true);
            boostSmoke.Play();
        }
    }

    private void StopBoostPlume()
    {
        if (boostFlame != null) boostFlame.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (boostSmoke != null)
        {
            if (Datum.origin != null) boostSmoke.transform.SetParent(Datum.origin, true);
            boostSmoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Destroy(boostSmoke.gameObject, 8f);
            boostSmoke = null;
        }
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            StopBoostPlume();
            line?.Release();
            line = null;
            enabled = false;
            return;
        }
        float age = missile.timeSinceSpawn;
        GlobalPosition here = missile.GlobalPosition();
        GlobalPosition aim = here + missile.transform.forward * 50000f;
        if (UnitRegistry.TryGetUnit(missile.targetID, out Unit target) && target != null) aim = target.GlobalPosition();
        GlidePhase phase;
        if (VanguardRegistry.TryGet(missile, out VanguardFlight flight) && age > 0f)
        {
            aim = flight.HawcxAim;
            phase = flight.HawcxPhase;
            glow = flight.HawcxGlows;
        }
        else
        {
            Vector3 to = aim - here;
            phase = GlideProfile.Plan(age, new Vector2(to.x, to.z).magnitude, here.y, 0f, terminal).Phase;
            glow = GlideProfile.Glow(phase, age, missile.speed, here.y, glow);
        }
        terminal |= phase == GlidePhase.Terminal;

        if (!separated && age >= GlideProfile.BoostTime) Separate();
        float heat = glow ? Mathf.Max(0.18f, GlideProfile.SheathGlow(missile.speed)) : 0f;
        Sheath(heat);
        Flaps(GlideProfile.FlapAngle(phase, age));
        Hud(phase, age, aim, heat);
    }

    private void Separate()
    {
        separated = true;
        StopBoostPlume();
        if (booster == null) return;
        Vector3 velocity = missile.rb != null ? missile.rb.linearVelocity : missile.transform.forward * missile.speed;
        VfxBuild.DetachDebris(booster, 400f, 0.3f, 0.2f,
            velocity * 0.97f - missile.transform.forward * 4f,
            missile.transform.right * 0.6f, BoosterLife, checkLodGroup: true);
        booster = null;
    }

    private void Sheath(float heat)
    {
        bool on = heat > 0.01f;
        if (on != sheathOn)
        {
            sheathOn = on;
            foreach (Renderer r in sheath) if (r != null) r.enabled = on;
        }
        if (!on) return;
        block ??= new MaterialPropertyBlock();
        VfxBuild.SetPropertyColor(sheath, block, EmissionColor, Hot * heat);
    }

    private void Flaps(float wanted)
    {
        if (!flapL.Valid && !flapR.Valid) return;
        flap = Mathf.MoveTowards(flap, wanted, FlapSlewDegPerSec * Time.deltaTime);
        flapL.Turn(-flap);
        flapR.Turn(-flap);
    }

    private void Hud(GlidePhase phase, float age, GlobalPosition aim, float heat)
    {
        if (!UnitRegistry.TryGetUnit(missile.ownerID, out Unit owner) || !GameManager.GetLocalAircraft(out Aircraft me) || me != owner) return;
        if (!HudBus.Bound) return;
        VanguardHudFeeds.DeclareChannel(Channel, "HAWC-X");
        uint id = missile.targetID.Id;
        if (hasAim && id != 0 && id != targetId && phase != GlidePhase.Boost)
            HudBus.Notice(Channel, HudTone.Info, GlideProfile.ShiftText(FastMath.Distance(lastAim, aim)),
                phase == GlidePhase.Terminal ? "FINAL DIVE" : "GLIDE");
        targetId = id;
        lastAim = aim;
        hasAim = true;
        line ??= VanguardHudFeeds.Acquire(Owner, Channel, missile.persistentID.Id.ToString());
        if (glow) line?.Set(HudTone.Caution, SkipText[GlideProfile.SkipAt(age)], "RETASK PAUSED", heat);
        else if (phase == GlidePhase.Terminal) line?.Set(HudTone.Info, "DIVE / RETASK", RetaskReach, 1f);
        else if (phase == GlidePhase.Boost) line?.Set(HudTone.Info, "HAWC-X BOOST", null, age / GlideProfile.BoostTime);
        else line?.Set(HudTone.Info, "GLIDE / RETASK", RetaskReach, 0f);
    }

    private void OnDestroy()
    {
        StopBoostPlume();
        line?.Release();
    }
}

/// <summary>
/// Animates the air-dropped Kestrel (MQ-14 Saker) drone: tail and wings unfold, propeller spins, camera turret looks
/// around, laser beam shows, and fired rockets vanish.
/// </summary>
internal sealed class KestrelVisuals : MonoBehaviour
{
    private const float TailFrom = .4f, TailTo = 1.4f, SwivelFrom = .9f, SwivelTo = 1.7f;
    private const float StarboardFrom = SwivelTo, StarboardTo = 2.35f, PortFrom = StarboardTo, PortTo = 3f;
    private const float PropFrom = 2.8f, PropTo = 3.8f;
    private const float TailRun = 1.3f;
    internal const float PropRate = 3000f;
    private const float StowedStarboard = 9f;

    private const float YawLimit = 150f, PitchDown = -90f, PitchUp = 20f, RestSight = -25f, YawRate = 120f, PitchRate = 90f;
    private const float BeamWidth = .3f, DotSize = 2.5f, DotLift = 1.2f;
    private static readonly Vector3 Lens = new Vector3(.026f, .05f, .05f) * .01f;
    private static Material beamMaterial;
    private static bool warned;
    private static Transform fittedSledWing;
    private static readonly HashSet<WeaponMount> SledFitted = new HashSet<WeaponMount>();

    private Missile missile;
    private KestrelDrone drone;
    private Transform body, tail;
    private Vector3 tailRest, tailRun;
    private RigJoint wing, port, starboard, prop, turret, eye, canardL, canardR;
    private Transform[] stores;
    private LineRenderer line, dot;
    private float tailShown, propAngle, yaw, pitch, stowedStarboard, portUnfoldDeg;
    private int shownAmmo = -1;

    internal static KestrelVisuals Attach(Missile missile, KestrelDrone drone)
    {
        if (missile.TryGetComponent<KestrelVisuals>(out var view)) return view;
        view = missile.gameObject.AddComponent<KestrelVisuals>();
        view.Bind(missile, drone);
        return view;
    }

    internal static void FitMountedModel(WeaponMount mount)
    {
        if (mount == null || mount.jsonKey != VanguardKeys.KestrelMount || mount.prefab == null) return;
        if (StoreArt.Prefab(StoreArt.Saker) != null)
        {
            if (!SledFitted.Add(mount)) return;
            if (!mount.prefab.scene.IsValid()) mount.prefab = RuntimeStores.Template(mount.prefab, mount.prefab.name);
            MountedMissile station = mount.prefab.GetComponentInChildren<MountedMissile>(true);
            if (station == null) return;
            Transform old = station.transform.Find("VanguardVisual");
            if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);
            station.transform.localPosition = Vector3.zero;
            station.transform.localRotation = Quaternion.identity;
            GameObject art = StoreArt.Spawn(StoreArt.Saker, station.transform);
            if (art == null) return;
            art.name = "VanguardVisual";
            Transform rootTf = mount.prefab.transform;
            if (StoreArt.Bounds(rootTf, art.transform, out Bounds b))
                art.transform.position -= rootTf.up * b.min.y;
            Transform kite = StoreArt.Joint(art.transform, "Kite");
            if (kite != null)
            {
                Vector3 delta = kite.position - station.transform.position;
                station.transform.position += delta;
                art.transform.position -= delta;
            }
            AirframePrefabBank.SanitizeColorableMounts(mount.prefab);
            StationFitGate.Invalidate(mount);
            return;
        }
        Transform root = mount.prefab.transform;
        Transform joint = StoreArt.Joint(root, "WingOuterR");
        if (joint == null || joint.parent == null || fittedSledWing == joint) return;
        RigJoint.Of(joint, root.up).Turn(StowedStarboard);
        fittedSledWing = joint;
    }

    private void Bind(Missile glider, KestrelDrone brain)
    {
        missile = glider;
        drone = brain;
        body = glider.transform;
        Transform visual = body.Find("VanguardVisual");
        Transform[] parts = visual != null ? visual.GetComponentsInChildren<Transform>(true) : System.Array.Empty<Transform>();
        string missing = null;
        wing = RigJoint.Find(parts, "Wing", body.up, ref missing);
        port = RigJoint.Find(parts, "WingOuterL", body.up, ref missing);
        starboard = RigJoint.Find(parts, "WingOuterR", body.up, ref missing);
        prop = RigJoint.Find(parts, "Prop", body.forward, ref missing);
        turret = RigJoint.Find(parts, "Turret", body.up, ref missing);
        eye = RigJoint.Find(parts, "Eye", body.right, ref missing);
        string optionalMissing = null;
        canardL = RigJoint.Find(parts, "CanardL", body.up, ref optionalMissing);
        canardR = RigJoint.Find(parts, "CanardR", body.up, ref optionalMissing);
        bool isSaker = canardL.Valid || StoreArt.Prefab(StoreArt.Saker) != null;
        float slideM = isSaker ? RemoraCarrierRules.SakerTailSlideM : TailRun;
        stowedStarboard = isSaker ? 0f : StowedStarboard;
        portUnfoldDeg = isSaker ? -180f : 180f;
        stores = new Transform[KestrelProfile.Rounds];
        foreach (Transform part in parts)
        {
            if (part.name == "Tail" && part.parent != null && tail == null)
            {
                tail = part;
                tailRest = part.localPosition;
                tailRun = part.parent.InverseTransformVector(-body.forward * slideM);
            }
            else if (part.name == "StoreL0") stores[0] = part;
            else if (part.name == "StoreR0") stores[1] = part;
            else if (part.name == "StoreL1") stores[2] = part;
            else if (part.name == "StoreR1") stores[3] = part;
        }
        if (tail == null) missing = missing == null ? "Tail" : missing + ", Tail";
        if (missing != null && !warned)
        {
            warned = true;
            Plugin.Logger?.LogWarning("[Vanguard] KESTREL rig has no " + missing + ": those parts stay still");
        }
        SyncStores();
        Unfold(missile.timeSinceSpawn);
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            if (line != null) line.enabled = dot.enabled = false;
            enabled = false;
            return;
        }
        float age = missile.timeSinceSpawn, dt = Time.deltaTime;
        Unfold(age);
        Spin(age, dt);
        SyncStores();
        if (age >= PropTo) Aim(dt);
        Beam();
    }

    private static float Ease(float age, float from, float to) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, age));

    private void Unfold(float age)
    {
        float slide = Ease(age, TailFrom, TailTo);
        if (tail != null && slide != tailShown)
        {
            tailShown = slide;
            tail.localPosition = tailRest + tailRun * slide;
        }
        if (canardL.Valid) canardL.Turn(RemoraCarrierRules.SakerCanardFoldDeg * slide);
        if (canardR.Valid) canardR.Turn(-RemoraCarrierRules.SakerCanardFoldDeg * slide);
        wing.Turn(90f * Ease(age, SwivelFrom, SwivelTo));
        // Legacy Kestrel staggers the starboard folded panel by 9 deg; Saker's Z-stacked wings lie flush at 0 deg
        // and sweep both outer panels symmetrically forward clear of the pusher prop.
        starboard.Turn(Mathf.Lerp(stowedStarboard, 180f, Ease(age, StarboardFrom, StarboardTo)));
        port.Turn(portUnfoldDeg * Ease(age, PortFrom, PortTo));
    }

    private void SyncStores()
    {
        if (drone == null || stores == null) return;
        int ammo = drone.AmmoLeft;
        if (ammo == shownAmmo) return;
        shownAmmo = ammo;
        int fired = KestrelProfile.Rounds - ammo;
        for (int i = 0; i < stores.Length; i++)
            if (stores[i] != null) stores[i].gameObject.SetActive(i >= fired);
    }

    private void Spin(float age, float dt)
    {
        float run = Ease(age, PropFrom, PropTo);
        if (run <= 0f) return;
        propAngle = (propAngle + PropRate * run * dt) % 360f;
        prop.Turn(propAngle);
    }

    private void Aim(float dt)
    {
        if (turret.Part == null || eye.Part == null) return;
        Vector3 to = drone.LookPoint.ToLocalPosition() - turret.Part.position;
        if (to.sqrMagnitude < 1f) return;
        Vector3 sight = body.InverseTransformDirection(to.normalized);
        float yawWant = Mathf.Clamp(Mathf.Atan2(sight.x, sight.z) * Mathf.Rad2Deg, -YawLimit, YawLimit);
        float pitchWant = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(sight.y, -1f, 1f)) * Mathf.Rad2Deg, PitchDown, PitchUp) - RestSight;
        yaw = Mathf.MoveTowards(yaw, yawWant, YawRate * dt);
        pitch = Mathf.MoveTowards(pitch, pitchWant, PitchRate * dt);
        turret.Turn(yaw);
        eye.Turn(-pitch);
    }

    private void Beam()
    {
        Unit target = drone.Lased;
        if (target == null || target.disabled || eye.Part == null || GameManager.IsHeadless || (line == null && !MakeBeam()))
        {
            if (line != null) line.enabled = dot.enabled = false;
            return;
        }
        Vector3 from = body.InverseTransformPoint(eye.Part.TransformPoint(Lens));
        Vector3 to = body.InverseTransformPoint(target.transform.position + Vector3.up * DotLift);
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        dot.SetPosition(0, to);
        dot.SetPosition(1, to + new Vector3(.01f, .01f, .01f));
        line.enabled = dot.enabled = true;
    }

    private bool MakeBeam()
    {
        if (beamMaterial == null)
        {
            beamMaterial = VfxBuild.CreateAdditiveMaterial(new Color(.6f, .04f, .03f));
            if (beamMaterial == null) return false;
        }
        line = VfxBuild.CreateLine("KestrelLaser", body, beamMaterial, 2, false, BeamWidth, 0, false);
        line.widthCurve = AnimationCurve.Linear(0f, .25f, 1f, 1f);
        dot = VfxBuild.CreateLine("KestrelDot", body, beamMaterial, 2, false, DotSize, 8, false);
        return true;
    }
}

/// <summary>
/// Animates the CG-9 Hamilcar cargo glider: wings unfold, belly landing with dust and sparks, nose opens, the vehicle rolls
/// down the ramp; also gives the owner HUD notices.
/// </summary>
internal sealed class HamilcarVisuals : MonoBehaviour
{
    private const float ProbeSeconds = 0.2f;
    private const float SeenSlack = 0.3f;
    private const float HuskSink = 1f, HuskSinkSeconds = 3f;

    private const float Deck = 0.20f + HamilcarProfile.RestHeight, RampTop = 1.56f, RampFoot = RampTop + 0.97f * 0.985f;
    private const float WheelRadius = 0.324f;

    private static readonly string[] AxleNames = { "axle1", "axle2", "axle3" };
    private static bool warned;

    private Missile missile;
    private VanguardFlight flight;
    private Transform body, visual, payload;
    private Vector3 visualRest, payloadRest;
    private Quaternion payloadRestRot;
    private RigJoint outerL, outerR, visor, ramp, prop;
    private float propAngle;
    private readonly RigJoint[] axles = new RigJoint[AxleNames.Length];

    private float axleFront = 0.01f, axleRear = -0.01f;
    private float rolled, rollGround;
    private HamilcarPhase phase;
    private HamilcarPhase lastPhase = HamilcarPhase.Release;
    private float phaseAt, agl = 1000f, speed = HamilcarProfile.GlideSpeed, seenTime, nextProbe, nextHud;
    private float startDist = -1f, lastRange, lastPhaseAge, slideEmitAccum, nextStrobeAt;
    private GlobalPosition seenAt;
    private bool mine, flightShort;
    private string hudKey;
    private TrailRenderer trailL, trailR;
    private ParticleSystem slideDust, slideSparks, strobe;
    private Light bayLight;
    private AudioSource sfx;

    internal bool PayloadHidden { get; private set; }

    internal static HamilcarVisuals Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || missile.definition.jsonKey != VanguardKeys.Hamilcar) return null;
        if (missile.TryGetComponent<HamilcarVisuals>(out var view)) return view;
        view = missile.gameObject.AddComponent<HamilcarVisuals>();
        view.Bind(missile);
        return view;
    }

    private void Bind(Missile glider)
    {
        missile = glider;
        body = glider.transform;
        string missing = null;
        visual = body.Find("VanguardVisual");
        if (visual != null) visualRest = visual.localPosition;
        Transform[] parts = visual != null ? visual.GetComponentsInChildren<Transform>(true) : System.Array.Empty<Transform>();

        outerL = RigJoint.Find(parts, "WingOuterL", body.TransformDirection(HamilcarProfile.OuterAxisL), ref missing);
        outerR = RigJoint.Find(parts, "WingOuterR", body.TransformDirection(HamilcarProfile.OuterAxisR), ref missing);
        visor = RigJoint.Find(parts, "Visor", body.right, ref missing);
        ramp = RigJoint.Find(parts, "Ramp", body.right, ref missing);
        prop = RigJoint.Find(parts, "Prop", body.forward, ref missing);

        payload = body.Find("Payload");
        parts = payload != null ? payload.GetComponentsInChildren<Transform>(true) : System.Array.Empty<Transform>();
        if (payload != null)
        {
            payloadRest = payload.localPosition;
            payloadRestRot = payload.localRotation;
        }
        else missing = missing == null ? "Payload" : missing + ", Payload";
        for (int i = 0; i < axles.Length; i++)
        {
            axles[i] = RigJoint.Find(parts, AxleNames[i], body.right, ref missing);
            if (axles[i].Part == null) continue;
            float along = payload.InverseTransformPoint(axles[i].Part.position).z;
            axleFront = Mathf.Max(axleFront, along);
            axleRear = Mathf.Min(axleRear, along);
        }
        if (missing != null && !warned)
        {
            warned = true;
            Plugin.Logger?.LogWarning("[Vanguard] HAMILCAR rig has no " + missing + ": those parts stay still");
        }
        if (!Application.isBatchMode) SetupFx();

        Apply(HamilcarProfile.Pose(HamilcarPhase.Release, glider.timeSinceSpawn, 0f));
    }

    private void SetupFx()
    {
        trailL = CreateWingtipTrail(outerL.Part, "WingtipTrailL", -1f);
        trailR = CreateWingtipTrail(outerR.Part, "WingtipTrailR", 1f);

        var lightGo = new GameObject("CargoBayFloodlight");
        lightGo.transform.SetParent(body, false);
        lightGo.transform.localPosition = new Vector3(0f, 1.54f, 0.44f);
        bayLight = lightGo.AddComponent<Light>();
        bayLight.type = LightType.Point;
        bayLight.color = new Color(1f, 0.91f, 0.74f);
        bayLight.range = 5f;
        bayLight.intensity = 0f;
        bayLight.shadows = LightShadows.None;
        bayLight.enabled = false;

        sfx = body.gameObject.AddComponent<AudioSource>();
        sfx.spatialBlend = 1f;
        sfx.minDistance = 20f;
        sfx.maxDistance = 450f;
        sfx.rolloffMode = AudioRolloffMode.Logarithmic;
        sfx.dopplerLevel = 0f;
        sfx.playOnAwake = false;

        if (SmokeFx.Puff != null)
            slideDust = CreateParticleLayer("SlideDust", SmokeFx.Puff, 128, ParticleSystemSimulationSpace.World, ParticleSystemRenderMode.Billboard, -0.08f);
        if (GlowFx.Glow != null)
        {
            slideSparks = CreateParticleLayer("SlideSparks", GlowFx.Glow, 128, ParticleSystemSimulationSpace.World, ParticleSystemRenderMode.Stretch, 0.5f);
            var sr = slideSparks.GetComponent<ParticleSystemRenderer>();
            sr.lengthScale = 2.2f;
            sr.velocityScale = 0.04f;
            strobe = CreateParticleLayer("NavStrobe", GlowFx.Glow, 16, ParticleSystemSimulationSpace.Local, ParticleSystemRenderMode.Billboard, 0f);
        }
    }

    private TrailRenderer CreateWingtipTrail(Transform wingPart, string trailName, float side)
    {
        if (wingPart == null || SmokeFx.Puff == null) return null;
        Renderer[] renderers = wingPart.GetComponentsInChildren<Renderer>(true);
        bool found = false;
        float bestDot = float.MinValue;
        Vector3 bestWorld = Vector3.zero;
        Vector3 axis = body.right * side;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            Bounds b = renderers[i].bounds;
            Vector3 c = b.center, e = b.extents;
            for (int mask = 0; mask < 8; mask++)
            {
                Vector3 corner = new Vector3(
                    c.x + ((mask & 1) != 0 ? e.x : -e.x),
                    c.y + ((mask & 2) != 0 ? e.y : -e.y),
                    c.z + ((mask & 4) != 0 ? e.z : -e.z));
                float dot = Vector3.Dot(corner - body.position, axis);
                if (dot > bestDot) { bestDot = dot; bestWorld = corner; found = true; }
            }
        }
        if (!found) return null;
        var go = new GameObject(trailName);
        go.transform.SetParent(wingPart, false);
        go.transform.localPosition = wingPart.InverseTransformPoint(bestWorld - body.forward * 0.2f);
        var tr = go.AddComponent<TrailRenderer>();
        tr.time = 0.55f;
        tr.startWidth = 0.14f;
        tr.endWidth = 0.01f;
        tr.minVertexDistance = 0.8f;
        tr.sharedMaterial = SmokeFx.Puff;
        tr.generateLightingData = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(new Color(0.88f, 0.94f, 1f), 0f), new GradientColorKey(new Color(0.88f, 0.94f, 1f), 1f) },
            new[] { new GradientAlphaKey(0.35f, 0f), new GradientAlphaKey(0f, 1f) });
        tr.colorGradient = grad;
        tr.shadowCastingMode = ShadowCastingMode.Off;
        tr.receiveShadows = false;
        tr.emitting = false;
        return tr;
    }

    private ParticleSystem CreateParticleLayer(string layerName, Material mat, int budget,
        ParticleSystemSimulationSpace space, ParticleSystemRenderMode renderMode, float gravity)
    {
        ParticleSystem ps = VfxBuild.CreateParticles(layerName, body, mat, budget, space,
            loop: true, playOnAwake: false, gravity: gravity, emissionEnabled: false, shapeEnabled: false,
            culling: ParticleSystemCullingMode.PauseAndCatchup, renderMode: renderMode, maxParticleSize: 0.6f, minParticleSize: 0f);
        ps.gameObject.SetActive(true);
        ps.Play(false);
        return ps;
    }

    private void PlaySfx(string clipName, float volume)
    {
        if (sfx == null || Application.isBatchMode) return;
        AudioClip clip = SfxClips.Get(clipName);
        if (clip != null) sfx.PlayOneShot(clip, volume);
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            Gone();
            return;
        }
        float age = missile.timeSinceSpawn, phaseAge;
        if (flight == null) VanguardRegistry.TryGet(missile, out flight);
        if (flight != null)
        {
            flight.HamilcarState(out phase, out phaseAge, out float rangeToSpot, out flightShort, out _);
            if (startDist < 0f && rangeToSpot > HamilcarProfile.GateRange) startDist = rangeToSpot;
            lastRange = rangeToSpot;
        }
        else phaseAge = Observe(age);
        lastPhaseAge = phaseAge;

        if (phase != lastPhase)
        {
            if (lastPhase == HamilcarPhase.Release && phase == HamilcarPhase.Glide) PlaySfx("gear-lever", 0.6f);
            else if (phase == HamilcarPhase.Slide)
            {
                if (!Application.isBatchMode && GameAssets.i != null && GameAssets.i.contactDust != null)
                {
                    GameObject dust = Instantiate(GameAssets.i.contactDust, body.position, Quaternion.identity);
                    dust.SetActive(true);
                    Destroy(dust, 3.5f);
                }
                PlaySfx("hull-thud", 0.85f);
            }
            else if (phase == HamilcarPhase.Unload) PlaySfx("canopy-close", 0.75f);
            lastPhase = phase;
        }

        HamilcarPose pose = HamilcarProfile.Pose(phase, age, phaseAge);
        Apply(pose);
        UpdateFx(pose, phaseAge);
        if (phase == HamilcarPhase.Husk) Husk(phaseAge);
        if (Time.unscaledTime >= nextHud) Hud();
    }

    private void UpdateFx(HamilcarPose pose, float phaseAge)
    {
        float curSpeed = flight != null && missile.rb != null ? missile.rb.linearVelocity.magnitude : speed;
        bool emitTrails = pose.Fold < 0.05f && phase <= HamilcarPhase.Flare && curSpeed > 45f;
        if (trailL != null && trailL.emitting != emitTrails) trailL.emitting = emitTrails;
        if (trailR != null && trailR.emitting != emitTrails) trailR.emitting = emitTrails;

        if (bayLight != null)
        {
            float sink = phase == HamilcarPhase.Husk ? Mathf.InverseLerp(VanguardFlight.HamilcarHusk - HuskSinkSeconds, VanguardFlight.HamilcarHusk, phaseAge) : 0f;
            float intensity = 3.4f * pose.Visor * (1f - sink);
            bayLight.enabled = intensity > 0.02f;
            if (bayLight.enabled) bayLight.intensity = intensity;
        }

        if (strobe != null && phase <= HamilcarPhase.Flare && Time.time >= nextStrobeAt)
        {
            nextStrobeAt = Time.time + 1.6f;
            var localTail = new Vector3(0f, 0.9f, -1.8f);
            strobe.Emit(new ParticleSystem.EmitParams
            {
                position = localTail,
                startSize = 1.6f,
                startLifetime = 0.12f,
                startColor = new Color(1f, 0.85f, 0.55f, 0.35f),
            }, 1);
            strobe.Emit(new ParticleSystem.EmitParams
            {
                position = localTail,
                startSize = 0.45f,
                startLifetime = 0.12f,
                startColor = new Color(1f, 0.98f, 0.90f, 0.95f),
            }, 1);
        }

        if (phase == HamilcarPhase.Slide && !Application.isBatchMode)
        {
            slideEmitAccum += Time.deltaTime * curSpeed;
            int steps = Mathf.Min(6, (int)(slideEmitAccum / 1.2f));
            if (steps > 0)
            {
                slideEmitAccum -= steps * 1.2f;
                Vector3 keel = body.position - body.forward * 1.2f + Vector3.up * 0.2f;
                for (int s = 0; s < steps; s++)
                {
                    if (slideDust != null && curSpeed > 1.5f)
                        slideDust.Emit(new ParticleSystem.EmitParams
                        {
                            position = keel + body.right * UnityEngine.Random.Range(-0.8f, 0.8f),
                            velocity = -body.forward * (curSpeed * 0.15f) + Vector3.up * 1.4f + body.right * UnityEngine.Random.Range(-1.2f, 1.2f),
                            startSize = UnityEngine.Random.Range(1.6f, 2.8f),
                            startLifetime = UnityEngine.Random.Range(1.0f, 1.6f),
                            startColor = new Color(0.58f, 0.52f, 0.43f, 0.55f),
                        }, 1);
                    if (slideSparks != null && curSpeed > 6f)
                        for (int k = 0; k < 2; k++)
                            slideSparks.Emit(new ParticleSystem.EmitParams
                            {
                                position = keel + body.right * UnityEngine.Random.Range(-0.4f, 0.4f),
                                velocity = -body.forward * (curSpeed * 0.45f) + Vector3.up * UnityEngine.Random.Range(1.5f, 4.5f) + body.right * UnityEngine.Random.Range(-3f, 3f),
                                startSize = UnityEngine.Random.Range(0.08f, 0.15f),
                                startLifetime = UnityEngine.Random.Range(0.28f, 0.55f),
                                startColor = new Color(1f, 0.72f, 0.28f, 1f),
                            }, 1);
                }
            }
        }
    }

    private float Observe(float age)
    {
        float now = Time.time;
        if (phase < HamilcarPhase.Unload && now >= nextProbe)
        {
            nextProbe = now + ProbeSeconds;
            GlobalPosition here = missile.GlobalPosition();
            if (seenTime > 0f) speed = (here - seenAt).magnitude / (now - seenTime);
            seenAt = here;
            seenTime = now;
            Vector3 at = body.position;
            bool ground = Physics.Raycast(at + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 3000f, (int)PhysicsLayers.StaticsMask) &&
                hit.point.y > Datum.LocalSeaY;
            agl = at.y - (ground ? hit.point.y : Datum.LocalSeaY);
        }

        float height = speed <= SeenSlack && agl < HamilcarProfile.FlareHeight ? 0f : agl - SeenSlack;
        float distance = height > HamilcarProfile.GateHeight - 2f ? HamilcarProfile.GateRange + 1f
            : height > HamilcarProfile.FlareHeight - 0.5f ? HamilcarProfile.FlareRange + 1f : 0f;
        HamilcarPhase next = HamilcarProfile.Next(phase, age, distance, height, speed - SeenSlack, age - phaseAt, true);
        if (next != phase)
        {
            phase = next;
            phaseAt = age;
        }
        return age - phaseAt;
    }

    private void Apply(HamilcarPose pose)
    {
        outerL.Turn(HamilcarProfile.OuterStow * pose.Fold);
        outerR.Turn(HamilcarProfile.OuterStow * pose.Fold);
        visor.Turn(-85f * pose.Visor);
        ramp.Turn(100f * pose.Ramp);

        if (pose.Spin > 0f) prop.Turn(propAngle = Mathf.Repeat(propAngle + HamilcarProfile.PropRpm * 6f * pose.Spin * Time.deltaTime, 360f));
        Roll(pose.Roll * HamilcarProfile.RollOff);
    }

    private float Track(float t) =>
        Deck * (1f - Mathf.InverseLerp(RampTop, RampFoot, t)) + rollGround * Mathf.InverseLerp(RampFoot, HamilcarProfile.RollOff, t);

    private void Roll(float metres)
    {
        if (metres == rolled || payload == null) return;
        if (rolled == 0f)
        {
            Vector3 end = body.TransformPoint(payloadRest + Vector3.forward * HamilcarProfile.RollOff);
            if (Physics.Raycast(end + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 12f, (int)PhysicsLayers.StaticsMask))
                rollGround = Mathf.Clamp(body.InverseTransformPoint(hit.point).y + HamilcarProfile.RestHeight, -1f, 1f);
        }
        rolled = metres;
        float front = Track(metres + axleFront), rear = Track(metres + axleRear), span = axleFront - axleRear;
        payload.SetLocalPositionAndRotation(payloadRest + new Vector3(0f, Mathf.LerpUnclamped(rear, front, -axleRear / span) - Deck, metres), Quaternion.LookRotation(new Vector3(0f, front - rear, span)) * payloadRestRot);
        float spin = metres / WheelRadius * Mathf.Rad2Deg;
        for (int i = 0; i < axles.Length; i++) axles[i].Turn(spin);
    }

    private void Husk(float husked)
    {
        if (!PayloadHidden)
        {
            PayloadHidden = true;
            if (payload != null) payload.gameObject.SetActive(false);
            if (mine) HamilcarHud.Notice(HudTone.Info, HamilcarProfile.DownText, HamilcarProfile.DownDetail);
        }

        float sink = Mathf.InverseLerp(VanguardFlight.HamilcarHusk - HuskSinkSeconds, VanguardFlight.HamilcarHusk, husked);
        if (sink > 0f && visual != null) visual.localPosition = visualRest + body.InverseTransformVector(Vector3.down * (HuskSink * sink));
    }

    private void Hud()
    {
        nextHud = Time.unscaledTime + ProbeSeconds;
        mine = GameManager.GetLocalAircraft(out Aircraft me) && me != null && me.Player != null && missile.owner == me && missile.persistentID.Id != 0;
        if (!mine) return;
        GlobalPosition here = missile.GlobalPosition();
        if (hudKey == null)
        {
            hudKey = missile.persistentID.Id.ToString();
            ShortNotice(here);
        }
        if (phase < HamilcarPhase.Husk)
        {
            float progress = HamilcarProfile.HudProgress(phase, flight != null ? lastRange : 0f, flight != null ? startDist : 0f, lastPhaseAge);
            HamilcarHud.Held(hudKey, FastMath.Distance(here, me.GlobalPosition()), phase, progress);
        }
    }

    private void ShortNotice(GlobalPosition here)
    {
        if (!UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || target == null) return;
        Vector3 from = here.AsVector3(), aim = target.GlobalPosition().AsVector3();
        Vector3 centre = HamilcarProfile.Centre(from, aim, HamilcarProfile.Reach(from.y - aim.y), out bool isShort);
        if (flight != null ? flightShort : isShort)
            HamilcarHud.Notice(HudTone.Caution, HamilcarProfile.ShortText,
                HamilcarProfile.ShortDetail(new Vector2(aim.x - centre.x, aim.z - centre.z).magnitude));
    }

    private void Gone()
    {
        enabled = false;
        if (!mine) return;
        if (flight != null) flight.HamilcarState(out phase, out _, out _, out _, out _);
        if (phase == HamilcarPhase.Husk) return;

        bool gaveUp = flight != null ? phase == HamilcarPhase.Lost
            : phase < HamilcarPhase.Slide && Mathf.Abs(agl - HamilcarProfile.LostHeight) < 6f;
        HamilcarHud.Notice(HudTone.Warning, HamilcarProfile.LostText, HamilcarProfile.LostDetail(!gaveUp));
    }
}

/// <summary>Draws the short, fading streak of an RG-12 Lance railgun shot between two points sent by the host, reusing a small pool of lines.</summary>
[DefaultExecutionOrder(1000)]
internal sealed class LanceFxPlayer : MonoBehaviour, ISceneService
{
    private const float Seconds = 0.45f;
    private const int Pool = 4;
    private static readonly int BaseColor = ShaderIds.BaseColor;
    private static readonly int Color0 = ShaderIds.Color;
    private static LanceFxPlayer instance;

    private sealed class BeamLine
    {
        public LineRenderer Line;
        public GlobalPosition A, B;
        public float At = -99f;
    }

    private readonly List<BeamLine> beams = new List<BeamLine>(Pool);
    private Material material;
    private MaterialPropertyBlock block;
    private int next;

    private void Awake() => instance = this;

    private void OnDestroy()
    {
        ResetForScene();
        if (instance == this) instance = null;
    }

    public void ResetForScene()
    {
        foreach (BeamLine beam in beams)
            if (beam.Line != null) Destroy(beam.Line.gameObject);
        beams.Clear();
        if (material != null) Destroy(material);
        material = null;
    }

    public static void Beam(GlobalPosition a, GlobalPosition b)
    {
        if (instance != null && !GameManager.IsHeadless) instance.Add(a, b);
    }

    private void Add(GlobalPosition a, GlobalPosition b)
    {
        if (material == null)
        {
            material = VfxBuild.CreateAdditiveMaterial();
            if (material == null) return;
            block = new MaterialPropertyBlock();
        }
        BeamLine beam;
        if (beams.Count < Pool)
            beams.Add(beam = new BeamLine { Line = VfxBuild.CreateLine("LanceBeam", transform, material, 2, worldSpace: true) });
        else beam = beams[next++ % Pool];
        beam.A = a;
        beam.B = b;
        beam.At = Time.time;
        beam.Line.enabled = true;
    }

    internal static void MakeAdditive(Material m)
    {
        if (!m.shader.name.StartsWith("Universal Render Pipeline", System.StringComparison.Ordinal)) return;
        m.SetFloat(ShaderIds.Surface, 1f);
        m.SetFloat(ShaderIds.Blend, 2f);
        m.SetFloat(ShaderIds.SrcBlend, (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat(ShaderIds.DstBlend, (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat(ShaderIds.ZWrite, 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    private void LateUpdate()
    {
        float now = Time.time;
        foreach (BeamLine beam in beams)
        {
            if (beam.Line == null || !beam.Line.enabled) continue;
            float t = (now - beam.At) / Seconds;
            if (t >= 1f)
            {
                beam.Line.enabled = false;
                continue;
            }
            float alpha = (1f - t) * (1f - t);
            beam.Line.SetPosition(0, beam.A.ToLocalPosition());
            beam.Line.SetPosition(1, beam.B.ToLocalPosition());
            beam.Line.startWidth = 0.35f * (1f - 0.5f * t);
            beam.Line.endWidth = 0.05f;

            var color = new Color(0.9f * 2.5f * alpha, 1.1f * 2.5f * alpha, 1.3f * 2.5f * alpha, alpha);
            block.SetColor(BaseColor, color);
            block.SetColor(Color0, color);
            beam.Line.SetPropertyBlock(block);
        }
    }
}

/// <summary>
/// Animates the RG-12 Lance railgun pod itself: glowing charge strips, barrel recoil, muzzle flash and the rising whine
/// while it charges, but only near the camera.
/// </summary>
internal sealed class LancePodView : MonoBehaviour
{
    private const float ViewRange = 1500f;
    private const float WhineRange = 800f;
    private const float FlashSeconds = 0.08f;
    private static readonly int EmissionColor = ShaderIds.EmissionColor;
    private static readonly Color Cyan = new Color(0.25f, 0.85f, 1f);
    private static readonly Color Orange = new Color(1f, 0.45f, 0.1f);
    private static readonly Color FaultColor = new Color(0.95f, 0.16f, 0.08f);
    private static AudioClip whineClip;

    private LancePod pod;
    private Transform mount, barrel, muzzle;
    private Vector3 barrelRest;
    private readonly Renderer[][] strips = new Renderer[LancePose.Strips][];
    private readonly float[] pushed = new float[LancePose.Strips];
    private float pushedBlend = -1f;
    private bool pushedFault;
    private MaterialPropertyBlock block;
    private bool idle = true;
    private Light flash;
    private float flashAt = -99f, flashPower;
    private AudioSource whine;
    private AudioSource weaponAudio;
    private string voiceId;
    private bool loopActive;

    public static LancePodView Attach(LancePod pod)
    {
        Transform visual = null;
        for (Transform t = pod.Gun.transform; t != null && visual == null; t = t.parent) visual = t.Find("VanguardVisual");
        if (visual == null) return null;
        var view = pod.Gun.gameObject.AddComponent<LancePodView>();
        view.pod = pod;
        view.mount = visual.parent;
        view.Find(visual);
        view.BuildFlash();
        return view;
    }

    private void BuildFlash()
    {
        var go = new GameObject("LanceFlash");
        go.transform.SetParent(transform, false);
        flash = go.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = new Color(0.7f, 0.85f, 1f);
        flash.range = 30f;
        flash.shadows = LightShadows.None;
        flash.enabled = false;
    }

    private void Find(Transform visual)
    {
        var joints = new Transform[LancePose.Strips];
        foreach (Transform t in visual.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Barrel") barrel = t;
            else if (t.name == "Muzzle") muzzle = t;
            else if (t.name.Length == 7 && t.name.StartsWith("Charge") && t.name[6] >= '0' && t.name[6] < '0' + LancePose.Strips)
                joints[t.name[6] - '0'] = t;
        }
        var missing = new List<string>();
        if (barrel == null) missing.Add("Barrel");
        else barrelRest = barrel.localPosition;
        for (int i = 0; i < strips.Length; i++)
        {
            strips[i] = joints[i] == null ? System.Array.Empty<Renderer>() : GlowRenderers(joints[i]);
            if (strips[i].Length == 0) missing.Add("Charge" + i);
        }
        if (missing.Count > 0) Plugin.Logger?.LogWarning("LANCE view: no " + string.Join(", ", missing) + " on " + visual.parent.name + "; those parts stay static.");
    }

    private static Renderer[] GlowRenderers(Transform joint)
    {
        var found = new List<Renderer>();
        foreach (Renderer r in joint.GetComponentsInChildren<Renderer>(true))
            if (r.name.StartsWith("Glow") || (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Vanguard_Glow"))) found.Add(r);
        return found.ToArray();
    }

    public void PlayShot(float power)
    {
        flashAt = Time.time;
        flashPower = power;
        if (flash == null) BuildFlash();
        Vector3 forward = mount != null ? mount.forward : transform.forward;
        flash.transform.position = (muzzle != null ? muzzle.position : transform.position + forward * 3f) + forward;
    }

    private void LateUpdate()
    {
        if (pod == null || pod.Gun == null)
        {
            Destroy(this);
            return;
        }
        float now = Time.time;
        LanceLook look = pod.Look(now);
        bool active = look.Charging || look.Recharge01 >= 0f || look.Heat > 0.05f || (look.SinceShot >= 0f && look.SinceShot < 6f);
        if (!active && idle) return;
        CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
        if (camera != null && (camera.transform.position - transform.position).sqrMagnitude > ViewRange * ViewRange)
        {
            if (!idle) Rest();
            return;
        }
        if (!active)
        {
            Rest();
            return;
        }
        idle = false;
        PushBarrel(look);
        PushStrips(look, now);
        PushFlash(now);
        PushWhine(look);
    }

    private void PushBarrel(LanceLook look)
    {
        if (barrel == null) return;
        float back = LancePose.BarrelOffset(look.SinceShot, look.LastPower);
        Vector3 forward = mount != null ? mount.forward : transform.forward;
        barrel.localPosition = barrelRest + barrel.parent.InverseTransformVector(-forward * back);
    }

    private void PushStrips(LanceLook look, float now)
    {
        block ??= new MaterialPropertyBlock();
        float blend = LancePose.HeatBlend(look.Heat);

        bool blendMoved = Mathf.Abs(blend - pushedBlend) >= 0.02f || pushedFault != look.Fault;
        Color tint = look.Fault ? FaultColor : Color.Lerp(Cyan, Orange, blend);
        for (int i = 0; i < strips.Length; i++)
        {
            float value = Mathf.Max(LancePose.StripIntensity(i, look.Charge, look.Charging, now, look.SinceShot, look.LastPower, look.Recharge01), 0.3f);
            if (Mathf.Abs(value - pushed[i]) < 0.02f && !blendMoved) continue;
            pushed[i] = value;
            VfxBuild.SetPropertyColor(strips[i], block, EmissionColor, tint * value);
        }
        if (blendMoved)
        {
            pushedBlend = blend;
            pushedFault = look.Fault;
        }
    }

    private void PushFlash(float now)
    {
        if (flash == null) return;
        float age = now - flashAt;
        if (age >= FlashSeconds)
        {
            flash.enabled = false;
            return;
        }
        float peak = 2f + 8f * flashPower;
        flash.intensity = age < 0.03f ? peak : peak * (1f - (age - 0.03f) / (FlashSeconds - 0.03f));
        flash.enabled = true;
    }

    private void PushWhine(LanceLook look)
    {
        if (!look.Charging || look.Charge < 0.02f)
        {
            StopWhine();
            return;
        }
        bool mine = pod.Owner && pod.Aircraft.Player != null && GameManager.GetLocalAircraft(out Aircraft me) && me == pod.Aircraft;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        Camera listener = cameras != null && cameras.mainCamera != null ? cameras.mainCamera : Camera.main;
        if (!mine && (listener == null || (listener.transform.position - transform.position).sqrMagnitude >= WhineRange * WhineRange))
        {
            StopWhine();
            return;
        }
        if (whine == null)
        {
            if (whineClip == null) whineClip = SfxClips.Get("lance-charge");
            if (whineClip == null) return;
            voiceId = "lance-charge-" + GetInstanceID();
            var go = new GameObject("LanceWhine");
            go.transform.SetParent(transform, false);
            whine = go.AddComponent<AudioSource>();
            whine.clip = whineClip;
            whine.loop = true;
            whine.playOnAwake = false;
            whine.dopplerLevel = 0f;
            whine.minDistance = 20f;
            whine.maxDistance = WhineRange;
            whine.rolloffMode = AudioRolloffMode.Linear;

            weaponAudio = pod.Gun.GetComponent<AudioSource>();
        }
        AudioMixerGroup group = weaponAudio != null ? weaponAudio.outputAudioMixerGroup : null;
        if (group == null && SoundManager.i != null) group = SoundManager.i.EffectsMixer;
        if (group == null) { StopWhine(); return; }
        if (whine.outputAudioMixerGroup != group) whine.outputAudioMixerGroup = group;
        whine.spatialBlend = mine ? 0f : 1f;
        whine.pitch = 0.55f + 1.65f * look.Charge;
        whine.volume = 0.25f + 0.35f * look.Charge;
        if (!whine.isPlaying && whine.outputAudioMixerGroup != null && FxVoiceBus.TryStartLoop(voiceId))
        {
            loopActive = true;
            whine.Play();
        }
    }

    private void Rest()
    {
        idle = true;
        pushedBlend = -1f;
        for (int i = 0; i < strips.Length; i++)
        {
            pushed[i] = 0f;
            foreach (Renderer r in strips[i])
                if (r != null) r.SetPropertyBlock(null);
        }
        if (barrel != null) barrel.localPosition = barrelRest;
        if (flash != null) flash.enabled = false;
        StopWhine();
    }

    private void OnDisable()
    {
        StopWhine();
    }

    private void StopWhine()
    {
        if (whine != null) whine.Stop();
        if (loopActive) FxVoiceBus.EndLoop(voiceId);
        loopActive = false;
    }

    private void OnDestroy() => StopWhine();
}
