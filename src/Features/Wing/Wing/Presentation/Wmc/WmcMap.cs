using UnityEngine;
using BoscaliSummer.Features.Wing.Domain.Ui.Wmc;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcMap
    {
        private static bool pending, hasZoom, follow, warned;
        private static float atX, atZ, zoom;

        public static void Fit(in MapBox box)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (!box.Any || map == null || map.mapBackground == null) return;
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
            zoom = MapFit.MinZoom;
            atX = atZ = 0f;
            follow = false;
            hasZoom = true;
            pending = true;
        }

        public static void Follow()
        {
            follow = true;
            hasZoom = false;
            pending = true;
        }

        public static bool Following
        {
            get
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                return map == null || map.positionOffset == Vector2.zero;
            }
        }

        internal static void Apply(DynamicMap map)
        {
            if (!pending || map == null) return;
            pending = false;
            try
            {
                if (hasZoom) map.SetZoomLevel(zoom);
                if (follow) map.positionOffset = Vector2.zero;
                else
                {
                    Vector2 st = map.stationaryOffset;
                    var (ox, oy) = MapFit.Offset(atX, atZ, map.mapDisplayFactor, st.x, st.y);
                    map.positionOffset = new Vector2(ox, oy);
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
