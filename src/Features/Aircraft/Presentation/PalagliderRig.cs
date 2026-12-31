using BoscaliSummer.Core.Math;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// Moves what is only seen to move on the Palaglider: wing and risers, propeller, front wheel, wheels, the pilot's hands, legs and
// head, and the instrument. The forces are PalagliderFlight's. All positions are in the aircraft's frame.
internal sealed class PalagliderRig : MonoBehaviour, ICockpitGlassFeed
{
    private const float SpinUp = 2600f, SpinDown = 700f, NoseDrop = 95f, DropHeight = 12f, DropTime = 1.2f;
    private const float HandTime = .8f, HandsRestAfter = 4f, FlareHeight = 15f, CloseUp = 90f;
    private const float HandleLength = .121f, HandleGap = .034f; // from the knot to the middle of the grip; from the pulley to the knot when parked
    private const int UpperArm = PilotSkeleton.UpperArm, Thigh = PilotSkeleton.Thigh;
    private static readonly int RiseId = Shader.PropertyToID("_Rise"), PullId = Shader.PropertyToID("_Pull"), FloorId = Shader.PropertyToID("_Floor"),
        InsideId = Shader.PropertyToID("_Inside"), SpeedId = Shader.PropertyToID("_Speed");
    private static readonly Quaternion Torso = Quaternion.Euler(-PalagliderMotion.Recline, 0f, 0f);

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private PalagliderFlight flight;
    [SerializeField] private Renderer[] cloth, blades, worn; // worn: on the pilot's own head
    [SerializeField] private Renderer disc;
    [SerializeField] private Transform rotor, nose, fork, throttle, vario, head;
    [SerializeField] private Transform[] wheels, risers, handles; // left, right (front)
    [SerializeField] private LineRenderer[] cords; // brake left, brake right, throttle cable
    [SerializeField] private List<GameObject> crew; // leaves with the pilot
    [SerializeField] private SkinnedMeshRenderer body;
    [SerializeField] private Vector3[] pulleys, pegAnkles;
    [SerializeField] private Vector3 seat, pegToe;

    private readonly float[] reach = new float[2], pull = new float[2], rolled = new float[3], grip = { -1f, -1f }, lift = { -1f, -1f };
    private readonly Vector3[] cable = new Vector3[17], bends = new Vector3[7];
    private PilotSkeleton skeleton;
    private MaterialPropertyBlock block;
    private Vector3 lastVelocity, push, weight = Vector3.up * 9.81f;
    private Quaternion bed; // which way the wing's own frame is turned
    private float back, backRate, side, sideRate, legAhead, legAheadRate, legRight, legRightRate, look;
    private float rpm, ghost, dropped, handsUsed = -99f, restless;
    private bool seen, inside, empty, grips;
    private int sleeves = -1; // Lift_L, with Lift_R behind it: the armpits for raised arms

    internal float Rpm => rpm;

