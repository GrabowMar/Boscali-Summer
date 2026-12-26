using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// A shot at a reindeer or at the sleigh itself is a shot at the airframe that carries them: the hit goes to its sturdiest
// part. A blast reaches every hitbox at once, so only the first one in a frame passes it on.
internal sealed class ReindeerHit : MonoBehaviour, IDamageable
{
    private static readonly ArmorProperties Soft = new ArmorProperties();
    private static int blastFrame = -1;

    internal Aircraft Carrier;
    internal UnitPart Target;

    public void TakeDamage(float pierceDamage, float blastDamage, float amountAffected, float fireDamage, float impactDamage, PersistentID dealerID)
    {
        if (Carrier == null || Carrier.disabled) return;
        if (Target == null || Target.IsDetached() || Target.hitPoints <= 0f) Target = SleighTeam.Sturdiest(Carrier);
        if (Target == null) return;
        if (pierceDamage <= 0f && impactDamage <= 0f && fireDamage <= 0f)
        {
            if (blastFrame == Time.frameCount) return;
            blastFrame = Time.frameCount;
        }
        Target.TakeDamage(pierceDamage, blastDamage, amountAffected, fireDamage, impactDamage, dealerID);
    }

    public void ApplyDamage(float pierceDamage, float blastDamage, float fireDamage, float impactDamage) =>
        TakeDamage(pierceDamage, blastDamage, 1f, fireDamage, impactDamage, PersistentID.None);

    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }

    public void Break(Vector3 velocity, Vector3 relativePos) { }

    public ArmorProperties GetArmorProperties() => Target != null ? Target.GetArmorProperties() : Soft;

    public Unit GetUnit() => Carrier;

    public float GetMass() => 150f;

    public Transform GetTransform() => transform;
}

// Santa's team around the rail-flown donor airframe: the sleigh with Santa, eight reindeer in pairs and Rudolph leading
// with his red nose, traces and reins between them, bells. Smoke trails the sleigh as its hull goes; when it goes down the
// reindeer tear free, scatter into the night and vanish. Host only, like the rest of the anomaly.
internal static class SleighTeam
{
    // The whole team is scaled up so it reads from a fighter at gun range.
    private const float Scale = 1.6f, PairGap = 2.5f, PairHalf = .72f, Lead = 1.7f, FreeSeconds = 14f;
    private static readonly Vector3 Mount = new Vector3(0f, -1.6f, -1f); // the sleigh's place under the donor, its metres

    private sealed class Deer
    {
        internal Transform Body;
        internal ArtPlayer Player;
        internal Vector3 Seat, Velocity, Flight;
        internal float Phase, Rate;
    }

    private static readonly List<Deer> deer = new List<Deer>();
    private static readonly Vector3[] leftTrace = new Vector3[6], rightTrace = new Vector3[6], rein = new Vector3[2];
    private static GameObject team, freed;
    private static Deer rudolph;
    private const float NoseGlow = 14f;
    private static Transform nose;
    private static Light noseLight;
    private static LineRenderer left, right, leftRein, rightRein;
    private static ParticleSystem smoke;
    private static AudioSource bells;
    private static ArtClip run;
    private static Vector3 sleighFront, hands;
    private static float deerHeight, deerLength, freedAt = -1f;

    internal static bool Dressed => team != null;

