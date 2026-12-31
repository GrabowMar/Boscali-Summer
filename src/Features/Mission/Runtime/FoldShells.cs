using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Random = UnityEngine.Random;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The bodies of the Null Strider and the Rift Shard over the game units that carry them: walking and opening, rocks torn off by hits,
/// and the burst at the end. All pieces of all units and all loose rocks are instances of five meshes: five draw calls, no objects.
/// </summary>
internal static class FoldShells
{
    private const int MaxLoose = 240, Meshes = 5;
    private const float DrawRange = 18000f, ShadowRange = 260f, FootReach = 5.9f, LooseSeconds = 16f, SinkSeconds = 1.6f;
    private const float AttackRange = 5000f;

    private sealed class Rig
    {
        public Unit Unit;
        public bool Air;
        public int Seed, Lost, Count;
        public uint Gone;
        public Turret Gun;
        public GameObject Hide;
        public float Full, Health, NextPoll, Open, Flash, Clock, Bank;
        public Vector3 Heart, Speed;
        public readonly FoldSolid[] Body = new FoldSolid[FoldBodies.MaxSolids];     // in the world
        public readonly Vector3[] Feet = new Vector3[FoldBodies.Legs], From = new Vector3[FoldBodies.Legs], Local = new Vector3[FoldBodies.Legs], To = new Vector3[FoldBodies.Legs];
        public readonly float[] Step = new float[FoldBodies.Legs];                  // 1 when planted
        public float DyingFor = -1f;
        public int Rocks => Air ? FoldBodies.ShardRocks : FoldBodies.StriderRocks;
    }

    private struct Loose
    {
        public bool Used, Lies;
        public FoldSolid Solid;
        public Vector3 Speed, Axis;
        public float Spin, Until, Floor, NextFloor, Flash, TieUntil;
        public int Tie;              // the rock at the other end of a sinew, or -1
    }

    private static readonly List<Rig> Rigs = new List<Rig>(32);
    private static readonly Loose[] Rubble = new Loose[MaxLoose];
    private static readonly int[] Room = { 260, 380, 620, 1000, 64 };               // instances per mesh, under 1023 each
    private static readonly int[] First = new int[Meshes], Used = new int[Meshes];
    private static readonly Mesh[] Shapes = new Mesh[Meshes];
    private static Vector4[] rows;
    private static Matrix4x4[] index;
    private static GraphicsBuffer buffer;
    private static Material skin;
    private static ParticleSystem gore;
    private static Gradient goreColour;
    private static Vector3 origin;
    private static int nextLoose;
    private static bool near;

    internal static int Striders { get; private set; }
    internal static int Shards { get; private set; }
    internal static int RocksTorn { get; private set; }
    internal static int Bursts { get; private set; }
    internal static int DrawCalls { get; private set; }
    internal static double LastMs { get; private set; }

    internal static void Attach(Unit unit)
    {
        if (unit == null || Find(unit) != null || SpookAssets.FoldFlesh == null) return;
        Prepare();
        var rig = new Rig { Unit = unit, Air = unit is Aircraft, Seed = unit.GetInstanceID() & 0x7FFF, Gun = unit.GetComponentInChildren<Turret>(true) };
        rig.Clock = rig.Seed * 0.013f;
        rig.Full = rig.Health = Mathf.Max(1f, HealthOf(unit));
        Vector3 ground = Ground(rig);
        for (int i = 0; i < FoldBodies.Legs; i++)
        {
            rig.Feet[i] = Footing(ground + Home(unit, i));
            rig.Step[i] = 1f;
        }
        if (!rig.Air) rig.Hide = MakeHide(unit, unit.transform, Vector3.zero, 2.1f);
        rig.Heart = ground + Vector3.up * FoldBodies.HeartHeight;
        Rigs.Add(rig);
    }

    private static Rig Find(Unit unit)
    {
        for (int i = 0; i < Rigs.Count; i++) if (Rigs[i].Unit == unit) return Rigs[i];
        return null;
    }

