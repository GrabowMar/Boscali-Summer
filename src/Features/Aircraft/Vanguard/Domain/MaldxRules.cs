using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal static class MaldxRules
    {
        public const float Lifetime = 420f;
        public const float CruiseSpeed = 230f;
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

        public static float Throttle(float speed) => Mathf.Clamp01(0.5f + (CruiseSpeed - speed) / 40f);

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
            public float Until = float.NegativeInfinity;
        }

        private readonly Dictionary<uint, Site> sites = new Dictionary<uint, Site>();

        public bool See(uint site, float now, float dt)
        {
            if (!sites.TryGetValue(site, out Site s)) sites[site] = s = new Site();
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
                else if (pair.Value.Seen <= 0f) (lapsed ??= new List<uint>()).Add(pair.Key);
            }
            if (lapsed != null)
                foreach (uint id in lapsed) sites.Remove(id);
        }

        public void Forget(uint site) => sites.Remove(site);
    }
}
