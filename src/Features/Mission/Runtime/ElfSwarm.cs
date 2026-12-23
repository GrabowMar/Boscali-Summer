using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

// What an elf (or Santa) is doing: it picks the clip it plays.
internal enum ElfAct : byte { Run, Attack, Wait, Throw, Swing, Rise, Rest }

// One of Santa's elves: not a game unit, just a collider the game's bullets and blasts already damage (BulletSim and
// DamageEffects look for IDamageable on what they hit). Moved and animated by ElfSwarm.
internal sealed class ChristmasElf : MonoBehaviour, IDamageable
{
    // A touch of blast armour keeps the game's blast falloff away from its 0/0 path.
    private static readonly ArmorProperties Armor = new ArmorProperties { blastArmor = .1f };

    internal ElfKind Kind;
    internal int Hits, Blows;
    internal bool Alive = true, Done, Flashing;
    internal float Speed, Phase, Radius, Stride, Clock;
    internal ArtPlayer Player;
    internal ElfAct Act;
    internal float ActAt, NextThrow, FlashUntil, FromTime, FadeAt = -1f;
    internal ArtClip From;
    internal Renderer Fuse;

    internal bool Bomber => Kind == ElfKind.Bomber;

    public void TakeDamage(float pierceDamage, float blastDamage, float amountAffected, float fireDamage, float impactDamage, PersistentID dealerID)
    {
        if (!Alive || pierceDamage + blastDamage * Mathf.Max(amountAffected, .2f) + fireDamage + impactDamage <= .01f) return;
        FlashUntil = Time.time + .09f;
        if (--Hits <= 0) ElfSwarm.Kill(this, shot: true);
    }

    public void ApplyDamage(float pierceDamage, float blastDamage, float fireDamage, float impactDamage) =>
        TakeDamage(pierceDamage, blastDamage, 1f, fireDamage, impactDamage, PersistentID.None);

    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }

    public void Break(Vector3 velocity, Vector3 relativePos) { }

    public ArmorProperties GetArmorProperties() => Armor;

    public Unit GetUnit() => null;

    public float GetMass() => Kind == ElfKind.Brute ? 160f : 35f;

    public Transform GetTransform() => transform;
}

// Santa himself, out of the snow every GiantEvery rounds: a 9 m angry old man who walks at the mech and swipes at it. His health
// counts weighted hits (ChristmasRules.HitWeight), so bullets, cannon splash and missiles all tell.
internal sealed class ChristmasGiant : MonoBehaviour, IDamageable
{
    private static readonly ArmorProperties Armor = new ArmorProperties { blastArmor = .1f };

    internal float Health, Full, Ground, Yaw, ActAt, FlashUntil, FromTime, FadeAt = -1f;
    internal bool Alive = true, Done, Flashing;
    internal ArtPlayer Player;
    internal ElfAct Act;
    internal ArtClip From;

    public void TakeDamage(float pierceDamage, float blastDamage, float amountAffected, float fireDamage, float impactDamage, PersistentID dealerID)
    {
        if (!Alive) return;
        float weight = ChristmasRules.HitWeight(pierceDamage, blastDamage, amountAffected) + (fireDamage + impactDamage > .01f ? .25f : 0f);
        if (weight <= 0f) return;
        Health -= weight;
        FlashUntil = Time.time + .06f;
        if (Health <= 0f) ElfSwarm.Fell(this);
    }

    public void ApplyDamage(float pierceDamage, float blastDamage, float fireDamage, float impactDamage) =>
        TakeDamage(pierceDamage, blastDamage, 1f, fireDamage, impactDamage, PersistentID.None);

    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }

    public void Break(Vector3 velocity, Vector3 relativePos) { }

    public ArmorProperties GetArmorProperties() => Armor;

    public Unit GetUnit() => null;

    public float GetMass() => 4000f;

    public Transform GetTransform() => transform;
}

// The endless rounds at the North Pole, host only. Elves pour out of the huts round the arena (or the workshop door, or up
// through the snow) in bursts and go for the mech: workers chew at its legs, bombers burst on contact (or on whatever is near
// when shot), throwers lob ornaments from range, brutes hammer; the mech stomps the small ones it walks into. Every
// GiantEvery rounds Santa climbs out of the snow himself. A cleared round gives back a little; the fallen leave the rest.
internal static class ElfSwarm
{
    private const float StompKillCap = 4f, FadeSeconds = .2f, BurstGap = .28f, SurroundedGap = .8f;
    // A crate is not dropped by a dry mech while one already lies this close, nor more often than this.
    private const float CrateReach = 60f, CrateRest = 8f;
    // Across open snow they sprint (the huts are 200 m out), then slow to a creep for the last stretch so they can be picked off.
    private const float SprintFrom = 45f, SprintShare = 2.1f, SprintCap = 9f;
    private const float ThrowPlay = 1.6f, ThrowRelease = .73f, BlowAt = .89f, SwipeAt = .63f, RiseSeconds = 2.8f, RiseDepth = 9.5f;
    // Santa's centre never comes closer to the mech than this: a muzzle inside his collider would shoot straight through him.
    private const float GiantClear = 5f;
    private const string CueThud = "xmas-press";
    private static readonly Vector3 Gravity = new Vector3(0f, -9.81f, 0f);
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    private static readonly Color FlashColour = new Color(3f, 3f, 3f);

    private sealed class Ornament
    {
        internal Transform Body;
        internal Vector3 Velocity;
        internal float LandBy;
    }

    private static readonly List<ChristmasElf> elves = new List<ChristmasElf>();
    private static readonly List<Vector3> moves = new List<Vector3>();
    private static readonly List<Ornament> ornaments = new List<Ornament>();
    private static readonly System.Random rng = new System.Random();
    private static MaterialPropertyBlock flash;
    private static ArtModel elfModel, giantModel;
    private static ArtClip run, attack, work, toss, walk, swipe, roar;
    private static Material bomberSkin, throwerSkin, bruteSkin;
    private static Material[] baubles;
    private static Gradient popColour, bomberColour, snowColour, sparkleColour, healColour, ammoColour;
    private static ChristmasGiant giant;
    private static int toSpawn, bombersLeft, throwersLeft, brutesLeft, burstLeft;
    private static Vector3 burstAt, burstFacing;
    private static bool burstUnder;
    private static float breakUntil, nextSpawn, nextGiggle, nextPop, giantDueAt = -1f, nextCrate, lastHealthDrop;
    private static int ringStep;
    private static Unit lastMech;
    private static Vector3 lastMechAt;
    private static bool lastOnFoot;

