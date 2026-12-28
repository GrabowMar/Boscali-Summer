using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;

namespace BoscaliSummer.Features.Airframes.Presentation;

// What there is to see and hear of the jumper: the trike's own pilot in the posture the flight asks for, the wings of the suit
// between the limbs, the pack, the canopy, and the air. Everything on the body is in the torso's axes: x right, y to the head,
// z out of the chest, from the pelvis.
internal sealed class PalagliderSuit : MonoBehaviour
{
    private const int UpperArm = PilotSkeleton.UpperArm, Thigh = PilotSkeleton.Thigh;
    private const int ArmCells = 5, LegCells = 4, Columns = PalagliderFabric.Across;
    private const float NeckBends = 62f, Detail = 400f, Audible = 900f;
    private static readonly Vector3 Skull = new Vector3(0f, .07f, .062f), Eyes = new Vector3(0f, .10f, .15f); // from the joint of the neck
    private static readonly Vector3 Harness = new Vector3(0f, .55f, -.02f); // where the canopy hangs on the shoulders
    private static readonly float[] ArmRows = { 0f, .03f, .06f, .11f, .22f, .38f, .57f, .80f, 1f }, LegRows = { 0f, .14f, .30f, .47f, .64f, .80f, .92f, 1f };
    private static readonly float[] Behind = { .13f, .31f, .53f, .78f, 1f }; // of the way from the arm to the trailing edge

    // One side of the body, given for the right one.
    private struct Pose
    {
        internal Vector3 Wrist, Fingers, Thumb, Elbow, Ankle, Toe, Knee;

        internal static Pose Mix(in Pose a, in Pose b, float t) => new Pose
        {
            Wrist = Vector3.Lerp(a.Wrist, b.Wrist, t), Fingers = Vector3.Slerp(a.Fingers, b.Fingers, t), Thumb = Vector3.Slerp(a.Thumb, b.Thumb, t),
            Elbow = Vector3.Slerp(a.Elbow, b.Elbow, t), Ankle = Vector3.Lerp(a.Ankle, b.Ankle, t), Toe = Vector3.Slerp(a.Toe, b.Toe, t), Knee = Vector3.Slerp(a.Knee, b.Knee, t),
        };
    }

    private static readonly Pose Sit = new Pose
    {
        Wrist = new Vector3(.20f, .10f, .20f), Fingers = new Vector3(-.2f, -.1f, 1f), Thumb = new Vector3(-1f, .2f, 0f), Elbow = new Vector3(1f, -.45f, -.5f),
        Ankle = new Vector3(.149f, -.563f, .588f), Toe = new Vector3(.08f, -.3f, .95f), Knee = new Vector3(.25f, .4f, 1f),
    };
    private static readonly Pose Tuck = new Pose
    {
        Wrist = new Vector3(.25f, .06f, .06f), Fingers = new Vector3(-.05f, -1f, .1f), Thumb = new Vector3(-.35f, .1f, 1f), Elbow = new Vector3(1f, 0f, -.9f),
        Ankle = new Vector3(.125f, -.80f, -.10f), Toe = new Vector3(.05f, -.85f, .5f), Knee = new Vector3(.1f, 0f, 1f),
    };
    private static readonly Pose Fly = new Pose
    {
        Wrist = new Vector3(.566f, .364f, 0f), Fingers = new Vector3(1f, -.3f, 0f), Thumb = new Vector3(.3f, 1f, 0f), Elbow = new Vector3(0f, 1f, -.25f),
        Ankle = new Vector3(.373f, -.795f, 0f), Toe = new Vector3(.32f, -.92f, .25f), Knee = new Vector3(.1f, 0f, 1f),
    };
    private static readonly Pose Hang = new Pose
    {
        Wrist = new Vector3(.281f, .904f, .082f), Fingers = new Vector3(-.05f, .72f, .7f), Thumb = new Vector3(-1f, 0f, 0f), Elbow = new Vector3(1f, -.45f, .1f),
        Ankle = new Vector3(.135f, -.79f, .06f), Toe = new Vector3(.12f, -.45f, .9f), Knee = new Vector3(.12f, .1f, 1f),
    };
    // The arms alone: brakes pulled right down; the right hand at the pocket on the thigh and letting the pilot chute go; standing.
    private static readonly Pose Flared = Arm(new Vector3(.29f, .10f, .15f), new Vector3(0f, -.35f, 1f), new Vector3(-1f, 0f, 0f), new Vector3(1f, .1f, -.8f));
    private static readonly Pose Reach = Arm(new Vector3(.24f, -.10f, -.02f), new Vector3(-.1f, -1f, -.1f), new Vector3(-.3f, 0f, 1f), new Vector3(1f, .2f, -.6f));
    private static readonly Pose Throw = Arm(new Vector3(.58f, .14f, -.20f), new Vector3(.9f, -.3f, -.3f), new Vector3(.2f, 1f, 0f), new Vector3(.2f, .4f, -1f));
    private static readonly Pose Guard = Arm(new Vector3(.24f, .52f, .34f), new Vector3(-.3f, .5f, .8f), new Vector3(-1f, .2f, .2f), new Vector3(1f, -.5f, 0f));
    private static readonly Pose Stand = Arm(new Vector3(.27f, .06f, .10f), new Vector3(-.05f, -1f, .3f), new Vector3(-.3f, .2f, 1f), new Vector3(.8f, 0f, -1f));

