using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BoscaliSummer.Features.Comms.Runtime
{
    internal static class CommsInput
    {
        internal static KeyCode DrawHoldKey = KeyCode.None;

        internal static bool GestureActive;

        private static readonly List<RaycastResult> hits = new List<RaycastResult>(16);
        private static PointerEventData pointer;
        private static EventSystem pointerSystem;

        public static bool HoldMapPan()
        {
            if (!DynamicMap.mapMaximized) return false;
            if (GestureActive) return true;
            if (!Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0)) return false;

            return DrawHoldKey != KeyCode.None && Input.GetKey(DrawHoldKey);
        }

        public static bool Typing()
        {
            EventSystem events = EventSystem.current;
            GameObject selected = events != null ? events.currentSelectedGameObject : null;
            if (selected != null && selected.GetComponent<TMP_InputField>() != null) return true;
            return ChatOpen();
        }

        public static bool OverForeignUi(DynamicMap map)
        {
            EventSystem events = EventSystem.current;
            if (events == null || map == null) return false;
            if (pointer == null || pointerSystem != events)
            {
                pointer = new PointerEventData(events);
                pointerSystem = events;
            }
            pointer.position = Input.mousePosition;
            hits.Clear();
            try
            {
                events.RaycastAll(pointer, hits);
            }
            catch (Exception)
            {
                return false;
            }
            if (hits.Count == 0) return false;
            GameObject top = hits[0].gameObject;
            if (top == null) return false;
            Transform mapImage = map.mapImage != null ? map.mapImage.transform : null;
            if (top == map.gameObject) return false;
            return mapImage == null || !top.transform.IsChildOf(mapImage);
        }

        private static bool ChatOpen() => CursorManager.GetFlag(CursorFlags.Chat);
    }
}