    internal static PalagliderRig Install(GameObject prefab, PalagliderVisuals.Model model, PalagliderFlight flight)
    {
        PalagliderRig rig = prefab.AddComponent<PalagliderRig>();
        rig.aircraft = prefab.GetComponent<Aircraft>();
        rig.flight = flight;
        var node = model.Nodes;
        var part = model.Parts;
        rig.cloth = new Renderer[] { part["wing"], part["wing_far"], part["lines"] };
        rig.blades = new Renderer[] { part["blades"], part["blades_far"] };
        rig.worn = new Renderer[] { part["helmet"], part["scarf"] };
        rig.disc = part["disc"];
        node["fork"].SetParent(node["nose"], true);
        node["wheel_n"].SetParent(node["fork"], true);
        node["scarf"].localPosition = node["helmet"].localPosition = model.Points["head"];
        rig.rotor = node["rotor"]; rig.nose = node["nose"]; rig.fork = node["fork"]; rig.throttle = node["throttle"]; rig.vario = node["vario"]; rig.head = node["helmet"];
        rig.wheels = new[] { node["wheel_l"], node["wheel_r"], node["wheel_n"] };
        rig.risers = new[] { node["riser_l"], node["riser_r"] };
        rig.handles = new[] { node["toggle_l"], node["toggle_r"] };
        rig.pulleys = new[] { model.Points["pulley_l"], model.Points["pulley_r"] };
        Vector3 steering = prefab.transform.InverseTransformPoint(node["fork"].position);
        rig.pegAnkles = new[] { model.Points["ank_l"] - steering, model.Points["ank_r"] - steering };
        rig.pegToe = model.Points["toe_r"] - model.Points["ank_r"];
        rig.seat = model.Points["pelvis"];
        rig.cords = new[] { PalagliderVisuals.Cord(prefab.transform, "brake_l", .0026f, 2), PalagliderVisuals.Cord(prefab.transform, "brake_r", .0026f, 2), PalagliderVisuals.Cord(prefab.transform, "cable", .0062f, rig.cable.Length) };
        rig.crew = new List<GameObject> { node["helmet"].gameObject, node["scarf"].gameObject, node["vario"].gameObject, node["throttle"].gameObject, part["pilot_far"].gameObject, part["pilot_pala_far"].gameObject, rig.cords[2].gameObject };
        if (model.Pilot != null) rig.crew.Add(model.Pilot.gameObject);
        rig.body = model.Pilot;
        Levels(prefab.transform, model);
        return rig;
    }

    private void Awake()
    {
        if (body != null && body.sharedMesh == null)
        {
            int side = TryGetComponent(out PalagliderLiverySwapper livery) ? livery.Current : 0;
            PalagliderVisuals.Outfit outfit = PalagliderVisuals.EnsurePilot(side);
            if (outfit != null && outfit.Pilot != null)
            {
                body.sharedMesh = outfit.Pilot;
                body.sharedMaterial = outfit.Suit;
            }
        }
        Wear();
    }

    // The bones follow the mesh the pilot wears: PalagliderLiverySwapper calls this after it has changed it.
    internal void Wear()
    {
        if (body == null || body.sharedMesh == null) return;
        skeleton = new PilotSkeleton(body);
        grips = body.sharedMesh.blendShapeCount >= 2;
        sleeves = body.sharedMesh.GetBlendShapeIndex("Lift_L");
        if (body.sharedMesh.GetBlendShapeIndex("Lift_R") != sleeves + 1) sleeves = -1;
        grip[0] = grip[1] = lift[0] = lift[1] = -1f;
        body.bones[PilotSkeleton.Head].localScale = Vector3.zero; // this one flies in our own helmet, not in the jet pilot's
    }

    internal bool HasPilot => body != null && body.sharedMesh != null;
    internal bool Inside => inside;

    // The flight computer's own values (PalagliderGlass): speed through the air, and whether the engine turns.
    void ICockpitGlassFeed.Feed(GlassData d)
    {
        d.Speed = (aircraft.rb.linearVelocity - aircraft.GetWindVelocity()).magnitude;
        PalagliderVarioPage page = d.Page<PalagliderVarioPage>();
        if (page != null) page.Running = rpm > 100f;
    }

    // The pilot once more, for the jumper.
    internal SkinnedMeshRenderer Double(Transform parent, out Transform helmet, out Transform scarf)
    {
        helmet = Instantiate(head.gameObject, parent).transform;
        scarf = Instantiate(worn[1].transform.parent.gameObject, parent).transform;
        return Instantiate(body.gameObject, parent).GetComponent<SkinnedMeshRenderer>();
    }

