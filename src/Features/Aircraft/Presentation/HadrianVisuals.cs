using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal static class HadrianHud
{
    private const string Owner = "vanguard.hadrian";
    private const string Channel = "vg.hadrian";

    public static void Held(string key, float metres, HadrianPhase phase, float progress = 0f)
    {
        if (Board())
            VanguardHudFeeds.Acquire(Owner, Channel, key)?.Set(
                HudTone.Info,
                HadrianProfile.HudText(metres),
                HadrianProfile.HudDetail(phase),
                progress);
    }

    public static void Notice(HudTone tone, string text, string detail)
    {
        if (Board()) HudBus.Notice(Channel, tone, text, detail);
    }

    private static bool Board()
    {
        if (!HudBus.Bound) return false;
        VanguardHudFeeds.DeclareChannel(Channel, "FENRIR");
        return true;
    }
}

/// <summary>
/// Presentation &amp; VFX rig for VG_Hadrian (clip-on glide-wing + parachute drop of Q-UGV-4 Fenrir).
/// Unfolds clip-on wings on release, detaches WingKit as tumbling debris at Separate -> Chute,
/// blooms cruciform parachute canopy while extending Fenrir's 4 legs to landing brace,
/// executes shock-absorbing 4-leg squat &amp; parachute cut-away on Touchdown, and drives HadrianHud.
/// </summary>
internal sealed class HadrianVisuals : MonoBehaviour
{
    private const float ProbeSeconds = 0.2f;
    private const float WingStowYawDeg = 82f;
    // Carriage: the fins fold flat inboard about the boom axis; the right one stops 10 deg higher and stacks over the left.
    internal const float TailStowRollLDeg = 115f;
    internal const float TailStowRollRDeg = 105f;
    private const float WingKitDebrisLife = 10f;
    private const float ChuteDebrisLife = 8f;

    private static Material fallbackCanopyMat;
    private static Material fallbackRiserMat;

    private Missile missile;
    private Transform body;
    private Transform wingKit;
    private Transform parachute;
    private Vector3 chuteUp, chuteRestScale, chuteSwayAxis;
    private Quaternion chuteRestRot;
    private RobodogGaitRig payloadRig;
    private RigJoint wingL, wingR, tailL, tailR;
    private AudioSource sfx;

    private HadrianPhase phase;
    private HadrianPhase lastPhase = HadrianPhase.Release;
    private float phaseAt;
    private float agl = 1000f;
    private float observedSpeed = HadrianProfile.GlideSpeed;
    private float seenTime;
    private float nextProbe;
    private float nextHud;
    private float startDist = -1f;
    private float lastRange;
    private float lastPhaseAge;
    private GlobalPosition seenAt;
    private bool mine;
    private bool flightShort;
    private bool wingKitDetached;
    private bool chuteCut;
    private bool touchdownFxPlayed;
    private string hudKey;

