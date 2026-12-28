using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Moves the kaiju's bones: blends the poses of its attack, plants the four feet on the ground through every gait and lets the trunk
/// ride on them, turns the neck to what it aims at, trails the tail and opens the ribs with the heat. Every machine works it out
/// for itself.
/// </summary>
internal sealed class KaijuMotion
{
    private const float FootSlack = 9f, SeaWade = 60f, ShoulderZ = 72f;
    private static readonly Vector3 Ball = new Vector3(0f, 0f, 9f);   // of the foot: it rolls over this
    private static readonly RaycastHit[] Hits = new RaycastHit[32];
    private static readonly string[] NeckChain = { "neck1", "neck2", "neck3", "neck4", "neck5", "head" };

    private struct Foot
    {
        public Vector3 Plant, From, Shown;   // global
        public Quaternion Tilt;              // of the ground under it
        public float Yaw, FromYaw, Start, Done, Peel, Curl, Load, Step;
        public bool Swinging;
    }

    private readonly KaijuBody body;
    private readonly Transform root;
    private readonly Transform[] bones, neck, tail, shutters, spine;
    private readonly Transform[][] toes = new Transform[KaijuGait.Feet][];
    private readonly Vector3[] rest;
    private readonly KaijuRig.Turn[] now;
    private readonly int[] mirror;
    private readonly Dictionary<string, KaijuRig.Turn[]> poses;
    private readonly Transform[,] legs = new Transform[KaijuGait.Feet, 3];
    private readonly Vector3[] wrist = new Vector3[KaijuGait.Feet];
    private readonly Foot[] feet = new Foot[KaijuGait.Feet];
    private readonly Transform mouth;
    private readonly float[] tailYaw, tailPitch, length = new float[KaijuGait.Feet];
    private Ride ride;
    private float cycle, gallop, aimWeight, height, pitch, roll, ribs, sink, sinking, pitching, climbing, rolling, lastSpeed, accel;
    private bool placed, still = true;

    /// <summary>How the trunk rides on its legs: metres and degrees on top of the pose.</summary>
    private struct Ride
    {
        public float Side, HipUp, ChestUp, HipYaw, ChestYaw, HipRoll, ChestRoll, Arch, Bend;

        public static Ride Toward(Ride a, Ride b, float k) => new Ride
        {
            Side = Mathf.Lerp(a.Side, b.Side, k), HipUp = Mathf.Lerp(a.HipUp, b.HipUp, k), ChestUp = Mathf.Lerp(a.ChestUp, b.ChestUp, k),
            HipYaw = Mathf.Lerp(a.HipYaw, b.HipYaw, k), ChestYaw = Mathf.Lerp(a.ChestYaw, b.ChestYaw, k),
            HipRoll = Mathf.Lerp(a.HipRoll, b.HipRoll, k), ChestRoll = Mathf.Lerp(a.ChestRoll, b.ChestRoll, k),
            Arch = Mathf.Lerp(a.Arch, b.Arch, k), Bend = Mathf.Lerp(a.Bend, b.Bend, k),
        };
    }

    /// <summary>A foot has come down: which one, and where in the world.</summary>
    public Action<int, Vector3> Landed;

