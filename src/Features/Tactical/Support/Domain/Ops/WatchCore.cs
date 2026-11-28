using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Ops
{
    internal enum WatchDomain : byte { Cyber = 0, Sof = 1, Ops = 2 }

    internal enum WatchCode : byte
    {
        None = 0,
        CyberHop = 1, CyberDeeper = 2, CyberBurnTrace = 3, CyberBurnPilots = 4, CyberDropTrace = 5, CyberDropYield = 6, CyberBurnYield = 7,
        SofRaise = 8, SofLase = 9, SofRecon = 10, SofSabotage = 11, SofPush = 12, SofHold = 13, SofResume = 14, SofExfil = 15, SofExfilDone = 16,
        OpPlan = 17, OpFund = 18,

        CyberPurge = 19, SofSweep = 20
    }

    internal struct WatchLogRow
    {
        public int Seq;
        public WatchDomain Domain;
        public WatchCode Code;
        public byte A, B;
    }

    internal sealed class WatchLogRing
    {
        public const int Capacity = 3;
        private readonly List<WatchLogRow> rows = new List<WatchLogRow>(Capacity);
        private int seq;

        public int Add(WatchDomain domain, WatchCode code, int a, int b)
        {
            if (seq == int.MaxValue) return seq;
            rows.Add(new WatchLogRow { Seq = ++seq, Domain = domain, Code = code, A = (byte)Math.Clamp(a, 0, 255), B = (byte)Math.Clamp(b, 0, 255) });
            while (rows.Count > Capacity) rows.RemoveAt(0);
            return seq;
        }

        public int CopyTo(List<WatchLogRow> into)
        {
            for (int i = 0; i < rows.Count; i++) into.Add(rows[i]);
            return rows.Count;
        }

        public void Clear() { rows.Clear(); seq = 0; }
    }

    internal static class WatchWords
    {
        public static string Reason(WatchCode code, int a, int b)
        {
            switch (code)
            {
                case WatchCode.CyberHop: return "HOP " + Node(a) + " — MOST VALUABLE REACHABLE NODE";
                case WatchCode.CyberDeeper: return "HOP DEEPER TO " + Node(a) + " — TRACE " + b + " %";
                case WatchCode.CyberBurnTrace: return "BURN " + Node(a) + " — TRACE " + b + " %";
                case WatchCode.CyberBurnPilots: return "BURN " + Node(a) + " — PILOTS " + b + " KM FROM THE NODE";
                case WatchCode.CyberDropTrace: return "DROP — TRACE " + b + " %, LEAVING BEFORE TRACED";
                case WatchCode.CyberDropYield: return "DROP — OPERATOR TAKING OVER";
                case WatchCode.CyberBurnYield: return "BURN " + Node(a) + " — OPERATOR TAKING OVER, PACKAGE KEPT";
                case WatchCode.SofRaise: return "RAISE TEAM — CAMP LIVE, NO TEAM IN THE FIELD";
                case WatchCode.SofLase: return "LASE — " + Team(a) + " ON A HIGH-VALUE CONTACT " + b + " KM FROM THE FRONT";
                case WatchCode.SofRecon: return "RECON — " + Team(a) + " FROM STAND-OFF, A CONTACT " + b + " KM FROM THE FRONT";
                case WatchCode.SofSabotage: return "SABOTAGE " + Anchor(a >> 2) + " — " + Team(a & 3) + ", ODDS " + b + " %";
                case WatchCode.SofPush: return "PUSH " + Team(a) + " — EXPOSURE " + b + " %, LONG WAY TO GO";
                case WatchCode.SofHold: return "HOLD " + Team(a) + " — EXPOSURE " + b + " %, LETTING IT FALL";
                case WatchCode.SofResume: return "RESUME " + Team(a) + " — EXPOSURE " + b + " %";
                case WatchCode.SofExfil: return "EXFIL " + Team(a) + " — EXPOSURE " + b + " % AND CLIMBING";
                case WatchCode.SofExfilDone: return "EXFIL " + Team(a) + " — NOTHING LEFT TO DO, AMMO " + b + " %";
                case WatchCode.OpPlan: return "PLAN " + OpsWords.Short((OpKind)Math.Clamp(a, 0, 3)) + " — LEADING " + b + " % OF OBJECTIVES";
                case WatchCode.OpFund: return "FUND " + OpsWords.Short((OpKind)Math.Clamp(a, 0, 3)) + " — LEADING, TREASURY ABOUT " + (b * 10).ToString(CultureInfo.InvariantCulture) + " CR";
                case WatchCode.CyberPurge: return "PURGE — " + a + " ENEMY HOLD" + (a == 1 ? "" : "S") + " ON OUR NETWORK";
                case WatchCode.SofSweep: return "SWEEP — QRF AFTER " + a + " HOSTILE TEAM" + (a == 1 ? "" : "S") + " NEAR OUR SITES";
                default: return "";
            }
        }

        public static string Domain(WatchDomain domain) => domain == WatchDomain.Cyber ? "CYBER" : domain == WatchDomain.Sof ? "SOF" : "OPERATION";

        private static string Node(int kind) => kind >= 0 && kind <= (int)NodeKind.DataCenter ? CyberNetWords.Name((NodeKind)kind) : "NODE";

        private static string Team(int slot) => SofRules.Callsign(slot);

        private static string Anchor(int sub) => sub == (int)AnchorSub.Uplink ? "UPLINK" : sub == (int)AnchorSub.EwTruck ? "EW TRUCK" : sub == (int)AnchorSub.DataCenter ? "DATA CENTER" : "CAMP";
    }

    internal abstract class WatchBrainBase
    {
        private const int MaxBackoffs = 32;
        private readonly Dictionary<int, float> backoff = new Dictionary<int, float>(MaxBackoffs);
        private readonly List<int> scratch = new List<int>(MaxBackoffs);
        protected float nextThinkAt, clock;

        public void Defer(float now, float seconds)
        {
            if (SpaceRules.MissionTime(now) && float.IsFinite(seconds) && seconds > 0f) nextThinkAt = Math.Max(nextThinkAt, now + seconds);
        }

        public virtual void Reset() { nextThinkAt = clock = 0f; backoff.Clear(); }

        protected bool Backed(int id) => backoff.TryGetValue(id, out float until) && until > clock;

        protected void Back(int id, float until)
        {
            if (!backoff.ContainsKey(id) && backoff.Count >= MaxBackoffs) return;
            backoff[id] = until;
        }

        protected void Prune(float now)
        {
            if (backoff.Count == 0) return;
            scratch.Clear();
            foreach (var pair in backoff) if (now >= pair.Value) scratch.Add(pair.Key);
            for (int i = 0; i < scratch.Count; i++) backoff.Remove(scratch[i]);
        }
    }

    internal sealed class WatchPacer
    {
        public const float DomainGapSeconds = 10f, AiGapSeconds = 30f;
        private readonly float[] last = { float.NegativeInfinity, float.NegativeInfinity };
        private float lastAi = float.NegativeInfinity;
        private readonly bool[] urgent = new bool[2];

        public static float AiGap() => AiGapSeconds;

        public bool CanAct(WatchDomain domain, bool aiFaction, float now)
        {
            if (!SpaceRules.MissionTime(now) || (int)domain > 1) return false;
            if (aiFaction && urgent[1 - (int)domain] && !urgent[(int)domain]) return false;
            return aiFaction ? now - lastAi >= AiGapSeconds : now - last[(int)domain] >= DomainGapSeconds;
        }

        public void SetUrgent(WatchDomain domain, bool value) { if ((int)domain <= 1) urgent[(int)domain] = value; }

        public void NoteAct(WatchDomain domain, bool aiFaction, float now)
        {
            if (!SpaceRules.MissionTime(now) || (int)domain > 1) return;
            if (aiFaction) lastAi = now; else last[(int)domain] = now;
        }

        public float WaitSeconds(WatchDomain domain, bool aiFaction, float now)
        {
            if (!SpaceRules.MissionTime(now) || (int)domain > 1) return 0f;
            float since = now - (aiFaction ? lastAi : last[(int)domain]);
            return Math.Max(0f, (aiFaction ? AiGapSeconds : DomainGapSeconds) - since);
        }

        public void Reset() { last[0] = last[1] = lastAi = float.NegativeInfinity; urgent[0] = urgent[1] = false; }
    }
}