    internal static bool Running { get; private set; }
    internal static int Round { get; private set; }
    internal static int Cleared { get; private set; }
    internal static float Integrity { get; private set; }
    internal static int Thrown { get; private set; }
    internal static int Remaining => toSpawn + elves.Count;
    internal static bool Resting => Running && breakUntil > 0f;
    internal static float RestLeft(float now) => breakUntil > 0f ? Mathf.Max(0f, breakUntil - now) : 0f;
    internal static bool GiantUp => giant != null && giant.Alive;
    internal static float GiantHealth => GiantUp ? Mathf.Clamp01(giant.Health / giant.Full) : -1f;
    internal static ChristmasGiant Giant => GiantUp ? giant : null;

    internal static int Count(ElfKind kind)
    {
        int n = 0;
        foreach (ChristmasElf elf in elves)
            if (elf != null && elf.Alive && elf.Kind == kind) n++;
        return n;
    }

    internal static void Begin(float now)
    {
        Clear();
        elfModel = ChristmasArt.Model(ChristmasArt.Elf);
        giantModel = ChristmasArt.Model(ChristmasArt.Claus);
        run = elfModel.Clip("run");
        attack = elfModel.Clip("attack");
        work = elfModel.Clip("work");
        toss = elfModel.Clip("throw");
        walk = giantModel.Clip("walk");
        swipe = giantModel.Clip("attack");
        roar = giantModel.Clip("roar");
        bomberSkin = ChristmasArt.Variant("elf-bomber", elfModel.Skin, new Color(1f, .45f, .4f));
        throwerSkin = ChristmasArt.Variant("elf-thrower", elfModel.Skin, new Color(.7f, .85f, 1.2f));
        bruteSkin = ChristmasArt.Variant("elf-brute", elfModel.Skin, new Color(.6f, .66f, .5f));
        baubles = new[]
        {
            ChristmasArt.Glow("ornament-red", new Color(1.6f, .12f, .1f)), ChristmasArt.Glow("ornament-gold", new Color(1.5f, 1.05f, .3f)),
            ChristmasArt.Glow("ornament-green", new Color(.2f, 1.4f, .35f))
        };
        flash ??= new MaterialPropertyBlock();
        popColour ??= Fade(new Color(1f, 1f, 1f), new Color(.2f, .9f, .3f));
        bomberColour ??= Fade(new Color(1f, .3f, .2f), new Color(1f, .85f, .4f));
        snowColour ??= Fade(new Color(.95f, .97f, 1f), new Color(.8f, .86f, .95f));
        sparkleColour ??= Fade(new Color(1f, .9f, .5f), new Color(1f, .2f, .15f));
        healColour ??= Fade(new Color(.5f, 1f, .6f), new Color(.1f, .8f, .3f));
        ammoColour ??= Fade(new Color(1f, .85f, .4f), new Color(1f, .55f, .1f));
        ElfPickups.Reset();
        lastMech = null;
        nextCrate = 0f;
        lastHealthDrop = float.NegativeInfinity;
        Round = Cleared = Thrown = 0;
        Integrity = ChristmasRules.MechIntegrity;
        breakUntil = now + ChristmasRules.FirstBreakSeconds;
        Running = true;
    }

    internal static void Clear()
    {
        foreach (ChristmasElf elf in elves) if (elf != null) Object.Destroy(elf.gameObject);
        elves.Clear();
        ClearOrnaments();
        ElfPickups.Clear();
        if (giant != null) Object.Destroy(giant.gameObject);
        giant = null;
        giantDueAt = -1f;
        NorthPoleWorkshop.Spotlight(null);
        Running = false;
        toSpawn = bombersLeft = throwersLeft = brutesLeft = burstLeft = 0;
        breakUntil = 0f;
    }

    // One frame of the defense. The elves go for the mech, or for the pilot's feet while the pilot is out of it on foot;
    // true when one of them (or Santa) reached the pilot.
    internal static bool Frame(float now, float dt, Unit mech, bool onFoot, Vector3 feet)
    {
        if (!Running || mech == null || mech.disabled) return false;
        lastMech = mech;
        Supplies(now, mech, onFoot);
        if (breakUntil > 0f)
        {
            if (now < breakUntil) return false;
            breakUntil = 0f;
            StartRound(Round + 1, now);
        }

        Vector3 mechAt = onFoot ? feet : mech.transform.position;
        lastMechAt = mechAt;
        lastOnFoot = onFoot;
        Vector3 mechVelocity = mech.rb != null ? mech.rb.linearVelocity : Vector3.zero;
        if (toSpawn > 0 && elves.Count < ChristmasRules.MaxAlive && now >= nextSpawn)
        {
            if (burstLeft <= 0) StartBurst(mechAt, now);
            else
            {
                Spawn(mechAt, now);
                nextSpawn = now + (burstLeft > 0 ? BurstGap
                    : ChristmasRules.Surrounded(Round) ? SurroundedGap : Mathf.Max(.6f, 2.4f - .15f * Round));
            }
        }
        if (giantDueAt >= 0f && now >= giantDueAt) RaiseGiant(mech, mechAt, now);

        if (MoveElves(now, dt, mechAt, mechVelocity, onFoot)) return true;
        if (giant != null && GiantFrame(now, dt, mechAt, onFoot)) return true;
        FlyOrnaments(now, dt, mechAt, onFoot);

        if (toSpawn == 0 && elves.Count == 0 && giant == null && giantDueAt < 0f)
        {
            Cleared = Round;
            Integrity = Mathf.Min(ChristmasRules.MechIntegrity, Integrity + ChristmasRules.RoundRepair);
            breakUntil = now + ChristmasRules.BreakSeconds;
            ClearOrnaments();
            Rearm(mech, ChristmasRules.FreeRearm);
            LayOut(mech, now);
            ChristmasBoss.OnRoundCleared(Round);
        }
        return false;
    }

