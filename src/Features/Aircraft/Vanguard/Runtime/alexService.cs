using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;
using BoscaliSummer.Features.Vanguard.Networking;
using BoscaliSummer.Features.Vanguard.Presentation;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class AlexCountermeasure : Countermeasure, ICountermeasureCapacity
    {
        private readonly List<MountedMissile> cells = new List<MountedMissile>();
        private Hardpoint mount;
        private bool rearmPending;
        private AlexPodRig door;

        public int MaxAmmo { get; private set; }

        internal void AddCell(MountedMissile cell, Aircraft carrier, Hardpoint hardpoint)
        {
            if (!cells.Contains(cell)) cells.Add(cell);
            if (aircraft != null) return;
            mount = hardpoint;
            if (mount.part != null) mount.part.onPartDetached += OnDetached;
            displayName = AlexScreenProfile.DisplayName;
            displayImage = cell.info != null ? cell.info.weaponIcon : null;
            ammo = MaxAmmo = GetComponentsInChildren<MountedMissile>(true).Length;
            door = AlexPodRig.Attach(transform);
            AlexService.Add(carrier, this);
            AttachToUnit(carrier);
        }

        public override List<string> GetThreatTypes() =>
            threatTypes ??= new List<string> { "IR", "ARH", "SARH" };

        public override void Fire() => AlexService.Fire(aircraft);

        public override void UpdateHUD()
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && aircraft != null && hud.aircraft == aircraft &&
                AircraftReadout.ActiveCountermeasure(aircraft) is AlexCountermeasure)
                hud.DisplayCountermeasures(displayName, displayImage, AlexService.TotalAmmo(aircraft));
        }

        internal int ReadyCell()
        {
            for (int i = 0; i < cells.Count; i++)
                if (cells[i] != null && cells[i].ammo > 0 && cells[i].IsAttached()) return i;
            return -1;
        }

        internal bool Eject(int slot)
        {
            if (slot < 0 || slot >= cells.Count) return false;
            MountedMissile cell = cells[slot];
            if (cell == null || cell.ammo <= 0 || !cell.IsAttached()) return false;
            cell.railVector = cell.railDirection switch
            {
                MountedMissile.RailDirection.Forward => Vector3.forward,
                MountedMissile.RailDirection.Backward => Vector3.back,
                MountedMissile.RailDirection.Up => Vector3.up,
                MountedMissile.RailDirection.Left => Vector3.left,
                MountedMissile.RailDirection.Right => Vector3.right,
                _ => Vector3.down,
            };
            cell.RemoveFromHardpoint();
            cell.fired = true;
            cell.ammo = 0;
            Count();
            if (mount.bayDoors != null) mount.SpringOpenBayDoors();
            if (door != null) door.Open();
            Release(cell).Forget();
            return true;
        }

        private async UniTask Release(MountedMissile cell)
        {
            await cell.RailLaunch(aircraft, null);
            if (this != null && aircraft != null && rearmPending) Rearm(aircraft, null);
        }

        public override void Rearm(Aircraft carrier, Unit rearmer)
        {
            rearmPending = false;
            foreach (MountedMissile cell in cells)
            {
                if (cell == null || cell.ammo > 0 || !cell.IsAttached()) continue;
                if (cell.gameObject.activeSelf) rearmPending = true;
                else cell.Rearm(1, null);
            }
            Count();
            Refresh();
        }

        private void Count()
        {
            ammo = 0;
            foreach (MountedMissile cell in cells)
                if (cell != null) ammo += cell.ammo;
        }

        internal void Refresh()
        {
            if (aircraft != null && GameManager.IsLocalAircraft(aircraft) &&
                AircraftReadout.ActiveCountermeasure(aircraft) is AlexCountermeasure)
                aircraft.countermeasureManager.UpdateHUD();
        }

        private void OnDetached(UnitPart _) => Destroy(this);

        public override void OnDestroy()
        {
            if (mount != null && mount.part != null) mount.part.onPartDetached -= OnDetached;
            if (aircraft != null) AlexService.Remove(aircraft, this);
            base.OnDestroy();
        }
    }

    internal sealed class AlexService : MonoBehaviour, ISceneService
    {
        private sealed class Rack
        {
            public readonly List<AlexCountermeasure> Pods = new List<AlexCountermeasure>();
            public float ReadyAt;
            public float LastTrigger = float.NegativeInfinity;
        }

        private static readonly Dictionary<Aircraft, Rack> Racks = new Dictionary<Aircraft, Rack>();

        public void ResetForScene() => Racks.Clear();

        internal static void Add(Aircraft aircraft, AlexCountermeasure pod)
        {
            if (!Racks.TryGetValue(aircraft, out Rack rack)) Racks[aircraft] = rack = new Rack();
            rack.Pods.Add(pod);
        }

        internal static void Remove(Aircraft aircraft, AlexCountermeasure pod)
        {
            if (!Racks.TryGetValue(aircraft, out Rack rack)) return;
            rack.Pods.Remove(pod);
            if (rack.Pods.Count == 0) Racks.Remove(aircraft);
        }

        internal static int TotalAmmo(Aircraft aircraft)
        {
            if (aircraft == null || !Racks.TryGetValue(aircraft, out Rack rack)) return 0;
            int count = 0;
            foreach (AlexCountermeasure pod in rack.Pods)
                if (pod != null) count += pod.ammo;
            return count;
        }

        internal static void Fire(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.disabled || !aircraft.IsServer || !Racks.TryGetValue(aircraft, out Rack rack)) return;
            float now = Time.timeSinceLevelLoad;
            bool fresh = now - rack.LastTrigger > AlexScreenProfile.TriggerGap;
            rack.LastTrigger = now;
            if (!fresh || now < rack.ReadyAt) return;
            for (int i = 0; i < rack.Pods.Count; i++)
            {
                AlexCountermeasure pod = rack.Pods[i];
                if (pod == null) continue;
                int slot = pod.ReadyCell();
                if (slot < 0 || !pod.Eject(slot)) continue;
                rack.ReadyAt = now + AlexScreenProfile.Lifetime;
                pod.Refresh();
                AlexNet.Publish(aircraft, (byte)i, (byte)slot);
                return;
            }
        }

        internal static void Mirror(Aircraft aircraft, int podIndex, int slot)
        {
            if (aircraft == null || aircraft.IsServer || !Racks.TryGetValue(aircraft, out Rack rack) || podIndex >= rack.Pods.Count) return;
            AlexCountermeasure pod = rack.Pods[podIndex];
            if (pod != null && pod.Eject(slot)) pod.Refresh();
        }
    }
}
