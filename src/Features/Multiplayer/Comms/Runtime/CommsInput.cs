using System;
using System.Collections.Generic;
using System.Reflection;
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
        private static bool chatResolved;
        private static MethodInfo chatGetFlag;
        private static object chatFlag;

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

        private static bool ChatOpen()
        {
            if (!chatResolved)
            {
                chatResolved = true;
                try
                {
                    Type manager = AccessType("CursorManager");
                    Type flags = AccessType("CursorFlags");
                    if (manager != null && flags != null && Enum.IsDefined(flags, "Chat"))
                    {
                        chatFlag = Enum.Parse(flags, "Chat");
                        chatGetFlag = manager.GetMethod("GetFlag", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                            null, new[] { flags }, null);
                    }
                }
                catch (Exception)
                {
                    chatGetFlag = null;
                }
            }
            if (chatGetFlag == null) return false;
            try
            {
                return chatGetFlag.Invoke(null, new[] { chatFlag }) is bool open && open;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static Type AccessType(string name)
        {
            Type type = typeof(DynamicMap).Assembly.GetType(name, false);
            if (type != null) return type;
            foreach (Type candidate in typeof(DynamicMap).Assembly.GetTypes())
                if (candidate.Name == name) return candidate;
            return null;
        }
    }
}
