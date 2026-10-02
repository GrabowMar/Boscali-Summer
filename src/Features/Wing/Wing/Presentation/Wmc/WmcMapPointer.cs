using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Features.Wing.Domain.Ui;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc
{
    internal static class WmcMapPointer
    {
        private static readonly List<RaycastResult> hits = new List<RaycastResult>();

        public static bool TryGet(DynamicMap map, out GlobalPosition point, out Unit unit, out bool overIcon)
        {
            unit = null;
            point = default;
            overIcon = false;
            if (map == null || !map.TryGetCursorCoordinates(out point)) return false;
            EventSystem events = EventSystem.current;

            if (events == null) return true;
            var pointer = new PointerEventData(events) { position = Input.mousePosition };
            hits.Clear();
            events.RaycastAll(pointer, hits);
            GraphicRaycaster mapRaycaster = map.GetComponent<GraphicRaycaster>();
            foreach (RaycastResult hit in hits)
            {
                if (hit.gameObject == null || !(hit.module is GraphicRaycaster raycaster)) continue;

                if (mapRaycaster != null && MapSelectionPolicy.IsBehindMap(raycaster.sortOrderPriority, raycaster.renderOrderPriority,
                        mapRaycaster.sortOrderPriority, mapRaycaster.renderOrderPriority)) continue;
                MapIcon icon = hit.gameObject.GetComponentInParent<MapIcon>();
                if (icon == null)
                {
                    UnitMapMarker marker = hit.gameObject.GetComponentInParent<UnitMapMarker>();
                    if (marker != null) icon = marker.Icon;
                }
                if (icon != null)
                {
                    overIcon = true;
                    UnitMapIcon unitIcon = icon as UnitMapIcon;
                    unit = unitIcon != null ? unitIcon.unit : null;
                    hits.Clear();
                    return true;
                }
                Transform target = hit.gameObject.transform;
                bool overMap = (map.mapBackground != null && target.IsChildOf(map.mapBackground.transform)) ||
                               (map.mapImage != null && target.IsChildOf(map.mapImage.transform));
                hits.Clear();
                if (overMap) unit = NearestSelected(map, out overIcon);
                return overMap;
            }
            hits.Clear();

            unit = NearestSelected(map, out overIcon);
            return true;
        }

        private const float SelectedPickPixels = 24f;

        private static Unit NearestSelected(DynamicMap map, out bool overIcon)
        {
            overIcon = false;
            Unit best = null;
            float bestSq = SelectedPickPixels * SelectedPickPixels;
            Vector2 mouse = Input.mousePosition;
            foreach (MapIcon icon in map.selectedIcons)
            {
                if (!(icon is UnitMapIcon u) || u.unit == null || u.unit.disabled || !u.gameObject.activeInHierarchy) continue;
                float d = ((Vector2)u.transform.position - mouse).sqrMagnitude;
                if (d >= bestSq) continue;
                bestSq = d;
                best = u.unit;
            }
            overIcon = best != null;
            return best;
        }
    }
}
