using BoscaliSummer.Features.Wing.Domain.Ai;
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