    private static void Levels(Transform root, PalagliderVisuals.Model model)
    {
        var near = new List<Renderer>();
        var far = new List<Renderer>();
        foreach (var part in model.Parts)
        {
            bool coarse = part.Key.EndsWith("_far", StringComparison.Ordinal);
            if (coarse) far.Add(part.Value); else near.Add(part.Value);
            if (part.Key == "lines" || part.Key == "disc") far.Add(part.Value);
        }
        if (model.Pilot != null) near.Add(model.Pilot);
        LODGroup group = PalagliderVisuals.Child("Palaglider_levels", root, new Vector3(0f, 2.6f, 0f)).gameObject.AddComponent<LODGroup>();
        group.SetLODs(new[] { new LOD(.17f, near.ToArray()), new LOD(.002f, far.ToArray()) });
        group.size = 9.7f;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        block ??= new MaterialPropertyBlock();
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        float away = cam != null ? Vector3.Distance(cam.transform.position, transform.position) : 0f;
        bool within = cam != null && cam.followingUnit == aircraft && cam.currentState == cam.cockpitState;
        if (within != inside)
        {
            inside = within;
            foreach (Renderer r in worn) r.shadowCastingMode = within ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }
        if (!empty && aircraft.pilots[0].ejected && !aircraft.pilots[0].gameObject.activeSelf) // the game hides its own pilot as the jumper appears
        {
            empty = true;
            foreach (GameObject it in crew) it.SetActive(false);
        }
        Feel(dt);
        Turn(dt);
        if (away < 2000f) Fly(dt, away);
        if (away > CloseUp) return;
        Hands(dt);
        Legs(dt);
    }

    // What the seat pushes with, smoothed: legs hang along it, the wing lags behind it.
    private void Feel(float dt)
    {
        Vector3 v = aircraft.rb.linearVelocity;
        if (!seen) { seen = true; lastVelocity = v; }
        float share = 1f - Mathf.Exp(-dt / .18f);
        push = Vector3.Lerp(push, Vector3.ClampMagnitude((v - lastVelocity) / dt, 25f), share);
        weight = Vector3.Lerp(weight, transform.InverseTransformDirection(push + Vector3.up * Scalar.Pull), share);
        lastVelocity = v;
        float ahead = Vector3.Dot(push, transform.forward);
        PalagliderMotion.Swing(ref back, ref backRate, Mathf.Clamp(ahead * .035f, -.10f, .10f) * flight.Wing, 2.6f, .35f, dt);
        PalagliderMotion.Swing(ref side, ref sideRate, (flight.Right - flight.Left) * .07f * flight.Wing, 3.2f, .5f, dt);
        float down = Mathf.Max(weight.y, 3f);
        PalagliderMotion.Swing(ref legAhead, ref legAheadRate, Mathf.Clamp(-Mathf.Atan2(weight.z, down), -.6f, .6f), 4.2f, .16f, dt);
        PalagliderMotion.Swing(ref legRight, ref legRightRate, Mathf.Clamp(-Mathf.Atan2(weight.x, down), -.5f, .5f), 4.6f, .18f, dt);
    }

    // Propeller, front wheel, wheels.
    private void Turn(float dt)
    {
        float wanted = PalagliderMotion.PropRpm(flight.Power);
        rpm = Mathf.MoveTowards(rpm, wanted, (wanted > rpm ? SpinUp : SpinDown) * dt);
        rotor.Rotate(0f, 0f, -rpm * 6f * dt, Space.Self);
        float blur = PalagliderMotion.Blur(rpm);
        foreach (Renderer r in blades) r.enabled = blur < 1f;
        disc.enabled = blur > 0f;
        if (blur > 0f)
        {
            ghost = Mathf.Repeat(ghost + dt * 2.3f, Mathf.PI);
            block.Clear();
            block.SetVector(SpeedId, new Vector4(rpm / PalagliderMotion.FullRpm, ghost, blur));
            block.SetFloat(InsideId, inside ? 1f : 0f);
            disc.SetPropertyBlock(block);
        }
        // The front wheel hangs out of the way in flight, so nothing hides the ground, and comes back up for the landing.
        dropped = Mathf.MoveTowards(dropped, aircraft.radarAlt > DropHeight ? 1f : 0f, dt / DropTime);
        nose.localRotation = Quaternion.Euler(NoseDrop * Mathf.SmoothStep(0f, 1f, dropped), 0f, 0f);
        fork.localRotation = Quaternion.Euler(0f, PalagliderDomain.Steer(aircraft.GetInputs().yaw, aircraft.speed) * Mathf.Rad2Deg * (1f - dropped), 0f);
        float roll = Vector3.Dot(aircraft.rb.linearVelocity, transform.forward) / PalagliderDomain.WheelRadius * Mathf.Rad2Deg * dt;
        for (int i = 0; i < 3; i++)
        {
            rolled[i] = Mathf.Repeat(rolled[i] + (flight.OnWheels > 0f || !aircraft.LocalSim ? roll : 0f), 360f);
            wheels[i].localRotation = Quaternion.Euler(rolled[i], 0f, 0f);
        }
    }

