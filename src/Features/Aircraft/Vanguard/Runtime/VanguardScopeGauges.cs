using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class VanguardScopeGauges
    {
        private readonly IDroneCommand drones;
        private readonly string[] percents = new string[101], lanceRounds = new string[100];
        private Aircraft stationsFor;
        private WeaponStation lance;
        private int droneKey = -1;
        private string droneSub;

        public VanguardScopeGauges(IDroneCommand drones) { this.drones = drones; }

        public void Register()
        {
            ScopeGauges.Register("lance", ReadLance);
            ScopeGauges.Register("remora", ReadRemora);
            ScopeGauges.Register("vanguard-power", ReadPower);
        }

        public void Unregister()
        {
            ScopeGauges.Unregister("lance", ReadLance);
            ScopeGauges.Unregister("remora", ReadRemora);
            ScopeGauges.Unregister("vanguard-power", ReadPower);
        }

        private static bool Local(out Aircraft me) => GameManager.GetLocalAircraft(out me) && me != null && !me.disabled;

        private void Stations(Aircraft me)
        {
            if (stationsFor == me) return;
            stationsFor = me;
            lance = null;
            for (int i = 0; me.weaponStations != null && i < me.weaponStations.Count; i++)
            {
                WeaponStation s = me.weaponStations[i];
                if (s?.WeaponInfo == null) continue;
                if (lance == null && s.WeaponInfo.name.Contains(VanguardKeys.LanceInfo)) lance = s;
            }
        }

        private string Percent(float v)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(v * 100f), 0, 100);
            return percents[n] ?? (percents[n] = n + "%");
        }

        private static string Rounds(int n, string[] cache, string tail)
        {
            n = Mathf.Clamp(n, 0, cache.Length - 1);
            return cache[n] ?? (cache[n] = n + tail);
        }

        public bool ReadLance(out GaugeSpec gauge)
        {
            gauge = default;
            if (!Local(out Aircraft me)) return false;
            Stations(me);
            WeaponStation selected = me.weaponManager != null ? me.weaponManager.currentWeaponStation : null;
            WeaponStation station = selected?.WeaponInfo != null && selected.WeaponInfo.name.Contains(VanguardKeys.LanceInfo) ? selected : lance;
            if (station == null) return false;
            LanceService.TryState(me, out float value, out bool charging, out bool recharging);
            bool empty = station.Ammo <= 0;
            gauge = new GaugeSpec
            {
                Id = "lance", Label = "LANCE", Kind = GaugeKind.Arc, Value = empty ? 0f : Mathf.Clamp01(value), Text = empty ? "EMPTY" : charging && value >= 1f ? "FIRE" : Percent(value),
                Sub = Rounds(station.Ammo, lanceRounds, " RDS"), Tone = empty ? ScopeTone.Amber : recharging ? ScopeTone.Dim : ScopeTone.Ink, Ready = !empty && charging && value >= 1f, Rank = 60,
            };
            return true;
        }

        public bool ReadRemora(out GaugeSpec gauge)
        {
            gauge = default;
            int ready = drones != null ? drones.Ready : 0;
            if (ready <= 0) return false;
            if (ready != droneKey) { droneKey = ready; droneSub = ready + " UP"; }
            gauge = new GaugeSpec { Id = "remora", Label = "REMORA", Kind = GaugeKind.Mode, Text = drones.Striking ? "STRIKE" : "SCREEN", Sub = droneSub, Value = 0f, Tone = ScopeTone.Ink, Rank = 48 };
            return true;
        }

        private bool ReadPower(out GaugeSpec gauge)
        {
            gauge = default;
            if (!Local(out Aircraft me)) return false;
            PowerSupply supply = me.GetPowerSupply();
            if (supply == null) return false;
            WeaponStation selected = me.weaponManager != null ? me.weaponManager.currentWeaponStation : null;
            bool sunspear = selected?.WeaponInfo != null && selected.WeaponInfo.name == SunspearProfile.Info;
            int pods = StormcellPod.Fitted(supply);
            if (!sunspear && pods == 0) return false;
            float charge = Mathf.Clamp01(supply.GetCharge());
            gauge = new GaugeSpec
            {
                Id = "vanguard-power", Label = sunspear ? "SUNSPEAR" : "STORMCELL", Kind = GaugeKind.Arc,
                Value = charge, Text = Percent(charge), Sub = pods == 0 ? "AIRFRAME PWR" : "BOOSTED RESERVE",
                Tone = charge < 0.25f ? ScopeTone.Amber : ScopeTone.Ink, Rank = sunspear ? 65 : 45
            };
            return true;
        }
    }
}