    internal static void Kill(ChristmasElf elf, bool shot, bool silent = false)
    {
        if (elf == null || !elf.Alive) return;
        elf.Alive = false;
        bool earned = !silent; // shot or stomped; a bomber going off on the mech leaves nothing
        Vector3 at = elf.transform.position + Vector3.up * (.7f * elf.transform.localScale.y);
        if (elf.Bomber && shot)
        {
            RadGhostLook.Burst(at, fire: true);
            Chain(elf, at);
            silent = true;
        }
        else Puff(at, elf.Bomber ? bomberColour : popColour, elf.Kind == ElfKind.Brute ? 1.6f : .8f);
        float now = Time.time;
        if (!silent && now >= nextPop)
        {
            nextPop = now + .12f;
            SpookAudio.Play(ChristmasBoss.CuePop, .45f);
        }
        if (earned && Running) LeaveBehind(elf.transform.position, elf.Kind == ElfKind.Brute, now);
        Object.Destroy(elf.gameObject);
    }

    internal static void Fell(ChristmasGiant fallen)
    {
        if (fallen == null || !fallen.Alive) return;
        fallen.Alive = false;
        Vector3 at = fallen.transform.position;
        for (int i = 0; i < 4; i++) RadGhostLook.Burst(at + Vector3.up * (1.5f + i * 2.4f) + Random.insideUnitSphere, fire: true);
        Puff(at + Vector3.up, snowColour, 4f, 120);
        WorldEffectCamera.Shake(at, 500f, 1.2f);
        SpookAudio.Play(ChristmasBoss.CueHoHo, 1f);
        Object.Destroy(fallen.gameObject);
        if (giant == fallen) giant = null;
        NorthPoleWorkshop.Spotlight(null);
        ChristmasBoss.OnGiantFell();
    }

    // ---------------------------------------------------------------- rounds and spawning

    private static void StartRound(int round, float now)
    {
        Round = round;
        toSpawn = ChristmasRules.ElvesInRound(round);
        bombersLeft = ChristmasRules.BombersInRound(round);
        throwersLeft = ChristmasRules.ThrowersInRound(round);
        brutesLeft = ChristmasRules.BrutesInRound(round);
        burstLeft = ringStep = 0;
        nextSpawn = now + .5f;
        giantDueAt = ChristmasRules.GiantInRound(round) ? now + 3.5f : -1f;
        ChristmasBoss.OnRoundStarted(round, toSpawn);
    }

    // The next few elves come out of one place: a hut on the rim (its door swings open first), the workshop door, or the snow.
    private static void StartBurst(Vector3 mechAt, float now)
    {
        burstLeft = Mathf.Min(3 + rng.Next(4) + Round / 3, 10, toSpawn);
        double roll = rng.NextDouble();
        int hut = PickHut(mechAt);
        Vector3 door = NorthPole.World(new Vector3(0f, 0f, NorthPoleWorkshop.Front + 4f));
        burstUnder = false;
        if (ChristmasRules.Surrounded(Round))
        {
            burstUnder = true;
            burstLeft = Mathf.Min(burstLeft, 3);
            burstAt = Circle(mechAt, ringStep++);
            Shout(ChristmasBoss.CueGiggle, burstAt, .9f);
            nextSpawn = now + .15f;
        }
        else if (roll < .16 || hut < 0)
        {
            burstUnder = true;
            burstLeft = Mathf.Min(burstLeft, 3);
            burstAt = Burrow(mechAt);
            Shout(ChristmasBoss.CueGiggle, burstAt, .9f);
            nextSpawn = now + .15f;
        }
        else if (Round >= 2 && roll < .3 && (door - mechAt).sqrMagnitude > 40f * 40f)
        {
            burstAt = door;
            burstFacing = NorthPole.Root != null ? NorthPole.Root.forward : Vector3.forward;
            nextSpawn = now + .2f;
        }
        else
        {
            NorthPoleWorkshop.OpenHut(hut, now, burstLeft * BurstGap + 2f);
            burstAt = NorthPoleWorkshop.HutDoor(hut);
            burstFacing = NorthPoleWorkshop.HutFacing(hut);
            Shout(ChristmasBoss.CueGiggle, burstAt, 1f);
            nextSpawn = now + .55f;
        }
    }

    // A hut at least 70 m from the mech, so the elves have ground to cover; any hut if the mech stands among them.
    private static int PickHut(Vector3 mechAt)
    {
        int count = NorthPoleWorkshop.HutCount, far = 0;
        for (int i = 0; i < count; i++)
            if ((NorthPoleWorkshop.HutDoor(i) - mechAt).sqrMagnitude > 70f * 70f) far++;
        if (far == 0) return count > 0 ? rng.Next(count) : -1;
        int pick = rng.Next(far);
        for (int i = 0; i < count; i++)
            if ((NorthPoleWorkshop.HutDoor(i) - mechAt).sqrMagnitude > 70f * 70f && pick-- == 0) return i;
        return -1;
    }

    private static Vector3 Burrow(Vector3 mechAt)
    {
        Vector3 local = NorthPole.Local(mechAt);
        for (int tries = 0; tries < 8; tries++)
        {
            float a = (float)(rng.NextDouble() * Mathf.PI * 2.0), r = 45f + (float)rng.NextDouble() * 35f;
            Vector3 p = local + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
            if (new Vector2(p.x, p.z).magnitude > 320f || NorthPoleWorkshop.InHall(p)) continue;
            return NorthPole.World(new Vector3(p.x, 0f, p.z));
        }
        return NorthPole.World(NorthPole.ArenaCenter);
    }

    // The next spot on a ring round the mech, a golden angle on from the last, so no side is left alone.
    private static Vector3 Circle(Vector3 mechAt, int step)
    {
        Vector3 local = NorthPole.Local(mechAt);
        float a = step * 2.39996f, r = 38f + (float)rng.NextDouble() * 10f;
        Vector3 p = local + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
        return new Vector2(p.x, p.z).magnitude > 320f || NorthPoleWorkshop.InHall(p) ? Burrow(mechAt) : NorthPole.World(new Vector3(p.x, 0f, p.z));
    }

    // Each kind is drawn by its share of what is left, so every bomber, thrower and brute of the round comes out.
    private static ElfKind PickKind()
    {
        int roll = rng.Next(toSpawn);
        if (roll < bombersLeft)
        {
            bombersLeft--;
            return ElfKind.Bomber;
        }
        roll -= bombersLeft;
        if (roll < throwersLeft)
        {
            throwersLeft--;
            return ElfKind.Thrower;
        }
        roll -= throwersLeft;
        if (roll < brutesLeft)
        {
            brutesLeft--;
            return ElfKind.Brute;
        }
        return ElfKind.Worker;
    }