    internal static void Dress(Aircraft carrier, AudioClip bellLoop)
    {
        Clear();
        UnitPart target = Sturdiest(carrier);
        team = new GameObject("Santa's Sleigh");
        team.transform.SetParent(carrier.transform, false);
        team.transform.localPosition = Mount;
        team.transform.localScale = Vector3.one * Scale;

        ArtModel sleigh = ChristmasArt.Model(ChristmasArt.Sleigh);
        var body = new GameObject("Sleigh");
        body.transform.SetParent(team.transform, false);
        ChristmasArt.Dress(body, sleigh, shadows: true);
        Hitbox(body, carrier, target, box: true, sleigh.Bounds);
        sleighFront = new Vector3(0f, sleigh.Bounds.size.y * .38f, sleigh.Bounds.max.z);
        hands = new Vector3(0f, sleigh.Bounds.size.y * .62f, sleigh.Bounds.max.z - sleigh.Bounds.size.z * .3f);

        ArtModel model = ChristmasArt.Model(ChristmasArt.Reindeer);
        run = model.Clip("run");
        deerHeight = model.Bounds.size.y;
        deerLength = model.Bounds.size.z;
        float y = sleigh.Bounds.size.y * .12f, z0 = sleighFront.z + Lead + deerLength * .5f;
        var rng = new System.Random();
        for (int i = 0; i < 9; i++)
        {
            bool lead = i == 8;
            int pair = i / 2;
            var seat = new Vector3(lead ? 0f : (i & 1) == 0 ? -PairHalf : PairHalf, y, z0 + pair * PairGap);
            var go = new GameObject(lead ? "Rudolph" : "Reindeer");
            go.transform.SetParent(team.transform, false);
            go.transform.localPosition = seat;
            if (lead) go.transform.localScale = Vector3.one * .92f;
            var d = new Deer
            {
                Body = go.transform,
                Player = ChristmasArt.Dress(go, model, shadows: true),
                Seat = seat,
                Phase = (float)rng.NextDouble() * 4f,
                Rate = .92f + (float)rng.NextDouble() * .16f
            };
            Hitbox(go, carrier, target, box: false, model.Bounds);
            deer.Add(d);
            if (lead) rudolph = d;
        }
        Nose();
        left = Strap("Trace", .07f);
        right = Strap("Trace", .07f);
        leftRein = Strap("Rein", .045f);
        rightRein = Strap("Rein", .045f);
        Smoke();
        if (bellLoop != null)
        {
            bells = team.AddComponent<AudioSource>();
            bells.clip = bellLoop;
            bells.loop = true;
            bells.spatialBlend = 1f;
            bells.rolloffMode = AudioRolloffMode.Linear;
            bells.minDistance = 150f;
            bells.maxDistance = 2500f;
            bells.volume = 1f;
            BoscaliSummer.Core.Effects.Fx.AudioKit.Route(bells, BoscaliSummer.Core.Effects.Fx.AudioMixerKind.Effects);
            bells.Play();
        }
    }

    // Every frame from ChristmasBoss: the gallop, the straps, Rudolph's nose, smoke for the hull, and the freed team's flight.
    internal static void Frame(float now, float dt, float hull)
    {
        if (deer.Count == 0) return;
        bool free = freedAt >= 0f;
        for (int i = 0; i < deer.Count; i++)
        {
            Deer d = deer[i];
            if (d.Body == null) continue;
            float time = now * d.Rate + d.Phase;
            d.Player.Play(run, time);
            if (!free)
            {
                d.Body.localPosition = d.Seat + Vector3.up * (Mathf.Sin(time * 6.8f) * .07f);
                continue;
            }
            d.Velocity = Vector3.MoveTowards(d.Velocity, d.Flight, 22f * dt);
            d.Body.position += d.Velocity * dt;
            if (d.Velocity.sqrMagnitude > 1f)
                d.Body.rotation = Quaternion.Slerp(d.Body.rotation, Quaternion.LookRotation(d.Velocity, Vector3.up), Mathf.Clamp01(dt * 2.2f));
        }
        if (!free && team != null) Straps();
        if (nose != null && rudolph != null && rudolph.Body != null)
        {
            nose.localPosition = rudolph.Player.Follow(rudolph.Player.Model.Front) + Vector3.forward * .04f;
            if (noseLight != null) noseLight.intensity = NoseGlow * (.8f + .2f * Mathf.Sin(now * 3.1f));
        }
        if (smoke != null)
        {
            ParticleSystem.EmissionModule emission = smoke.emission;
            float hurt = free ? 1f : Mathf.InverseLerp(.94f, .62f, hull);
            emission.rateOverTime = hurt <= 0f ? 0f : Mathf.Lerp(3f, 40f, hurt) * FxBus.Scales.Particles;
        }
        if (free && now - freedAt > FreeSeconds) Vanish();
    }