    private static Pose Arm(Vector3 wrist, Vector3 fingers, Vector3 thumb, Vector3 elbow) =>
        new Pose { Wrist = wrist, Fingers = fingers, Thumb = thumb, Elbow = elbow, Ankle = Hang.Ankle, Toe = Hang.Toe, Knee = Hang.Knee };

    private readonly Vector3[] limbs = new Vector3[12]; // per side, left first: shoulder, elbow, wrist, hip, knee, ankle
    private readonly Vector3[] fists = new Vector3[2];
    private readonly Vector3[] nose = new Vector3[ArmCells * Columns], chord = new Vector3[ArmCells * Columns], back = new Vector3[ArmCells * Columns], bow = new Vector3[ArmCells * Columns];
    private PalagliderJumper jumper;
    private Transform frame, helmet, scarf;
    private Renderer[] worn;
    private SkinnedMeshRenderer body;
    private PilotSkeleton skeleton;
    private PalagliderFabric wings;
    private PalagliderCanopy canopy;
    private PalagliderVisuals.Outfit outfit; // the colours of the trike he left
    private Mesh pack;
    private AudioSource wind, roar, flutter, lines, once, vario;
    private float seat, tilt, steps, beepAt;
    private bool inside, cracked, dead;

    internal static PalagliderSuit Build(PalagliderJumper jumper, Aircraft trike)
    {
        Transform root = PalagliderVisuals.Child("Palaglider_jumper", jumper.transform, Vector3.zero);
        PalagliderSuit suit = root.gameObject.AddComponent<PalagliderSuit>();
        suit.jumper = jumper;
        suit.frame = PalagliderVisuals.Child("torso", root, Vector3.zero);
        suit.seat = Mathf.DeltaAngle(0f, trike.transform.eulerAngles.x) - PalagliderMotion.Recline;
        suit.body = trike.GetComponent<PalagliderRig>().Double(suit.frame, out suit.helmet, out suit.scarf);
        suit.skeleton = new PilotSkeleton(suit.body);
        suit.body.localBounds = new Bounds(new Vector3(0f, -.05f, .1f), new Vector3(1.6f, 2.5f, 1.6f));
        suit.worn = new[] { suit.helmet.GetComponentInChildren<Renderer>(), suit.scarf.GetComponentInChildren<Renderer>() };
        foreach (Renderer r in suit.worn) r.shadowCastingMode = ShadowCastingMode.On;
        suit.outfit = PalagliderVisuals.Side(trike.TryGetComponent(out PalagliderLiverySwapper livery) ? livery.Current : 0);
        suit.Sew();
        suit.canopy = PalagliderCanopy.Build(root, suit.outfit);
        suit.wind = suit.Voice("palaglider-wind", true, 1f);
        suit.roar = suit.Voice("palaglider-roar", true, 5f);
        suit.flutter = suit.Voice("palaglider-flutter", true, 3f);
        suit.lines = suit.Voice("palaglider-lines", true, 1f);
        suit.vario = suit.Voice("palaglider-vario", false, 1f);
        suit.once = suit.Voice(null, false, 6f);
        return suit;
    }

