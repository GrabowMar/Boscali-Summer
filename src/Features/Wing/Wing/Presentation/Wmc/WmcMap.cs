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

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcMap
    {
        private static AccessTools.FieldRef<DynamicMap, Vector2> positionOffset, stationaryOffset;
        private static bool resolved, usable, pending, hasZoom, follow, warned;
        private static float atX, atZ, zoom;

        public static bool Usable
        {
            get
            {
                Resolve();
                return usable;
            }
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                positionOffset = AccessTools.FieldRefAccess<DynamicMap, Vector2>("positionOffset");
                stationaryOffset = AccessTools.FieldRefAccess<DynamicMap, Vector2>("stationaryOffset");
                usable = true;
            }
            catch (System.Exception e)
            {
                usable = false;
                WingLog.Logger.LogWarning("[WMC] map view fields not found (" + e.Message + "): FIT is off.");
            }
        }

        public static void Fit(in MapBox box)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (!Usable || !box.Any || map == null || map.mapBackground == null) return;
            Rect r = map.mapBackground.rectTransform.rect;

            float visible = Mathf.Min(r.width, r.height) * 0.75f;
            zoom = MapFit.Zoom(box.Span, visible, map.mapDisplayFactor);
            atX = box.CenterX;
            atZ = box.CenterZ;
            follow = false;
            hasZoom = true;
            pending = true;
        }

        public static void All()
        {
            if (!Usable) return;
            zoom = MapFit.MinZoom;
            atX = atZ = 0f;
            follow = false;
            hasZoom = true;
            pending = true;
        }

        public static void Follow()
        {
            if (!Usable) return;
            follow = true;
            hasZoom = false;
            pending = true;
        }

        public static bool Following
        {
            get
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                return !Usable || map == null || positionOffset(map) == Vector2.zero;
            }
        }

        internal static void Apply(DynamicMap map)
        {
            if (!pending || map == null) return;
            pending = false;
            try
            {
                if (hasZoom) map.SetZoomLevel(zoom);
                if (follow) positionOffset(map) = Vector2.zero;
                else
                {
                    Vector2 st = stationaryOffset(map);
                    var (ox, oy) = MapFit.Offset(atX, atZ, map.mapDisplayFactor, st.x, st.y);
                    positionOffset(map) = new Vector2(ox, oy);
                }
                WmcPanel.Instance?.Overlay.Dirty();
            }
            catch (System.Exception e)
            {
                if (warned) return;
                warned = true;
                WingLog.Logger.LogWarning("[WMC] could not move the map: " + e.Message);
            }
        }
    }
}
