using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Support.Presentation.Fronts
{
    internal static class FrontPointer
    {
#pragma warning disable CS0649
        private struct Frame { public Vector2 Pos; public int Held; public float Wheel; public bool Esc; public float Gap; }

        private static readonly Queue<Frame> script = new Queue<Frame>(64);
        private static Frame cur, prev;
        private static int frame = -1;
        private static bool scripted;
#pragma warning restore CS0649
        private static float steppedAt;

        public static Vector2 Position { get { Step(); return scripted ? cur.Pos : (Vector2)Input.mousePosition; } }
        public static bool Held(int button) { Step(); return scripted ? (cur.Held & (1 << button)) != 0 : Input.GetMouseButton(button); }
        public static bool Down(int button) { Step(); return scripted ? (cur.Held & ~prev.Held & (1 << button)) != 0 : Input.GetMouseButtonDown(button); }
        public static bool Up(int button) { Step(); return scripted ? (prev.Held & ~cur.Held & (1 << button)) != 0 : Input.GetMouseButtonUp(button); }
        public static float Wheel { get { Step(); return scripted ? cur.Wheel : Input.mouseScrollDelta.y; } }
        public static bool Escape { get { Step(); return scripted ? cur.Esc : Input.GetKeyDown(KeyCode.Escape); } }

        private static void Step()
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            if (!scripted) return;
            prev = cur;

            if (script.Count > 0 && Time.unscaledTime - steppedAt >= script.Peek().Gap) { cur = script.Dequeue(); steppedAt = Time.unscaledTime; }
            else if (script.Count > 0) { cur.Wheel = 0f; cur.Esc = false; }
            else { cur.Wheel = 0f; cur.Esc = false; }
#if !PUBLIC_RELEASE
            Played++;
            if (cur.Wheel != 0f) { LastWheel = cur.Wheel; LastWheelAt = cur.Pos; LastWheelFrame = frame; }
#endif
        }

#if !PUBLIC_RELEASE

        internal static void Play(Vector2 pos, int held, float wheel = 0f, bool esc = false, float gap = 0f)
        {
            scripted = true;
            script.Enqueue(new Frame { Pos = pos, Held = held, Wheel = wheel, Esc = esc, Gap = gap });
        }

        internal static int Pending => script.Count;

        internal static int Played, LastWheelFrame;
        internal static float LastWheel;
        internal static Vector2 LastWheelAt;

        internal static void Release() { script.Clear(); scripted = false; cur = prev = default; }
#endif
    }
}
