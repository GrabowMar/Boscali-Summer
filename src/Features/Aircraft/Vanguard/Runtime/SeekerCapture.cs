using HarmonyLib;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal static class SeekerCapture
    {
        public static void Retarget(Missile threat, Unit decoy)
        {
            threat.SetTarget(decoy);
            MissileSeeker seeker = threat.GetComponent<MissileSeeker>();
            if (seeker != null) seeker.targetUnit = decoy;
            if (decoy.rb != null) threat.SetProxyFuse(decoy.transform, decoy.rb);
        }

        public static void Drop(Missile threat)
        {
            threat.SetTarget(null);
            MissileSeeker seeker = threat.GetComponent<MissileSeeker>();
            if (seeker != null) seeker.targetUnit = null;
        }

        public static bool Blind(Missile threat, Unit decoy)
        {
            MissileSeeker seeker = threat.GetComponent<MissileSeeker>();
            if (seeker is ARHSeeker)
            {
                threat.SetTarget(null);
                seeker.targetUnit = null;
                return true;
            }
            if (decoy == null || decoy.disabled) return false;
            Retarget(threat, decoy);
            return true;
        }
    }
}
