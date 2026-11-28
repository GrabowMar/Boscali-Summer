#if !PUBLIC_RELEASE
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using static BoscaliSummer.Core.Diagnostics.AutomationArgs;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Presentation.MapUi;

namespace BoscaliSummer.Features.Command.Runtime
{
    public static partial class StrAutomation
    {
        public static Dictionary<string, object> Probe(Dictionary<string, object> args)
        {
            StrMapOverlay overlay = StrMapOverlay.Active;
            StrViewHub hub = StrViewHub.Active;
            if (overlay == null || hub == null) return Fail("Probe", "no STR overlay in this scene");
            hub.TickNow();
            overlay.RefreshNow();
            string id = Text(args, "id");
            if (!StrControlIds.TryItem(hub.Current, id, out StrItemId item)) return Fail("Probe", "no board item named '" + id + "'");
            var r = new Dictionary<string, object> { { "ok", true }, { "found", 0 }, { "hit", 0 }, { "blockedBy", "" } };
            if (!overlay.TryGetTagScreenPoint(item, out Vector2 at)) return r;
            r["found"] = 1;
            GameObject first = FirstAt(at);
            StrMapTag tag = first != null ? first.GetComponentInParent<StrMapTag>() : null;
            bool hit = tag != null && tag.Id == item;
            r["hit"] = hit ? 1 : 0;
            r["blockedBy"] = hit || first == null ? "" : first.name;
            return r;
        }

        public static Dictionary<string, object> ProbeAt(Dictionary<string, object> args)
        {
            if (Text(args, "kind") != "airbase") return Fail("ProbeAt", "only kind 'airbase' is probed");
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            StrMapOverlay overlay = StrMapOverlay.Active;
            if (map == null || !DynamicMap.mapMaximized || map.HQ == null) return Fail("ProbeAt", "the map is closed or has no side");
            overlay?.RefreshNow();
            int want = Mathf.Max(1, (int)Number(args, "n", 1f)), seen = 0;
            Canvas canvas = map.mapImage != null ? map.mapImage.GetComponentInParent<Canvas>() : null;
            if (canvas != null) canvas = canvas.rootCanvas;
            Camera camera = MapUiPointer.UiCamera(canvas);
            var r = new Dictionary<string, object> { { "ok", true }, { "found", 0 }, { "hit", 0 }, { "blockedBy", "" } };
            RectTransform viewport = map.mapBackground.rectTransform;

            AirbaseMapIcon[] icons = Object.FindObjectsOfType<AirbaseMapIcon>();
            for (int i = 0; i < icons.Length; i++)
            {
                AirbaseMapIcon icon = icons[i];
                if (icon.airbase == null || icon.airbase.CurrentHQ != map.HQ) continue;
                if (icon.iconImage == null || !icon.iconImage.gameObject.activeInHierarchy) continue;

                if (!viewport.rect.Contains(viewport.InverseTransformPoint(icon.iconImage.transform.position))) continue;
                if (++seen != want) continue;
                Vector2 at = RectTransformUtility.WorldToScreenPoint(camera, icon.iconImage.transform.position);
                r["found"] = 1;
                GameObject first = FirstAt(at);

                bool ours = first != null && (first.GetComponentInParent<StrMapTag>() != null || first.GetComponentInParent<StrMapCardMarker>() != null);
                r["hit"] = first != null && !ours ? 1 : 0;
                r["blockedBy"] = ours ? first.name : "";
                r["icon"] = first != null && (first.GetComponentInParent<AirbaseMapIcon>() == icon || first.GetComponent<AirbaseHitTarget>()?.Icon == icon) ? 1 : 0;
            }
            return r;
        }

        private static GameObject FirstAt(Vector2 screen)
        {
            EventSystem es = EventSystem.current;
            if (es == null)
            {
                EventSystem[] all = Resources.FindObjectsOfTypeAll<EventSystem>();
                if (all.Length > 0) es = all[0];
            }
            var results = new List<RaycastResult>();
            var data = new PointerEventData(es) { position = screen };
            if (es != null) es.RaycastAll(data, results);
            else
            {
                foreach (UnityEngine.UI.GraphicRaycaster raycaster in Object.FindObjectsOfType<UnityEngine.UI.GraphicRaycaster>()) raycaster.Raycast(data, results);
                results.Sort(Order);
            }
            return results.Count > 0 ? results[0].gameObject : null;
        }

        private static int Order(RaycastResult a, RaycastResult b)
        {
            if (a.module != b.module)
            {
                Camera ca = a.module.eventCamera, cb = b.module.eventCamera;
                if (ca != null && cb != null && ca.depth != cb.depth) return ca.depth < cb.depth ? 1 : -1;
                if (a.module.sortOrderPriority != b.module.sortOrderPriority) return b.module.sortOrderPriority.CompareTo(a.module.sortOrderPriority);
                if (a.module.renderOrderPriority != b.module.renderOrderPriority) return b.module.renderOrderPriority.CompareTo(a.module.renderOrderPriority);
            }
            if (a.sortingLayer != b.sortingLayer) return SortingLayer.GetLayerValueFromID(b.sortingLayer).CompareTo(SortingLayer.GetLayerValueFromID(a.sortingLayer));
            if (a.sortingOrder != b.sortingOrder) return b.sortingOrder.CompareTo(a.sortingOrder);
            if (a.depth != b.depth && a.module.rootRaycaster == b.module.rootRaycaster) return b.depth.CompareTo(a.depth);
            if (a.distance != b.distance) return a.distance.CompareTo(b.distance);
            return a.index.CompareTo(b.index);
        }

        private static void AddOverlay(Dictionary<string, object> r)
        {
            StrMapOverlay o = StrMapOverlay.Active;
            if (o == null)
            {
                r["overlay"] = new Dictionary<string, object> { { "present", 0 }, { "visible", 0 } };
                return;
            }
            r["overlay"] = new Dictionary<string, object>
            {
                { "present", 1 }, { "visible", o.Visible ? 1 : 0 }, { "relief", o.Relief ? 1 : 0 }, { "quads", o.InkQuads }, { "pulseQuads", o.PulseQuads },
                { "overflow", o.Overflowed ? 1 : 0 }, { "card", o.CardView != null && o.CardView.Visible ? 1 : 0 }, { "rebuilds", o.Rebuilds }, { "rebuildsPerSecond", o.RebuildsPerSecond }, { "msPerSecond", o.MsPerSecond },
                { "lastRebuildMs", o.LastRebuildMs },
                { "tags", new Dictionary<string, object>
                    {
                        { "effort", o.TagCount(StrTagKind.Effort) }, { "prop", o.TagCount(StrTagKind.Proposal) }, { "front", o.TagCount(StrTagKind.Front) },
                        { "sortie", o.TagCount(StrTagKind.Sortie) }, { "post", o.TagCount(StrTagKind.Post) },
                    } },
            };
        }
    }
}
#endif