    // The wing and its lines (PalagliderWing.hlsl) and the risers between them and the frame.
    private void Fly(float dt, float away)
    {
        float wing = flight.Wing, rising = 4f * wing * (1f - wing), stir = Mathf.Abs(backRate) + Mathf.Abs(sideRate);
        restless = Mathf.MoveTowards(restless, Mathf.Clamp01(.10f * wing + rising + stir * .5f + (pull[0] + pull[1]) * .12f), dt * 1.5f);
        bool grass = wing < 1f && aircraft.radarAlt < 4f;
        // In the air the wing leans with the trike. On the grass it lies level, whichever way up the trike ended.
        bed = Quaternion.Slerp(transform.rotation, Quaternion.FromToRotation(transform.up, Vector3.up) * transform.rotation, (1f - wing) * 3f);
        Quaternion level = Quaternion.Inverse(transform.rotation) * bed;
        block.Clear();
        block.SetVector(RiseId, new Vector4(wing, PalagliderMotion.Lean(wing), back, side));
        block.SetVector(PullId, new Vector4(pull[0], pull[1], restless, Mathf.Repeat(Time.time, 3600f)));
        block.SetFloat(InsideId, inside ? 1f : 0f);
        block.SetVector(FloorId, grass && away < 300f ? Grass() : new Vector4(0f, 0f, 0f, grass ? 1f : 0f));
        foreach (Renderer r in cloth)
        {
            r.transform.localRotation = level;
            r.SetPropertyBlock(block);
        }
        for (int k = 0; k < 2; k++)
        {
            Vector3 foot = risers[k].localPosition, flying = new Vector3(foot.x * 1.075f, .49f, -.02f), way = flying - foot;
            Vector3 now = PalagliderMotion.RiserTop(flying, wing, back, side) - foot;
            risers[k].localRotation = level * Quaternion.FromToRotation(way, now);
            risers[k].localScale = new Vector3(1f, now.magnitude / way.magnitude, 1f);
        }
    }

    // How the ground behind the trike differs from flat: height, slope to the right, slope forward.
    private Vector4 Grass()
    {
        float at = Drop(0f, -2.5f), left = Drop(-3.5f, -6f), right = Drop(3.5f, -6f), ahead = (at - (left + right) * .5f) / 3.5f;
        return new Vector4(at + 2.5f * ahead, (right - left) / 7f, ahead, 1f);
    }

    private float Drop(float x, float z)
    {
        const float High = 2f;
        return Physics.Raycast(transform.position + bed * new Vector3(x, High, z), bed * Vector3.down, out RaycastHit hit, 7f, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore)
            ? High - hit.distance + PalagliderDomain.HangHeight : 0f;
    }

