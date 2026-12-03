using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Formation;
namespace BoscaliSummer.Features.Wing.Runtime
{
    internal sealed partial class WingService
    {
        public static float SampleSeconds = 1f;

        private void SampleMembers()
        {
            foreach (WingMember m in Members)
            {
                if (m.SampledAt != frameTime || missionTime < m.NextConditionSample) continue;
                // Sample immediately on admission, then spread part scans across the squad.
                float phase = m.NextConditionSample == 0f ? (m.Id % FormationCatalog.MaxSlots) / (float)FormationCatalog.MaxSlots : 0f;
                m.NextConditionSample = missionTime + SampleSeconds * (1f - phase);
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