    private static void Spawn(Vector3 mechAt, float now)
    {
        Vector3 at = burstAt;
        if (burstUnder) at += new Vector3((float)rng.NextDouble() - .5f, 0f, (float)rng.NextDouble() - .5f) * 9f;
        else at += new Vector3(burstFacing.z, 0f, -burstFacing.x) * (((float)rng.NextDouble() - .5f) * 2.4f);
        at.y = NorthPole.GroundY(at);
        ElfKind kind = PickKind();
        toSpawn--;
        burstLeft--;
        if (burstUnder) Puff(at + Vector3.up * .4f, snowColour, 1.2f);

        var go = new GameObject(kind == ElfKind.Worker ? "Elf" : "Elf " + kind, typeof(CapsuleCollider), typeof(Rigidbody))
            { layer = PhysicsLayers.IgnoreCollisions };
        go.transform.SetParent(NorthPole.Root, true);
        Vector3 face = burstUnder ? MissionUnitOps.Flat(mechAt - at) : burstFacing;
        go.transform.SetPositionAndRotation(at, Quaternion.LookRotation(face, Vector3.up));
        float scale = kind == ElfKind.Brute ? ChristmasRules.BruteScale : kind == ElfKind.Bomber ? 1.05f : .92f + (float)rng.NextDouble() * .16f;
        go.transform.localScale = Vector3.one * scale;
        CapsuleCollider body = go.GetComponent<CapsuleCollider>();
        body.height = 1.45f;
        body.radius = .38f;
        body.center = new Vector3(0f, .72f, 0f);
        Rigidbody rb = go.GetComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        ChristmasElf elf = go.AddComponent<ChristmasElf>();
        elf.Kind = kind;
        elf.Player = ChristmasArt.Dress(go, elfModel, SkinOf(kind), shadows: kind == ElfKind.Brute);
        elf.Hits = kind == ElfKind.Bomber ? 1 : kind == ElfKind.Brute ? ChristmasRules.BruteHits(Round) : ChristmasRules.ElfHits(Round);
        float speed = ChristmasRules.ElfSpeed(Round);
        elf.Speed = kind switch
        {
            ElfKind.Bomber => speed * 1.25f,
            ElfKind.Brute => speed * ChristmasRules.BruteSpeedShare,
            ElfKind.Thrower => speed * .95f,
            _ => speed * (.85f + (float)rng.NextDouble() * .3f)
        };
        elf.Stride = kind == ElfKind.Brute ? .8f : 1f;
        elf.Radius = kind == ElfKind.Brute ? .95f : .42f;
        elf.Phase = (float)rng.NextDouble();
        elf.NextThrow = now + 1f + (float)rng.NextDouble() * 2f;
        elf.Act = ElfAct.Run;
        elf.ActAt = now;
        if (kind == ElfKind.Bomber) elf.Fuse = Gift(go.transform);
        elves.Add(elf);
    }

    private static Material SkinOf(ElfKind kind) => kind switch
    {
        ElfKind.Bomber => bomberSkin,
        ElfKind.Thrower => throwerSkin,
        ElfKind.Brute => bruteSkin,
        _ => elfModel.Skin
    };

    // A wrapped present held over the bomber's head, its fuse blinking.
    private static Renderer Gift(Transform elf)
    {
        Material ribbon = ChristmasArt.Plain("ribbon", new Color(.95f, .78f, .2f), .7f);
        GameObject box = Piece(PrimitiveType.Cube, "Bomb Gift", elf, new Vector3(0f, 1.32f, .06f), Vector3.one * .36f,
            ChristmasArt.Plain("gift-red", new Color(.7f, .06f, .08f), .4f));
        Piece(PrimitiveType.Cube, "Ribbon", box.transform, Vector3.zero, new Vector3(1.04f, 1.04f, .18f), ribbon);
        Piece(PrimitiveType.Cube, "Ribbon", box.transform, Vector3.zero, new Vector3(.18f, 1.04f, 1.04f), ribbon);
        return Piece(PrimitiveType.Sphere, "Fuse", box.transform, new Vector3(0f, .62f, 0f), Vector3.one * .3f,
            ChristmasArt.Glow("fuse", new Color(2f, .9f, .2f))).GetComponent<Renderer>();
    }

    private static GameObject Piece(PrimitiveType type, string name, Transform parent, Vector3 at, Vector3 size, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        Object.Destroy(go.GetComponent<Collider>());
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        go.transform.localScale = size;
        MeshRenderer r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;
        return go;
    }

    // ---------------------------------------------------------------- the elves