    private void Hands(float dt)
    {
        if (flight.Left + flight.Right + flight.Bar > .04f) handsUsed = Time.time;
        bool up = !empty && flight.Wing > .35f && (Time.time - handsUsed < HandsRestAfter || flight.OnWheels > 0f || aircraft.radarAlt < FlareHeight);
        for (int k = 0; k < 2; k++)
        {
            bool right = k == 1;
            reach[k] = Mathf.MoveTowards(reach[k], up ? 1f : 0f, dt / HandTime);
            float held = Mathf.InverseLerp(PalagliderMotion.Pickup, 1f, reach[k]);
            pull[k] = Mathf.MoveTowards(pull[k], (right ? flight.Right : flight.Left) * held, dt * 2.6f);
            Vector3 pulley = PalagliderMotion.RiserTop(pulleys[k], flight.Wing, back, side), fist = PalagliderMotion.Fist(right, reach[k], pull[k]);

            // the handle hangs on the riser until the hand takes it
            Vector3 cord = held > 0f ? (pulley - fist).normalized : transform.InverseTransformDirection(Vector3.up);
            Vector3 knot = held > 0f ? fist + cord * HandleLength : pulley - cord * HandleGap;
            handles[k].SetLocalPositionAndRotation(knot, Quaternion.LookRotation(Vector3.Cross(cord, Vector3.Cross(right ? Vector3.left : Vector3.right, cord)), cord));
            cords[k].SetPosition(0, pulley);
            cords[k].SetPosition(1, knot);
            if (body == null || skeleton == null) continue;

            int arm = UpperArm + 3 * k;
            Vector3 shoulder = seat + Torso * skeleton.Rest[arm], fingers = PalagliderMotion.Fingers(shoulder, fist);
            Quaternion hand = Quaternion.LookRotation(right ? Vector3.left : Vector3.right, fingers);
            skeleton.Limb(arm, Torso, shoulder, PalagliderMotion.Wrist(fist, fingers), PalagliderMotion.ElbowPole(right, reach[k]), hand, true);
            float closed = right ? 100f : 100f * Mathf.InverseLerp(PalagliderMotion.Pickup - .1f, PalagliderMotion.Pickup, reach[k]) * .9f + 10f;
            if (grips && Mathf.Abs(closed - grip[k]) > .5f) body.SetBlendShapeWeight(k, grip[k] = closed);
            float raised = 100f * PalagliderMotion.Raised(shoulder, skeleton.At(arm + 1));
            if (sleeves >= 0 && Mathf.Abs(raised - lift[k]) > .5f) body.SetBlendShapeWeight(sleeves + k, lift[k] = raised);
            if (!right) continue;
            throttle.SetLocalPositionAndRotation(fist + hand * new Vector3(-.004f, .002f, 0f), Quaternion.LookRotation(hand * Vector3.up, hand * Vector3.forward));
            PalagliderMotion.Cable(bends, fist, fingers, hand * Vector3.forward, skeleton.At(arm + 2), skeleton.At(arm + 1));
            for (int i = 0; i < cable.Length; i++) cable[i] = PalagliderMotion.Spline(bends, i / (cable.Length - 1f));
            cords[2].SetPositions(cable);
        }
    }

    private void Legs(float dt)
    {
        look = Mathf.MoveTowards(look, Mathf.Clamp((flight.Right - flight.Left) * 70f, -35f, 35f), dt * 60f);
        head.localRotation = Quaternion.Euler(8f, look, 0f);
        if (body == null || skeleton == null) return;
        skeleton.Trunk(seat, Torso);
        float loose = Mathf.SmoothStep(0f, 1f, dropped * 2.5f);
        for (int k = 0; k < 2; k++)
        {
            int leg = Thigh + 3 * k;
            bool right = skeleton.Rest[leg].x > 0f; // the skeleton names its legs from the other side than its arms
            Vector3 hip = seat + Torso * skeleton.Rest[leg];
            Vector3 free = hip + PalagliderMotion.LooseAnkle(right, skeleton.Length(leg), skeleton.Length(leg + 1), legAhead, legRight, out Vector3 toe);
            Vector3 peg = transform.InverseTransformPoint(fork.TransformPoint(pegAnkles[right ? 1 : 0]));
            Vector3 onPeg = transform.InverseTransformDirection(fork.TransformDirection(new Vector3(right ? pegToe.x : -pegToe.x, pegToe.y, pegToe.z))).normalized;
            toe = Vector3.Slerp(onPeg, toe, loose); // on the pegs the boots turn with them
            Vector3 up = Vector3.Cross(toe, Vector3.Cross(Vector3.up, toe));
            Vector3 knee = skeleton.Limb(leg, Torso, hip, Vector3.Lerp(peg, free, loose), PalagliderMotion.KneePole(right), Quaternion.LookRotation(up, toe), false);
            if (right) continue;
            Vector3 at = PalagliderMotion.Instrument(hip, knee, out Vector3 face);
            vario.SetLocalPositionAndRotation(at, Quaternion.LookRotation(Vector3.Cross(face, Vector3.Cross(Vector3.left, face)), face));
        }
    }
}
