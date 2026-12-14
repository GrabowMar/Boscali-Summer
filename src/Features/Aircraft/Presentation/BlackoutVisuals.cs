using System.Collections.Generic;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal sealed class BlackoutVisuals : MonoBehaviour
{
    private const string Channel = "vg.blackout";
    private static readonly Dictionary<uint, BlackoutVisuals> Active = new Dictionary<uint, BlackoutVisuals>();
    private static Material filamentMaterial;
    private static Material sparkMaterial;

    private uint id;
    private float expiresAt;
    private ParticleSystem filaments;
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
        fx.BuildParticles(radius, remainingS);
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
                    inside ? "GRAPHITE SHORT — ELECTRONICS JAMMED" : "BLACKOUT CLOUD DEPLOYED",
                    inside ? "EXIT 350 M FILAMENT ZONE" : "350 M FILAMENT SHORT · 30 S");
            }
        }
    }

    private void BuildParticles(float radius, float duration)
    {
        if (filamentMaterial == null)
        {
            Shader shader = VfxBuild.FindUnlitShader();
            if (shader != null)
                filamentMaterial = new Material(shader) { name = "BlackoutFilaments", color = new Color(0.08f, 0.09f, 0.11f, 0.85f) };
        }
        if (sparkMaterial == null)
            sparkMaterial = VfxBuild.CreateAdditiveMaterial(new Color(0.55f, 0.82f, 1f, 0.9f));

        if (filamentMaterial != null)
        {
            filaments = VfxBuild.CreateParticles("BlackoutFilaments", transform, filamentMaterial, 220,
                ParticleSystemSimulationSpace.World, loop: true, playOnAwake: false, gravity: 0.04f,
                emissionEnabled: true, shapeEnabled: true);
            ParticleSystem.MainModule main = filaments.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 12f);
            main.startSize = new ParticleSystem.MinMaxCurve(3.5f, 8.5f);
            main.startColor = new Color(0.08f, 0.09f, 0.12f, 0.8f);
            ParticleSystem.EmissionModule emission = filaments.emission;
            emission.rateOverTime = 24f;
            ParticleSystem.ShapeModule shape = filaments.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius * 0.65f;
            filaments.gameObject.SetActive(true);
            filaments.Play();
        }

        if (sparkMaterial != null)
        {
            sparks = VfxBuild.CreateParticles("BlackoutSparks", transform, sparkMaterial, 80,
                ParticleSystemSimulationSpace.World, loop: true, playOnAwake: false, gravity: 0.02f,
                emissionEnabled: true, shapeEnabled: true);
            ParticleSystem.MainModule main = sparks.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(4f, 11f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.45f, 0.85f, 1f, 0.95f), new Color(1f, 0.8f, 0.35f, 0.9f));
            ParticleSystem.EmissionModule emission = sparks.emission;
            emission.rateOverTime = 14f;
            ParticleSystem.ShapeModule shape = sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius * 0.72f;
            sparks.gameObject.SetActive(true);
            sparks.Play();
        }
        _ = duration;
    }

    private void Update()
    {
        if (Time.time < expiresAt) return;
        if (filaments != null) filaments.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (sparks != null) sparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        Active.Remove(id);
        Destroy(gameObject, 3f);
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