    // The sleigh is down: the reindeer tear loose and scatter, climbing away from the falling wreck.
    internal static void BreakFree(Vector3 velocity, float now)
    {
        if (team == null || freedAt >= 0f) return;
        freedAt = now;
        freed = new GameObject("Freed Reindeer");
        if (Datum.origin != null) freed.transform.SetParent(Datum.origin, false);
        Vector3 forward = MissionUnitOps.Flat(team.transform.forward);
        var rng = new System.Random();
        foreach (Deer d in deer)
        {
            if (d.Body == null) continue;
            foreach (Collider c in d.Body.GetComponents<Collider>()) Object.Destroy(c);
            Object.Destroy(d.Body.GetComponent<ReindeerHit>());
            Object.Destroy(d.Body.GetComponent<Rigidbody>());
            d.Body.SetParent(freed.transform, true);
            d.Velocity = velocity;
            float side = d.Seat.x != 0f ? Mathf.Sign(d.Seat.x) : (float)rng.NextDouble() - .5f;
            Vector3 away = Quaternion.AngleAxis(side * (25f + (float)rng.NextDouble() * 50f), Vector3.up) * forward;
            d.Flight = (away + Vector3.up * (.25f + (float)rng.NextDouble() * .35f)).normalized * (38f + (float)rng.NextDouble() * 18f);
        }
        foreach (LineRenderer line in new[] { left, right, leftRein, rightRein }) if (line != null) Object.Destroy(line.gameObject);
        left = right = leftRein = rightRein = null;
        if (bells != null) bells.loop = false;
        if (team != null)
        {
            RadGhostLook.Burst(team.transform.position + Vector3.up * 2f, fire: true);
            ParticleSystem flames = RadGhostLook.NewEmbers("Sleigh Fire", team.transform, 2.4f, 260, RadGhostLook.FireColour);
            flames.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            ParticleSystem.EmissionModule emission = flames.emission;
            emission.rateOverTime = 110f * FxBus.Scales.Particles;
            flames.Play();
        }
    }

    internal static void Clear()
    {
        if (team != null) Object.Destroy(team);
        if (freed != null) Object.Destroy(freed);
        team = freed = null;
        deer.Clear();
        rudolph = null;
        nose = null;
        noseLight = null;
        left = right = leftRein = rightRein = null;
        smoke = null;
        bells = null;
        freedAt = -1f;
    }

    private static void Vanish()
    {
        foreach (Deer d in deer)
            if (d.Body != null) RadGhostLook.Burst(d.Body.position + Vector3.up * 1.5f);
        if (freed != null) Object.Destroy(freed);
        freed = null;
        deer.Clear();
        rudolph = null;
        nose = null;
        noseLight = null;
        freedAt = -1f;
    }

    internal static UnitPart Sturdiest(Aircraft carrier)
    {
        UnitPart best = null;
        if (carrier == null || carrier.partLookup == null) return null;
        foreach (UnitPart part in carrier.partLookup)
            if (part != null && !part.IsDetached() && (best == null || part.hitPoints > best.hitPoints)) best = part;
        return best;
    }

    // A collider the game's bullets and blasts find (layer and kinematic body as the elves have), passing hits on.
    private static void Hitbox(GameObject go, Aircraft carrier, UnitPart target, bool box, Bounds bounds)
    {
        go.layer = PhysicsLayers.IgnoreCollisions;
        if (box)
        {
            BoxCollider c = go.AddComponent<BoxCollider>();
            c.center = bounds.center;
            c.size = bounds.size * .9f;
        }
        else
        {
            CapsuleCollider c = go.AddComponent<CapsuleCollider>();
            c.direction = 2;
            c.center = new Vector3(0f, bounds.size.y * .5f, bounds.center.z);
            c.radius = bounds.size.y * .24f;
            c.height = bounds.size.z;
        }
        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        ReindeerHit hit = go.AddComponent<ReindeerHit>();
        hit.Carrier = carrier;
        hit.Target = target;
    }