    // The stock vehicle is far lower than the heart of a tripod or an anchor, so rounds at the heart need something to strike.
    internal static GameObject MakeHide(Unit unit, Transform parent, Vector3 at, float radius)
    {
        UnitPart body = null;
        for (int i = 0; unit.partLookup != null && i < unit.partLookup.Count && body == null; i++) body = unit.partLookup[i];
        if (body == null) return null;
        var go = new GameObject("FoldHide") { layer = body.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        SphereCollider ball = go.AddComponent<SphereCollider>();
        ball.isTrigger = true;
        ball.radius = radius;
        go.AddComponent<FoldHide>().Body = body;
        return go;
    }

    private static void Prepare()
    {
        if (rows == null)
        {
            int total = 0;
            for (int m = 0; m < Meshes; m++) { First[m] = total; total += Room[m]; }
            rows = new Vector4[total * 3];
            index = new Matrix4x4[total];
            for (int i = 0; i < total; i++)
            {
                index[i] = Matrix4x4.identity;
                index[i].m03 = i;       // the shader finds the piece by it; the pieces are in world space
            }
        }
        if (skin != null) return;
        origin = Datum.origin != null ? Datum.origin.position : Vector3.zero;
        skin = new Material(SpookAssets.FoldFlesh) { name = "FoldFlesh", enableInstancing = true };
        buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, rows.Length, 16);
        skin.SetBuffer(SolidsId, buffer);
        for (int m = 0; m < Meshes; m++) Shapes[m] = FoldBodies.Build((FoldPart)m);
    }

    private static readonly int SolidsId = Shader.PropertyToID("_Solids");

    internal static void Clear()
    {
        for (int i = 0; i < Rigs.Count; i++) if (Rigs[i].Hide != null) UnityEngine.Object.Destroy(Rigs[i].Hide);
        Rigs.Clear();
        Array.Clear(Rubble, 0, Rubble.Length);
        buffer?.Dispose();
        buffer = null;
        for (int m = 0; m < Meshes; m++) FoldMeshKit.DestroyMesh(ref Shapes[m]);
        if (skin != null) UnityEngine.Object.Destroy(skin);
        if (gore != null) UnityEngine.Object.Destroy(gore.gameObject);
        skin = null;
        gore = null;
        Striders = Shards = RocksTorn = Bursts = DrawCalls = 0;
        LastMs = 0;
    }

