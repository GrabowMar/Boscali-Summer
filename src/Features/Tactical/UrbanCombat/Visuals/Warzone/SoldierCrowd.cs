using System;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal enum SoldierState : byte
    {
        Idle = 0,
        Moving = 1,
        Firing = 2,
        Prone = 3,
        Thrown = 4,
        Down = 5,
        Gone = 6
    }

    internal sealed class SoldierCrowd
    {
        public const int Capacity = CrowdBudget.HardCap;
        public const byte FlagRooftop = 1;
        public const byte FlagStatic = 2;
        public const byte FlagExitOnArrival = 4;
        public const byte FlagSuppressible = 8;
        public const byte FlagDefender = 16;
        public const byte FlagHeavyGunner = 32;

        public readonly Vector3[] Pos = new Vector3[Capacity];
        public readonly Vector3[] Vel = new Vector3[Capacity];
        public readonly Vector3[] Goal = new Vector3[Capacity];
        public readonly Vector3[] AimAt = new Vector3[Capacity];
        public readonly float[] Yaw = new float[Capacity];
        public readonly float[] StartY = new float[Capacity];
        public readonly float[] GoalY = new float[Capacity];
        public readonly float[] GroundY = new float[Capacity];
        public readonly float[] MoveStartDist = new float[Capacity];
        public readonly float[] Timer = new float[Capacity];
        public readonly float[] FireCd = new float[Capacity];
        public readonly float[] ShotsPerSec = new float[Capacity];
        public readonly SoldierPose[] Pose = new SoldierPose[Capacity];
        public readonly SoldierState[] State = new SoldierState[Capacity];
        public readonly byte[] Burst = new byte[Capacity];
        public readonly byte[] Faction = new byte[Capacity];
        public readonly byte[] Flags = new byte[Capacity];
        public readonly byte[] Cover = new byte[Capacity];
        public readonly int[] SquadId = new int[Capacity];
        public readonly int[] ZoneKey = new int[Capacity];
        public readonly int[] NestId = new int[Capacity];

        private readonly FactionHQ[] factionHqs = new FactionHQ[4];
        private readonly Color[] factionColors = new Color[4];
        private int factionCount;

        private readonly int[] freeStack = new int[Capacity];
        private int freeCount;
        private uint rng = 0x7F4A7C15u;

        public int LiveCount { get; private set; }
        public int DownCount { get; private set; }

        public SoldierCrowd()
        {
            Clear();
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++)
            {
                State[i] = SoldierState.Gone;
                freeStack[i] = Capacity - 1 - i;
            }
            freeCount = Capacity;
            LiveCount = 0;
            DownCount = 0;
            Array.Clear(factionHqs, 0, factionHqs.Length);
            factionCount = 0;
        }

        public byte RegisterFaction(FactionHQ hq)
        {
            for (int i = 0; i < factionCount; i++)
                if (factionHqs[i] == hq) return (byte)i;
            if (factionCount < 4)
            {
                byte slot = (byte)factionCount;
                factionHqs[slot] = hq;
                Color c = hq != null && hq.faction != null ? hq.faction.color : new Color(0.75f, 0.65f, 0.3f, 1f);
                c.a = 1f;
                factionColors[slot] = c;
                factionCount++;
                return slot;
            }
            return 0;
        }

        public FactionHQ GetFactionHq(int slot) =>
            slot >= 0 && slot < factionCount ? factionHqs[slot] : null;

        public Color GetFactionColor(int slot) =>
            slot >= 0 && slot < factionCount ? factionColors[slot] : new Color(1f, 0.65f, 0.25f, 1f);

        public int Spawn(
            Vector3 globalPos,
            float yawRad,
            SoldierPose pose,
            SoldierState state,
            byte factionSlot,
            byte flags,
            bool hasCover,
            int squadId,
            int zoneKey,
            int nestId,
            Vector3 aimAtGlobal,
            float shotsPerSec)
        {
            if (freeCount <= 0) return -1;
            int idx = freeStack[--freeCount];
            Pos[idx] = globalPos;
            Vel[idx] = Vector3.zero;
            Goal[idx] = globalPos;
            AimAt[idx] = aimAtGlobal;
            Yaw[idx] = yawRad;
            StartY[idx] = globalPos.y;
            GoalY[idx] = globalPos.y;
            GroundY[idx] = globalPos.y;
            MoveStartDist[idx] = 0f;
            Timer[idx] = 0f;
            FireCd[idx] = 0.2f + Next01() * 1.5f;
            ShotsPerSec[idx] = shotsPerSec;
            Pose[idx] = pose;
            State[idx] = state;
            Burst[idx] = 0;
            Faction[idx] = factionSlot;
            Flags[idx] = flags;
            Cover[idx] = (byte)(hasCover ? 1 : 0);
            SquadId[idx] = squadId;
            ZoneKey[idx] = zoneKey;
            NestId[idx] = nestId;
            LiveCount++;
            if (state == SoldierState.Down || state == SoldierState.Thrown) DownCount++;
            return idx;
        }

        public void MoveTo(int idx, Vector3 goalGlobal, bool hasCover, bool exitOnArrival = false)
        {
            if (idx < 0 || idx >= Capacity || State[idx] == SoldierState.Gone) return;
            if (State[idx] == SoldierState.Down || State[idx] == SoldierState.Thrown) return;
            Goal[idx] = goalGlobal;
            StartY[idx] = Pos[idx].y;
            GoalY[idx] = goalGlobal.y;
            GroundY[idx] = goalGlobal.y;
            Cover[idx] = (byte)(hasCover ? 1 : 0);
            if (exitOnArrival) Flags[idx] |= FlagExitOnArrival;
            else Flags[idx] = (byte)(Flags[idx] & ~FlagExitOnArrival);
            Vector3 d = goalGlobal - Pos[idx];
            d.y = 0f;
            MoveStartDist[idx] = d.magnitude;
            if (MoveStartDist[idx] > 0.25f)
            {
                State[idx] = SoldierState.Moving;
                Yaw[idx] = Mathf.Atan2(d.x, d.z);
            }
        }

        public void ForceDown(int idx)
        {
            if (idx < 0 || idx >= Capacity) return;
            SoldierState prev = State[idx];
            if (prev == SoldierState.Gone || prev == SoldierState.Down || prev == SoldierState.Thrown) return;
            State[idx] = SoldierState.Down;
            Pose[idx] = SoldierPose.Down;
            Timer[idx] = 0f;
            DownCount++;
        }

        public void ForceProne(int idx, float seconds)
        {
            if (idx < 0 || idx >= Capacity) return;
            SoldierState prev = State[idx];
            if (prev == SoldierState.Gone || prev == SoldierState.Down || prev == SoldierState.Thrown) return;
            State[idx] = SoldierState.Prone;
            Pose[idx] = SoldierPose.Prone;
            Timer[idx] = Mathf.Max(Timer[idx], seconds);
            Burst[idx] = 0;
        }

        public void Free(int idx)
        {
            if (idx < 0 || idx >= Capacity) return;
            SoldierState prev = State[idx];
            if (prev == SoldierState.Gone) return;
            if (prev == SoldierState.Down || prev == SoldierState.Thrown) DownCount = Math.Max(0, DownCount - 1);
            State[idx] = SoldierState.Gone;
            freeStack[freeCount++] = idx;
            LiveCount = Math.Max(0, LiveCount - 1);
        }

        public void Tick(float dt, float now, BattleFx fx, float fxRangeSq, Vector3 camGlobal)
        {
            if (LiveCount == 0) return;
            for (int i = 0; i < Capacity; i++)
            {
                SoldierState st = State[i];
                if (st == SoldierState.Gone) continue;

                switch (st)
                {
                    case SoldierState.Moving:
                        TickMoving(i, dt, now, fx, fxRangeSq, camGlobal);
                        break;
                    case SoldierState.Firing:
                        TickFiring(i, dt, fx, fxRangeSq, camGlobal);
                        break;
                    case SoldierState.Prone:
                        Pose[i] = SoldierPose.Prone;
                        Timer[i] -= dt;
                        if (Timer[i] <= 0f)
                        {
                            State[i] = SoldierState.Firing;
                            Pose[i] = Cover[i] != 0 ? SoldierPose.KneelAim : SoldierPose.StandAim;
                        }
                        break;
                    case SoldierState.Thrown:
                        TickThrown(i, dt);
                        break;
                    case SoldierState.Down:
                        Pose[i] = SoldierPose.Down;
                        Timer[i] += dt;
                        if (Timer[i] >= SquadTactics.SinkAfter)
                            Pos[i].y -= 0.02f * dt;
                        if (Timer[i] >= SquadTactics.DownSeconds)
                            Free(i);
                        break;
                }
            }
        }

        public int React(Vector3 globalBlast, float killRadius, float suppressRadius, bool casualties, BattleFx fx)
        {
            int downed = 0;
            for (int i = 0; i < Capacity; i++)
            {
                SoldierState st = State[i];
                if (st == SoldierState.Gone || st == SoldierState.Down || st == SoldierState.Thrown) continue;

                Vector3 delta = Pos[i] - globalBlast;
                float dist = delta.magnitude;
                BlastReaction reaction = SquadTactics.React(dist, killRadius, suppressRadius);
                if (reaction == BlastReaction.None) continue;

                if (reaction == BlastReaction.Thrown)
                {
                    downed++;
                    if (!casualties)
                    {
                        if (fx != null) fx.EmitDustPuff(Pos[i], 1.1f, 3.0f);
                        Free(i);
                        continue;
                    }
                    Vector3 dir = dist > 0.25f
                        ? new Vector3(delta.x / dist, 0f, delta.z / dist)
                        : new Vector3(Mathf.Cos(i * 1.7f), 0f, Mathf.Sin(i * 1.7f));
                    bool rooftop = (Flags[i] & FlagRooftop) != 0;
                    float speed = rooftop ? (1.0f + Next01() * 1.0f) : (5.5f + Next01() * 5.0f);
                    float lift = rooftop ? (2.0f + Next01() * 1.2f) : (4.0f + Next01() * 3.0f);
                    Vel[i] = dir * speed + Vector3.up * lift;
                    State[i] = SoldierState.Thrown;
                    Pose[i] = SoldierPose.Down;
                    Timer[i] = 0f;
                    DownCount++;
                }
                else if (reaction == BlastReaction.Prone)
                {
                    ForceProne(i, 6f + (i % 5));
                }
            }
            return downed;
        }

        private void TickMoving(int i, float dt, float now, BattleFx fx, float fxRangeSq, Vector3 camGlobal)
        {
            Vector3 g = Goal[i];
            Vector3 p = Pos[i];
            float dx = g.x - p.x;
            float dz = g.z - p.z;
            float distSq = dx * dx + dz * dz;
            float step = SquadTactics.RunSpeed * dt;
            if (distSq <= step * step)
            {
                Pos[i] = g;
                if ((Flags[i] & FlagExitOnArrival) != 0)
                {
                    if (fx != null && (g - camGlobal).sqrMagnitude <= fxRangeSq)
                        fx.EmitDustPuff(g, 0.9f, 2.5f);
                    Free(i);
                    return;
                }
                State[i] = SoldierState.Firing;
                Pose[i] = Cover[i] != 0 ? SoldierPose.KneelAim : SoldierPose.StandAim;
                Vector3 aim = AimAt[i] - g;
                aim.y = 0f;
                if (aim.sqrMagnitude > 0.1f) Yaw[i] = Mathf.Atan2(aim.x, aim.z);
                return;
            }

            float dist = Mathf.Sqrt(distSq);
            float inv = step / dist;
            p.x += dx * inv;
            p.z += dz * inv;
            float total = MoveStartDist[i];
            float progress = total > 0.25f ? Mathf.Clamp01(1f - (dist - step) / total) : 1f;
            p.y = Mathf.Lerp(StartY[i], GoalY[i], progress);
            Pos[i] = p;
            Yaw[i] = Mathf.Atan2(dx, dz);
            int phase = (int)Mathf.Floor((now + (i & 7) * 0.11f) / 0.3f) & 1;
            Pose[i] = phase == 0 ? SoldierPose.RunA : SoldierPose.RunB;
        }

        private void TickFiring(int i, float dt, BattleFx fx, float fxRangeSq, Vector3 camGlobal)
        {
            Pose[i] = Cover[i] != 0 ? SoldierPose.KneelAim : SoldierPose.StandAim;
            Vector3 p = Pos[i];
            Vector3 aim = AimAt[i];
            Vector3 look = aim - p;
            look.y = 0f;
            if (look.sqrMagnitude > 0.1f) Yaw[i] = Mathf.Atan2(look.x, look.z);

            float rate = ShotsPerSec[i];
            if (rate <= 0f || fx == null) return;

            FireCd[i] -= dt;
            if (FireCd[i] > 0f) return;

            if (Burst[i] == 0)
                Burst[i] = (byte)(3 + (Deterministic.Hash(i, (int)(FireCd[i] * -1000f), SquadId[i]) & 3));

            if ((p - camGlobal).sqrMagnitude <= fxRangeSq)
            {
                Vector3 fwd = new Vector3(Mathf.Sin(Yaw[i]), 0f, Mathf.Cos(Yaw[i]));
                Vector3 muzzle = p + Vector3.up * (Cover[i] != 0 ? 1.05f : 1.38f) + fwd * 0.55f;
                Color fCol = GetFactionColor(Faction[i]);
                bool defender = (Flags[i] & FlagDefender) != 0;
                bool heavy = (Flags[i] & FlagHeavyGunner) != 0;
                fx.EmitFlash(muzzle, heavy ? 2.6f : 1.9f, new Color(1f, 0.82f, 0.38f, 1f));
                int tracerMod = heavy ? 1 : (rate >= 0.6f ? 2 : 3);
                if ((Burst[i] % tracerMod) == 0)
                {
                    Vector3 spread = new Vector3((Next01() - 0.5f) * 3.5f, (Next01() - 0.5f) * 1.6f, (Next01() - 0.5f) * 3.5f);
                    fx.EmitTracer(muzzle, aim + spread, fCol, defender, heavy);
                }
            }

            Burst[i]--;
            if (Burst[i] > 0)
                FireCd[i] = (Flags[i] & FlagHeavyGunner) != 0 ? 0.085f : 0.12f;
            else
                FireCd[i] = (1.1f + Next01() * 2.0f) / Mathf.Max(0.1f, rate);
        }

        private void TickThrown(int i, float dt)
        {
            Vector3 v = Vel[i];
            Vector3 p = Pos[i];
            v.y -= 9.81f * dt;
            p += v * dt;
            Yaw[i] += 5.2f * dt;
            Pose[i] = SoldierPose.Down;

            float floor = GroundY[i];
            if (p.y <= floor && v.y <= 0f)
            {
                p.y = floor;
                Vel[i] = Vector3.zero;
                State[i] = SoldierState.Down;
                Timer[i] = 0f;
            }
            else
            {
                Vel[i] = v;
            }
            Pos[i] = p;
        }

        private float Next01()
        {
            rng ^= rng << 13;
            rng ^= rng >> 17;
            rng ^= rng << 5;
            return (rng & 0x00FFFFFFu) / 16777216f;
        }
    }
}