    private static bool MoveElves(float now, float dt, Vector3 mechAt, Vector3 mechVelocity, bool onFoot)
    {
        float reach = onFoot ? ChristmasRules.ElfCatch : ChristmasRules.MechReach;
        bool stomping = !onFoot && new Vector2(mechVelocity.x, mechVelocity.z).magnitude > ChristmasRules.StompSpeed;
        float bite = ChristmasRules.ElfBite(Round);
        int stomped = 0;
        bool chewing = false;
        for (int i = elves.Count - 1; i >= 0; i--)
            if (elves[i] == null || !elves[i].Alive) elves.RemoveAt(i);
        moves.Clear();
        for (int i = 0; i < elves.Count; i++)
        {
            ChristmasElf elf = elves[i];
            Vector3 at = elf.transform.position;
            moves.Add(at);
            if (!elf.Alive) continue; // a bomber's chain took it this frame
            Vector3 to = mechAt - at;
            to.y = 0f;
            float distance = to.magnitude;
            Vector3 heading = distance > .01f ? to / distance : elf.transform.forward;
            float near = reach + (elf.Kind == ElfKind.Brute && !onFoot ? 1.2f : 0f);
            bool lobbing = elf.Kind == ElfKind.Thrower && !onFoot && distance <= ChristmasRules.ThrowRange && distance > near + 3f
                && (elf.Act == ElfAct.Throw || elf.Act == ElfAct.Wait || distance <= ChristmasRules.ThrowRange - 4f);
            if (lobbing) Lob(elf, now, at, heading, mechAt, mechVelocity);
            else if (distance > near + .4f)
            {
                if (elf.Act != ElfAct.Run) SetAct(elf, ElfAct.Run, now);
                Vector3 weave = elf.Kind == ElfKind.Brute ? Vector3.zero
                    : new Vector3(heading.z, 0f, -heading.x) * (Mathf.Sin(now * 1.7f + elf.Phase * 6f) * .35f);
                float speed = distance > SprintFrom ? Mathf.Max(elf.Speed, Mathf.Min(elf.Speed * SprintShare, SprintCap)) : elf.Speed;
                moves[i] = at + (heading + weave) * (speed * dt);
                elf.Clock += dt * Mathf.Clamp(speed / 5f, .7f, 1.7f) * elf.Stride;
            }
            else if (onFoot) return true;
            else if (stomping && (elf.Kind == ElfKind.Worker || elf.Kind == ElfKind.Thrower) && stomped < StompKillCap)
            {
                stomped++;
                Kill(elf, shot: false);
            }
            else if (elf.Kind == ElfKind.Bomber)
            {
                Integrity -= ChristmasRules.BomberBlast;
                RadGhostLook.Burst(at + Vector3.up, fire: true);
                WorldEffectCamera.Shake(at, 400f, .7f);
                Kill(elf, shot: false, silent: true);
            }
            else if (elf.Kind == ElfKind.Brute) Hammer(elf, now, at, mechAt);
            else
            {
                if (elf.Act != ElfAct.Attack) SetAct(elf, ElfAct.Attack, now);
                Integrity -= bite * dt;
                chewing = true;
            }
        }
        Separate(mechAt, onFoot ? 0f : ChristmasRules.MechReach * .8f);

        for (int i = 0; i < elves.Count; i++)
        {
            ChristmasElf elf = elves[i];
            if (!elf.Alive) continue;
            Vector3 at = moves[i];
            at.y = NorthPole.GroundY(at);
            if (!elfModel.Shipped && elf.Act == ElfAct.Run) at.y += Mathf.Abs(Mathf.Sin(now * 9f + elf.Phase * 6f)) * .14f;
            Vector3 look = MissionUnitOps.Flat(mechAt - at);
            elf.transform.SetPositionAndRotation(at, Quaternion.RotateTowards(elf.transform.rotation, Quaternion.LookRotation(look, Vector3.up), 400f * dt));
            Animate(elf, now);
            Flash(elf.Player.Renderer, ref elf.Flashing, now < elf.FlashUntil);
            if (elf.Fuse != null)
            {
                float rate = (mechAt - at).sqrMagnitude < 20f * 20f ? 9f : 3.5f;
                elf.Fuse.enabled = Mathf.Repeat(now * rate + elf.Phase, 1f) < .5f;
            }
        }
        if (chewing && now >= nextGiggle)
        {
            nextGiggle = now + 2.2f + (float)rng.NextDouble() * 2f;
            SpookAudio.Play(ChristmasBoss.CueGiggle, .7f);
        }
        return false;
    }