    private static void Nose()
    {
        if (rudolph == null) return;
        GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(ball.GetComponent<Collider>());
        ball.name = "Rudolph's Nose";
        ball.transform.SetParent(rudolph.Body, false);
        ball.transform.localScale = Vector3.one * .13f;
        MeshRenderer r = ball.GetComponent<MeshRenderer>();
        r.sharedMaterial = ChristmasArt.Glow("rudolph-nose", new Color(4f, .22f, .14f));
        r.shadowCastingMode = ShadowCastingMode.Off;
        nose = ball.transform;
        // The light hangs ~1.7 m ahead of the nose: right at it, the 1/d² falloff turned Rudolph himself orange.
        var glow = new GameObject("Rudolph's Glow");
        glow.transform.SetParent(nose, false);
        glow.transform.localPosition = new Vector3(0f, 0f, 9f);
        noseLight = glow.AddComponent<Light>();
        noseLight.type = LightType.Point;
        noseLight.color = new Color(1f, .12f, .08f);
        noseLight.range = 18f;
        noseLight.intensity = NoseGlow;
        noseLight.shadows = LightShadows.None;
    }

    private static LineRenderer Strap(string name, float width)
    {
        var go = new GameObject(name);
        go.transform.SetParent(team.transform, false);
        LineRenderer line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.widthMultiplier = width * Scale;
        line.numCapVertices = 0;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = ChristmasArt.Glow("harness", new Color(.3f, .09f, .05f));
        return line;
    }

    // Traces from the sleigh's front corners along each side's reindeer to Rudolph's harness; reins from Santa's hands.
    private static void Straps()
    {
        for (int i = 0; i < 4; i++)
        {
            leftTrace[i + 1] = Chest(deer[i * 2]);
            rightTrace[i + 1] = Chest(deer[i * 2 + 1]);
        }
        Vector3 lead = Chest(rudolph);
        leftTrace[0] = sleighFront + Vector3.left * PairHalf * .7f;
        rightTrace[0] = sleighFront + Vector3.right * PairHalf * .7f;
        leftTrace[5] = rightTrace[5] = lead;
        Set(left, leftTrace);
        Set(right, rightTrace);
        rein[0] = hands + Vector3.left * .2f;
        rein[1] = Head(deer[0]);
        Set(leftRein, rein);
        rein[0] = hands + Vector3.right * .2f;
        rein[1] = Head(deer[1]);
        Set(rightRein, rein);
    }

    private static Vector3 Chest(Deer d) => d.Body.localPosition + new Vector3(0f, deerHeight * .5f, deerLength * .22f) * d.Body.localScale.y;

    private static Vector3 Head(Deer d) => d.Body.localPosition + d.Player.Follow(d.Player.Model.Front) * d.Body.localScale.y + Vector3.down * .08f;

    private static void Set(LineRenderer line, Vector3[] points)
    {
        if (line == null) return;
        if (line.positionCount != points.Length) line.positionCount = points.Length;
        line.SetPositions(points);
    }

    private static void Smoke()
    {
        var go = new GameObject("Sleigh Smoke");
        go.SetActive(false);
        go.transform.SetParent(team.transform, false);
        go.transform.localPosition = new Vector3(0f, 1f, -1.6f);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(.5f, 2f);
        main.startSize = new ParticleSystem.MinMaxCurve(3f, 6f);
        main.startColor = new Color(.16f, .15f, .15f, .55f);
        main.maxParticles = 240;
        if (Datum.origin != null)
        {
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
        }
        else main.simulationSpace = ParticleSystemSimulationSpace.World;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = .8f;
        ParticleSystem.SizeOverLifetimeModule grow = ps.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, .5f, 1f, 2.6f));
        ParticleSystem.ColorOverLifetimeModule fade = ps.colorOverLifetime;
        fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .1f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;
        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        SmokeFx.Bind(renderer, SmokeFx.Puff);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        go.SetActive(true);
        ps.Play();
        smoke = ps;
    }
}
