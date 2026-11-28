using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class MissileFeedCamera
    {
        private const int Width = 320, Height = 180;
        private const float Fps = 15f, FieldOfView = 45f, HoldSeconds = 1.5f;

        private readonly FeedCamera feed = new FeedCamera("BoscaliMissileFeed", Width, Height, FeedLook.Seeker, pointFilter: false) { Fps = Fps, FieldOfView = FieldOfView };
        private Missile riding;

        internal static bool CardOnScreen = true;
        private float lostAt = -1f;

        public Texture Texture { get; private set; }

        public string Name { get; private set; }

        public bool Lost => lostAt >= 0f;

        public float RangeM
        {
            get
            {
                Unit target = riding != null && !riding.disabled ? ShotBook.TargetOf(riding) : null;
                return target != null ? Vector3.Distance(riding.transform.position, target.transform.position) : float.NaN;
            }
        }

        public void Guidance(out float rangeM, out float closureMps, out float ttiS)
        {
            rangeM = closureMps = ttiS = float.NaN;
            Unit target = riding != null && !riding.disabled ? ShotBook.TargetOf(riding) : null;
            if (target == null) return;
            Vector3 los = target.transform.position - riding.transform.position;
            rangeM = los.magnitude;
            if (rangeM <= 1f) return;
            Vector3 own = riding.rb != null ? riding.rb.velocity : Vector3.zero, theirs = target.rb != null ? target.rb.velocity : Vector3.zero;
            closureMps = -Vector3.Dot(theirs - own, los / rangeM);
            ttiS = BoscaliSummer.Features.Hud.Domain.Scope.ShotMath.TimeToGo(rangeM, closureMps);
        }

        public void Tick(IReadOnlyList<Missile> live, bool allowed, float now)
        {
            if (!allowed)
            {
                feed.Idle();
                riding = null;
                Texture = null;
                lostAt = -1f;
                return;
            }

            Missile last = null;
            for (int i = live.Count - 1; last == null && i >= 0; i--)
                if (live[i] != null && !live[i].disabled) last = live[i];

            if (last == null)
            {
                feed.Idle();
                riding = null;
                if (Texture == null) { lostAt = -1f; }
                else if (lostAt < 0f) lostAt = now;
                else if (now - lostAt > HoldSeconds) { Texture = null; lostAt = -1f; }
                return;
            }

            Transform t = last.transform;
            if (CardOnScreen) { if (!feed.Shoot(t.position + t.forward * (last.maxRadius + 0.5f), t.rotation, now)) { Texture = null; return; } }
            else feed.Idle();
            if (!ReferenceEquals(last, riding))
            {
                riding = last;
                WeaponInfo info = null;
                try { info = last.GetWeaponInfo(); } catch { info = null; }
                Name = ShotBook.Short(info);
            }
            lostAt = -1f;
            Texture = feed.Texture;
        }

        public void Release()
        {
            feed.Release();
            CardOnScreen = true;
            riding = null;
            Texture = null;
            Name = null;
            lostAt = -1f;
        }
    }
}