    internal static HadrianVisuals Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || missile.definition.jsonKey != VanguardKeys.Hadrian) return null;

        // Defensive guard: HamilcarVisuals currently gates on RoleOf == Lander before Vanguard2GroundWiring.AttachMissile runs.
        // Remove it immediately so HamilcarVisuals never runs LateUpdate or posts Hamilcar HUD notices for Hadrian.
        if (missile.TryGetComponent(out HamilcarVisuals staleHamilcar))
        {
            staleHamilcar.enabled = false;
            Destroy(staleHamilcar);
            CleanupStaleHamilcarFx(missile.transform);
        }

        if (missile.TryGetComponent(out HadrianVisuals existing)) return existing;
        HadrianVisuals view = missile.gameObject.AddComponent<HadrianVisuals>();
        view.Bind(missile);
        return view;
    }

    private static void CleanupStaleHamilcarFx(Transform root)
    {
        string[] staleNames = { "CargoBayFloodlight", "SlideDust", "SlideSparks", "NavStrobe" };
        for (int i = 0; i < staleNames.Length; i++)
        {
            Transform child = root.Find(staleNames[i]);
            if (child != null) Destroy(child.gameObject);
        }
    }

    private void Bind(Missile drop)
    {
        missile = drop;
        body = drop.transform;
        Transform visual = body.Find("VanguardVisual");
        Transform chutePack = null;
        if (visual != null)
        {
            Transform[] parts = visual.GetComponentsInChildren<Transform>(true);
            wingKit = FindNamed(parts, "WingKit");
            chutePack = FindNamed(parts, "ChutePack");
            parachute = FindNamed(parts, "Parachute");

            wingL = RigJoint.Of(FindNamed(parts, "WingL"), body.up);
            wingR = RigJoint.Of(FindNamed(parts, "WingR"), body.up);
            tailL = RigJoint.Of(FindNamed(parts, "TailL"), body.forward);
            tailR = RigJoint.Of(FindNamed(parts, "TailR"), body.forward);

            if (parachute == null && !Application.isBatchMode)
                parachute = BuildProceduralParachute(chutePack != null ? chutePack : visual);
            if (parachute != null)
            {
                parachute.gameObject.SetActive(false);
                // Bundle joints keep Blender's axes: grow along the store's up, sway about its forward.
                Vector3 up = parachute.InverseTransformDirection(body.up);
                chuteUp = new Vector3(Mathf.Abs(up.x), Mathf.Abs(up.y), Mathf.Abs(up.z));
                chuteRestScale = parachute.localScale;
                chuteRestRot = parachute.localRotation;
                chuteSwayAxis = parachute.parent.InverseTransformDirection(body.forward);
            }
        }

        Transform payload = body.Find("Payload");
        if (payload != null)
        {
            payloadRig = RobodogGaitRig.AttachExternal(payload);
            // The pack stays on the dog when the kit goes: ride the chassis from the stowed crouch the art is built around.
            Transform chassis = chutePack != null ? FindNamed(payload.GetComponentsInChildren<Transform>(true), "ChassisBody") : null;
            if (chassis != null)
            {
                payloadRig.ApplyExternalPose(RobodogGaitDomain.StowedCrouchPose());
                chutePack.SetParent(chassis, true);
            }
        }

        if (!Application.isBatchMode)
        {
            sfx = body.gameObject.AddComponent<AudioSource>();
            sfx.spatialBlend = 1f;
            sfx.minDistance = 15f;
            sfx.maxDistance = 350f;
            sfx.rolloffMode = AudioRolloffMode.Logarithmic;
            sfx.dopplerLevel = 0f;
            sfx.playOnAwake = false;
        }

        Apply(HadrianProfile.Pose(HadrianPhase.Release, drop.timeSinceSpawn, 0f));
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            Gone();
            return;
        }

        float age = missile.timeSinceSpawn;
        float phaseAge;
        bool authoritative = HadrianController.TryGetState(missile, out HadrianPhase authPhase, out float authPhaseAge,
            out float rangeToDrop, out float authAgl, out bool authShort, out _);
        if (authoritative)
        {
            phase = authPhase;
            phaseAge = authPhaseAge;
            agl = authAgl;
            flightShort = authShort;
            if (startDist < 0f && rangeToDrop > HadrianProfile.SeparateRange) startDist = rangeToDrop;
            lastRange = rangeToDrop;
        }
        else
        {
            phaseAge = ObserveRemote(age);
        }
        lastPhaseAge = phaseAge;

        if (phase != lastPhase)
        {
            OnPhaseChanged(lastPhase, phase);
            lastPhase = phase;
        }

        HadrianPose pose = HadrianProfile.Pose(phase, age, phaseAge);
        Apply(pose);

        if (Time.unscaledTime >= nextHud) UpdateHud(authoritative);
    }

    private void OnPhaseChanged(HadrianPhase from, HadrianPhase to)
    {
        if (from == HadrianPhase.Release && to == HadrianPhase.Glide)
        {
            PlaySfx("gear-lever", 0.55f);
        }
        else if (to == HadrianPhase.Chute)
        {
            PlaySfx("canopy-close", 0.75f);
        }
        else if (to == HadrianPhase.Touchdown && !touchdownFxPlayed)
        {
            touchdownFxPlayed = true;
            PlaySfx("hull-thud", 0.8f);
            if (!Application.isBatchMode && GameAssets.i != null && GameAssets.i.contactDust != null)
            {
                GameObject dust = Instantiate(GameAssets.i.contactDust, body.position, Quaternion.identity);
                dust.SetActive(true);
                Destroy(dust, 3f);
            }
        }
    }

    private void Apply(in HadrianPose pose)
    {
        if (!wingKitDetached)
        {
            wingL.Turn(-WingStowYawDeg * pose.Fold);
            wingR.Turn(WingStowYawDeg * pose.Fold);
            tailL.Turn(-TailStowRollLDeg * pose.Fold);
            tailR.Turn(TailStowRollRDeg * pose.Fold);
        }

        if (pose.WingKitDetached && !wingKitDetached)
            DetachWingKit();

        if (parachute != null && !chuteCut)
        {
            bool showChute = pose.ParachuteDeploy > 0.01f;
            if (parachute.gameObject.activeSelf != showChute) parachute.gameObject.SetActive(showChute);
            if (showChute)
            {
                float s = Mathf.Lerp(0.08f, 1f, pose.ParachuteDeploy);
                float width = Mathf.Lerp(0.25f, 1f, pose.ParachuteDeploy);
                parachute.localScale = Vector3.Scale(chuteRestScale, Vector3.one * width + chuteUp * (s - width));
                float sway = Mathf.Sin(Time.time * 2.4f) * 3.5f * (1f - pose.Squat);
                parachute.localRotation = Quaternion.AngleAxis(sway, chuteSwayAxis) * chuteRestRot;
            }
        }

        if (pose.ChuteCut && !chuteCut)
            CutParachute();

        if (payloadRig != null)
        {
            if (phase == HadrianPhase.Touchdown || phase == HadrianPhase.Done)
                payloadRig.ApplyExternalPose(RobodogGaitDomain.LandingSquatPose(pose.Squat));
            else if (pose.LegExtend > 0.001f)
                payloadRig.ApplyExternalPose(RobodogGaitDomain.ChuteBracePose(pose.LegExtend));
            else
                payloadRig.ApplyExternalPose(RobodogGaitDomain.StowedCrouchPose());
        }
    }

    private void DetachWingKit()
    {
        wingKitDetached = true;
        if (wingKit == null || Application.isBatchMode || Datum.origin == null) return;
        Vector3 vel = missile.rb != null ? missile.rb.linearVelocity : body.forward * HadrianProfile.SeparateSpeed;
        VfxBuild.DetachDebris(
            wingKit,
            mass: 35f,
            drag: 0.9f,
            angularDrag: 0.45f,
            velocity: vel * 0.65f + Vector3.up * 6f - body.forward * 5f,
            angularVelocity: new Vector3(Random.Range(-2f, 2f), Random.Range(-3f, 3f), Random.Range(-5f, 5f)),
            lifetime: WingKitDebrisLife,
            checkLodGroup: false);
        wingKit = null;
    }

    private void CutParachute()
    {
        chuteCut = true;
        if (parachute == null || Application.isBatchMode || Datum.origin == null) return;
        parachute.gameObject.SetActive(true);
        VfxBuild.DetachDebris(
            parachute,
            mass: 4f,
            drag: 3.4f,
            angularDrag: 1.2f,
            velocity: Vector3.up * 2.5f + body.right * 3.2f - body.forward * 1.5f,
            angularVelocity: new Vector3(0.4f, 0.9f, 0.6f),
            lifetime: ChuteDebrisLife,
            checkLodGroup: false);
        parachute = null;
    }

    private float ObserveRemote(float age)
    {
        float now = Time.time;
        if (phase < HadrianPhase.Touchdown && now >= nextProbe)
        {
            nextProbe = now + ProbeSeconds;
            GlobalPosition here = missile.GlobalPosition();
            if (seenTime > 0f)
            {
                float dt = now - seenTime;
                if (dt > 1e-3f) observedSpeed = (here - seenAt).magnitude / dt;
            }
            seenAt = here;
            seenTime = now;
            Vector3 at = body.position;
            bool ground = Physics.Raycast(at + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 3000f, (int)PhysicsLayers.StaticsMask) &&
                hit.point.y > Datum.LocalSeaY;
            agl = at.y - (ground ? hit.point.y : Datum.LocalSeaY);
        }

        HadrianPhase next = phase;
        switch (phase)
        {
            case HadrianPhase.Release:
                if (age >= HadrianProfile.DeployEnd) next = HadrianPhase.Glide;
                break;
            case HadrianPhase.Glide:
                if (agl <= HadrianProfile.SeparateHeight + 12f || observedSpeed <= HadrianProfile.SeparateSpeed + 12f)
                    next = HadrianPhase.Separate;
                break;
            case HadrianPhase.Separate:
                if (observedSpeed <= 20f || age - phaseAt >= HadrianProfile.SeparateFlareSeconds)
                    next = HadrianPhase.Chute;
                break;
            case HadrianPhase.Chute:
                if (agl <= HadrianProfile.RestHeight + 1.2f && observedSpeed < 1.5f)
                    next = HadrianPhase.Touchdown;
                break;
            case HadrianPhase.Touchdown:
                if (age - phaseAt >= HadrianProfile.TouchdownSeconds)
                    next = HadrianPhase.Done;
                break;
        }
        if (next != phase)
        {
            phase = next;
            phaseAt = age;
        }
        return age - phaseAt;
    }

    private void UpdateHud(bool authoritative)
    {
        nextHud = Time.unscaledTime + ProbeSeconds;
        mine = GameManager.GetLocalAircraft(out Aircraft me) && me != null && me.Player != null &&
            missile.owner == me && missile.persistentID.Id != 0;
        if (!mine) return;

        GlobalPosition here = missile.GlobalPosition();
        if (hudKey == null)
        {
            hudKey = missile.persistentID.Id.ToString();
            ShowShortNotice(here, authoritative);
        }
        if (phase < HadrianPhase.Done)
        {
            float progress = HadrianProfile.HudProgress(phase, authoritative ? lastRange : 0f, authoritative ? startDist : 0f, lastPhaseAge, agl);
            HadrianHud.Held(hudKey, FastMath.Distance(here, me.GlobalPosition()), phase, progress);
        }
    }

    private void ShowShortNotice(GlobalPosition here, bool authoritative)
    {
        if (!UnitRegistry.TryGetUnit(missile.targetID, out Unit target) || target == null) return;
        Vector3 from = here.AsVector3();
        Vector3 aim = target.GlobalPosition().AsVector3();
        Vector3 centre = HadrianProfile.Centre(from, aim, HadrianProfile.Reach(Mathf.Max(0f, from.y - aim.y)), out bool computedShort);
        if (authoritative ? flightShort : computedShort)
            HadrianHud.Notice(HudTone.Caution, HadrianProfile.ShortText,
                HadrianProfile.ShortDetail(new Vector2(aim.x - centre.x, aim.z - centre.z).magnitude));
    }

    private void Gone()
    {
        enabled = false;
        if (!mine) return;
        if (HadrianController.TryGetState(missile, out HadrianPhase finalPhase, out _, out _, out _, out _, out _))
            phase = finalPhase;

        if (phase == HadrianPhase.Done || phase == HadrianPhase.Touchdown)
        {
            HadrianHud.Notice(HudTone.Info, HadrianProfile.DownText, HadrianProfile.DownDetail);
            return;
        }
        bool noZone = phase == HadrianPhase.Lost || (phase <= HadrianPhase.Separate && Mathf.Abs(agl - HadrianProfile.LostHeight) < 8f);
        HadrianHud.Notice(HudTone.Warning, HadrianProfile.LostText, HadrianProfile.LostDetail(!noZone));
    }

    private void PlaySfx(string clipName, float volume)
    {
        if (sfx == null || Application.isBatchMode) return;
        AudioClip clip = SfxClips.Get(clipName);
        if (clip != null) sfx.PlayOneShot(clip, volume);
    }

    /// <summary>
    /// Builds a clean matte-olive cruciform tactical parachute with 4 riser lines when StoreArt.Hadrian has no Parachute child yet.
    /// </summary>
    private static Transform BuildProceduralParachute(Transform parent)
    {
        var root = new GameObject("Parachute") { layer = parent.gameObject.layer };
        root.transform.SetParent(parent, false);
        root.transform.localPosition = new Vector3(0f, 0.12f, 0f);

        if (fallbackCanopyMat == null) fallbackCanopyMat = MakeChuteMaterial(new Color(0.38f, 0.42f, 0.34f, 1f));
        if (fallbackRiserMat == null) fallbackRiserMat = MakeChuteMaterial(new Color(0.18f, 0.18f, 0.18f, 1f));
        Material canopyMat = fallbackCanopyMat;
        Material riserMat = fallbackRiserMat;

        const float canopyHeight = 4.2f;
        // Cruciform canopy crown + 4 flared corner panels
        AddBox(root.transform, "Crown", new Vector3(0f, canopyHeight, 0f), new Vector3(2.4f, 0.12f, 2.4f), Quaternion.identity, canopyMat);
        AddBox(root.transform, "FlapN", new Vector3(0f, canopyHeight - 0.32f, 1.55f), new Vector3(1.9f, 0.10f, 1.15f), Quaternion.Euler(34f, 0f, 0f), canopyMat);
        AddBox(root.transform, "FlapS", new Vector3(0f, canopyHeight - 0.32f, -1.55f), new Vector3(1.9f, 0.10f, 1.15f), Quaternion.Euler(-34f, 0f, 0f), canopyMat);
        AddBox(root.transform, "FlapE", new Vector3(1.55f, canopyHeight - 0.32f, 0f), new Vector3(1.15f, 0.10f, 1.9f), Quaternion.Euler(0f, 0f, -34f), canopyMat);
        AddBox(root.transform, "FlapW", new Vector3(-1.55f, canopyHeight - 0.32f, 0f), new Vector3(1.15f, 0.10f, 1.9f), Quaternion.Euler(0f, 0f, 34f), canopyMat);

        // Four tensioned suspension lines converging to the dorsal harness pack
        Vector3[] corners =
        {
            new Vector3(1.15f, canopyHeight - 0.1f, 1.15f),
            new Vector3(-1.15f, canopyHeight - 0.1f, 1.15f),
            new Vector3(1.15f, canopyHeight - 0.1f, -1.15f),
            new Vector3(-1.15f, canopyHeight - 0.1f, -1.15f),
        };
        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 c = corners[i];
            float len = c.magnitude;
            AddBox(root.transform, "Riser_" + i, c * 0.5f, new Vector3(0.025f, len, 0.025f),
                Quaternion.FromToRotation(Vector3.up, c / len), riserMat);
        }
        return root.transform;
    }

    private static void AddBox(Transform parent, string name, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.layer = parent.gameObject.layer;
        Collider col = box.GetComponent<Collider>();
        if (col != null) Destroy(col);
        box.transform.SetParent(parent, false);
        box.transform.SetLocalPositionAndRotation(pos, rot);
        box.transform.localScale = scale;
        if (mat != null && box.TryGetComponent(out Renderer r)) r.sharedMaterial = mat;
    }

    private static Material MakeChuteMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;
        var mat = new Material(shader) { color = color };
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, color);
        if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 0.12f);
        return mat;
    }

    private static Transform FindNamed(Transform[] parts, string name)
    {
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null && parts[i].name == name) return parts[i];
        return null;
    }
}
