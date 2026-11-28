using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal static class GroundReasonRule
    {
        internal static GroundReason Decide(bool host, bool fieldsFound, bool tacticsOn, bool rtsInstalled,
            int eligibleVehicles, int traces)
        {
            if (!host) return GroundReason.NotHost;
            if (!fieldsFound) return GroundReason.Unsupported;
            if (!tacticsOn) return GroundReason.TacticsOff;
            if (rtsInstalled) return GroundReason.RtsOwnsOrders;
            if (eligibleVehicles < 0 || traces < 0) return GroundReason.Pending;
            if (eligibleVehicles == 0) return GroundReason.NoVehicles;
            if (traces == 0) return GroundReason.NoFront;
            return GroundReason.Ready;
        }

        internal static string Token(GroundReason reason)
        {
            switch (reason)
            {
                case GroundReason.Ready: return "READY";
                case GroundReason.TacticsOff: return "TACTICS_OFF";
                case GroundReason.RtsOwnsOrders: return "RTS_OWNS_ORDERS";
                case GroundReason.Unsupported: return "UNSUPPORTED";
                case GroundReason.NotHost: return "NOT_HOST";
                case GroundReason.NoVehicles: return "NO_VEHICLES";
                case GroundReason.NoFront: return "NO_FRONT";
                case GroundReason.Pending: return "PENDING";
                default: return "UNKNOWN";
            }
        }
    }

    internal struct ContactClock
    {
        internal float Since;

        internal float GraceUntil;

        internal float TailUntil;
    }

    internal static class ContactRule
    {
        internal const float RadiusMeters = 700f;

        internal const float FreshSeconds = ContactWindow.FreshSeconds;

        internal const float MaxHoldSeconds = 90f;

        internal const float GraceSeconds = 60f;

        internal const float TailSeconds = 25f;

        internal static bool Fresh(float lastSpottedAgeSeconds) =>
            lastSpottedAgeSeconds >= 0f && lastSpottedAgeSeconds <= FreshSeconds;

        internal static bool Step(ref ContactClock clock, bool sighting, float now)
        {
            if (!float.IsFinite(now)) return false;
            if (now < clock.GraceUntil) sighting = false;
            if (sighting)
            {
                if (clock.Since <= 0f) clock.Since = now;
                if (now - clock.Since > MaxHoldSeconds)
                {
                    clock.Since = 0f; clock.TailUntil = 0f; clock.GraceUntil = now + GraceSeconds;
                    return false;
                }
                clock.TailUntil = Math.Min(now + TailSeconds, clock.Since + MaxHoldSeconds);
                return true;
            }
            if (clock.Since > 0f && now < clock.TailUntil) return true;

            if (clock.Since > 0f && clock.TailUntil >= clock.Since + MaxHoldSeconds) clock.GraceUntil = now + GraceSeconds;
            clock.Since = 0f; clock.TailUntil = 0f;
            return false;
        }
    }

    internal struct Approach
    {
        internal bool Active;

        internal float Best;

        internal float Since;

        internal float StartDistance, StartAt;
    }

    internal static class ApproachProgress
    {
        internal const float WindowSeconds = 180f;

        internal const float MinGainMeters = 150f;

        internal const float ArrivedMeters = 400f;

        internal const float NearMeters = 600f;

        internal const float ClosingWindowSeconds = 60f;

        internal static void Reset(ref Approach approach, float distance, float now)
        {
            approach.Active = true;
            approach.Best = approach.StartDistance = distance;
            approach.Since = approach.StartAt = now;
        }

        internal static bool Stalled(ref Approach approach, float distance, float now)
        {
            if (!float.IsFinite(distance)) return false;
            if (!approach.Active) { Reset(ref approach, distance, now); return false; }
            if (distance <= ArrivedMeters || distance <= approach.Best - MinGainMeters)
            { approach.Best = distance; approach.Since = now; return false; }
            return now - approach.Since >= WindowSeconds;
        }

        internal static bool Closing(in Approach approach, float distance, float now) =>
            approach.Active && float.IsFinite(distance) &&
            (distance <= NearMeters || approach.Best < approach.StartDistance && now - approach.Since < ClosingWindowSeconds);

        internal static int EtaSeconds(in Approach approach, float distance, float now)
        {
            float elapsed = now - approach.StartAt, gained = approach.StartDistance - distance;

            if (!approach.Active || !(elapsed >= 30f) || !(gained >= 50f) || !float.IsFinite(distance)) return -1;
            return (int)Math.Clamp(distance / (gained / elapsed), 0f, 3600f);
        }
    }

    internal static class FrozenClock
    {
        internal const float Seconds = 120f;

        internal static bool Step(ref float since, bool frozen, float now)
        {
            if (!frozen || !float.IsFinite(now)) { since = 0f; return false; }
            if (!(since > 0f)) { since = now; return false; }
            return now - since >= Seconds;
        }
    }

    internal static class SlotSearch
    {
        internal const int Candidates = 9;
        private static readonly float[] Along = { 0f, 0f, 120f, -120f, 0f, 240f, -240f, 0f, 0f };
        private static readonly float[] Back = { 0f, 120f, 0f, 0f, 240f, 0f, 0f, 360f, 480f };

        internal static bool Offset(int index, out float along, out float back)
        {
            along = back = 0f;
            if (index < 0 || index >= Candidates) return false;
            along = Along[index];
            back = Back[index];
            return true;
        }
    }

    internal static class SlotPull
    {
        internal const int Steps = 6;
        internal const float StepMeters = 500f;

        internal static bool Offset(int step, float toGroupX, float toGroupZ, out float dx, out float dz)
        {
            dx = dz = 0f;
            if (step < 0 || step >= Steps) return false;
            float length = (float)Math.Sqrt(toGroupX * toGroupX + toGroupZ * toGroupZ);
            if (!float.IsFinite(length) || length < 1f) return false;
            float reach = StepMeters * (step + 1);

            if (step > 0 && StepMeters * step >= length) return false;
            float along = Math.Min(reach, length) / length;
            dx = toGroupX * along;
            dz = toGroupZ * along;
            return true;
        }
    }

    internal static class LandMarch
    {
        internal const float StepMeters = 200f, ShoreMarginMeters = 100f;
        internal const int MaxSteps = 60;

        internal static float Reach(float length, Func<float, bool> dryAt)
        {
            if (!float.IsFinite(length) || length <= 0f) return 0f;
            float limit = Math.Min(length, StepMeters * MaxSteps), last = 0f;
            for (float at = Math.Min(StepMeters, limit); ; at = Math.Min(at + StepMeters, limit))
            {
                if (!dryAt(at)) return last > 0f ? Math.Max(last - ShoreMarginMeters, 0f) : 0f;
                last = at;
                if (at >= limit) return limit;
            }
        }
    }

    internal static class FrontSide
    {
        internal const float HistoryMinDot = 0.2f;

        internal const float CentroidClearMeters = 300f;

        internal static float Decide(float probeSign, bool hasHistory, float lastFriendlyX, float lastFriendlyZ,
            float normalX, float normalZ, bool allowCentroid, float offsetX, float offsetZ)
        {
            if (probeSign > 0f) return 1f;
            if (probeSign < 0f) return -1f;
            if (hasHistory)
            {
                float dot = lastFriendlyX * normalX + lastFriendlyZ * normalZ;
                if (Math.Abs(dot) >= HistoryMinDot) return dot > 0f ? 1f : -1f;
            }
            if (allowCentroid)
            {
                float along = offsetX * normalX + offsetZ * normalZ;
                if (Math.Abs(along) >= CentroidClearMeters) return along > 0f ? 1f : -1f;
            }
            return 0f;
        }
    }

    internal static class GroupLedger
    {
        internal static int FormedAfterLoss(int formed, bool destroyed) =>
            Math.Max(0, destroyed ? formed : formed - 1);
    }

    internal struct GroundOpReport
    {
        internal const int Unknown = -1;

        internal GroundReason Reason;

        internal bool Steering => Reason == GroundReason.Ready;

        internal int Groups, Vehicles, Formed;

        internal int Rally, Line, Assault, Contact, Withdraw;

        internal int Moving, Steered, OnSlot, Stalled, EtaSeconds;

        internal float NearestToFixMeters;

        internal static GroundOpReport Unavailable(GroundReason reason) => new GroundOpReport
        {
            Reason = reason,
            Groups = Unknown, Vehicles = Unknown, Formed = Unknown,
            Rally = Unknown, Line = Unknown, Assault = Unknown, Contact = Unknown, Withdraw = Unknown,
            Moving = Unknown, Steered = Unknown, OnSlot = Unknown, Stalled = Unknown, EtaSeconds = Unknown,
            NearestToFixMeters = Unknown,
        };
    }

    internal readonly struct GroundMark
    {
        internal readonly float X, Z;

        internal readonly GroundStage Stage;

        internal readonly byte Alive;

        internal GroundMark(float x, float z, GroundStage stage, byte alive)
        { X = x; Z = z; Stage = stage; Alive = alive; }
    }
}
