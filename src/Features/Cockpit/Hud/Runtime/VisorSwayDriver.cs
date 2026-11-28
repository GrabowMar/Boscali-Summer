using UnityEngine;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class VisorSwayDriver
    {
        private VisorSway sway;
        private Quaternion last;
        private bool have;

        public float X => sway.X;
        public float Y => sway.Y;

        public void Tick(float dt, bool on)
        {
            CameraStateManager state = on ? SceneSingleton<CameraStateManager>.i : null;
            Camera camera = state != null && state.currentState == state.cockpitState ? state.mainCamera : null;
            if (camera == null) { Reset(); return; }
            Quaternion now = camera.transform.localRotation;
            if (!have) { have = true; last = now; sway.Reset(); return; }
            Quaternion turn = Quaternion.Inverse(last) * now;
            last = now;

            float s = (turn.w < 0f ? -2f : 2f) * Mathf.Rad2Deg;
            sway.Step(dt, turn.y * s, -turn.x * s);
        }

        public void Reset()
        {
            have = false;
            sway.Reset();
        }
    }
}