    // Elves keep a body's width apart, out of the mech and out of Santa's feet. shortcut: O(n^2) over at most MaxAlive (48)
    // elves, about a thousand pair checks a frame; bucket them into a grid if MaxAlive goes into the hundreds.
    private static void Separate(Vector3 mechAt, float mechClear)
    {
        int n = elves.Count;
        Vector3 giantAt = giant != null ? giant.transform.position : Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            ChristmasElf a = elves[i];
            if (!a.Alive) continue;
            for (int j = i + 1; j < n; j++)
            {
                ChristmasElf b = elves[j];
                if (!b.Alive) continue;
                Vector3 d = moves[j] - moves[i];
                d.y = 0f;
                float min = a.Radius + b.Radius, sq = d.sqrMagnitude;
                if (sq >= min * min) continue;
                float dist = Mathf.Sqrt(sq);
                Vector3 push = dist > 1e-3f ? d * ((min - dist) * .5f / dist) : new Vector3(min * .5f, 0f, 0f);
                moves[i] -= push;
                moves[j] += push;
            }
            Vector3 p = moves[i];
            if (mechClear > 0f) p = PushOut(p, mechAt, mechClear);
            if (giant != null && giant.Alive) p = PushOut(p, giantAt, 1.9f + a.Radius);
            moves[i] = p;
        }
    }

    private static Vector3 PushOut(Vector3 p, Vector3 from, float clear)
    {
        Vector3 d = p - from;
        d.y = 0f;
        float sq = d.sqrMagnitude;
        if (sq >= clear * clear) return p;
        float dist = Mathf.Sqrt(sq);
        Vector3 dir = dist > 1e-3f ? d / dist : Vector3.forward;
        return new Vector3(from.x + dir.x * clear, p.y, from.z + dir.z * clear);
    }

    // A thrower stands off and lobs an ornament (released at the throw's peak), then waits out its cooldown crouched.
    private static void Lob(ChristmasElf elf, float now, Vector3 at, Vector3 heading, Vector3 mechAt, Vector3 mechVelocity)
    {
        if (elf.Act == ElfAct.Throw)
        {
            float t = (now - elf.ActAt) * ThrowPlay, length = toss.Length;
            if (!elf.Done && t >= length * ThrowRelease)
            {
                elf.Done = true;
                Release(elf, at, heading, mechAt, mechVelocity, now);
            }
            if (t < length) return;
            SetAct(elf, ElfAct.Wait, now);
            elf.NextThrow = now + ChristmasRules.ThrowSeconds * (.75f + (float)rng.NextDouble() * .5f);
        }
        else if (now >= elf.NextThrow)
        {
            SetAct(elf, ElfAct.Throw, now);
            elf.Done = false;
        }
        else if (elf.Act != ElfAct.Wait) SetAct(elf, ElfAct.Wait, now);
    }

    // A brute's two-handed blow lands near the end of each "work" swing.
    private static void Hammer(ChristmasElf elf, float now, Vector3 at, Vector3 mechAt)
    {
        if (elf.Act != ElfAct.Swing)
        {
            SetAct(elf, ElfAct.Swing, now);
            elf.Blows = 0;
        }
        float cycle = work.Length > 0f ? work.Length : 1.8f;
        int blows = Mathf.FloorToInt((now - elf.ActAt) / cycle + (1f - BlowAt));
        if (blows <= elf.Blows) return;
        elf.Blows = blows;
        Integrity -= ChristmasRules.BruteBlow;
        WorldEffectCamera.Shake(at, 40f, .3f);
        Puff(Vector3.Lerp(at, mechAt, .5f) + Vector3.up * .3f, snowColour, 1f);
        Shout(CueThud, at, .7f, 250f);
    }

    // Kills or wounds what stands near a shot bomber, and singes the mech when it was close.
    private static void Chain(ChristmasElf bomber, Vector3 at)
    {
        float reach = ChristmasRules.BomberChainRadius;
        for (int i = 0; i < elves.Count; i++)
        {
            ChristmasElf other = elves[i];
            if (other == null || other == bomber || !other.Alive) continue;
            Vector3 d = other.transform.position - at;
            if (d.x * d.x + d.z * d.z > reach * reach) continue;
            if (other.Kind == ElfKind.Brute)
            {
                other.Hits -= 3;
                other.FlashUntil = Time.time + .12f;
                if (other.Hits <= 0) Kill(other, shot: true);
            }
            else Kill(other, shot: true);
        }
        Vector3 m = lastMechAt - at;
        if (!lastOnFoot && m.x * m.x + m.z * m.z <= ChristmasRules.BomberShotRadius * ChristmasRules.BomberShotRadius)
            Integrity -= ChristmasRules.BomberBlast * ChristmasRules.BomberShotShare;
        WorldEffectCamera.Shake(at, 300f, .5f);
    }

    private static void SetAct(ChristmasElf elf, ElfAct act, float now)
    {
        elf.From = ClipOf(elf.Act);
        elf.FromTime = TimeOf(elf, now);
        elf.FadeAt = now;
        elf.Act = act;
        elf.ActAt = now;
    }

    private static ArtClip ClipOf(ElfAct act) => act switch
    {
        ElfAct.Attack => attack,
        ElfAct.Swing => work,
        ElfAct.Throw or ElfAct.Wait => toss,
        _ => run
    };

    private static float TimeOf(ChristmasElf elf, float now) => elf.Act switch
    {
        ElfAct.Run => elf.Clock + elf.Phase * 3f,
        ElfAct.Throw => (now - elf.ActAt) * ThrowPlay,
        ElfAct.Wait => 0f,
        ElfAct.Swing => now - elf.ActAt,
        _ => now - elf.ActAt + elf.Phase
    };

    private static void Animate(ChristmasElf elf, float now)
    {
        float fade = elf.FadeAt < 0f ? 1f : Mathf.Clamp01((now - elf.FadeAt) / FadeSeconds);
        if (fade >= 1f) elf.FadeAt = -1f;
        elf.Player.Play(ClipOf(elf.Act), TimeOf(elf, now), elf.From, elf.FromTime, fade);
    }

    private static void Flash(Renderer renderer, ref bool flashing, bool want)
    {
        if (flashing == want || renderer == null) return;
        flashing = want;
        if (!want)
        {
            renderer.SetPropertyBlock(null);
            return;
        }
        flash.Clear();
        flash.SetColor(BaseColor, FlashColour);
        renderer.SetPropertyBlock(flash);
    }

    // ---------------------------------------------------------------- ornaments

    private static void Release(ChristmasElf elf, Vector3 at, Vector3 heading, Vector3 mechAt, Vector3 mechVelocity, float now)
    {
        if (NorthPole.Root == null) return;
        Vector3 from = at + Vector3.up * (1.45f * elf.transform.localScale.y) + heading * .3f;
        Vector3 target = mechAt + Vector3.up * 2f + new Vector3(mechVelocity.x, 0f, mechVelocity.z) * (ChristmasRules.OrnamentFlight * .5f)
            + new Vector3((float)rng.NextDouble() - .5f, 0f, (float)rng.NextDouble() - .5f) * 3f;
        float t = ChristmasRules.OrnamentFlight;
        Material glow = baubles[rng.Next(baubles.Length)];
        GameObject ball = Piece(PrimitiveType.Sphere, "Ornament", NorthPole.Root, Vector3.zero, Vector3.one * .45f, glow);
        ball.transform.position = from;
        TrailRenderer trail = ball.AddComponent<TrailRenderer>();
        trail.time = .3f;
        trail.minVertexDistance = .3f;
        trail.widthMultiplier = .22f;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        trail.sharedMaterial = glow;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        trail.receiveShadows = false;
        Thrown++;
        ornaments.Add(new Ornament { Body = ball.transform, Velocity = (target - from) / t - Gravity * (.5f * t), LandBy = now + t * 2f });
    }

    // Ornaments fly ballistic; one that reaches the mech's hull or lands within OrnamentRadius of it hurts.
    private static void FlyOrnaments(float now, float dt, Vector3 mechAt, bool onFoot)
    {
        Vector3 hull = mechAt + Vector3.up * 2f;
        for (int i = ornaments.Count - 1; i >= 0; i--)
        {
            Ornament o = ornaments[i];
            if (o.Body == null)
            {
                ornaments.RemoveAt(i);
                continue;
            }
            o.Velocity += Gravity * dt;
            Vector3 p = o.Body.position + o.Velocity * dt;
            o.Body.position = p;
            bool struck = !onFoot && (p - hull).sqrMagnitude < 2.4f * 2.4f;
            if (!struck && p.y > NorthPole.GroundY(p) + .1f && now < o.LandBy) continue;
            Vector3 off = p - mechAt;
            if (!onFoot && (struck || off.x * off.x + off.z * off.z <= ChristmasRules.OrnamentRadius * ChristmasRules.OrnamentRadius))
            {
                Integrity -= ChristmasRules.OrnamentHit;
                WorldEffectCamera.Shake(p, 60f, .25f);
            }
            Puff(p + Vector3.up * .2f, sparkleColour, .7f, 30);
            Shout(ChristmasBoss.CuePop, p, .7f);
            Object.Destroy(o.Body.gameObject);
            ornaments.RemoveAt(i);
        }
    }

    private static void ClearOrnaments()
    {
        foreach (Ornament o in ornaments) if (o.Body != null) Object.Destroy(o.Body.gameObject);
        ornaments.Clear();
    }

    // ---------------------------------------------------------------- Santa

    private static void RaiseGiant(Unit mech, Vector3 mechAt, float now)
    {
        giantDueAt = -1f;
        if (NorthPole.Root == null) return;
        Vector3 toCentre = NorthPole.World(NorthPole.ArenaCenter) - mechAt;
        toCentre.y = 0f;
        Vector3 dir = toCentre.sqrMagnitude > 400f ? toCentre.normalized : NorthPole.Root.forward;
        // Off the straight line to the arena, which the NORTH POLE marker would hide him behind.
        dir = Quaternion.Euler(0f, (rng.Next(2) == 0 ? -1f : 1f) * (18f + (float)rng.NextDouble() * 14f), 0f) * dir;
        Vector3 local = NorthPole.Local(mechAt + dir * 80f);
        var flat = new Vector2(local.x, local.z);
        if (flat.magnitude > 300f) flat = flat.normalized * 300f;
        Vector3 at = NorthPole.World(new Vector3(flat.x, 0f, flat.y));
        float ground = NorthPole.GroundY(at);
        at.y = ground - RiseDepth;

        var go = new GameObject("Santa", typeof(CapsuleCollider), typeof(Rigidbody)) { layer = PhysicsLayers.IgnoreCollisions };
        go.transform.SetParent(NorthPole.Root, true);
        Vector3 back = MissionUnitOps.Flat(mechAt - at);
        float yaw = Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg;
        go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
        go.transform.localScale = Vector3.one * ChristmasRules.GiantScale;
        CapsuleCollider body = go.GetComponent<CapsuleCollider>();
        body.height = 2.4f;
        body.radius = .45f;
        body.center = new Vector3(0f, 1.2f, 0f);
        Rigidbody rb = go.GetComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;

        giant = go.AddComponent<ChristmasGiant>();
        giant.Player = ChristmasArt.Dress(go, giantModel, shadows: true);
        // A soft warm light before his chest, so he never stands as a plain black shape in the night.
        var glow = new GameObject("Santa Glow");
        glow.transform.SetParent(go.transform, false);
        glow.transform.localPosition = new Vector3(0f, 1.75f, .7f);
        Light fill = glow.AddComponent<Light>();
        fill.type = LightType.Point;
        fill.color = new Color(1f, .86f, .7f);
        fill.range = 16f;
        fill.intensity = 6f;
        fill.shadows = LightShadows.None;
        giant.Full = giant.Health = ChristmasRules.GiantHits(Round, GunRounds(mech));
        giant.Ground = ground;
        giant.Yaw = yaw;
        giant.Act = ElfAct.Rise;
        giant.ActAt = now;
        Puff(new Vector3(at.x, ground + 1f, at.z), snowColour, 4f, 120);
        WorldEffectCamera.Shake(at, 500f, .9f);
        Shout(ChristmasBoss.CueHoHo, at, 1f, 900f);
        Rearm(mech);
        Plugin.Logger.LogInfo("[Christmas] Santa rises in round " + Round + " with " + Mathf.RoundToInt(giant.Full) + " hits of health.");
        ChristmasBoss.OnGiantRises();
    }

    // Rise out of the snow stamping, walk at the mech, swipe when in reach, breathe, swipe again. True when he caught the pilot.
    private static bool GiantFrame(float now, float dt, Vector3 mechAt, bool onFoot)
    {
        ChristmasGiant g = giant;
        if (g == null || !g.Alive) return false;
        Vector3 at = g.transform.position, to = mechAt - at;
        to.y = 0f;
        float distance = to.magnitude, t = now - g.ActAt, turn = 70f;
        switch (g.Act)
        {
            case ElfAct.Rise:
                at.y = g.Ground - RiseDepth * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / RiseSeconds)));
                turn = 0f;
                if (t >= RiseSeconds)
                {
                    SetGiantAct(g, ElfAct.Run, now);
                    WorldEffectCamera.Shake(at, 300f, .6f);
                }
                break;
            case ElfAct.Run:
                if (distance <= ChristmasRules.GiantReach) SetGiantAct(g, ElfAct.Attack, now);
                else if (distance > .01f) at += to / distance * (ChristmasRules.GiantSpeed * dt);
                break;
            case ElfAct.Attack:
                turn = 25f;
                float length = swipe.Length > 0f ? swipe.Length : 1.5f;
                if (!g.Done && t >= length * SwipeAt)
                {
                    g.Done = true;
                    if (distance <= ChristmasRules.GiantReach + 2.5f)
                    {
                        if (!onFoot) Integrity -= ChristmasRules.GiantSwipe;
                        WorldEffectCamera.Shake(mechAt, 150f, 1.1f);
                        Shout(CueThud, mechAt, 1f, 400f);
                        Puff(mechAt + Vector3.up, snowColour, 2f, 60);
                    }
                }
                if (t >= length) SetGiantAct(g, ElfAct.Rest, now);
                break;
            case ElfAct.Rest:
                turn = 40f;
                if (t >= ChristmasRules.GiantRest) SetGiantAct(g, distance <= ChristmasRules.GiantReach ? ElfAct.Attack : ElfAct.Run, now);
                break;
        }
        if (g.Act != ElfAct.Rise)
        {
            if (onFoot && distance <= 4f) return true;
            if (!onFoot) at = PushOut(at, mechAt, GiantClear);
            at.y = NorthPole.GroundY(at);
        }
        if (distance > .01f && turn > 0f) g.Yaw = Mathf.MoveTowardsAngle(g.Yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, turn * dt);
        g.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, g.Yaw, 0f));
        NorthPoleWorkshop.Spotlight(new Vector3(at.x, g.Ground + 6f, at.z));
        float fade = g.FadeAt < 0f ? 1f : Mathf.Clamp01((now - g.FadeAt) / FadeSeconds);
        if (fade >= 1f) g.FadeAt = -1f;
        g.Player.Play(GiantClip(g.Act), GiantTime(g, now), g.From, g.FromTime, fade);
        Flash(g.Player.Renderer, ref g.Flashing, now < g.FlashUntil);
        return false;
    }

    private static void SetGiantAct(ChristmasGiant g, ElfAct act, float now)
    {
        g.From = GiantClip(g.Act);
        g.FromTime = GiantTime(g, now);
        g.FadeAt = now;
        g.Act = act;
        g.ActAt = now;
        g.Done = false;
    }

    private static ArtClip GiantClip(ElfAct act) => act switch
    {
        ElfAct.Rise => roar,
        ElfAct.Attack or ElfAct.Rest => swipe,
        _ => walk
    };

    private static float GiantTime(ChristmasGiant g, float now) => g.Act switch
    {
        ElfAct.Run => now * .85f,
        ElfAct.Rest => swipe.Length,
        _ => now - g.ActAt
    };

    private static int GunRounds(Unit mech)
    {
        int most = 0;
        if (mech.weaponStations != null)
            foreach (WeaponStation station in mech.weaponStations)
                if (station != null) most = Mathf.Max(most, station.FullAmmo);
        return most;
    }

    // Tops every rack up by this share of its full load (1: full).
    private static void Rearm(Unit mech, float share = 1f)
    {
        if (mech.weaponStations == null) return;
        foreach (WeaponStation station in mech.weaponStations)
        {
            if (station == null) continue;
            int add = Mathf.Min(station.FullAmmo - station.Ammo, Mathf.CeilToInt(station.FullAmmo * share));
            if (add <= 0) continue;
            // The game's Rearm leaves a gun's magazines out of step with its counter unless it fills it up; setting the level does not.
            if (station.Weapons.Count > 0 && station.Weapons[0] is Gun) station.SetAmmoLevel((station.Ammo + add) / (float)station.FullAmmo);
            else station.Rearm(add);
        }
    }

    // What is left of the guns' load: the racks holding at least half as much as the fullest (the cannons, not the missiles).
    private static float GunShare(Unit mech)
    {
        int most = GunRounds(mech), have = 0, full = 0;
        if (most > 0)
            foreach (WeaponStation station in mech.weaponStations)
                if (station != null && station.FullAmmo * 2 >= most)
                {
                    have += station.Ammo;
                    full += station.FullAmmo;
                }
        return full > 0 ? (float)have / full : 1f;
    }

    private static bool Loaded(Unit mech)
    {
        if (mech.weaponStations != null)
            foreach (WeaponStation station in mech.weaponStations)
                if (station != null && station.Ammo < station.FullAmmo) return false;
        return true;
    }

    // ---------------------------------------------------------------- supplies

    // The mech takes what it walks over (only what helps it); a mech with its guns all but dry gets a crate by it.
    private static void Supplies(float now, Unit mech, bool onFoot)
    {
        Vector3 at = mech.transform.position;
        PickupKind? taken = ElfPickups.Frame(now, at, !onFoot && Integrity < ChristmasRules.MechIntegrity, !onFoot && !Loaded(mech), out Vector3 was);
        if (taken != null)
        {
            bool health = taken == PickupKind.Health;
            if (health) Integrity = Mathf.Min(ChristmasRules.MechIntegrity, Integrity + ChristmasRules.HealthPickup);
            else Rearm(mech, ChristmasRules.AmmoPickup);
            Puff(was + Vector3.up * 2f, health ? healColour : ammoColour, 1.6f, 60);
            ChristmasBoss.OnPickup(taken.Value);
        }
        if (!onFoot && now >= nextCrate && GunShare(mech) < ChristmasRules.DryShare && !ElfPickups.Near(PickupKind.Ammo, at, CrateReach))
        {
            nextCrate = now + CrateRest;
            ElfPickups.Drop(PickupKind.Ammo, Ahead(mech, 16f), at, now);
        }
    }

    private static void LeaveBehind(Vector3 at, bool brute, float now)
    {
        Unit mech = lastMech;
        if (mech == null || mech.disabled) return;
        Vector3 near = mech.transform.position; // one lying at the far huts helps nobody
        PickupKind? kind = ChristmasRules.Drop(brute, Integrity / ChristmasRules.MechIntegrity, GunShare(mech),
            ElfPickups.Near(PickupKind.Health, near, CrateReach) || now - lastHealthDrop < ChristmasRules.HealthDropRest,
            ElfPickups.Near(PickupKind.Ammo, near, CrateReach), rng.NextDouble());
        if (kind == null) return;
        if (kind == PickupKind.Health) lastHealthDrop = now;
        ElfPickups.Drop(kind.Value, at, mech.transform.position, now);
    }

    // One or two lie ready ahead of the pilot as a break starts.
    private static void LayOut(Unit mech, float now)
    {
        float health = Integrity / ChristmasRules.MechIntegrity, ammo = GunShare(mech);
        PickupKind first = ChristmasRules.Shortest(health, ammo);
        ElfPickups.Drop(first, Ahead(mech, 18f, -18f), mech.transform.position, now);
        if (ChristmasRules.SecondReady(health, ammo))
            ElfPickups.Drop(first == PickupKind.Health ? PickupKind.Ammo : PickupKind.Health, Ahead(mech, 24f, 18f), mech.transform.position, now);
    }

    // A spot so far out, so many degrees off where the pilot is looking.
    private static Vector3 Ahead(Unit mech, float far, float turn = 0f)
    {
        CameraStateManager view = SceneSingleton<CameraStateManager>.i;
        Vector3 look = MissionUnitOps.Flat(view != null ? view.transform.forward : mech.transform.forward);
        return mech.transform.position + Quaternion.Euler(0f, turn, 0f) * look * far;
    }

    // ---------------------------------------------------------------- effects

    // A one-shot sound in the world (giggles at a hut door, a blow landing), within the shared voice budget.
    private static void Shout(string cue, Vector3 at, float volume, float far = 450f)
    {
        AudioClip clip = SfxClips.Get(cue);
        if (clip == null || NorthPole.Root == null || !FxVoiceBus.TryOneShot(clip.length)) return;
        var go = new GameObject("Christmas Voice");
        go.transform.SetParent(NorthPole.Root, true);
        go.transform.position = at;
        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = volume;
        source.pitch = .92f + (float)rng.NextDouble() * .2f;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.minDistance = 25f;
        source.maxDistance = far;
        source.dopplerLevel = 0f;
        if (SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        source.Play();
        Object.Destroy(go, clip.length / source.pitch + .1f);
    }

    private static void Puff(Vector3 at, Gradient colour, float scale = .8f, int count = 40)
    {
        if (NorthPole.Root == null) return;
        ParticleSystem ps = RadGhostLook.NewEmbers("Elf Puff", NorthPole.Root, scale, Mathf.Max(count, 10) + 20, colour ?? popColour);
        ps.transform.position = at;
        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(.4f, .9f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f * scale, 5f * scale);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = .4f * scale;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(6f, count * FxBus.Scales.Particles)) });
        ps.Play();
        Object.Destroy(ps.gameObject, 1.5f);
    }

    private static Gradient Fade(Color a, Color b)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        return g;
    }
}
