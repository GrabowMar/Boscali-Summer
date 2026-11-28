using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class NativeCorner
    {
        private static readonly AccessTools.FieldRef<CombatHUD, WeaponStatus> WeaponStatusRef = FieldRefs.OrNull<CombatHUD, WeaponStatus>("weaponStatus");
        private static readonly AccessTools.FieldRef<CombatHUD, GameObject> CountermeasureRef = FieldRefs.OrNull<CombatHUD, GameObject>("countermeasureBackground");
        private static readonly AccessTools.FieldRef<WeaponStatus, GameObject> WeaponPanelRef = FieldRefs.OrNull<WeaponStatus, GameObject>("weaponPanel");

        private CanvasGroup plate, weapon, countermeasures, capacitor;
        private Transform panel;
        private int boxes;

        public void Find(CombatHUD hud, Transform topRightPanel, Transform board)
        {
            Dispose();
            panel = topRightPanel;
            WeaponStatus status = NativeRefs.Get(WeaponStatusRef, hud);
            weapon = Own(NativeRefs.Get(WeaponPanelRef, status), true);
            countermeasures = Own(NativeRefs.Get(CountermeasureRef, hud), true);
            ChargeIndicator charge = topRightPanel != null ? topRightPanel.GetComponentInChildren<ChargeIndicator>(true) : null;
            capacitor = Own(charge != null ? charge.gameObject : null, true);
            boxes = (weapon != null ? 1 : 0) + (countermeasures != null ? 1 : 0) + (capacitor != null ? 1 : 0);
            plate = Own(topRightPanel != null ? topRightPanel.gameObject : null, false);
            this.board = board;
        }

        private Transform board;

        private static CanvasGroup Own(GameObject target, bool ignoreParent)
        {
            if (target == null) return null;
            CanvasGroup group = target.AddComponent<CanvasGroup>();
            if (group == null) return null;
            group.alpha = 1f;
            group.ignoreParentGroups = ignoreParent;
            return group;
        }

        public void Apply(bool hideWeapon, bool hideCountermeasures, bool hideCapacitor)
        {
            Set(weapon, hideWeapon);
            Set(countermeasures, hideCountermeasures);
            Set(capacitor, hideCapacitor);

            bool alone = panel != null && board != null && panel.childCount == boxes + 1;
            Set(plate, alone && (hideWeapon || hideCountermeasures || hideCapacitor));
        }

        private static void Set(CanvasGroup group, bool hide)
        {
            if (group == null) return;
            float alpha = hide ? 0f : 1f;
            if (group.alpha != alpha) group.alpha = alpha;
        }

        public bool Uncovered(bool weaponDrawn, bool capacitorDrawn) => (!weaponDrawn && Up(weapon)) || (!capacitorDrawn && Up(capacitor));

        private static bool Up(CanvasGroup group) => group != null && group.gameObject.activeInHierarchy;

        public void Release() => Apply(false, false, false);

        public void Dispose()
        {
            Release();
            Drop(ref weapon);
            Drop(ref countermeasures);
            Drop(ref capacitor);
            Drop(ref plate);
            panel = null;
            board = null;
            boxes = 0;
        }

        private static void Drop(ref CanvasGroup group)
        {
            if (group != null) Object.Destroy(group);
            group = null;
        }
    }
}
