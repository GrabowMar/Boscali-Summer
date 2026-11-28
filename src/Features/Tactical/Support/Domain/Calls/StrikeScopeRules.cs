using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Calls
{
    internal static class StrikeScopeRules
    {
        public const int MaxTracks = 3, MaxPerks = 3;

        public const float LandedSeconds = 6f, EffectMargin = 2f;

        public const float SatSeconds = SpaceRevealWindow.ObservationSeconds;

        public const float TraceHorizon = 2.5f;

        public static readonly SupportActionId[] PricedStrikes = { SupportActionId.Prsm, SupportActionId.Cruise, SupportActionId.Artillery };

        public static bool TryKind(SupportActionId id, out StrikeKind kind)
        {
            switch (id)
            {
                case SupportActionId.Artillery: kind = StrikeKind.Rod; return true;
                case SupportActionId.Prsm: kind = StrikeKind.Prsm; return true;
                case SupportActionId.Cruise: kind = StrikeKind.Cruise; return true;
                case SupportActionId.Emp: kind = StrikeKind.Emp; return true;
                case SupportActionId.FlareMissile: kind = StrikeKind.Decoy; return true;
                default: kind = default; return false;
            }
        }

        public static float Linger(StrikeKind kind, float impactTime, float expiryTime) =>
            kind == StrikeKind.Emp || kind == StrikeKind.Decoy ? Math.Max(0f, expiryTime - impactTime) : 0f;

        public static bool Keep(float eta, float linger)
        {
            if (eta > 0f) return true;
            float since = -eta;
            return since <= (linger > 0f ? linger + EffectMargin : LandedSeconds);
        }

        public static int Pick(int count, int[] ids, bool[] inFlight, int[] into)
        {
            int n = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                while (n < MaxTracks)
                {
                    int best = -1;
                    for (int i = 0; i < count; i++)
                    {
                        if (inFlight[i] != (pass == 0) || Array.IndexOf(into, i, 0, n) >= 0) continue;
                        if (best < 0 || ids[i] > ids[best]) best = i;
                    }
                    if (best < 0) break;
                    into[n++] = best;
                }
            }
            for (int a = 1; a < n; a++)
                for (int b = a; b > 0 && ids[into[b]] < ids[into[b - 1]]; b--) { int t = into[b]; into[b] = into[b - 1]; into[b - 1] = t; }
            return n;
        }

        public static int PickPerks(int count, PerkPhase[] state, float[] cooldown, int[] into)
        {
            int n = 0;
            for (int i = 0; i < count && n < MaxPerks; i++) if (state[i] == PerkPhase.Armed) into[n++] = i;
            while (n < MaxPerks)
            {
                int best = -1;
                for (int i = 0; i < count; i++)
                    if (state[i] == PerkPhase.Cooling && Array.IndexOf(into, i, 0, n) < 0 && (best < 0 || cooldown[i] < cooldown[best])) best = i;
                if (best < 0) break;
                into[n++] = best;
            }
            for (int i = 0; i < count && n < MaxPerks; i++) if (state[i] == PerkPhase.Ready) into[n++] = i;
            return n;
        }

        public static string PerkName(string label)
        {
            switch (label)
            {
                case "ORBITAL ROD": return "ROD";
                case "RECON PASS": return "RECON";
                case "SAT CAMERA": return "CAMERA";
                case "CRUISE SALVO": return "CRUISE";
                case "ELINT SWEEP": return "ELINT";
                case "DECOY BARRAGE": return "DECOY";
                case "RADAR BLIND": return "BLIND";
                case "SAM NET DOWN": return "SAM NET";
                case "RECON TEAM": return "TEAM";
                case "SABOTAGE STRIKE": return "SABOTAGE";
                case "DIRECT ACTION": return "DIRECT";
                default: return string.IsNullOrEmpty(label) ? "" : label.Length <= 9 ? label : label.Substring(0, 9);
            }
        }

        public static PerkFront Front(string frontWord) => frontWord == "CYBER" ? PerkFront.Cyber : frontWord == "SOF" ? PerkFront.Sof : PerkFront.Space;

        public static float TraceRate(bool hopping, int held) => (hopping ? CyberRules.HopTraceRate : 0f) + CyberRules.HeldTraceRate * Math.Max(0, held);

        public const float TraceWindow = 3f;

        public static float TraceFactor(float gained, float seconds, float ruleRate, float previous)
        {
            if (seconds <= 0f || ruleRate <= 0f) return previous;
            float f = Math.Max(0f, gained) / (ruleRate * seconds);
            return Math.Clamp(f, 0.25f, 3f);
        }

        public static float TraceNow(float trace, float rate, float age) => Math.Min(CyberRules.TraceMax, trace + rate * Math.Max(0f, Math.Min(age, TraceHorizon)));

        public static ChainNodeKind Chain(NodeKind kind) => (ChainNodeKind)(byte)kind;

        public static bool OnMission(TeamState state, MissionKind mission) =>
            mission != MissionKind.None && (state == TeamState.Moving || state == TeamState.OnSite || state == TeamState.Pinned || state == TeamState.Returning);

        public static string MissionWord(MissionKind mission) =>
            mission == MissionKind.Recon ? "RECON" : mission == MissionKind.Lase ? "LASE" : mission == MissionKind.Sabotage ? "SABOT" : mission == MissionKind.Seize ? "SEIZE" : mission == MissionKind.Tap ? "TAP" : "";
    }
}
