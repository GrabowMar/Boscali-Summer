using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class NativeFlightArcs
    {
        private static readonly AccessTools.FieldRef<FuelGauge, Transform> FuelPivot = FieldRefs.OrNull<FuelGauge, Transform>("fuelReadingPivot");
        private static readonly AccessTools.FieldRef<FuelGauge, Image> FuelArc = FieldRefs.OrNull<FuelGauge, Image>("fuelArc");
        private static readonly AccessTools.FieldRef<ThrottleGauge, Transform> ThrottlePivot = FieldRefs.OrNull<ThrottleGauge, Transform>("throttleReadingPivot");
        private static readonly AccessTools.FieldRef<ThrottleGauge, Transform> ThrottleBoundary = FieldRefs.OrNull<ThrottleGauge, Transform>("throttleBoundaryPivot");
        private static readonly AccessTools.FieldRef<ThrottleGauge, Image> ThrottleArc = FieldRefs.OrNull<ThrottleGauge, Image>("throttleArc");
        private static readonly AccessTools.FieldRef<ThrottleGauge, bool> ThrottleAfterburner = FieldRefs.OrNull<ThrottleGauge, bool>("afterburner");
        private static readonly AccessTools.FieldRef<ThrottleGauge, TextMeshProUGUI> ThrottleReading = FieldRefs.OrNull<ThrottleGauge, TextMeshProUGUI>("throttleReading");

        internal struct Arc
        {
            public float X, Y, Radius, AxisDeg;
        }

        private FuelGauge fuel;
        private ThrottleGauge throttle;
        private readonly List<CanvasRenderer> fuelRenderers = new List<CanvasRenderer>(8), throttleRenderers = new List<CanvasRenderer>(12);
        private float nextFind;
        private bool hidden;

        public bool Measure(RectTransform canvasRoot, out Arc fuelArc, out Arc throttleArc, out float detent, out string throttleText)
        {
            fuelArc = throttleArc = default;
            detent = float.NaN;
            throttleText = null;
            if (canvasRoot == null || !Find()) return false;
            Transform fuelPivot = NativeRefs.Get(FuelPivot, fuel), throttlePivot = NativeRefs.Get(ThrottlePivot, throttle);
            Image fuelImage = NativeRefs.Get(FuelArc, fuel), throttleImage = NativeRefs.Get(ThrottleArc, throttle);
            if (fuelPivot == null || throttlePivot == null || !Up(fuelImage) || !Up(throttleImage)) return false;
            if (!Circle(canvasRoot, fuelPivot, fuelImage, FlightArcs.FuelNativeHalfDeg, out fuelArc)) return false;
            if (!Circle(canvasRoot, throttlePivot, throttleImage, FlightArcs.ThrottleNativeHalfDeg, out throttleArc)) return false;
            Transform boundary = NativeRefs.Get(ThrottleBoundary, throttle);
            if (boundary != null && NativeRefs.Get(ThrottleAfterburner, throttle)) detent = FlightArcs.DetentFraction(boundary.localEulerAngles.z);
            TextMeshProUGUI reading = NativeRefs.Get(ThrottleReading, throttle);
            throttleText = reading != null ? reading.text : null;
            return true;
        }

        private static bool Up(Image image) =>
            image != null && image.isActiveAndEnabled && image.canvas != null && image.canvas.isActiveAndEnabled;

        private static bool Circle(RectTransform canvasRoot, Transform pivot, Image arc, float nativeHalfDeg, out Arc circle)
        {
            circle = default;
            RectTransform rect = arc.rectTransform;
            Vector3 centre = canvasRoot.InverseTransformPoint(pivot.position);
            Vector3 middle = canvasRoot.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
            float dx = middle.x - centre.x, dy = middle.y - centre.y, distance = Mathf.Sqrt(dx * dx + dy * dy);
            if (!(distance > 60f && distance < 1500f)) return false;
            circle = new Arc { X = centre.x, Y = centre.y, Radius = FlightArcs.RadiusFromRect(distance, nativeHalfDeg), AxisDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg };
            return true;
        }

        private bool Find()
        {
            if (fuel != null && throttle != null && fuel.gameObject.activeInHierarchy && throttle.gameObject.activeInHierarchy) return true;
            float now = Time.unscaledTime;
            if (now < nextFind) return false;
            nextFind = now + 2f;
            Show();
            fuel = null;
            throttle = null;
            fuelRenderers.Clear();
            throttleRenderers.Clear();
            FlightHud hud = SceneSingleton<FlightHud>.i;
            if (hud == null) return false;
            fuel = First<FuelGauge>(hud);
            throttle = First<ThrottleGauge>(hud);
            if (fuel == null || throttle == null) return false;
            fuel.GetComponentsInChildren(true, fuelRenderers);
            throttle.GetComponentsInChildren(true, throttleRenderers);
            return true;
        }

        private static T First<T>(Component hud) where T : Component
        {
            foreach (T candidate in hud.GetComponentsInChildren<T>(true))
                if (candidate.gameObject.activeInHierarchy) return candidate;
            return null;
        }

        public void Hide()
        {
            Set(fuelRenderers, 0f);
            Set(throttleRenderers, 0f);
            hidden = true;
        }

        public void Show()
        {
            if (!hidden) return;
            Set(fuelRenderers, 1f);
            Set(throttleRenderers, 1f);
            hidden = false;
        }

        internal string TextAlphas()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Component gauge in new Component[] { fuel, throttle })
            {
                if (gauge == null) continue;
                foreach (TMP_Text tmp in gauge.GetComponentsInChildren<TMP_Text>(true))
                    sb.Append(tmp.name).Append('[').Append(tmp.text).Append("]=").Append(tmp.canvasRenderer.GetAlpha().ToString("0.##")).Append(tmp.isActiveAndEnabled ? "" : "(off)").Append(' ');
            }
            return sb.ToString();
        }

        public bool Hidden => hidden;

        private static void Set(List<CanvasRenderer> renderers, float alpha)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                CanvasRenderer r = renderers[i];
                if (r != null && r.GetAlpha() != alpha) r.SetAlpha(alpha);
            }
        }

        public void Dispose()
        {
            Show();
            fuel = null;
            throttle = null;
            fuelRenderers.Clear();
            throttleRenderers.Clear();
            nextFind = 0f;
        }
    }
}