    private AudioSource Voice(string clip, bool loop, float near)
    {
        AudioSource source = PalagliderAudio.Source(transform, loop, near);
        AudioKit.Route(source, AudioMixerKind.Effects);
        if (clip != null) source.clip = SfxClips.Get(clip);
        return source;
    }

    private void Sew()
    {
        wings = new PalagliderFabric("wings", frame, outfit.JumpSuit);
        for (int side = -1; side <= 1; side += 2)
            for (int j = 0; j < ArmCells; j++)
            {
                float from = side * (.38f + .108f * j), to = side * (.38f + .108f * (j + 1));
                wings.Cell(from, to, ArmRows, .9f, PalagliderFabric.Top);
                wings.Cell(from, to, ArmRows, .9f, PalagliderFabric.Below);
            }
        for (int j = 0; j < LegCells; j++)
        {
            float from = -.30f + .15f * j;
            wings.Cell(from, from + .15f, LegRows, .9f, PalagliderFabric.Top);
            wings.Cell(from, from + .15f, LegRows, .9f, PalagliderFabric.Below);
        }
        pack = Pack();
        PalagliderVisuals.Show(pack, frame, outfit.Pack, true);
    }

    // Where the eyes are when they look this way.
    internal Vector3 Eye(Quaternion view) => frame.TransformPoint(skeleton.Rest[PilotSkeleton.Head]) + view * Eyes;

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (dt <= 0f || cam == null) return;
        if (!dead && jumper.Pilot.animationState == PilotDismounted.PilotState.dead)
        {
            dead = true;
            frame.gameObject.SetActive(false); // the game's death animation lays its pilot down, this figure cannot
            jumper.ShowVanillaPilot();
        }
        WingsuitFlight flight = jumper.Flight;
        Vector3 air = jumper.Air;
        bool down = jumper.DownFor >= 0f, own = jumper.Inside;
        float away = Vector3.Distance(cam.transform.position, transform.position);
        if (own != inside)
        {
            inside = own;
            foreach (Renderer r in worn) r.shadowCastingMode = own ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
        }
        Sound(flight, air.magnitude, away, own, down);
        if (away > Detail && Time.frameCount % 8 != 0) return;

        float t = flight.Airborne, open = flight.Open;
        if (!dead)
        {
            float belly = Mathf.Lerp(seat, 90f - flight.Nose(air) * Mathf.Rad2Deg, WingsuitFlight.Smooth(.25f, 1.4f, t));
            float turned = Mathf.Lerp(belly, 0f, down ? 1f : WingsuitFlight.Smooth(.25f, .65f, open));
            tilt = t < .1f ? turned : Mathf.Lerp(tilt, turned, 1f - Mathf.Exp(-dt / .08f));
            frame.localRotation = Quaternion.Euler(tilt, 0f, 0f);
            Head(own ? cam.transform.rotation : transform.rotation * Quaternion.Euler(12f, 0f, 0f));
            for (int k = 0; k < 2; k++) Limbs(k, flight, t, open, down, air.sqrMagnitude, dt);
            Wings(Mathf.Clamp01(air.magnitude / 24f) * flight.Spread, down ? 0f : air.magnitude, open);
        }

