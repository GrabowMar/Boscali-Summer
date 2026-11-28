using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class AlexService : MonoBehaviour, ISceneService
    {
        private const float ScanInterval = 1f;
        private const float DeployCooldown = 15f;
        private const float MinAgl = 300f;

        private readonly Dictionary<uint, float> readyAt = new Dictionary<uint, float>();
        private readonly List<uint> expired = new List<uint>();
        private readonly List<Missile> inbound = new List<Missile>();
        private float next;

        public void ResetForScene()
        {
            readyAt.Clear();
            AlexFire.Clear();
            AlexBoard.Clear();
            AlexDeflect.Clear();
            AlexSuppress.Clear();
        }

        public static bool Cut(Aircraft host, KiteCut reason)
        {
            if (host == null || !AlexBoard.TowedBy(host.persistentID.Id, out AlexView view)) return false;
            if (!UnitRegistry.TryGetUnit(new PersistentID { Id = view.Decoy }, out Unit unit) || !(unit is Missile decoy) ||
                !VanguardRegistry.TryGet(decoy, out VanguardFlight flight)) return false;
            return flight.CutKite(reason);
        }

        public static WeaponStation PodStation(Aircraft a, bool loaded)
        {
            if (a == null || a.weaponStations == null) return null;
            for (int i = 0; i < a.weaponStations.Count; i++)
            {
                WeaponStation s = a.weaponStations[i];
                if (AlexFire.IsPod(s) && (!loaded || s.Ammo > 0)) return s;
            }
            return null;
        }

        private void Update()
        {
            float now = Time.timeSinceLevelLoad;
            if (now < next || !GameAccess.IsServer()) return;
            next = now + ScanInterval;
            PruneCooldowns(now);
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
                if (units[i] is Aircraft a && !a.disabled && a.LocalSim && a.Player == null) TryDeploy(a, now);
        }

        private void PruneCooldowns(float now)
        {
            expired.Clear();
            foreach (KeyValuePair<uint, float> pair in readyAt)
                if (now >= pair.Value) expired.Add(pair.Key);
            for (int i = 0; i < expired.Count; i++) readyAt.Remove(expired[i]);
        }

        private void TryDeploy(Aircraft a, float now)
        {
            WeaponStation station = PodStation(a, true);
            if (station == null || AlexBoard.TowedBy(a.persistentID.Id, out _)) return;
            if (readyAt.TryGetValue(a.persistentID.Id, out float at) && now < at) return;
            if (a.radarAlt < MinAgl || !station.Ready()) return;
            float nearest = TowedTrail.NoThreat;
            ThreatScan.Inbound(a, inbound);
            for (int i = 0; i < inbound.Count; i++)
                if (SeductionRule.IsRadarSeeker(inbound[i].GetSeekerType()))
                    nearest = Mathf.Min(nearest, FastMath.Distance(inbound[i].GlobalPosition(), a.GlobalPosition()));
            if (!AlexKite.AiDeploys(nearest)) return;
            readyAt[a.persistentID.Id] = now + DeployCooldown;
            station.LaunchMount(a, null, a.GlobalPosition() + a.transform.forward * 50000f);
            VanguardStats.Bump("alex.ai_deployed");
        }
    }

    internal static class AlexFire
    {
        private static readonly Dictionary<WeaponInfo, bool> PodInfos = new Dictionary<WeaponInfo, bool>();
        private static readonly Dictionary<uint, float> LastCall = new Dictionary<uint, float>();

        public static void Clear() => LastCall.Clear();

        public static bool IsPod(WeaponStation station)
        {
            WeaponInfo info = station?.WeaponInfo;
            if (info == null) return false;
            if (!PodInfos.TryGetValue(info, out bool pod)) PodInfos[info] = pod = info.name.Contains(AlexKite.InfoName);
            return pod;
        }

        public static bool Press(Aircraft aircraft, WeaponStation station)
        {
            if (aircraft == null || !aircraft.LocalSim || !IsPod(station)) return false;
            uint id = aircraft.persistentID.Id;
            float now = Time.unscaledTime;
            bool fresh = !LastCall.TryGetValue(id, out float last) || AlexKite.FreshPress(now - last, Time.unscaledDeltaTime);
            LastCall[id] = now;
            switch (AlexKite.Press(fresh, AlexBoard.TowedBy(id, out _)))
            {
                case PodPress.Cut:
                    Ask(aircraft, KiteCut.Pilot);
                    break;
                case PodPress.Launch:

                    if (!station.SafetyIsOn(aircraft) && station.Ready() && !station.SalvoInProgress)
                        station.LaunchMount(aircraft, null, aircraft.GlobalPosition() + aircraft.transform.forward * 50000f);
                    break;
            }
            return true;
        }

        public static bool Intercept(WeaponStation station, Unit owner) =>
            owner is Aircraft aircraft && aircraft.Player == null && IsPod(station) &&
            AlexBoard.TowedBy(aircraft.persistentID.Id, out _) && Ask(aircraft, KiteCut.Auto);

        private static bool Ask(Aircraft aircraft, KiteCut reason)
        {
            if (GameAccess.IsServer()) return AlexService.Cut(aircraft, reason);
            if (!aircraft.LocalSim) return false;
            Networking.AlexNet.RequestCut();
            return true;
        }
    }
}
