using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Presentation;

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
        }

        public void Unregister()
        {
            ScopeGauges.Unregister("lance", ReadLance);
            ScopeGauges.Unregister("remora", ReadRemora);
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
            if (lance == null) return false;
            LanceService.TryState(me, out float value, out bool charging, out bool recharging);
            bool empty = lance.Ammo <= 0;
            gauge = new GaugeSpec
            {
                Id = "lance", Label = "LANCE", Kind = GaugeKind.Arc, Value = empty ? 0f : Mathf.Clamp01(value), Text = empty ? "EMPTY" : charging && value >= 1f ? "FIRE" : Percent(value),
                Sub = Rounds(lance.Ammo, lanceRounds, " RDS"), Tone = empty ? ScopeTone.Amber : recharging ? ScopeTone.Dim : ScopeTone.Ink, Ready = !empty && charging && value >= 1f, Rank = 60,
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
    }
}
