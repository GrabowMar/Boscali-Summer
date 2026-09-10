using System;
using System.Globalization;

namespace BoscaliSummer.Features.Support.Domain.Sof
{
    internal enum TeamState : byte { Raising = 0, Ready = 1, Moving = 2, OnSite = 3, Pinned = 4, Returning = 5, Recovering = 6, Lost = 7 }

    internal enum MissionKind : byte { None = 0, Recon = 1, Lase = 2, Sabotage = 3, Seize = 4, Tap = 5 }

    internal enum TargetKind : byte { Ground = 0, Anchor = 1, Building = 2, Relay = 3 }

    internal enum AnchorSub : byte { Uplink = 0, EwTruck = 1, DataCenter = 2, Camp = 3 }

    internal enum TeamVerb : byte { Push = 1, Hold = 2, Exfil = 3, Lift = 4, Cancel = 5 }

    internal enum Insertion : byte { Ground = 0, Helicopter = 1 }

    internal static class SofRules
    {
        public const int RaiseCost = 60, MaxTeams = 4, HeldCap = 4;
        public const float RaiseSeconds = 90f, SpeedMetresPerSecond = 35000f / 3600f, PushSpeedFactor = 1.5f, PushExposureFactor = 1.5f;
        public const float ExposureRadius = 1000f, CoverRadius = 2000f, ExposurePerEnemyPerSecond = 0.5f, BirdStareFactor = 1.25f, ExposureDecayPerSecond = 0.75f, HoldDecayFactor = 2f;
        public const float PinExposure = 100f, UnpinExposure = 60f, PinnedLostSeconds = 120f, CoverExtendSeconds = 60f, CoverKillRelief = 25f, LostExposure = 90f;

        public const int SweepCost = 4, HuntExposers = 5, MaxHostiles = 4;
        public const float SweepSeconds = 30f, SweepCooldownSeconds = 120f, HuntSeconds = 60f, DetectMetres = 3000f, DetectExposure = 50f;
        public const float WoundedSeconds = 60f, LaseMaxSeconds = 300f, MaxAdvanceSeconds = 5f, ArrivalMetres = 40f;
        public const float ReconRadius = 2000f, ReconRevealSeconds = 300f, TapSeconds = 600f, ExploitDurationFactor = 1.5f, ExploitCostFactor = 0.75f;
        public const float HeldSeconds = 600f, HeldObserveRadius = 3000f, HeldRetakeSeconds = 60f, HeldRevealPulseSeconds = 20f;
        public const float RingBoostMetres = 12000f;
        public const float LiftPickupMetres = 150f, LiftDropMetres = 300f, LiftDwellSeconds = 10f, LiftMinPayMetres = 2000f;
        public const int LiftPay = 40, ExtractionPay = 40, CoverPay = 25;
        public const int BaseOdds = 70, MinOdds = 10, MaxOdds = 95;

        public static int TeamCap(int humans, bool fob) => (humans >= 5 ? 3 : 2) + (fob ? 1 : 0);

        public static string Callsign(int slot) => (char)('A' + Math.Max(0, Math.Min(MaxTeams - 1, slot))) + "-1";

        public static int MissionCost(MissionKind kind)
        {
            switch (kind)
            {
                case MissionKind.Recon:
                case MissionKind.Lase:
                case MissionKind.Tap:
                case MissionKind.Seize:
                case MissionKind.Sabotage: return 4;
                default: return 0;
            }
        }

        public static int CostOf(MissionKind kind, bool exploit) =>
            exploit ? (int)Math.Ceiling(MissionCost(kind) * ExploitCostFactor - 1e-6) : MissionCost(kind);

        public static float OnSiteSeconds(MissionKind kind)
        {
            switch (kind)
            {
                case MissionKind.Recon: return 60f;
                case MissionKind.Lase: return LaseMaxSeconds;
                case MissionKind.Sabotage: return 90f;
                case MissionKind.Seize: return 120f;
                case MissionKind.Tap: return 60f;
                default: return 0f;
            }
        }

        public static bool Valid(MissionKind kind, TargetKind target, AnchorSub sub)
        {
            switch (kind)
            {
                case MissionKind.Lase: return target == TargetKind.Ground;
                case MissionKind.Sabotage: return target == TargetKind.Anchor;
                case MissionKind.Seize: return target == TargetKind.Building;
                case MissionKind.Tap: return target == TargetKind.Relay || (target == TargetKind.Anchor && sub == AnchorSub.DataCenter);
                default: return false;
            }
        }

        public static bool Exploit(TargetKind target, AnchorSub sub) =>
            target == TargetKind.Relay || (target == TargetKind.Anchor && (sub == AnchorSub.EwTruck || sub == AnchorSub.DataCenter));