    public KaijuMotion(KaijuBody body, Transform[] bones, string poseText)
    {
        this.body = body;
        this.bones = bones;
        root = body.transform;
        rest = new Vector3[bones.Length];
        now = new KaijuRig.Turn[bones.Length];
        mirror = new int[bones.Length];
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < bones.Length; i++)
        {
            index[bones[i].name] = i;
            rest[i] = bones[i].localPosition;
        }
        for (int i = 0; i < bones.Length; i++)
        {
            string name = bones[i].name;
            char last = name[name.Length - 1];
            mirror[i] = last == 'L' ? index[name.Substring(0, name.Length - 1) + "R"] : last == 'R' ? index[name.Substring(0, name.Length - 1) + "L"] : i;
        }
        poses = KaijuRig.ReadPoses(poseText, index);
        Transform[] Chain(params string[] names) => Array.ConvertAll(names, n => bones[index[n]]);
        neck = Chain(NeckChain);
        tail = Chain("tail1", "tail2", "tail3", "tail4", "tail5", "tail6", "tail7", "tail8", "tail9");
        tailYaw = new float[tail.Length];
        tailPitch = new float[tail.Length];
        spine = Chain("spine1", "spine2", "spine3");
        shutters = Chain("shutter1L", "shutter2L", "shutter3L", "shutter1R", "shutter2R", "shutter3R");
        for (int f = 0; f < KaijuGait.Feet; f++)
        {
            KaijuRig.Leg leg = KaijuRig.Legs[f];
            Transform[] chain = Chain(leg.Root, leg.Mid, leg.End);
            for (int k = 0; k < 3; k++) legs[f, k] = chain[k];
            wrist[f] = root.InverseTransformPoint(chain[2].position) - leg.Home;
            length[f] = Vector3.Distance(chain[0].position, chain[1].position) + Vector3.Distance(chain[1].position, chain[2].position);
            toes[f] = Array.FindAll(bones, b => b.parent == chain[2] && (b.name.StartsWith("finger", StringComparison.Ordinal) || b.name.StartsWith("toe", StringComparison.Ordinal)));
        }
        mouth = body.Point("mouth");
    }

    public Vector3 FootAt(int foot) => legs[foot, 2].position;

    /// <summary>For the checks: whether a foot stands, where its sole is, and how far its leg falls short of where the foot should be.</summary>
    internal bool Stands(int foot) => !feet[foot].Swinging;
    internal Vector3 Sole(int foot) => legs[foot, 2].TransformPoint(Ball - wrist[foot]);
    internal float Short(int foot) => shortfall[foot];
    private readonly float[] shortfall = new float[KaijuGait.Feet];
    public Vector3 TailAt(int joint) => tail[joint].position;

    /// <summary>Solid ground, or the shelf the beast wades on: it is never deeper than its chest.</summary>
    public static float Floor(Vector3 world, Func<Collider, bool> own)
    {
        float y = Datum.LocalSeaY - SeaWade;
        int n = Physics.RaycastNonAlloc(new Vector3(world.x, world.y + 400f, world.z), Vector3.down, Hits, 1200f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (Hits[i].point.y > y && !own(Hits[i].collider) && Hits[i].collider.GetComponentInParent<Unit>() == null) y = Hits[i].point.y;
        return y;
    }

    private static Vector3 Local(Vector3 global) => new GlobalPosition(global).ToLocalPosition();
    private static Vector3 Global(Vector3 local) => local.ToGlobalPosition().AsVector3();
    private static float Ease(float t) => Mathf.SmoothStep(0f, 1f, t);

    public void Update(float dt, Vector3 at, float yaw, float speed, float yawRate)
    {
        KaijuMove move = body.Move;
        KaijuStage stage = body.Stage;
        float t = body.StageTime;
        KaijuBeast.Spec spec = KaijuBeast.Of(move);
        float part = stage == KaijuStage.Windup ? Ease(t / Mathf.Max(0.01f, spec.Windup)) : stage == KaijuStage.Active ? 1f : 1f - Ease(t / Mathf.Max(0.01f, spec.Recover));

        Quaternion heading = Quaternion.Euler(0f, yaw, 0f);
        bool grounded = Mathf.Abs(body.Lift) < 1f;
        float air = Mathf.Clamp01(Mathf.Abs(body.Lift) / 10f);
        Vector3 ground = Local(at);
        if (!placed) Place(ground, heading);
        StepFeet(dt, ground, heading, speed, yawRate, grounded);

        // The trunk lies along the slope between its feet.
        float fore = (feet[0].Plant.y + feet[1].Plant.y) * 0.5f, hind = (feet[2].Plant.y + feet[3].Plant.y) * 0.5f;
        float wantPitch = grounded ? Mathf.Clamp(Mathf.Atan2(hind - fore, 73f) * Mathf.Rad2Deg, -20f, 20f) : 0f;
        float wantY = grounded ? Mathf.Lerp(hind, fore, 0.35f) : at.y;
        // Each landing moves the ground under the trunk in one step; it takes that up without a kick, and faster at a run.
        float ease = Mathf.Lerp(0.4f, 0.2f, speed / KaijuGait.Gallop);
        pitch = Mathf.SmoothDamp(pitch, wantPitch, ref pitching, ease, Mathf.Infinity, dt);
        height = Mathf.SmoothDamp(height, wantY, ref climbing, ease, Mathf.Infinity, dt);
        float port = (feet[0].Plant.y + feet[2].Plant.y) * 0.5f, starboard = (feet[1].Plant.y + feet[3].Plant.y) * 0.5f;
        roll = Mathf.SmoothDamp(roll, grounded ? Mathf.Clamp(Mathf.Atan2(starboard - port, 50f) * Mathf.Rad2Deg * 0.5f, -10f, 10f) : 0f, ref rolling, ease, Mathf.Infinity, dt);
        ground.y = Local(new Vector3(at.x, height, at.z)).y + body.Lift;
        root.SetPositionAndRotation(ground, heading * Quaternion.Euler(pitch, 0f, roll));

        Array.Copy(poses["stand"], now, now.Length);
        int hold = -1;   // the foot the attack has taken off the ground
        bool both = false;
        switch (move)
        {
            case KaijuMove.Claw:
                both = body.Combo == 2;
                hold = body.Combo == 1 ? 0 : 1;
                Layer("claw", part, hold == 0);
                if (both) RaiseOther(part);
                break;
            case KaijuMove.Tail: Layer("tail", part); break;
            case KaijuMove.Jaws: Layer("jaws", part); break;
            case KaijuMove.Lance: Layer("lance", part); break;
            case KaijuMove.Barrage: Layer("barrage", part); break;
            case KaijuMove.Roar: Layer("roar", part); break;
            case KaijuMove.Pounce:
                if (stage == KaijuStage.Active) { Layer("crouch", 1f); Layer("leap", Ease(t / 0.35f)); }
                else Layer("crouch", stage == KaijuStage.Windup ? part : Mathf.Min(1f, part * 1.4f));
                break;
            case KaijuMove.Burrow: Layer("burrow", stage == KaijuStage.Recover ? 0f : part); break;
            case KaijuMove.Rise: Layer("roar", stage == KaijuStage.Active ? 0.5f * Ease(t / 4f) : 0.5f * part); break;
            case KaijuMove.Vent: Layer("crouch", 0.7f * (stage == KaijuStage.Active ? Ease(t / 0.8f) : part)); break;
            case KaijuMove.Death:
                Layer("crouch", Ease(t / 2.5f));
                Layer("burrow", 0.6f * Ease((t - 1f) / 3f));
                break;
        }
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i].localPosition = rest[i] + now[i].Loc;
            bones[i].localRotation = now[i].Rot;
        }
        Carry(dt, ground, heading, speed, yawRate, grounded && move != KaijuMove.Death);
        if (move == KaijuMove.Death)
        {
            float fall = Ease((t - 1.5f) / 2.5f);
            bones[0].localPosition += Vector3.down * (24f * fall);
            bones[0].localRotation = Quaternion.Euler(0f, 0f, 24f * fall) * bones[0].localRotation;
        }

        Tail(dt, move, stage, t, part);
        ribs = Mathf.MoveTowards(ribs, move == KaijuMove.Roar ? 1f : KaijuBeast.Ribs(body.Heat), dt * 0.6f);
        KaijuRig.Turn[] open = poses["roar"];
        for (int i = 0; i < shutters.Length; i++) shutters[i].localRotation = Quaternion.Slerp(Quaternion.identity, open[Index(shutters[i])].Rot, ribs);

        for (int f = 0; f < KaijuGait.Feet; f++)
        {
            Quaternion turned = legs[f, 2].rotation;
            Vector3 free = legs[f, 2].position;
            Vector3 target = Ankle(f, out Quaternion flat, out Quaternion sole);
            float held = air;
            if (f == hold || both && f < 2)
            {
                held = part;
                if (stage != KaijuStage.Windup)
                {
                    Vector3 blow = StrikePoint(f) + root.rotation * wrist[f];
                    float s = stage == KaijuStage.Active ? Mathf.Clamp01(t / spec.Active) : 1f;
                    free = Vector3.Lerp(free, blow, s * s);
                }
            }
            target = Vector3.Lerp(target, free, held);
            Solve(legs[f, 0], legs[f, 1], legs[f, 2], target);
            legs[f, 2].rotation = Quaternion.Slerp(sole, turned, held);
            shortfall[f] = held > 0f ? 0f : Vector3.Distance(legs[f, 2].position, target);
            // The toes stay flat while the heel comes up over them, and curl in the air.
            Quaternion toe = Quaternion.Slerp(flat * Quaternion.Euler(feet[f].Curl, 0f, 0f) * Quaternion.Inverse(sole), Quaternion.identity, held);
            foreach (Transform b in toes[f]) b.rotation = toe * b.rotation;
        }
        Aim(dt, move);
    }

    /// <summary>Where the ankle has to be for the foot to stand, roll over its toes or swing as it now does.</summary>
    private Vector3 Ankle(int f, out Quaternion flat, out Quaternion sole)
    {
        flat = feet[f].Tilt * Quaternion.Euler(0f, feet[f].Yaw, 0f);
        sole = flat * Quaternion.Euler(feet[f].Peel, 0f, 0f);
        return Local(feet[f].Shown) + flat * Ball + sole * (wrist[f] - Ball);
    }

    /// <summary>
    /// The trunk rides on the legs: it leans over the feet that bear it, rises and falls over them, swings hips and shoulders after the
    /// steps, arches at the gallop and bends into a turn, while the neck keeps the head calm. Then it sinks until every foot reaches.
    /// </summary>
    private void Carry(float dt, Vector3 ground, Quaternion heading, float speed, float yawRate, bool grounded)
    {
        accel = Mathf.Lerp(accel, (speed - lastSpeed) / dt, 1f - Mathf.Exp(-4f * dt));
        lastSpeed = speed;
        var want = new Ride();
        if (grounded)
        {
            KaijuGait gait = KaijuGait.At(Pace(speed, yawRate), gallop);
            float going = Mathf.Clamp01(speed / 10f), usual = still ? 2f : 4f * gait.Duty / Mathf.PI;
            float a = feet[0].Load, b = feet[1].Load, c = feet[2].Load, d = feet[3].Load;
            Quaternion back = Quaternion.Inverse(heading);
            float Ahead(int f) => (back * (Local(feet[f].Shown) - ground)).z - KaijuRig.Legs[f].Home.z;
            float fl = Ahead(0), fr = Ahead(1), hl = Ahead(2), hr = Ahead(3);
            want.Side = 3.5f * (1f - 0.6f * gallop) * (b + d - a - c) / Mathf.Max(1f, a + b + c + d);
            // Walking it vaults over a standing leg, running it comes down on it.
            float vault = 25f * (gait.Duty - 0.55f) * going;
            want.HipUp = vault * (c + d - usual) + 3f * gallop;
            want.ChestUp = vault * (a + b - usual) + 3f * gallop;
            want.HipYaw = Mathf.Clamp((hl - hr) * 0.09f, -7f, 7f);
            want.ChestYaw = Mathf.Clamp((fl - fr) * 0.08f, -6f, 6f);
            float lean = Mathf.Clamp(yawRate * speed * 0.013f, -6f, 6f);
            want.HipRoll = 3f * (d - c) - lean;
            want.ChestRoll = 2.5f * (b - a) - lean;
            want.Arch = 8f * gallop * Mathf.Clamp((hl + hr - fl - fr) / 80f, -1f, 1f) + Mathf.Clamp(accel * 0.25f, -3f, 3f);
            want.Bend = Mathf.Clamp(yawRate * 0.7f, -11f, 11f);
        }
        ride = Ride.Toward(ride, want, 1f - Mathf.Exp(-9f * dt));

        float breath = Mathf.Sin(Time.time * 1.1f);
        float lift = Mathf.Atan2(ride.HipUp - ride.ChestUp, ShoulderZ) * Mathf.Rad2Deg;   // nose down is positive
        bones[0].localPosition += new Vector3(ride.Side, ride.HipUp + 0.35f * breath, 0f);
        bones[0].localRotation = Quaternion.Euler(lift - ride.Arch, ride.HipYaw, ride.HipRoll) * bones[0].localRotation;
        float chestYaw = ride.ChestYaw + ride.Bend;
        foreach (Transform t in spine)
            Twist(t, (2f * ride.Arch - 0.8f * breath) / 3f, (chestYaw - ride.HipYaw) / 3f, (ride.ChestRoll - ride.HipRoll) / 3f);
        float nod = still ? 0f : 3f * (feet[0].Load + feet[1].Load - 1f) * Mathf.Clamp01(speed / 10f);
        for (int i = 0; i < neck.Length; i++)
            Twist(neck[i], (nod - 0.75f * (lift + ride.Arch) + 0.5f * breath) / neck.Length, (ride.Bend - 0.75f * ride.ChestYaw) / neck.Length, -0.75f * ride.ChestRoll / neck.Length);
        // The shoulder blades slide along with the arms.
        for (int f = 0; f < 2; f++)
        {
            float ahead = (Quaternion.Inverse(heading) * (Local(feet[f].Shown) - ground)).z - KaijuRig.Legs[f].Home.z;
            if (grounded) legs[f, 0].position += root.forward * Mathf.Clamp(ahead * 0.11f, -4.5f, 4.5f);
        }

        float need = 0f;
        for (int f = 0; f < feet.Length && grounded; f++)
        {
            if (feet[f].Swinging) continue;
            Vector3 hip = legs[f, 0].position, to = Ankle(f, out _, out _);
            float flatWay = new Vector2(hip.x - to.x, hip.z - to.z).sqrMagnitude, reach = length[f] * 0.985f;
            need = Mathf.Max(need, hip.y - to.y - Mathf.Sqrt(Mathf.Max(0f, reach * reach - flatWay)));
        }
        sink = Mathf.SmoothDamp(sink, Mathf.Min(need, 16f), ref sinking, need > sink ? 0.16f : 0.4f, Mathf.Infinity, dt);
        bones[0].position += Vector3.down * sink;
    }

    private void Twist(Transform bone, float x, float y, float z) =>
        bone.rotation = root.rotation * Quaternion.Euler(x, y, z) * Quaternion.Inverse(root.rotation) * bone.rotation;

    public Vector3 StrikePoint(int foot)
    {
        Vector3 p = root.position + root.rotation * new Vector3(KaijuRig.Legs[foot].Home.x * 0.45f, 0f, 104f);
        p.y = Floor(p, body.Owns);
        return p;
    }

    private void Place(Vector3 ground, Quaternion heading)
    {
        placed = true;
        height = Global(ground).y;
        Plant(ground, heading);
    }

    /// <summary>All feet stand under the body again, after a leap or a dig.</summary>
    private void Plant(Vector3 ground, Quaternion heading)
    {
        for (int f = 0; f < feet.Length; f++)
        {
            Vector3 p = ground + heading * KaijuRig.Legs[f].Home;
            p.y = Floor(p, body.Owns);
            feet[f].Plant = feet[f].From = feet[f].Shown = Global(p);
            feet[f].Swinging = false;
            feet[f].Yaw = heading.eulerAngles.y;
            feet[f].Tilt = Slope(p);
            feet[f].Peel = feet[f].Curl = 0f;
            feet[f].Load = 1f;
        }
        still = true;
    }

    private Quaternion Slope(Vector3 at)
    {
        const float Arm = 12f;
        float x = Floor(at + Vector3.right * Arm, body.Owns) - at.y, z = Floor(at + Vector3.forward * Arm, body.Owns) - at.y;
        return Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, new Vector3(-x, Arm, -z)), 30f);
    }

    private void StepFeet(float dt, Vector3 ground, Quaternion heading, float speed, float yawRate, bool grounded)
    {
        if (!grounded)
        {
            Plant(ground, heading);
            return;
        }
        bool restless = speed > 0.5f || Mathf.Abs(yawRate) > 1f;
        for (int f = 0; f < feet.Length && !restless; f++) restless = feet[f].Swinging || Off(f, ground, heading) > FootSlack;
        if (!restless || body.Move == KaijuMove.Death)
        {
            still = true;
            for (int f = 0; f < feet.Length; f++) Settle(ref feet[f], 0f, 1f, dt);
            return;
        }
        KaijuGait gait = KaijuGait.At(Pace(speed, yawRate), gallop);
        // No faster than the feet go round, so that a foot never goes back in its step.
        gallop = Mathf.MoveTowards(gallop, KaijuGait.Gallops(speed, gallop > 0.5f) ? 1f : 0f, gait.Rate * dt);
        if (still)
        {
            // The foot that stands worst goes first.
            int worst = 2;
            for (int f = 0; f < feet.Length; f++) if (Off(f, ground, heading) > Off(worst, ground, heading) + 1f) worst = f;
            cycle = gait.LiftOff(worst);
            still = false;
        }
        cycle = Mathf.Repeat(cycle + gait.Rate * dt, 1f);
        Vector3 velocity = heading * Vector3.forward * speed;
        float going = Mathf.Clamp01(speed / 12f), yaw = heading.eulerAngles.y;
        for (int f = 0; f < feet.Length; f++)
        {
            ref Foot foot = ref feet[f];
            float s = gait.Swing(f, cycle);
            if (s < 0f)
            {
                if (foot.Swinging) Land(f, ref foot);
                foot.Shown = Vector3.Lerp(foot.Shown, foot.Plant, 1f - Mathf.Exp(-25f * dt));
                float stance = gait.Stance(f, cycle);
                Settle(ref foot, KaijuGait.PeelStanding(stance) * going, Mathf.Lerp(1f, Mathf.Sin(Mathf.PI * stance), going), dt);
                continue;
            }
            // It aims for the place that will be under its joint halfway through the next stance.
            float ahead = ((1f - s) * (1f - gait.Duty) + gait.Duty * 0.5f) / gait.Rate, turned = Mathf.Clamp(yawRate * ahead, -40f, 40f);
            Vector3 to = ground + Quaternion.Euler(0f, turned * 0.5f, 0f) * velocity * ahead + Quaternion.Euler(0f, turned, 0f) * heading * KaijuRig.Legs[f].Home;
            to.y = Floor(to, body.Owns);
            if (!foot.Swinging)
            {
                float far = Vector3.ProjectOnPlane(Local(foot.Plant) - to, Vector3.up).magnitude;
                // A foot that stands well, or that has missed most of its step, stays where it is.
                if (s > 0.8f || speed < 3f && far < 5f)
                {
                    Settle(ref foot, 0f, 1f, dt);
                    continue;
                }
                foot.Swinging = true;
                foot.From = foot.Shown;
                foot.FromYaw = foot.Yaw;
                foot.Start = s;
                foot.Done = 0f;
                foot.Step = Mathf.Clamp(far / 45f, 0.4f, 1.15f);
            }
            foot.Done = Mathf.Max(foot.Done, (s - foot.Start) / (1f - foot.Start));
            Vector3 p = Vector3.LerpUnclamped(Local(foot.From), to, KaijuGait.Path(foot.Done));
            p.y = Mathf.Max(p.y, Floor(p, body.Owns)) + KaijuGait.Arc(foot.Done) * gait.Lift * foot.Step;
            p += heading * Vector3.right * (Mathf.Sign(KaijuRig.Legs[f].Home.x) * 3f * Mathf.Sin(Mathf.PI * foot.Done));
            foot.Shown = Vector3.Lerp(foot.Shown, Global(p), 1f - Mathf.Exp(-25f * dt));
            foot.Yaw = Mathf.LerpAngle(foot.FromYaw, yaw + turned, Ease(foot.Done));
            foot.Tilt = Quaternion.Slerp(foot.Tilt, Quaternion.identity, 1f - Mathf.Exp(-3f * dt));
            Settle(ref foot, KaijuGait.PeelSwinging(foot.Done) * foot.Step, 0f, dt);
            foot.Curl = foot.Peel * 0.6f * Ease(foot.Done * 3f);
        }
    }

    // Turning swings the shoulders round the hips, and the feet have to keep up with that too.
    private static float Pace(float speed, float yawRate)
    {
        float round = yawRate * Mathf.Deg2Rad * 60f;
        return Mathf.Sqrt(speed * speed + round * round);
    }

    private static void Settle(ref Foot foot, float peel, float load, float dt)
    {
        float k = 1f - Mathf.Exp(-14f * dt);
        foot.Peel = Mathf.Lerp(foot.Peel, peel, k);
        foot.Load = Mathf.Lerp(foot.Load, load, k);
        if (!foot.Swinging) foot.Curl = Mathf.Lerp(foot.Curl, 0f, k);
    }

    private void Land(int f, ref Foot foot)
    {
        foot.Swinging = false;
        Vector3 down = Local(foot.Shown);
        down.y = Floor(down, body.Owns);
        foot.Plant = Global(down);
        foot.Tilt = Slope(down);
        Landed?.Invoke(f, down);
    }

    private float Off(int f, Vector3 ground, Quaternion heading)
    {
        Vector3 off = Local(feet[f].Plant) - (ground + heading * KaijuRig.Legs[f].Home);
        off.y = 0f;
        return off.magnitude;
    }

    private int Index(Transform bone) => Array.IndexOf(bones, bone);

    private void Layer(string name, float weight, bool flip = false)
    {
        if (weight <= 0f) return;
        KaijuRig.Turn[] pose = poses[name];
        for (int i = 0; i < now.Length; i++) Blend(i, flip ? Flip(pose[mirror[i]]) : pose[i], weight);
    }

    private void Blend(int i, KaijuRig.Turn to, float weight)
    {
        now[i].Loc = Vector3.Lerp(now[i].Loc, to.Loc, weight);
        now[i].Rot = Quaternion.Slerp(now[i].Rot, to.Rot, weight);
    }

    private static KaijuRig.Turn Flip(KaijuRig.Turn t) => new KaijuRig.Turn
    {
        Loc = new Vector3(-t.Loc.x, t.Loc.y, t.Loc.z),
        Rot = new Quaternion(t.Rot.x, -t.Rot.y, -t.Rot.z, t.Rot.w),
    };

    // The slam: the port arm goes up like the starboard one.
    private void RaiseOther(float weight)
    {
        KaijuRig.Turn[] pose = poses["claw"];
        for (int i = 0; i < bones.Length; i++)
        {
            string n = bones[i].name;
            if (n[n.Length - 1] == 'L' && (n.StartsWith("arm", StringComparison.Ordinal) || n.StartsWith("fore", StringComparison.Ordinal) ||
                n.StartsWith("hand", StringComparison.Ordinal) || n.StartsWith("finger", StringComparison.Ordinal)))
                Blend(i, Flip(pose[mirror[i]]), weight);
        }
    }

    private void Tail(float dt, KaijuMove move, KaijuStage stage, float t, float part)
    {
        float side = 0f;
        if (move == KaijuMove.Tail)
            side = stage == KaijuStage.Windup ? 22f * part : stage == KaijuStage.Active ? Mathf.Lerp(22f, -22f, Ease(t / 0.7f)) : -22f * part;
        // Each joint follows the one before it, so a swing of the hips runs down the tail as a wave.
        float yaw = Mathf.Clamp(-0.55f * ride.Bend - 0.45f * ride.HipYaw, -8f, 8f), lift = Mathf.Clamp(0.35f * ride.HipUp, -3f, 3f);
        float k = 1f - Mathf.Exp(-6f * dt);
        for (int i = 0; i < tail.Length; i++)
        {
            yaw = tailYaw[i] = Mathf.Lerp(tailYaw[i], yaw, k);
            lift = tailPitch[i] = Mathf.Lerp(tailPitch[i], lift, k);
            float sway = 1.6f * Mathf.Sin(Time.time * 0.9f - i * 0.55f);
            tail[i].localRotation = Quaternion.Euler(lift, side + yaw + sway, 0f) * tail[i].localRotation;
        }
    }

    private void Aim(float dt, KaijuMove move)
    {
        float want = !body.HasAim ? 0f : move switch
        {
            KaijuMove.Lance => 1f,
            KaijuMove.None or KaijuMove.Jaws or KaijuMove.Barrage => 0.7f,
            KaijuMove.Claw => 0.4f,
            _ => 0f,
        };
        aimWeight = Mathf.MoveTowards(aimWeight, want, dt * 1.2f);
        if (aimWeight <= 0.001f) return;
        Vector3 along = mouth.position - neck[neck.Length - 1].position;
        Vector3 facing = root.InverseTransformDirection(along);
        Vector3 wanted = root.InverseTransformDirection(Clamped(mouth.position, Local(body.ShownAim)));
        float dy = Mathf.DeltaAngle(Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg, Mathf.Atan2(wanted.x, wanted.z) * Mathf.Rad2Deg);
        float dp = (Mathf.Atan2(wanted.y, new Vector2(wanted.x, wanted.z).magnitude) - Mathf.Atan2(facing.y, new Vector2(facing.x, facing.z).magnitude)) * Mathf.Rad2Deg;
        dy *= aimWeight / neck.Length;
        dp = Mathf.Clamp(dp, -60f, 80f) * aimWeight / neck.Length;
        Quaternion yawStep = Quaternion.AngleAxis(dy, root.up);
        Vector3 flat = Vector3.ProjectOnPlane(along, root.up);
        Vector3 axis = flat.sqrMagnitude > 1e-6f ? Vector3.Cross(root.up, flat).normalized : root.right;
        Quaternion step = Quaternion.AngleAxis(-dp, yawStep * axis) * yawStep;
        for (int i = 0; i < neck.Length; i++) neck[i].rotation = step * neck[i].rotation;
    }

    /// <summary>The nearest direction to the target that the neck can reach.</summary>
    public Vector3 Clamped(Vector3 from, Vector3 to)
    {
        Vector3 d = root.InverseTransformDirection(to - from);
        if (d.sqrMagnitude < 1e-4f) return root.forward;
        float y = Mathf.Clamp(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -80f, 80f);
        float p = Mathf.Clamp(Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -50f, 70f);
        return root.rotation * (Quaternion.Euler(-p, y, 0f) * Vector3.forward);
    }

    private static void Solve(Transform a, Transform b, Transform c, Vector3 target)
    {
        Vector3 from = a.position, knee = b.position;
        float l1 = Vector3.Distance(from, knee), l2 = Vector3.Distance(knee, c.position);
        Vector3 toward = target - from;
        float reach = Mathf.Clamp(toward.magnitude, Mathf.Abs(l1 - l2) + 0.5f, (l1 + l2) * 0.999f);
        Vector3 dir = toward.normalized, side = Vector3.Cross(dir, knee - from);
        if (side.sqrMagnitude < 1e-6f) return;
        float bend = Mathf.Acos(Mathf.Clamp((l1 * l1 + reach * reach - l2 * l2) / (2f * l1 * reach), -1f, 1f)) * Mathf.Rad2Deg;
        Vector3 to = from + Quaternion.AngleAxis(bend, side.normalized) * dir * l1;
        a.rotation = Quaternion.FromToRotation(knee - from, to - from) * a.rotation;
        Vector3 m = b.position;
        b.rotation = Quaternion.FromToRotation(c.position - m, target - m) * b.rotation;
    }
}
