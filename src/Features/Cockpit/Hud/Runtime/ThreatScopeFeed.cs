using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Services;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class ThreatScopeFeed
    {
        private const float SamEvery = 1f;

        private readonly ThreatWatch watch;
        private readonly ThreatMissile[] missiles = new ThreatMissile[8];
        private readonly ThreatEmitter[] emitters = new ThreatEmitter[8];
        private readonly AirDefenceRing[] rings = new AirDefenceRing[ThreatPictureLimits.MaximumRings];
        private ThreatScope cache;
        private bool live;
        private int stamp = -1;
        private Aircraft aircraft;
        private CmStation[] cm;
        private int cmCount, samRings;
        private bool hasSam;
        private float nextSam;

        public ThreatScopeFeed(ThreatWatch watch) { this.watch = watch; }

        public void Update(Aircraft hud, BoardFrame frame)
        {
            aircraft = hud;
            cm = frame.Cm;
            cmCount = frame.CmCount;
            stamp = -1;
        }

        public bool Read(out ThreatScope data)
        {
            if (stamp != Time.frameCount)
            {
                stamp = Time.frameCount;
                live = Build();
            }
            data = cache;
            return live;
        }

        private bool Build()
        {
            cache = default;
            if (aircraft == null || aircraft.disabled) return false;
            float now = Time.unscaledTime;
            watch.Fill(aircraft, now, missiles, out int mc, emitters, out int ec);
            if (mc == 0 && ec == 0) return false;
            Sam(now);
            cache = new ThreatScope { MissileCount = mc, Missiles = missiles, EmitterCount = ec, Emitters = emitters, Cm = cm, CmCount = cmCount, HasSam = hasSam, SamRings = samRings };
            return true;
        }

        private void Sam(float now)
        {
            if (now < nextSam) return;
            nextSam = now + SamEvery;
            hasSam = false;
            samRings = 0;
            ModuleServices.TryGet(out IThreatPicture picture);
            FactionHQ hq = aircraft.NetworkHQ;
            if (picture == null || hq == null) return;
            int observer = hq.GetInstanceID();
            if (!picture.IsReady(observer)) return;
            GlobalPosition at = aircraft.transform.position.ToGlobalPosition();
            int n = picture.CopyAirDefence(observer, rings);
            hasSam = true;
            for (int i = 0; i < n; i++)
                if (ObjectiveMath.Radar(rings[i]) && ObjectiveMath.Expose(rings[i], at.x, at.z, aircraft.radarAlt).Inside) samRings++;
        }

        public void Clear()
        {
            live = false;
            aircraft = null;
            stamp = -1;
        }
    }
}