        if (canopy == null) return;
        // Killed in the air, the canopy stays: a rag streaming above the falling body until it is down.
        if (dead) open = Mathf.Min(open, .45f);
        if (down && !(dead && open > 0f && jumper.Pilot.radarAlt >= 20f))
        {
            if (open > .3f && jumper.Pilot.radarAlt < 20f) canopy.Drop(Under());
            else Destroy(canopy.gameObject);
            canopy = null;
            return;
        }
        // It hangs in the wind behind its jumper first and is overhead once it flies.
        Vector3 across = transform.right, stream = Vector3.ProjectOnPlane(-air, across).normalized;
        Vector3 axis = Vector3.Slerp(stream, transform.up, WingsuitFlight.Smooth(.40f, .85f, open));
        canopy.transform.SetPositionAndRotation(frame.TransformPoint(Harness), Quaternion.LookRotation(Vector3.Cross(across, axis), axis));
        canopy.Fly(open, flight.Left, flight.Right, frame.TransformPoint(fists[0]), frame.TransformPoint(fists[1]));
    }

    // Whatever the canopy came down on, so that it stays on a moving deck.
    private Transform Under() =>
        Physics.Raycast(transform.position, Vector3.down, out RaycastHit hit, 5f, PhysicsLayers.OnlySolid, QueryTriggerInteraction.Ignore) && hit.rigidbody != null
            ? hit.rigidbody.transform : Datum.origin;

    private void Head(Quaternion look)
    {
        Vector3 neck = skeleton.Rest[PilotSkeleton.Head];
        Quaternion turn = Quaternion.RotateTowards(Quaternion.identity, Quaternion.Inverse(frame.rotation) * look, NeckBends), half = Quaternion.Slerp(Quaternion.identity, turn, .4f);
        skeleton.Trunk(Vector3.zero, Quaternion.identity);
        skeleton.Bone(PilotSkeleton.Head - 1, half, skeleton.Rest[PilotSkeleton.Head - 1]);
        skeleton.Bone(PilotSkeleton.Head, turn, neck);
        helmet.SetLocalPositionAndRotation(neck + turn * Skull, turn);
        scarf.SetLocalPositionAndRotation(neck + half * Skull, half * Quaternion.Euler(PalagliderMotion.Recline, 0f, 0f));
    }

    private void Limbs(int k, WingsuitFlight flight, float t, float open, bool down, float air2, float dt)
    {
        bool right = k == 1;
        float s = right ? 1f : -1f, pull = right ? flight.Right : flight.Left;
        Pose at = Pose.Mix(Pose.Mix(Sit, Tuck, WingsuitFlight.Smooth(.1f, .65f, t)), Fly, WingsuitFlight.Smooth(.7f, WingsuitFlight.SpreadTime, t));
        if (open > 0f)
        {
            Pose legs = Pose.Mix(at, Hang, WingsuitFlight.Smooth(.10f, .55f, open));
            if (right) at = Pose.Mix(Pose.Mix(at, Reach, WingsuitFlight.Smooth(0f, .09f, open)), Throw, WingsuitFlight.Smooth(.10f, .17f, open));
            at = Pose.Mix(at, Guard, right ? WingsuitFlight.Smooth(.18f, .42f, open) : WingsuitFlight.Smooth(0f, .25f, open));
            Pose braking = Pose.Mix(Hang, Flared, pull);
            braking.Wrist.z += .16f * 4f * pull * (1f - pull); // down in front of the shoulders, not through them
            at = Pose.Mix(at, braking, WingsuitFlight.Smooth(.42f, .82f, open));
            at.Ankle = legs.Ankle;
            at.Toe = legs.Toe;
            at.Knee = legs.Knee;
        }
        if (down)
        {
            // It runs the last speed off, then stands.
            float pace = Mathf.Clamp01(jumper.Pilot.speed / 4f);
            if (right) steps += dt * (3f + 7f * pace) * (pace > .05f ? 1f : 0f);
            float phase = steps + (right ? 0f : Mathf.PI), arms = Mathf.Clamp01(jumper.DownFor / .7f);
            Pose legs = at;
            at = Pose.Mix(at, Stand, arms);
            at.Ankle = Vector3.Lerp(legs.Ankle, new Vector3(.11f, -.80f + .20f * pace * Mathf.Max(Mathf.Cos(phase), 0f), .34f * pace * Mathf.Sin(phase) - .02f), Mathf.Clamp01(jumper.DownFor / .15f));
            at.Toe = Vector3.Slerp(legs.Toe, new Vector3(.12f, -.02f, 1f), Mathf.Clamp01(jumper.DownFor / .15f));
        }
        else if (open <= 0f)
        {
            // Nobody holds an arm still in this wind.
            float shake = Mathf.Min(air2 / 1300f, 1.5f) * .007f, beat = Time.time * 7f + k * 40f;
            at.Wrist += new Vector3(0f, Mathf.PerlinNoise(beat, 3f) - .5f, Mathf.PerlinNoise(beat, 9f) - .5f) * 2f * shake;
            at.Ankle += new Vector3(0f, 0f, Mathf.PerlinNoise(beat, 17f) - .5f) * 2f * shake;
        }

        Vector3 Side(Vector3 p) => new Vector3(p.x * s, p.y, p.z);
        int arm = UpperArm + 3 * k, leg = Thigh + 3 * (skeleton.Rest[Thigh].x > 0f == right ? 0 : 1), own = 6 * k; // the skeleton names its legs from the other side
        Vector3 fingers = Side(at.Fingers).normalized, shoulder = skeleton.Rest[arm], hip = skeleton.Rest[leg], toe = Side(at.Toe).normalized;
        limbs[own] = shoulder;
        limbs[own + 1] = skeleton.Limb(arm, Quaternion.identity, shoulder, Side(at.Wrist), Side(at.Elbow), Quaternion.LookRotation(Side(at.Thumb), fingers), true);
        limbs[own + 2] = skeleton.At(arm + 2);
        limbs[own + 3] = hip;
        limbs[own + 4] = skeleton.Limb(leg, Quaternion.identity, hip, Side(at.Ankle), Side(at.Knee), Quaternion.LookRotation(Vector3.Cross(toe, Vector3.Cross(new Vector3(0f, .4f, 1f), toe)), toe), false);
        limbs[own + 5] = skeleton.At(leg + 2);
        fists[k] = limbs[own + 2] + fingers * PalagliderMotion.PalmAlong;
        if (body.sharedMesh.blendShapeCount > k) body.SetBlendShapeWeight(k, 100f);
    }

    // full: how hard the air fills the cells, 0 to 1. Slack cloth flaps, full cloth only trembles at the back.
    private void Wings(float full, float speed, float open)
    {
        float slack = (1f - full) * Mathf.Clamp01(speed / 20f), unzipped = WingsuitFlight.Smooth(.3f, .7f, open), now = Time.time;
        for (int k = 0; k < 2; k++)
        {
            float s = k == 0 ? -1f : 1f;
            Vector3 shoulder = limbs[6 * k], elbow = limbs[6 * k + 1], wrist = limbs[6 * k + 2] + (fists[k] - limbs[6 * k + 2]) * .25f;
            Vector3 leg = Vector3.Lerp(limbs[6 * k + 3], limbs[6 * k + 4], .80f) + new Vector3(.05f * s, 0f, 0f);
            Vector3 tied = Vector3.Lerp(leg, new Vector3(.15f * s, .02f, -.02f), unzipped);
            Vector3 corner = wrist + (Vector3.down + (tied - wrist).normalized * .8f).normalized * .17f;
            for (int i = 0; i < nose.Length; i++)
            {
                float u = (i / Columns + i % Columns / (Columns - 1f)) / ArmCells;
                Vector3 q = shoulder * ((1f - u) * (1f - 2f * u)) + elbow * (4f * u * (1f - u)) + wrist * (u * (2f * u - 1f));
                Vector3 along = shoulder * (4f * u - 3f) + elbow * (4f - 8f * u) + wrist * (4f * u - 1f);
                Vector3 rear = Vector3.Lerp(tied, corner, u), ahead = Vector3.ProjectOnPlane(q - rear, along).normalized;
                rear += ahead * (.05f * 4f * u * (1f - u));
                nose[i] = q + ahead * Mathf.Lerp(.095f, .062f, u);
                chord[i] = rear - nose[i];
                back[i] = (s * Vector3.Cross(along, chord[i])).normalized;
                bow[i] = new Vector3(-.075f * s * (1f - u), 0f, 0f);
            }
            for (int j = 0; j < ArmCells; j++)
                for (int side = 0; side < 2; side++)
                    for (int c = 0; c < Columns; c++)
                    {
                        int i = j * Columns + c;
                        float u = (j + c / (Columns - 1f)) / ArmCells, long_ = chord[i].magnitude, lead = Mathf.Min(Mathf.Lerp(.095f, .062f, u), long_ * .6f);
                        float thick = side == 0 ? Mathf.Lerp(.135f, .078f, u) : Mathf.Lerp(.092f, .062f, u), puff = Mathf.Sin(c / (Columns - 1f) * Mathf.PI) * .020f * full;
                        Vector3 way = chord[i] / Mathf.Max(long_, .01f);
                        for (int r = 0; r < ArmRows.Length; r++)
                        {
                            float d, h, w = 0f;
                            if (r < 4) { float a = r * Mathf.PI / 6f; d = lead * (1f - Mathf.Cos(a)); h = Mathf.Sin(a) * thick; } // round the sleeve
                            else
                            {
                                w = Behind[r - 4];
                                d = Mathf.Lerp(lead, long_, w);
                                h = thick * Mathf.Pow(1f - w, 1.3f) * (1f + 1.3f * w) * Mathf.Lerp(Mathf.Lerp(1f, .35f, w), 1f, full) + .004f + puff * (1f - w * .7f);
                            }
                            float share = d / Mathf.Max(long_, .01f), wave = Mathf.Sin(now * Mathf.Lerp(38f, 71f, full) - d * 14f + u * 5f + k) * .6f + Mathf.Sin(now * 53f - d * 23f + u * 11f) * .4f;
                            float lift = full * .030f * 4f * w * (1f - w) + wave * w * w * (.008f * full + .055f * slack);
                            wings.Put(nose[i] + way * d + bow[i] * (4f * share * (1f - share)) + back[i] * ((side == 0 ? h : -h) + lift));
                        }
                    }
        }
        for (int j = 0; j < LegCells; j++)
            for (int side = 0; side < 2; side++)
                for (int c = 0; c < Columns; c++)
                    foreach (float v in LegRows)
                    {
                        float u = (j + c / (Columns - 1f)) / LegCells, puff = Mathf.Sin(c / (Columns - 1f) * Mathf.PI) * .022f * full, out_ = 2f * u - 1f;
                        Vector3 p = Vector3.Lerp(Down(0, v, out_), Down(1, v, out_), u);
                        float h = Mathf.Lerp(.072f, .006f, v * v) + puff * (1f - v * .6f);
                        float wave = Mathf.Sin(now * 61f - v * 11f + u * 7f) * v * v * (.007f * full + .035f * slack);
                        wings.Put(p + new Vector3(0f, 0f, (side == 0 ? -h : h) + wave));
                    }
        wings.Done();
    }

    // Down a leg from the crotch to a hand's breadth past the ankle; the hem is cut hollow between the feet.
    private Vector3 Down(int k, float v, float out_)
    {
        const float Knee = .43f, Ankle = .89f;
        Vector3 hip = limbs[6 * k + 3] + Vector3.down * .05f, knee = limbs[6 * k + 4], ankle = limbs[6 * k + 5];
        if (v < Knee) return Vector3.Lerp(hip, knee, v / Knee);
        return v < Ankle ? Vector3.Lerp(knee, ankle, (v - Knee) / (Ankle - Knee))
            : ankle + (ankle - knee).normalized * ((v - Ankle) / (1f - Ankle) * Mathf.Lerp(.03f, .10f, out_ * out_));
    }

    // The slim pack on the back.
    private static Mesh Pack()
    {
        const int Rings = 9, Round = 24;
        var at = new Vector3[Rings * Round + 2];
        var uv = new Vector2[at.Length];
        var triangles = new int[(Rings * Round) * 6];
        for (int r = 0; r < Rings; r++)
        {
            float y = r / (Rings - 1f) * 2f - 1f, slim = Mathf.Pow(1f - y * y * y * y, .3f) * .5f + .5f;
            if (r == 0 || r == Rings - 1) slim = .55f;
            for (int i = 0; i < Round; i++)
            {
                float a = i * 2f * Mathf.PI / Round, x = Mathf.Cos(a), z = Mathf.Sin(a);
                at[r * Round + i] = new Vector3(Mathf.Sign(x) * Mathf.Sqrt(Mathf.Abs(x)) * .125f * slim * (1f + .12f * y), .30f + y * .205f, -.168f + (y > 0f ? .02f * y : -.03f * y) + Mathf.Sign(z) * Mathf.Sqrt(Mathf.Abs(z)) * .052f * slim);
            }
        }
        at[Rings * Round] = new Vector3(0f, .095f, -.14f);
        at[Rings * Round + 1] = new Vector3(0f, .505f, -.15f);
        for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(.17f + .06f * (i % Round) / Round, .345f + .04f * (i / Round) / Rings);
        int n = 0;
        for (int i = 0; i < Round; i++)
        {
            int next = (i + 1) % Round;
            for (int r = 0; r < Rings - 1; r++)
            {
                int a = r * Round + i, b = r * Round + next;
                foreach (int v in new[] { a, a + Round, b, b, a + Round, b + Round }) triangles[n++] = v;
            }
            foreach (int v in new[] { Rings * Round, i, next, Rings * Round + 1, (Rings - 1) * Round + next, (Rings - 1) * Round + i }) triangles[n++] = v;
        }
        var mesh = new Mesh { name = "Palaglider_pack", vertices = at, uv = uv, triangles = triangles };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        return mesh;
    }

    // A click, half a second of nothing, then the roar builds with the speed. Under the canopy only the lines are left.
    private void Sound(WingsuitFlight flight, float speed, float away, bool own, bool down)
    {
        bool near = away < Audible;
        float flying = down ? 0f : 1f, open = flight.Open, suit = flight.Spread;
        wind.spatialBlend = lines.spatialBlend = vario.spatialBlend = 0f;
        roar.spatialBlend = flutter.spatialBlend = own ? 0f : 1f;
        PalagliderAudio.Loop(wind, own ? flying * Mathf.Min(speed * speed / 420f, .8f) : 0f, .75f + speed * .012f);
        PalagliderAudio.Loop(roar, near ? flying * Mathf.Pow(Mathf.InverseLerp(12f, 62f, speed), 1.3f) * .9f : 0f, .80f + speed * .006f);
        float loose = 4f * suit * (1f - suit), filling = 4f * WingsuitFlight.Smooth(.2f, .5f, open) * (1f - WingsuitFlight.Smooth(.6f, 1f, open));
        PalagliderAudio.Loop(flutter, near ? flying * Mathf.Min(speed / 36f, 1.2f) * Mathf.Max(suit * .22f + loose * .6f, Mathf.Min(filling, 1f) * .6f) : 0f, .8f + speed * .008f);
        PalagliderAudio.Loop(lines, own ? flying * WingsuitFlight.Smooth(.8f, 1f, open) * Mathf.InverseLerp(5f, 14f, speed) * .14f : 0f, .6f + speed * .035f);
        if (!cracked && open > .40f)
        {
            cracked = true;
            AudioClip crack = SfxClips.Get("palaglider-open");
            if (crack != null && near) { once.spatialBlend = own ? .3f : 1f; once.PlayOneShot(crack, .8f); }
        }
        if (!jumper.Mine || down || flight.Pulled || Time.time < beepAt) return;
        int alarm = WingsuitFlight.Alarm(jumper.Pilot.radarAlt, -jumper.Air.y);
        if (alarm == 0 || flight.Airborne < 1f) return;
        beepAt = Time.time + (alarm == 1 ? .8f : .22f);
        vario.pitch = alarm == 1 ? 1.1f : 1.5f;
        vario.PlayOneShot(vario.clip, .35f);
    }

    private void OnDestroy()
    {
        wings?.Release();
        Destroy(pack);
    }
}