        public static bool Resisted(TargetKind target, AnchorSub sub) => target == TargetKind.Anchor && sub == AnchorSub.Uplink;

        public static int Odds(float exposure, int armoredNear, bool helicopter, bool exploit, bool cyberNear)
        {
            if (!float.IsFinite(exposure)) exposure = 100f;
            float v = BaseOdds - Math.Clamp(exposure, 0f, 100f) * 0.5f - 10f * Math.Clamp(armoredNear, 0, 20)
                + (helicopter ? 20f : 0f) + (exploit ? 25f : 0f) + (cyberNear ? 15f : 0f);
            return (int)Math.Max(MinOdds, Math.Min(MaxOdds, Math.Round(v)));
        }

        public static float ExposureDelta(int enemies, bool stare, bool pushed, bool held, float dt, float pressure = 1f)
        {
            if (dt <= 0f || float.IsNaN(dt)) return 0f;
            if (enemies > 0)
            {
                float rate = Math.Min(60, enemies) * ExposurePerEnemyPerSecond * (stare ? BirdStareFactor : 1f) * (pushed ? PushExposureFactor : 1f) * (float.IsFinite(pressure) && pressure > 0f ? pressure : 1f);
                return (rate - ExposureDecayPerSecond * (held ? HoldDecayFactor : 1f)) * dt;
            }
            return -ExposureDecayPerSecond * (held ? HoldDecayFactor : 1f) * dt;
        }

        public static float Distance(float ax, float az, float bx, float bz)
        {
            double dx = (double)ax - bx, dz = (double)az - bz;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }

    internal static class SofCodes
    {
        public const float CellMetres = 40f;
        private const int Bias = 16384, Mask = 0x7FFF;

        public static int PackPoint(float x, float z)
        {
            int cx = (int)Math.Clamp(Math.Round(x / CellMetres) + Bias, 0, Mask), cz = (int)Math.Clamp(Math.Round(z / CellMetres) + Bias, 0, Mask);
            return (cx << 15) | cz;
        }

        public static bool TryUnpackPoint(int packed, out float x, out float z)
        {
            x = z = 0f;
            if (packed < 0) return false;
            x = (((packed >> 15) & Mask) - Bias) * CellMetres;
            z = ((packed & Mask) - Bias) * CellMetres;
            return true;
        }

        public static int PackOrder(int slot, TeamVerb verb) => (slot & 3) | ((int)verb << 2);

        public static bool TryUnpackOrder(int packed, out int slot, out TeamVerb verb)
        {
            slot = packed & 3; verb = (TeamVerb)(packed >> 2);
            return packed >= 0 && (int)verb >= (int)TeamVerb.Push && (int)verb <= (int)TeamVerb.Cancel;
        }

        public static int PackMission(int slot, MissionKind kind) => (slot & 3) | ((int)kind << 2);

        public static bool TryUnpackMission(int packed, out int slot, out MissionKind kind)
        {
            slot = packed & 3; kind = (MissionKind)(packed >> 2);
            return packed >= 0 && (int)kind >= (int)MissionKind.Recon && (int)kind <= (int)MissionKind.Tap;
        }
    }

    internal static class SofWords
    {
        public static string Kind(MissionKind kind)
        {
            switch (kind)
            {
                case MissionKind.Recon: return "RECON";
                case MissionKind.Lase: return "LASE";
                case MissionKind.Sabotage: return "SABOTAGE";
                case MissionKind.Seize: return "SEIZE";
                case MissionKind.Tap: return "NETWORK TAP";
                default: return "NONE";
            }
        }

        public static string State(TeamState state)
        {
            switch (state)
            {
                case TeamState.Raising: return "RAISING";
                case TeamState.Ready: return "READY";
                case TeamState.Moving: return "MOVING";
                case TeamState.OnSite: return "ON SITE";
                case TeamState.Pinned: return "PINNED";
                case TeamState.Returning: return "EXFIL";
                case TeamState.Recovering: return "WIA";
                default: return "LOST";
            }
        }

        public static string Target(TargetKind kind, AnchorSub sub, int id)
        {
            string name = kind == TargetKind.Ground ? "GROUND CONTACT" : kind == TargetKind.Building ? "BUILDING" : kind == TargetKind.Relay ? "RELAY" :
                sub == AnchorSub.Uplink ? "UPLINK" : sub == AnchorSub.EwTruck ? "EW TRUCK" : sub == AnchorSub.DataCenter ? "DATA CENTER" : "CAMP";
            return name + " #" + id.ToString(CultureInfo.InvariantCulture);
        }
    }
}
