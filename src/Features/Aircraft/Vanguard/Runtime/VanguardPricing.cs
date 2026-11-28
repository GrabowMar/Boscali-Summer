using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Domain;

namespace BoscaliSummer.Features.Vanguard.Runtime
{
    internal sealed class VanguardPricing : MonoBehaviour, ISceneService
    {
        private float nextProbe;

        public void ResetForScene()
        {
            nextProbe = 0f;
            Apply();
        }

        private void Update()
        {
            if (Time.unscaledTime < nextProbe) return;
            nextProbe = Time.unscaledTime + 1f;
            if (Drifted()) Apply();
        }

        private int labelledMounts;

        private bool Drifted()
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (encyclopedia == null) return false;
            if (encyclopedia.weaponMounts.Count != labelledMounts) return true;
            foreach (MissileDefinition def in encyclopedia.missiles)
                if (def != null && def.jsonKey == VanguardKeys.MaldX)
                    return def.value != VanguardPrices.Munition(VanguardKeys.MaldX) || def.unitName != VanguardLabels.MaldXName;
            return false;
        }

        private void Apply()
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (encyclopedia == null) return;
            VanguardLabels.Apply(encyclopedia);
            labelledMounts = encyclopedia.weaponMounts.Count;
            foreach (MissileDefinition def in encyclopedia.missiles)
            {
                float price = def != null ? VanguardPrices.Munition(def.jsonKey) : 0f;
                if (price <= 0f) continue;
                def.value = price;
                WeaponInfo info = def.unitPrefab != null && def.unitPrefab.TryGetComponent(out Missile missile) ? missile.GetWeaponInfo() : null;
                if (info != null) info.costPerRound = price;
            }
            foreach (WeaponInfo info in Resources.FindObjectsOfTypeAll<WeaponInfo>())
            {
                float price = VanguardPrices.Gun(info.name);
                if (price > 0f) info.costPerRound = price;
            }
        }
    }
}
