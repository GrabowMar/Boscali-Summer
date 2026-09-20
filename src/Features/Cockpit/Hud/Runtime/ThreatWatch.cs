using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class ThreatWatch
    {
        private const int MaxKnown = 16, MaxEmitters = 8, TrailSamples = 10;
        private const float TrailStepS = 0.22f;

        private sealed class Inbound
        {
            public Missile Ref;
            public int Number, Side;
            public float Since, DefeatedAt = float.NaN;
            public string Seeker;
            public ThreatSeeker Class;
            public readonly TrailRing Trail = new TrailRing(TrailSamples, 3, TrailStepS);
            public readonly float[] TrailOut = new float[TrailSamples * 3];
            public bool Defeated => !float.IsNaN(DefeatedAt);
        }

        private struct EmitterRec
        {
            public Unit Unit;
            public string Name;
            public float LockAt, SpikeAt, Since;
            public bool Active, IsLock, Held;
        }

        private Aircraft subscribed;
        private MissileWarning warning;
        private readonly List<Inbound> tracks = new List<Inbound>(8);
        private readonly EmitterRec[] emitters = new EmitterRec[MaxEmitters];
        private int emitterCount, counter;
        private Unit lockEmitter, spikeEmitter;
        private float lastLock = float.NegativeInfinity, lastSpike = float.NegativeInfinity;
        private float lockSince, spikeSince;

        public const float Hold = HudThreats.ContactHoldS;

        public ThreatPicture Read(Aircraft aircraft, BoardFrame frame)
        {
            if (aircraft != subscribed) Swap(aircraft);
            frame.ContactCount = 0;
            frame.InboundMask = 0;
            ThreatPicture t = ThreatPicture.Clear;
            if (aircraft == null) return t;
            float now = Time.unscaledTime;
            Vector3 ownPos = aircraft.transform.position;
            Vector3 ownVelocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;

            int count = 0;
            Prune(now);
            for (int i = 0; i < tracks.Count; i++)
            {
                Inbound k = tracks[i];
                if (k.Defeated) continue;
                ThreatContact c = MissileContact(k.Ref, aircraft, ownPos, ownVelocity, now - k.Since);
                count++;
                frame.InboundMask |= HudCm.SeekerMask(c.Seeker);
                frame.ContactCount = ThreatRank.Insert(frame.Contacts, frame.ContactCount, c);
            }
            if (now - lastLock < HudThreats.LockHold && lockEmitter != null && !lockEmitter.disabled)
                frame.ContactCount = ThreatRank.Insert(frame.Contacts, frame.ContactCount,
                    EmitterContact(ThreatKind.Lock, lockEmitter, aircraft, ownPos, now - lockSince));
            if (now - lastSpike < HudThreats.SpikeHold && spikeEmitter != null && !spikeEmitter.disabled)
                frame.ContactCount = ThreatRank.Insert(frame.Contacts, frame.ContactCount,
                    EmitterContact(ThreatKind.Spike, spikeEmitter, aircraft, ownPos, now - spikeSince));

            t.Missiles = count;
            t.SinceLock = now - lastLock;
            t.SinceSpike = now - lastSpike;
            if (frame.ContactCount > 0)
            {
                ThreatContact top = frame.Contacts[0];
                t.HasBearing = true;
                t.BearingDeg = top.BearingDeg;
                t.ElevationDeg = top.ElevationDeg;
                t.BearingIsMissile = top.Kind == ThreatKind.Missile;
            }
            return t;
        }

        private void Prune(float now)
        {
            for (int i = tracks.Count - 1; i >= 0; i--)
            {
                Inbound k = tracks[i];
                if (k.Ref == null || k.Ref.disabled || (k.Defeated && now - k.DefeatedAt > ThreatMath.GhostS)) tracks.RemoveAt(i);
            }
        }

        public void Fill(Aircraft aircraft, float now, ThreatMissile[] missiles, out int missileCount, ThreatEmitter[] into, out int emitterOut)
        {
            missileCount = emitterOut = 0;
            if (aircraft == null || aircraft != subscribed) return;
            Prune(now);
            Transform own = aircraft.transform;
            Vector3 ownVelocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero;
            for (int i = 0; i < tracks.Count && missileCount < missiles.Length; i++)
            {
                Inbound k = tracks[i];
                Missile m = k.Ref;
                if (m == null || m.disabled) continue;
                Vector3 rel = m.transform.position - own.position;
                float range = rel.magnitude, bearing = Bearing(own, rel);
                Vector3 velocity = m.rb != null ? m.rb.velocity : Vector3.zero;
                float closure = range > 1f ? -Vector3.Dot(velocity - ownVelocity, rel / range) : float.NaN;
                float tti = Tti(range, closure, velocity.magnitude);
                if (!k.Defeated) k.Side = ThreatMath.BeamSide(bearing, k.Side);
                k.Trail.Add(now, bearing, tti, range);
                int n = k.Trail.CopyTo(k.TrailOut);
                missiles[missileCount++] = new ThreatMissile
                {
                    Id = m.GetInstanceID(), Number = k.Number, Seeker = k.Seeker, Class = k.Class, Live = !k.Defeated,
                    Locked = m.seekerMode == Missile.SeekerMode.activeLock, BearingDeg = bearing, RangeM = range, ClosureMps = closure, TtiS = tti,
                    AgeS = now - k.Since, DefeatedS = k.Defeated ? now - k.DefeatedAt : 0f, BeamSide = k.Defeated ? 0 : k.Side, Trail = k.TrailOut, TrailCount = n,
                };
            }

            for (int i = emitterCount - 1; i >= 0; i--)
            {
                ref EmitterRec e = ref emitters[i];

                bool locked = now - e.LockAt < HudThreats.LockHold, spiked = now - e.SpikeAt < HudThreats.SpikeHold;
                if (e.Unit == null || e.Unit.disabled || !HudThreats.Retained(now, e.LockAt, e.SpikeAt, Hold)) { emitters[i] = emitters[--emitterCount]; emitters[emitterCount] = default; continue; }
                if (!e.Active || e.IsLock != locked) { e.Since = now; e.Active = true; e.IsLock = locked; }
                e.Held = !locked && !spiked;
            }
            for (int i = 0; i < emitterCount && emitterOut < into.Length; i++)
            {
                EmitterRec e = emitters[i];
                Vector3 rel = e.Unit.transform.position - own.position;
                into[emitterOut++] = new ThreatEmitter { Id = e.Unit.GetInstanceID(), Name = e.Name, Lock = e.IsLock, Held = e.Held, BearingDeg = Bearing(own, rel), RangeM = rel.magnitude, AgeS = now - e.Since };
            }
        }

        public int LiveMissiles(Missile[] into, int[] numbers)
        {
            int n = 0;
            for (int i = 0; i < tracks.Count && n < into.Length; i++)
            {
                Inbound k = tracks[i];
                if (k.Defeated || k.Ref == null || k.Ref.disabled) continue;
                into[n] = k.Ref;
                numbers[n++] = k.Number;
            }
            return n;
        }

        public bool TryLock(float now, out Unit emitter, out string name)
        {
            emitter = now - lastLock < HudThreats.LockHold && lockEmitter != null && !lockEmitter.disabled ? lockEmitter : null;
            name = emitter != null ? NameOf(emitter) : null;
            return emitter != null;
        }

        private static float Bearing(Transform own, Vector3 rel)
        {
            Vector3 f = own.forward;
            float heading = Mathf.Atan2(f.x, f.z);
            return Scalar.Wrap360((Mathf.Atan2(rel.x, rel.z) - heading) * Mathf.Rad2Deg);
        }

        internal static float Tti(float range, float closure, float speed)
        {
            float t = ThreatRank.Tti(range, closure);
            return !float.IsNaN(t) ? t : range / Mathf.Max(speed, ThreatRank.MinClosureMps);
        }

        private static ThreatContact MissileContact(Missile m, Aircraft own, Vector3 ownPos, Vector3 ownVelocity, float age)
        {
            Vector3 rel = m.transform.position - ownPos;
            float range = rel.magnitude;

            float closure = range > 1f && m.rb != null ? -Vector3.Dot(m.rb.velocity - ownVelocity, rel / range) : float.NaN;
            string seeker;
            try { seeker = m.GetSeekerType() ?? ""; } catch { seeker = ""; }
            WeaponInfo info = m.GetWeaponInfo();
            var c = new ThreatContact
            {
                Kind = ThreatKind.Missile,
                Name = info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName : "",
                Seeker = seeker,
                Locked = m.seekerMode == Missile.SeekerMode.activeLock,
                RangeM = range,
                ClosureMps = closure,
                TtiS = ThreatRank.Tti(range, closure),
                AgeS = age,
            };
            Locate(own, m.transform.position, ref c);
            return c;
        }

        private static ThreatContact EmitterContact(ThreatKind kind, Unit emitter, Aircraft own, Vector3 ownPos, float age)
        {
            var c = new ThreatContact
            {
                Kind = kind,
                Name = NameOf(emitter),
                Seeker = "",
                RangeM = Vector3.Distance(emitter.transform.position, ownPos),
                ClosureMps = float.NaN,
                TtiS = float.NaN,
                AgeS = age,
            };
            Locate(own, emitter.transform.position, ref c);
            return c;
        }

        private static string NameOf(Unit emitter) =>
            emitter.definition != null && !string.IsNullOrEmpty(emitter.definition.unitName) ? emitter.definition.unitName : emitter.unitName ?? "";

        private static void Locate(Aircraft own, Vector3 world, ref ThreatContact c)
        {
            Vector3 local = own.transform.InverseTransformPoint(world);
            HudThreats.Clock(local.x, local.y, local.z, out c.BearingDeg, out c.ElevationDeg);
        }

        private void Swap(Aircraft aircraft)
        {
            if (subscribed != null) subscribed.onRadarWarning -= OnRadarWarning;
            if (warning != null)
            {
                warning.onMissileWarning -= OnMissileKnown;
                warning.offMissileWarning -= OnMissileGone;
            }
            subscribed = aircraft;
            warning = aircraft != null ? aircraft.GetComponent<MissileWarning>() : null;
            lockEmitter = spikeEmitter = null;
            lastLock = lastSpike = float.NegativeInfinity;
            tracks.Clear();
            counter = 0;
            System.Array.Clear(emitters, 0, emitters.Length);
            emitterCount = 0;
            if (aircraft != null) aircraft.onRadarWarning += OnRadarWarning;
            if (warning == null) return;
            warning.onMissileWarning += OnMissileKnown;
            warning.offMissileWarning += OnMissileGone;

            List<Missile> existing = warning.knownMissiles;
            for (int i = 0; existing != null && i < existing.Count; i++) AddKnown(existing[i], Time.unscaledTime);
        }

        private void AddKnown(Missile missile, float now)
        {
            if (missile == null || tracks.Count >= MaxKnown) return;

            for (int i = 0; i < tracks.Count; i++) if (ReferenceEquals(tracks[i].Ref, missile)) { tracks[i].DefeatedAt = float.NaN; return; }
            string seeker;
            try { seeker = missile.GetSeekerType() ?? ""; } catch { seeker = ""; }
            tracks.Add(new Inbound { Ref = missile, Number = ++counter, Since = now, Seeker = seeker, Class = ThreatMath.ClassOf(seeker) });
        }

        private void OnMissileKnown(MissileWarning.OnMissileWarning e) => AddKnown(e.missile, Time.unscaledTime);

        private void OnMissileGone(MissileWarning.OffMissileWarning e)
        {
            for (int i = 0; i < tracks.Count; i++)
            {
                if (!ReferenceEquals(tracks[i].Ref, e.missile)) continue;
                if (e.missile == null || e.missile.disabled) tracks.RemoveAt(i);
                else if (!tracks[i].Defeated) tracks[i].DefeatedAt = Time.unscaledTime;
                return;
            }
        }

        private void OnRadarWarning(Aircraft.OnRadarWarning e)
        {
            if (e.emitter == null || e.emitter is Missile) return;
            float now = Time.unscaledTime;
            if (e.isTarget)
            {
                if (now - lastLock > HudThreats.LockHold) lockSince = now;
                lastLock = now;
                lockEmitter = e.emitter;
            }
            else
            {
                if (now - lastSpike > HudThreats.SpikeHold) spikeSince = now;
                lastSpike = now;
                spikeEmitter = e.emitter;
            }
            Note(e.emitter, e.isTarget, now);
        }

        private void Note(Unit unit, bool locked, float now)
        {
            int at = -1;
            for (int i = 0; i < emitterCount && at < 0; i++) if (ReferenceEquals(emitters[i].Unit, unit)) at = i;
            if (at < 0)
            {
                if (emitterCount == MaxEmitters)
                {
                    at = 0;
                    for (int i = 1; i < emitterCount; i++) if (System.Math.Max(emitters[i].LockAt, emitters[i].SpikeAt) < System.Math.Max(emitters[at].LockAt, emitters[at].SpikeAt)) at = i;
                }
                else at = emitterCount++;
                emitters[at] = new EmitterRec { Unit = unit, Name = NameOf(unit).ToUpperInvariant(), LockAt = float.NegativeInfinity, SpikeAt = float.NegativeInfinity };
            }
            if (locked) emitters[at].LockAt = now; else emitters[at].SpikeAt = now;
        }

        public void Release() => Swap(null);
    }
}
