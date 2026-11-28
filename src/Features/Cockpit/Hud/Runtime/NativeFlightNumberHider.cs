using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Hud.Domain;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class NativeFlightNumberHider
    {
        private const int Capacity = 96;

        private struct Hidden
        {
            public CanvasGroup Group;
            public float OriginalAlpha;
            public bool Added;
        }

        private readonly List<Hidden> hidden = new List<Hidden>(Capacity);

        private bool active;
        private bool capacityWarned;
        private DiscoveryGate gate;

        public void Tick(bool wantActive, Aircraft aircraft)
        {
            if (!wantActive || aircraft == null)
            {
                if (active) Restore();
                active = false;
                return;
            }

            HUDAppManager appManager = SceneSingleton<HUDAppManager>.i;
            if (gate.Needs(aircraft.GetInstanceID(), appManager != null ? appManager.GetInstanceID() : 0)) Discover();

            active = true;
            for (int i = 0; i < hidden.Count; i++)
            {
                CanvasGroup group = hidden[i].Group;
                if (group != null && group.alpha != 0f) group.alpha = 0f;
            }
        }

        private void Discover()
        {
            hidden.RemoveAll(h => h.Group == null);
            FlightHud hud = SceneSingleton<FlightHud>.i;
            if (hud != null)
            {
                Hide(hud.compass);
                Hide(hud.pitchCompassCenter);

                foreach (HUDApp app in hud.GetComponentsInChildren<HUDApp>(true))
                {
                    if (app is SpeedGauge speed)
                    {
                        Hide(speed.airspeedDisplay);
                        Hide(speed.border);
                    }
                    else if (app is AoADisplay aoa)
                    {
                        Hide(aoa.AoAText);
                    }
                    else if (app is Altitude || app is Climbrate || app is Bearing ||
                        app is MachIndicator || app is GIndicators || app is FuelGauge || app is ThrottleGauge)
                    {
                        Hide(app.gameObject);
                    }
                }
            }

            HeadMountedDisplay hmd = SceneSingleton<HeadMountedDisplay>.i;
            if (hmd != null)
            {
                Hide(hmd.speed);
                Hide(hmd.altitude);
                Hide(hmd.bearing);
                Hide(hmd.horizon);
            }
        }

        private void Hide(Component part)
        {
            if (part != null) Hide(part.gameObject);
        }

        private void Hide(GameObject target)
        {
            if (target == null) return;
            if (hidden.Count >= Capacity)
            {
                if (!capacityWarned) Plugin.Logger?.LogWarning("[Hud] NativeFlightNumberHider is full (" + Capacity + "); some native numbers will stay visible in third person.");
                capacityWarned = true;
                return;
            }
            for (int i = 0; i < hidden.Count; i++)
                if (hidden[i].Group != null && hidden[i].Group.gameObject == target) return;

            CanvasGroup group = target.GetComponent<CanvasGroup>();
            bool added = group == null;
            if (added) group = target.AddComponent<CanvasGroup>();
            hidden.Add(new Hidden { Group = group, OriginalAlpha = group.alpha, Added = added });
            group.alpha = 0f;
        }

        public void Restore()
        {
            for (int i = 0; i < hidden.Count; i++)
                if (hidden[i].Group != null) hidden[i].Group.alpha = hidden[i].OriginalAlpha;
        }

        public void Dispose()
        {
            Restore();
            for (int i = 0; i < hidden.Count; i++)
                if (hidden[i].Added && hidden[i].Group != null) Object.Destroy(hidden[i].Group);
            hidden.Clear();
            gate.Reset();
            capacityWarned = false;
            active = false;
        }
    }
}
