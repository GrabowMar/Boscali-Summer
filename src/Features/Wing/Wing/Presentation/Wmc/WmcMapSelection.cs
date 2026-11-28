using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Domain.Ai;
using BoscaliSummer.Features.Wing.Domain.Chatter;
using BoscaliSummer.Features.Wing.Domain.Combat;
using BoscaliSummer.Features.Wing.Domain.Diagnostics;
using BoscaliSummer.Features.Wing.Domain.Economy;
using BoscaliSummer.Features.Wing.Domain.Flight;
using BoscaliSummer.Features.Wing.Domain.Formation;
using BoscaliSummer.Features.Wing.Domain.Ground;
using BoscaliSummer.Features.Wing.Domain.Orders;
using BoscaliSummer.Features.Wing.Domain.Personnel;
using BoscaliSummer.Features.Wing.Domain.Plans;
using BoscaliSummer.Features.Wing.Domain.Tasks;
using BoscaliSummer.Features.Wing.Domain.Ui;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;
using BoscaliSummer.Features.Wing.Runtime.Chatter;
using BoscaliSummer.Features.Wing.Runtime.Personnel;


#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcMapSelection
    {
        public static bool Take(UnitMapIcon icon, MapIcon.ClickSource source)
        {
            WmcPanel panel = WmcPanel.Instance;
            WingService w = WingService.Instance;
            if (panel == null || !panel.Visible || w == null || icon == null || !(icon.unit is Aircraft a)) return false;
            bool member = false;
            foreach (WingMember m in w.Members) member |= ReferenceEquals(m.Aircraft, a);
            if (!member) return false;

            if (!WmcMapPointer.TryGet(SceneSingleton<DynamicMap>.i, out _, out _, out bool overIcon)) return true;

            bool mouse = Input.GetMouseButton(0) || Input.GetMouseButtonDown(0) || Input.GetMouseButtonUp(0);
            if (MapSelectionPolicy.DeferToMouseClick(source == MapIcon.ClickSource.Controller, mouse, overIcon)) return true;
            WmcContext c = panel.Context;
            uint id = a.persistentID.Id;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) c.Selection.Toggle(id);
            else c.Selection.SelectOnly(id);
            c.Rescope();
            panel.Refresh();
            return true;
        }

        [HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon))]
        internal static class ClickIconPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(UnitMapIcon __instance, MapIcon.ClickSource clickSource) => !Take(__instance, clickSource);
        }
    }
}
