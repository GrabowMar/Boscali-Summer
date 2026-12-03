using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class MaldxRules
    {
        public const float Lifetime = 420f;
        public const float CruiseSpeed = 230f;
        public const float EvasionSpeed = 275f;
        public const float SpoofDelay = 1.5f;
        public const float SpoofRcsFloor = 5f;
        public const float SpoofRange = 6500f;
        public const float SpoofScreen = 4500f;
        public const float EvasionRange = 5800f;
        public const float EvasionLookahead = 1100f;
        public const float EvasionCycle = 4f;
        private const float EvasionTurn = 70f * Mathf.Deg2Rad;
        public const float MinCruiseAltitude = 1500f;
        public const float MinClearance = 500f;
        public const float OrbitEnter = 4000f;
        public const float OrbitRadius = 3000f;
        public const float OrbitLeadDeg = 35f;
        public const float ScanInterval = 1f;
        public const float SeeSeconds = 3f;
        public const float ExposeSeconds = 60f;
        public const int MaxExposed = 8;

        public const int ShedCharges = 4;
        public const float ShedRange = 2500f;
        public const float ShedClosing = 80f;
        public const float ShedInterval = 2f;
        public const float ShedBreak = 0.8f;

        public static bool ShouldShed(bool radarSeeker, float range, float closing, int charges, float sinceShed) =>
            radarSeeker && charges > 0 && range <= ShedRange && closing >= ShedClosing && sinceShed >= ShedInterval;

        public const float ChaffSpacing = 300f;
        public const float ChaffSeconds = 60f;
        public const float ChaffRadius = 750f;
        public const float ChaffInterval = 0.5f;

        public static bool Screens(Vector3 toCloud, Vector3 toTarget)
        {
            float along = toTarget.sqrMagnitude > 1e-3f ? Mathf.Clamp01(Vector3.Dot(toCloud, toTarget) / toTarget.sqrMagnitude) : 0f;
            return (toTarget * along - toCloud).sqrMagnitude <= ChaffRadius * ChaffRadius;
        }

        public static float CruiseAltitude(float launchY, float groundY) =>
            Mathf.Max(Mathf.Max(launchY, MinCruiseAltitude), groundY + MinClearance);

        public static float Throttle(float speed, bool evading = false) =>
            Mathf.Clamp01(0.5f + ((evading ? EvasionSpeed : CruiseSpeed) - speed) / 40f);

        public static float SpoofSignature(float launchSignature) =>
            float.IsFinite(launchSignature) ? Mathf.Max(SpoofRcsFloor, launchSignature) : SpoofRcsFloor;

        public static bool SpoofOpportunity(Vector3 toAircraft, Vector3 toBait, Vector3 seekerForward, float closing)
        {
            float range = toBait.magnitude;
            return range >= 350f && range <= SpoofRange && closing > 20f &&
                range <= toAircraft.magnitude + 750f &&
                (toAircraft - toBait).sqrMagnitude <= SpoofScreen * SpoofScreen &&
                Vector3.Dot(seekerForward, toBait / range) >= 0.88f;
        }

        public static Vector3 EvasiveDirection(Vector3 awayFromThreat, Vector3 flightForward, float breakSide, float elapsed)
        {
            Vector3 away = Vector3.ProjectOnPlane(awayFromThreat, Vector3.up).normalized;
            Vector3 forward = Vector3.ProjectOnPlane(flightForward, Vector3.up).normalized;
            if (away.sqrMagnitude < 0.1f) away = forward.sqrMagnitude > 0.1f ? forward : Vector3.forward;
            if (forward.sqrMagnitude < 0.1f) forward = away;
            Vector3 across = Vector3.Cross(Vector3.up, away) * breakSide;
            float cycle = Mathf.Max(0f, elapsed) * (2f * Mathf.PI / EvasionCycle);
            Vector3 wanted = away * 0.65f + across * (0.9f + 0.5f * Mathf.Sin(cycle)) +
                Vector3.up * (0.13f + 0.38f * Mathf.Sin(cycle + 0.9f));
            wanted.Normalize();
            float alignment = Vector3.Dot(forward, wanted);
            float limit = Mathf.Cos(EvasionTurn);
            if (alignment >= limit) return wanted;
            Vector3 tangent = (wanted - forward * alignment).normalized;
            if (tangent.sqrMagnitude < 0.1f) tangent = Vector3.Cross(Vector3.up, forward) * breakSide;
            return forward * limit + tangent * Mathf.Sin(EvasionTurn);
        }

        public static bool AboveHorizon(float radarY, float baitY, float flatRange) =>
            Mathf.Sqrt(12742000f * Mathf.Max(radarY, 0f)) + Mathf.Sqrt(12742000f * Mathf.Max(baitY, 0f)) >= flatRange;

        public static Vector2 OrbitOffset(Vector2 fromCentre, float radius, float leadDeg)
        {
            float bearing = fromCentre.sqrMagnitude > 1f ? Mathf.Atan2(fromCentre.x, fromCentre.y) : 0f;
            float aim = bearing + leadDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(aim), Mathf.Cos(aim)) * radius;
        }
    }

    internal sealed class MaldxLedger
    {
        private sealed class Site
        {
            public float Seen;
            public float LastSeen = float.NegativeInfinity;
            public float Until = float.NegativeInfinity;
        }

        private readonly Dictionary<uint, Site> sites = new Dictionary<uint, Site>();

        public bool See(uint site, float now, float dt)
        {
            if (!sites.TryGetValue(site, out Site s)) sites[site] = s = new Site();
            if (now - s.LastSeen > dt * 1.5f) s.Seen = 0f;
            s.LastSeen = now;
            if (s.Until > now)
            {
                s.Until = now + MaldxRules.ExposeSeconds;
                return false;
            }
            s.Seen += dt;
            if (s.Seen < MaldxRules.SeeSeconds || Exposed(now) >= MaldxRules.MaxExposed) return false;
            s.Seen = 0f;
            s.Until = now + MaldxRules.ExposeSeconds;
            return true;
        }

        public int Exposed(float now)
        {
            int n = 0;
            foreach (Site s in sites.Values)
                if (s.Until > now) n++;
            return n;
        }

        public void Live(float now, List<uint> into)
        {
            into.Clear();
            List<uint> lapsed = null;
            foreach (KeyValuePair<uint, Site> pair in sites)
            {
                if (pair.Value.Until > now) into.Add(pair.Key);
                else if (now - pair.Value.LastSeen > MaldxRules.ScanInterval * 1.5f)
                    (lapsed ??= new List<uint>()).Add(pair.Key);
            }
            if (lapsed != null)
                foreach (uint id in lapsed) sites.Remove(id);
        }

        public void Forget(uint site) => sites.Remove(site);
    }
}
