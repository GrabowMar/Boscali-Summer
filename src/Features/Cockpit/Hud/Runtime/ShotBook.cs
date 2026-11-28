using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class ShotRec
    {
        public int Id;
        public Missile Ref;
        public bool Bomb;

        public bool Arh, Radar;

        public float ConeDeg, ActiveRangeM;
        public string Short, Full, Seeker;
        public Unit FirstTarget;

        public bool Lost;
        public float LostAt, PitbullAt = float.NaN, PitbullRangeM = float.NaN, EndedAt = float.NaN;
        public bool EverPitbull;
        public GPos Launch;

        public float MaxRangeM;
        public readonly MissilePath Path = new MissilePath();
        public readonly float[] TrailOut = new float[MissilePath.RecentSamples * 3];
        public bool Ended => !float.IsNaN(EndedAt);
    }

    internal sealed class ShotBook
    {
        private const float KeepEndedS = 10f;
        private const int MaxRecs = 24;

        private static readonly AccessTools.FieldRef<Missile, Unit> TargetRef = FieldRefs.OrNull<Missile, Unit>("target");
        private static readonly AccessTools.FieldRef<ARHSeeker, float> ArhCone = FieldRefs.OrNull<ARHSeeker, float>("maxTrackingAngle");
        private static readonly AccessTools.FieldRef<ARHSeeker, float> ArhActiveRange = FieldRefs.OrNull<ARHSeeker, float>("terminalRange");
        private static readonly AccessTools.FieldRef<SARHSeeker, float> SarhCone = FieldRefs.OrNull<SARHSeeker, float>("seekerAngle");

        private readonly ShotLedger ledger;
        private readonly List<ShotRec> recs = new List<ShotRec>(8);
        private int stamp = -1;

        public ShotBook(ShotLedger ledger) { this.ledger = ledger; }

        public IReadOnlyList<ShotRec> Recs => recs;

        public ShotRec Of(int id)
        {
            for (int i = 0; i < recs.Count; i++) if (recs[i].Id == id) return recs[i];
            return null;
        }

        public ShotRec Ensure(Missile m, float now) => Of(m.GetInstanceID()) ?? Launched(m, m.GetWeaponInfo(), now);

        public ShotRec Launched(Missile m, WeaponInfo info, float now)
        {
            if (m == null || (recs.Count >= MaxRecs && !Prune())) return null;
            string seeker;
            try { seeker = m.GetSeekerType() ?? ""; } catch { seeker = ""; }
            var rec = new ShotRec
            {
                Id = m.GetInstanceID(), Ref = m, Bomb = info != null && info.bomb, Short = Short(info), Seeker = seeker.Trim().ToUpperInvariant(),
                Full = info != null && !string.IsNullOrEmpty(info.weaponName) ? info.weaponName.ToUpperInvariant() : Short(info), FirstTarget = TargetOf(m),
            };
            GlobalPosition at = m.transform.position.ToGlobalPosition();
            rec.Launch = new GPos(at.x, at.y, at.z);
            rec.Path.Add(now, at.x, at.y, at.z);
            MissileSeeker s = m.GetComponent<MissileSeeker>();
            if (s is ARHSeeker arh)
            {
                rec.Arh = rec.Radar = true;
                rec.ConeDeg = NativeRefs.Get(ArhCone, arh);
                rec.ActiveRangeM = NativeRefs.Get(ArhActiveRange, arh);
            }
            else if (s is SARHSeeker sarh)
            {
                rec.Radar = true;
                rec.ConeDeg = NativeRefs.Get(SarhCone, sarh);
            }
            recs.Add(rec);
            return rec;
        }

        public static string Short(WeaponInfo info) =>
            info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName.ToUpperInvariant() : info != null && !string.IsNullOrEmpty(info.weaponName) ? info.weaponName.ToUpperInvariant() : "MSL";

        public void Track(float now)
        {
            if (stamp == Time.frameCount) return;
            stamp = Time.frameCount;
            for (int i = recs.Count - 1; i >= 0; i--)
            {
                ShotRec r = recs[i];
                Missile m = r.Ref;
                if (m == null || m.disabled)
                {
                    if (!r.Ended) r.EndedAt = now;
                    else if (now - r.EndedAt > KeepEndedS) recs.RemoveAt(i);
                    continue;
                }
                GlobalPosition at = m.transform.position.ToGlobalPosition();
                r.Path.Add(now, at.x, at.y, at.z);
                Unit target = TargetOf(m);
                if (target != null)
                {
                    if (r.FirstTarget == null) r.FirstTarget = target;
                    r.MaxRangeM = Mathf.Max(r.MaxRangeM, Vector3.Distance(m.transform.position, target.transform.position));
                }
                if (r.Arh && !r.EverPitbull && Locked(r, m, target != null))
                {
                    r.EverPitbull = true;
                    r.PitbullAt = now;
                    r.PitbullRangeM = Vector3.Distance(m.transform.position, target.transform.position);
                }
                bool lost = ShotMath.LostTarget(r.Bomb, r.FirstTarget != null && !r.FirstTarget.disabled, ReferenceEquals(target, r.FirstTarget));
                if (lost == r.Lost) continue;
                r.Lost = lost;
                r.LostAt = now;
                ledger.MarkLost(r.Id, lost);
            }
        }

        private bool Prune()
        {
            int oldest = -1;
            for (int i = 0; i < recs.Count; i++)
                if (recs[i].Ended && (oldest < 0 || recs[i].EndedAt < recs[oldest].EndedAt)) oldest = i;
            if (oldest >= 0) recs.RemoveAt(oldest);
            return oldest >= 0;
        }

        public void Clear() => recs.Clear();

        public static Unit TargetOf(Missile m)
        {
            Unit t = NativeRefs.Get(TargetRef, m);
            return t != null && !t.disabled ? t : null;
        }

        public static bool Locked(ShotRec r, Missile m, bool hasTarget) => ShotMath.SeekerLocked(r.Radar, m.seekerMode == Missile.SeekerMode.activeLock, hasTarget);
    }
}
