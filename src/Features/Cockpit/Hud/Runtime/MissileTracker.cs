using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class MissileTracker
    {
        private const int MaxLive = 32;

        private static readonly AccessTools.FieldRef<Missile, Unit> TargetRef = FieldRefs.OrNull<Missile, Unit>("target");

        private readonly List<Missile> live = new List<Missile>(8);
        private Aircraft subscribed;

        public event Action<Missile> Launched;

        public IReadOnlyList<Missile> Missiles => live;

        public bool IsLive(int instanceId)
        {
            for (int i = 0; i < live.Count; i++)
                if (live[i] != null && !live[i].disabled && live[i].GetInstanceID() == instanceId) return true;
            return false;
        }

        public int Read(Aircraft own, List<MissileTrack> into)
        {
            into.Clear();
            if (own != subscribed) Swap(own);
            for (int i = live.Count - 1; i >= 0; i--)
                if (live[i] == null || live[i].disabled) live.RemoveAt(i);
            if (own == null || own.disabled) return 0;
            Vector3 ownPos = own.transform.position;

            ulong taken = 0;
            int shown = 0;
            while (shown < MissileTracks.MaxShown && shown < live.Count)
            {
                int best = -1;
                float bestSqr = float.MaxValue;
                for (int i = 0; i < live.Count; i++)
                {
                    if ((taken & (1UL << i)) != 0) continue;
                    float d = (live[i].transform.position - ownPos).sqrMagnitude;
                    if (d < bestSqr) { bestSqr = d; best = i; }
                }
                if (best < 0) break;
                taken |= 1UL << best;
                into.Add(TrackOf(live[best], ownPos));
                shown++;
            }
            return shown;
        }

        public void Release() => Swap(null);

        private void Swap(Aircraft own)
        {
            if (subscribed != null)
            {
                subscribed.onRegisterMissile -= OnRegister;
                subscribed.onDeregisterMissile -= OnDeregister;
            }
            live.Clear();
            subscribed = own;
            if (own == null) return;
            own.onRegisterMissile += OnRegister;
            own.onDeregisterMissile += OnDeregister;

            List<Unit> all = UnitRegistry.allUnits;
            for (int i = 0; all != null && i < all.Count; i++)
                if (all[i] is Missile m && m.owner == own && !m.disabled && live.Count < MaxLive) live.Add(m);
        }

        private void OnRegister(Missile missile)
        {
            if (missile == null) return;
            if (live.Count < MaxLive && !live.Contains(missile)) live.Add(missile);

            try { Launched?.Invoke(missile); }
            catch (Exception e) { BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.MissileLaunched", e); }
        }

        private void OnDeregister(Missile missile) => live.Remove(missile);

        private static MissileTrack TrackOf(Missile m, Vector3 ownPos)
        {
            Vector3 mPos = m.transform.position;
            Unit target = NativeRefs.Get(TargetRef, m);
            bool hasTarget = target != null && !target.disabled;
            WeaponInfo info = null;
            try { info = m.GetWeaponInfo(); } catch { info = null; }
            string name = info != null && !string.IsNullOrEmpty(info.shortName) ? info.shortName
                : info != null && !string.IsNullOrEmpty(info.weaponName) ? info.weaponName : "MSL";
            string targetName = hasTarget && target.definition != null && !string.IsNullOrEmpty(target.definition.unitName)
                ? target.definition.unitName : hasTarget ? "TGT" : string.Empty;
            return new MissileTrack
            {
                Id = m.GetInstanceID(),
                Name = name,
                OwnM = Vector3.Distance(ownPos, mPos),
                TargetM = hasTarget ? Vector3.Distance(mPos, target.transform.position) : float.NaN,
                HasTarget = hasTarget,
                TargetName = targetName,
                AgeS = m.timeSinceSpawn,
            };
        }
    }
}