    internal static void Frame(float now, float dt)
    {
        if (skin == null) return;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        Shift();
        Array.Clear(Used, 0, Meshes);
        near = false;
        Camera cam = WorldEffectCamera.Main;
        Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
        int striders = 0, shards = 0;
        for (int i = Rigs.Count - 1; i >= 0; i--)
        {
            Rig rig = Rigs[i];
            bool seen = (rig.Heart - eye).sqrMagnitude < DrawRange * DrawRange;
            if (rig.DyingFor >= 0f)
            {
                if (!Die(rig, dt, eye)) { Rigs.RemoveAt(i); continue; }
            }
            else if (rig.Unit == null || !HellArmy.IsHell(rig.Unit))
            {
                if (rig.Hide != null) UnityEngine.Object.Destroy(rig.Hide);
                Rigs.RemoveAt(i);       // taken away, not killed
                continue;
            }
            else if (rig.Unit.disabled)
            {
                if (rig.Hide != null) UnityEngine.Object.Destroy(rig.Hide);
                rig.DyingFor = 0f;
            }
            else
            {
                if (rig.Air) shards++;
                else striders++;
                if (now >= rig.NextPoll) Poll(rig, now);
                if (!seen) { rig.Heart = rig.Unit.transform.position; continue; }
                Pose(rig, dt);
            }
            if (seen) Queue(rig.Body, rig.Count, rig.Gone, rig.Flash, eye);
        }
        Roll(now, dt, eye);
        Draw(eye);
        Striders = striders;
        Shards = shards;
        LastMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    private static void Shift()
    {
        if (Datum.origin == null) return;
        Vector3 by = Datum.origin.position - origin;
        if (by.sqrMagnitude < 1e-6f) return;
        origin = Datum.origin.position;
        for (int i = 0; i < Rigs.Count; i++)
        {
            Rig rig = Rigs[i];
            rig.Heart += by;
            for (int f = 0; f < FoldBodies.Legs; f++) { rig.Feet[f] += by; rig.From[f] += by; rig.To[f] += by; }
            for (int s = 0; s < rig.Count; s++) rig.Body[s].At += by;
        }
        for (int i = 0; i < MaxLoose; i++)
        {
            Rubble[i].Solid.At += by;
            Rubble[i].Floor += by.y;
        }
    }

    // ---- Alive -----------------------------------------------------------------------------------------------------------

    private static float HealthOf(Unit unit)
    {
        float sum = 0f;
        for (int i = 0; unit.partLookup != null && i < unit.partLookup.Count; i++)
            if (unit.partLookup[i] != null) sum += Mathf.Max(0f, unit.partLookup[i].hitPoints);
        return sum;
    }

    private static void Poll(Rig rig, float now)
    {
        rig.NextPoll = now + 0.1f;
        float health = HealthOf(rig.Unit), hurt = rig.Health - health;
        rig.Health = health;
        if (hurt < 0.5f) return;
        rig.Flash = 1f;
        if (rig.Open > 0.5f && GameAccess.IsServer())
        {
            // The heart is bare: the same again.
            UnitPart worst = null;
            for (int i = 0; i < rig.Unit.partLookup.Count; i++)
            {
                UnitPart part = rig.Unit.partLookup[i];
                if (part != null && part.hitPoints > 0f && (worst == null || part.hitPoints < worst.hitPoints)) worst = part;
            }
            if (worst != null) worst.TakeDamage(0f, 0f, 1f, 0f, hurt * (FoldUnits.BareFactor - 1f), rig.Unit.persistentID);
            rig.Health = HealthOf(rig.Unit);
        }
        int lost = FoldUnits.RocksLost(rig.Health / rig.Full, rig.Rocks);
        for (; rig.Lost < lost; rig.Lost++) TearOff(rig, FoldUnits.RockToLose(rig.Lost, rig.Rocks, rig.Seed));
    }

    private static void TearOff(Rig rig, int rock)
    {
        rig.Gone |= 1u << rock;
        RocksTorn++;
        for (int s = 0; s < rig.Count; s++)
        {
            FoldSolid solid = rig.Body[s];
            if (solid.Rock != rock || solid.Part == FoldPart.Sinew) continue;
            Vector3 away = (solid.At - rig.Heart).normalized;
            Throw(solid, rig.Speed + away * Random.Range(9f, 19f) + Vector3.up * Random.Range(3f, 9f), 1f);
            Gore(solid.At - away * 0.5f, 10, 9f, rig.Speed);
        }
    }

    private static Vector3 Home(Unit unit, int leg)
    {
        Vector3 ahead = MissionUnitOps.Flat(unit.transform.forward);
        return Quaternion.Euler(0f, 60f + leg * 120f, 0f) * ahead * FootReach;
    }

    private static Vector3 Ground(Rig rig) =>
        rig.Unit.transform.position - Vector3.up * (rig.Air || rig.Unit.definition == null ? 0f : rig.Unit.definition.spawnOffset.y);

    private static Vector3 Footing(Vector3 at)
    {
        if (Physics.Raycast(at + Vector3.up * 6f, Vector3.down, out RaycastHit hit, 14f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) at.y = hit.point.y;
        return at;
    }

    private static void Pose(Rig rig, float dt)
    {
        Transform body = rig.Unit.transform;
        rig.Speed = rig.Unit.rb != null && !rig.Unit.rb.isKinematic ? rig.Unit.rb.linearVelocity : Vector3.zero;
        rig.Clock += dt;
        rig.Flash = Mathf.MoveTowards(rig.Flash, 0f, dt * 3.5f);
        rig.Open = Mathf.MoveTowards(rig.Open, Strikes(rig) ? 1f : 0f, dt * (rig.Open < 0.99f ? 1.3f : 0.7f));
        if (rig.Air)
        {
            rig.Heart = body.position;
            rig.Bank = Mathf.Lerp(rig.Bank, body.right.y * -2f, dt * 2f);
            rig.Count = FoldBodies.Shard(rig.Body, rig.Open, rig.Bank, rig.Clock);
            Place(rig, body.position, body.rotation);
            return;
        }

        Vector3 ground = Ground(rig), flat = new Vector3(rig.Speed.x, 0f, rig.Speed.z);
        float speed = flat.magnitude;
        Quaternion facing = Quaternion.LookRotation(MissionUnitOps.Flat(body.forward), Vector3.up);
        for (int f = 0; f < FoldBodies.Legs; f++)
        {
            Vector3 home = ground + Home(rig.Unit, f) + flat * 0.22f;
            if (rig.Step[f] < 1f)
            {
                rig.Step[f] = Mathf.Min(1f, rig.Step[f] + dt / FoldUnits.StepSeconds);
                float k = rig.Step[f];
                rig.To[f] += flat * dt * (1f - k);
                rig.Feet[f] = Vector3.Lerp(rig.From[f], rig.To[f], k * k * (3f - 2f * k)) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * 1.7f);
                continue;
            }
            float lag = Vector2.Distance(new Vector2(home.x, home.z), new Vector2(rig.Feet[f].x, rig.Feet[f].z));
            int up = 0;
            for (int o = 0; o < FoldBodies.Legs; o++) if (rig.Step[o] < 1f) up++;
            if (lag > 16f) rig.Feet[f] = Footing(home);
            else if (FoldUnits.MayStep(lag, speed, up))
            {
                rig.From[f] = rig.Feet[f];
                rig.To[f] = Footing(home + flat * FoldUnits.StepSeconds);
                rig.Step[f] = 0f;
            }
        }
        Quaternion back = Quaternion.Inverse(facing);
        for (int f = 0; f < FoldBodies.Legs; f++) rig.Local[f] = back * (rig.Feet[f] - ground);
        float look = rig.Gun != null ? rig.Gun.traverseAngle : 0f;
        rig.Count = FoldBodies.Strider(rig.Body, rig.Local, look, rig.Open, rig.Clock);
        Place(rig, ground, facing);
        rig.Heart = rig.Body[0].At;
        if (rig.Hide != null) rig.Hide.transform.position = rig.Heart;
    }

    // It opens when it has something to shoot at.
    private static bool Strikes(Rig rig)
    {
        if (!rig.Air) return rig.Gun != null && !rig.Gun.disabled && rig.Gun.target != null;
        // shortcut: the flyer opens for the player only, not for AI aircraft; read its weapon manager's targets when others should see it too.
        if (!GameAccess.TryGetLiveLocalAircraft(out Aircraft pilot) || !HellSide.IsHostile(pilot.NetworkHQ)) return false;
        Vector3 to = pilot.transform.position - rig.Unit.transform.position;
        float far = to.magnitude;
        return far < AttackRange && Vector3.Dot(to, rig.Unit.transform.forward) > far * 0.80f;
    }

    private static void Place(Rig rig, Vector3 at, Quaternion turn)
    {
        for (int s = 0; s < rig.Count; s++)
        {
            rig.Body[s].At = at + turn * rig.Body[s].At;
            rig.Body[s].Turn = turn * rig.Body[s].Turn;
        }
    }

    // ---- The end ---------------------------------------------------------------------------------------------------------

    // The sinews pull every rock in, there is a short hush, and the heart bursts. False once it is over.
    private static bool Die(Rig rig, float dt, Vector3 eye)
    {
        if (rig.Count == 0) return false;
        float before = FoldUnits.Pull(rig.DyingFor);
        rig.DyingFor += dt;
        float pull = FoldUnits.Pull(rig.DyingFor);
        rig.Speed *= Mathf.Exp(-dt * 1.5f);
        Vector3 move = rig.Speed * dt;
        rig.Heart += move;
        // Each frame takes the same share of what is left of the way in.
        float share = before < 1f ? (pull - before) / (1f - before) * 0.72f : 0f;
        Quaternion wring = Quaternion.AngleAxis(140f * share, Vector3.up);
        for (int s = 0; s < rig.Count; s++)
        {
            ref FoldSolid solid = ref rig.Body[s];
            solid.At = rig.Heart + wring * (solid.At + move - rig.Heart) * (1f - share);
            solid.Turn = wring * solid.Turn;
            solid.Heat = Mathf.Max(solid.Heat, pull);
            if (solid.Part == FoldPart.Sinew) solid.Size *= 1f - share * 0.8f;
            if (solid.Part == FoldPart.Heart) solid.Size *= 1f + (pull - before) * 0.7f;
        }
        rig.Flash = pull;
        // Rubble lying about is dragged along the ground towards it, to be thrown out again.
        for (int i = 0; i < MaxLoose; i++)
        {
            if (!Rubble[i].Used) continue;
            Vector3 to = rig.Heart - Rubble[i].Solid.At;
            if (to.sqrMagnitude > 40f * 40f) continue;
            Rubble[i].Lies = false;
            Rubble[i].Speed += to.normalized * (55f * dt);
        }
        if (rig.DyingFor < FoldUnits.PullSeconds + FoldUnits.HushSeconds) return true;
        Burst(rig, eye);
        return false;
    }

    private static void Burst(Rig rig, Vector3 eye)
    {
        Bursts++;
        Vector3 at = rig.Heart;
        int last = -1;
        for (int s = 0; s < rig.Count; s++)
        {
            FoldSolid solid = rig.Body[s];
            if (solid.Part >= FoldPart.Sinew || solid.Rock >= 0 && (rig.Gone & 1u << solid.Rock) != 0) continue;
            Vector3 away = (solid.At - at).normalized + Random.insideUnitSphere * 0.5f;
            if (!rig.Air) away.y = Mathf.Abs(away.y) + 0.35f;
            Vector3 speed = rig.Speed + away.normalized * Random.Range(20f, 52f) / Mathf.Max(0.8f, Mathf.Sqrt(solid.Size.z));
            // The long stones break in two.
            if (solid.Part == FoldPart.Spike)
            {
                FoldSolid half = solid;
                half.Part = FoldPart.Boulder;
                half.Size = new Vector3(solid.Size.x * 0.8f, solid.Size.y * 0.9f, solid.Size.z * 0.42f);
                half.At = solid.At - solid.Turn * Vector3.forward * (solid.Size.z * 0.5f);
                Throw(half, speed + Random.insideUnitSphere * 12f, 1f);
                solid.At += solid.Turn * Vector3.forward * (solid.Size.z * 0.4f);
                solid.Size = new Vector3(solid.Size.x * 0.65f, solid.Size.y * 0.8f, solid.Size.z * 0.58f);
            }
            int now = Throw(solid, speed, 1f);
            // Every other pair is still tied together and tumbles as one.
            if (last >= 0)
            {
                Rubble[now].Tie = last;
                Rubble[now].TieUntil = Time.time + Random.Range(2.5f, 6f);
                last = -1;
            }
            else last = now;
        }
        for (int i = 0; i < MaxLoose; i++)
        {
            if (!Rubble[i].Used) continue;
            Vector3 d = Rubble[i].Solid.At - at;
            if (d.sqrMagnitude < 14f * 14f && Rubble[i].Until < Time.time + LooseSeconds - 1f) Rubble[i].Speed = (d.normalized + Vector3.up * 0.6f) * 26f;
        }
        Gore(at, 70, 30f, rig.Speed);
        HellDimension.SpawnPhaseBurst(at);
        WorldEffectCamera.Shake(at, 500f, 1f);
        float far = (at - eye).magnitude;
        if (far < 3000f) FoldAudio.PlayShatter(0.9f * Mathf.Pow(1f - far / 3000f, 2f));
        if (GameAccess.IsServer()) DamageEffects.BlastFrag(FoldUnits.BurstYield, at, default, default);
    }

    // ---- Loose rocks -----------------------------------------------------------------------------------------------------

    private static int Throw(FoldSolid solid, Vector3 speed, float flash)
    {
        int i = nextLoose;
        nextLoose = (nextLoose + 1) % MaxLoose;
        Rubble[i] = new Loose
        {
            Used = true, Solid = solid, Speed = speed, Axis = Random.onUnitSphere, Spin = Random.Range(120f, 520f) / Mathf.Max(1f, solid.Size.z), Flash = flash,
            Until = Time.time + LooseSeconds + Random.value * 4f, Floor = float.NegativeInfinity, Tie = -1
        };
        return i;
    }

    private static void Roll(float now, float dt, Vector3 eye)
    {
        for (int i = 0; i < MaxLoose; i++)
        {
            ref Loose r = ref Rubble[i];
            if (!r.Used) continue;
            if (now > r.Until) { r.Used = false; continue; }
            r.Flash = Mathf.MoveTowards(r.Flash, 0f, dt * 0.8f);
            if (r.Tie >= 0) Tug(ref r, now, dt);
            if (!r.Lies)
            {
                r.Speed += Vector3.down * (9.81f * dt);
                Vector3 next = r.Solid.At + r.Speed * dt;
                if (now >= r.NextFloor)
                {
                    r.NextFloor = now + 0.2f;
                    r.Floor = Physics.Raycast(next + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 400f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)
                        ? Mathf.Max(hit.point.y, Datum.LocalSeaY - 6f) : Datum.LocalSeaY - 6f;
                }
                float rest = r.Floor + Mathf.Min(r.Solid.Size.x, r.Solid.Size.z) * 0.55f;
                if (next.y < rest && r.Speed.y < 0f)
                {
                    next.y = rest;
                    // It bounces, rolls and comes to rest.
                    r.Speed = new Vector3(r.Speed.x * 0.68f, r.Speed.y * -0.32f, r.Speed.z * 0.68f);
                    r.Axis = Vector3.Cross(Vector3.up, r.Speed).normalized;
                    r.Spin = r.Speed.magnitude * 40f / Mathf.Max(0.5f, r.Solid.Size.x);
                    r.Lies = r.Speed.sqrMagnitude < 2f;
                }
                r.Solid.At = next;
                r.Solid.Turn = Quaternion.AngleAxis(r.Spin * dt, r.Axis) * r.Solid.Turn;
            }
            FoldSolid shown = r.Solid;
            shown.Heat = 0f;
            shown.Size *= Mathf.Clamp01((r.Until - now) / SinkSeconds);
            if ((shown.At - eye).sqrMagnitude < 5000f * 5000f) Add(shown, r.Flash, eye);
        }
    }

    // Two rocks on one sinew pull on each other until it tears.
    private static void Tug(ref Loose r, float now, float dt)
    {
        ref Loose other = ref Rubble[r.Tie];
        Vector3 d = other.Solid.At - r.Solid.At;
        float length = d.magnitude;
        if (!other.Used || now > r.TieUntil || length > 26f)
        {
            Gore(r.Solid.At + d * 0.5f, 5, 5f, r.Speed);
            r.Tie = -1;
            return;
        }
        if (length > 4f && !(r.Lies && other.Lies))
        {
            Vector3 pull = d / length * ((length - 4f) * 14f * dt);
            r.Speed += pull;
            other.Speed -= pull;
            r.Lies = other.Lies = false;
        }
        Add(FoldBodies.Tie(r.Solid.At, other.Solid.At, 0.30f, 3f, 0f), r.Flash, Vector3.positiveInfinity);
    }

    // ---- Drawing ---------------------------------------------------------------------------------------------------------

    private static void Queue(FoldSolid[] body, int count, uint gone, float flash, Vector3 eye)
    {
        for (int s = 0; s < count; s++)
            if (body[s].Rock < 0 || (gone & 1u << body[s].Rock) == 0) Add(body[s], flash, eye);
    }

    private static void Add(in FoldSolid s, float flash, Vector3 eye)
    {
        int m = (int)s.Part;
        if (Used[m] >= Room[m]) return;
        int row = (First[m] + Used[m]++) * 3;
        rows[row] = new Vector4(s.At.x, s.At.y, s.At.z, flash);
        rows[row + 1] = new Vector4(s.Turn.x, s.Turn.y, s.Turn.z, s.Turn.w);
        rows[row + 2] = new Vector4(s.Size.x, s.Size.y, s.Size.z, s.Heat);
        if (!near) near = (s.At - eye).sqrMagnitude < ShadowRange * ShadowRange;
    }

    private static void Draw(Vector3 eye)
    {
        DrawCalls = 0;
        if (Application.isBatchMode) return;
        // No culling by view: a whole body is under twenty thousand triangles, and targeting cameras see it too.
        var look = new RenderParams(skin)
        {
            worldBounds = new Bounds(eye, Vector3.one * (DrawRange * 2f)), receiveShadows = false, lightProbeUsage = LightProbeUsage.Off,
            shadowCastingMode = near ? ShadowCastingMode.On : ShadowCastingMode.Off
        };
        for (int m = 0; m < Meshes; m++)
        {
            if (Used[m] == 0) continue;
            buffer.SetData(rows, First[m] * 3, First[m] * 3, Used[m] * 3);
            Graphics.RenderMeshInstanced(look, Shapes[m], 0, index, Used[m], First[m]);
            DrawCalls++;
        }
    }

    // One system for every splash, so a splash is a handful of particles and no object.
    private static void Gore(Vector3 at, int count, float speed, Vector3 carried)
    {
        if (Datum.origin == null || Application.isBatchMode) return;
        if (gore == null)
        {
            goreColour ??= new Gradient();
            goreColour.SetKeys(new[] { new GradientColorKey(new Color(0.55f, 0.84f, 1.00f), 0f), new GradientColorKey(new Color(0.16f, 0.09f, 0.34f), 0.6f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
            gore = RadGhostLook.NewEmbers("FoldGore", Datum.origin, 3f, 500, goreColour);
            ParticleSystem.EmissionModule emission = gore.emission;
            emission.rateOverTime = 0f;
            ParticleSystem.MainModule main = gore.main;
            main.gravityModifier = 0.9f;
            gore.gameObject.SetActive(true);
            gore.Play();
        }
        Vector3 local = Datum.origin.InverseTransformPoint(at);
        for (int i = 0; i < count; i++)
        {
            Vector3 v = Random.insideUnitSphere * speed;
            v.y = Mathf.Abs(v.y);
            gore.Emit(new ParticleSystem.EmitParams { position = local, velocity = v + carried }, 1);
        }
    }
}

/// <summary>Hit shape round the heart of a Null Strider or an anchor: what strikes it strikes the vehicle that carries it.</summary>
internal sealed class FoldHide : MonoBehaviour, IDamageable
{
    public UnitPart Body;

    public void TakeDamage(float pierce, float blast, float affected, float fire, float impact, PersistentID dealer)
    {
        if (Body != null) Body.TakeDamage(pierce, blast, affected, fire, impact, dealer);
    }

    public void ApplyDamage(float pierce, float blast, float fire, float impact) { if (Body != null) Body.ApplyDamage(pierce, blast, fire, impact); }
    public void TakeShockwave(Vector3 origin, float overpressure, float blastPower) { }     // the vehicle feels the blast itself
    public void Break(Vector3 velocity, Vector3 relativePos) { }
    public ArmorProperties GetArmorProperties() => Body.GetArmorProperties();
    public Unit GetUnit() => Body != null ? Body.parentUnit : null;
    public float GetMass() => Body != null ? Body.GetMass() : 1000f;
    public Transform GetTransform() => transform;
}
