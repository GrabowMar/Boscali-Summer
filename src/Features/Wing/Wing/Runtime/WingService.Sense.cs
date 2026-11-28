using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public static float SampleSeconds = 1f;

        private float sampleClock;

        private void SampleMembers(float dt)
        {
            if ((sampleClock += dt) < SampleSeconds) return;
            sampleClock = 0f;
            foreach (WingMember m in Members)
            {
                if (m.Released || !m.Alive) continue;
                Aircraft a = m.Aircraft;
                float sum = 0f;
                int n = 0;
                bool off = false;
                var parts = a.partLookup;
                if (parts != null)
                    for (int i = 0; i < parts.Count; i++)
                    {
                        UnitPart p = parts[i];
                        if (p == null) continue;
                        n++;

                        if (p.IsDetached()) off = true;
                        else sum += UnityEngine.Mathf.Clamp01(p.hitPoints / 100f);
                    }
                if (m.Damage.Update(sum, n, off))
                    Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Damaged, Element = (byte)ElementOf(m) });
                bool inFormation = !m.Engaged && m.Recovery == null && !m.OnGround && m.Settle == null;
                m.Ammo = AmmoFraction(m);
                if (m.Winchester.Update(m.Ammo <= 0f, inFormation))
                    Events.Push(new WingEvent { Time = missionTime, Member = m.Seat, Kind = WingEventKind.Winchester, Element = (byte)ElementOf(m) });
            }
        }
    }
}
