using UnityEngine;

namespace BoscaliSummer.Features.Vanguard.Domain
{
    internal sealed class LanceRail
    {
        public float Heat, HeatAt, ReadyAt;

        public int LastAmmo = -1;

        public bool TryRelease(float requested01, float now, float airspeed, int ammo, out float power)
        {
            power = 0f;
            if (LastAmmo >= 0 && ammo > LastAmmo)
            {
                Heat = 0f;
                ReadyAt = 0f;
            }
            LastAmmo = ammo;
            if (now < ReadyAt - LanceCapacitor.ServerSlack) return false;
            float bound = LanceCapacitor.Power01(LanceCapacitor.ServerChargeBound(now - ReadyAt));
            Heat = LanceHeat.Step(Heat, airspeed, now - HeatAt);
            HeatAt = now;
            bool fault = LanceHeat.IsFault(Heat);
            power = Mathf.Min(requested01, bound) * (fault ? LanceHeat.FaultPower : LanceHeat.Derate(Heat));
            Heat += LanceHeat.ShotHeat(power);
            float recharge = LanceCapacitor.RechargeSeconds(power);
            ReadyAt = now + (fault ? Mathf.Max(recharge, LanceHeat.FaultLockout) : recharge);
            return true;
        }
    }
}
