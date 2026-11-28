using System;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.TheaterOps.Domain
{
    internal static class ViewStateRules
    {
        internal const float WaitingSeconds = 12f;
        internal const int LacksModuleQueries = 2;
        internal const float CommandResultSeconds = 6f;

        internal static TheaterViewState Decide(bool localEnabled, bool hasFaction, bool isServer, bool hasSnapshot, float ageSeconds,
            float secondsSinceFirstQuery, int unansweredQueries)
        {
            if (!localEnabled) return TheaterViewState.StaffOff;
            if (!hasFaction) return TheaterViewState.NoFaction;
            if (isServer) return TheaterViewState.Live;
            if (!hasSnapshot)
                return unansweredQueries >= LacksModuleQueries && secondsSinceFirstQuery >= WaitingSeconds
                    ? TheaterViewState.HostLacksModule : TheaterViewState.WaitingForHost;
            return ageSeconds >= 0f && ageSeconds <= LivingWarRules.SnapshotFreshSeconds ? TheaterViewState.Live : TheaterViewState.Stale;
        }

        internal static bool CommandFresh(float nowUnscaled, float stampUnscaled)
        {
            float age = nowUnscaled - stampUnscaled;
            return age >= 0f && age <= CommandResultSeconds;
        }
    }

    internal static class SnapshotAge
    {
        internal static float Host(float missionNow, float sensedAt)
        {
            if (!IsFinite(missionNow) || !IsFinite(sensedAt) || sensedAt < 0f) return -1f;
            return Math.Max(0f, missionNow - sensedAt);
        }

        internal static float Client(float sensedAgeAtSend, float unscaledNow, float receivedAt)
        {
            if (!IsFinite(sensedAgeAtSend) || !IsFinite(unscaledNow) || !IsFinite(receivedAt)) return -1f;
            return Math.Max(0f, sensedAgeAtSend) + Math.Max(0f, unscaledNow - receivedAt);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
