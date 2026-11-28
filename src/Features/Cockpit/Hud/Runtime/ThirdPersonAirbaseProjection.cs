using UnityEngine;
using UnityEngine.UI;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal static class ThirdPersonAirbaseProjection
    {
        public static void Refresh(AirbaseOverlay overlay, Aircraft aircraft, Camera camera)
        {
            if (overlay == null || !overlay.isActiveAndEnabled || aircraft == null || camera == null) return;
            bool landing = overlay.landing;
            Airbase.Runway.RunwayUsage? usage = overlay.runwayUsage;
            RefreshMarker(overlay, aircraft, camera, landing, usage);

            if (landing && usage.HasValue && usage.Value.Runway != null)
                overlay.DrawRunwayBorders(usage.Value.Runway);
            Image glide = overlay.glideslope;
            Image aim = overlay.glideslopeAimPoint;
            if (glide == null || aim == null) return;

            bool show = usage.HasValue && usage.Value.Runway != null && aircraft.gearDeployed &&
                overlay.DrawGlideslope(aircraft, usage.Value);
            glide.enabled = aim.enabled = show;
        }

        private static void RefreshMarker(AirbaseOverlay overlay, Aircraft aircraft, Camera camera,
            bool landing, Airbase.Runway.RunwayUsage? usage)
        {
            Image marker = overlay.airbaseMarker;
            Graphic label = overlay.airbaseLabel;
            if (marker == null || label == null) return;
            Airbase nearest = overlay.nearestAirbase;
            bool taxiing = overlay.taxiingToRunway;
            bool show = nearest != null && nearest.center != null && !landing &&
                (aircraft.radarAlt >= 1f || taxiing);
            Vector3 world = show ? nearest.center.position : Vector3.zero;
            if (show && aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null &&
                aircraft.pilots[0].flightInfo != null && !aircraft.pilots[0].flightInfo.HasTakenOff)
            {
                bool reached = overlay.reachedRunway;
                Transform start = usage.HasValue && usage.Value.Runway != null ? usage.Value.GetStart() : null;
                show = taxiing && !reached && start != null;
                if (show) world = start.position;
            }
            show &= Vector3.Dot(world - camera.transform.position, camera.transform.forward) >= 0f;
            marker.enabled = label.enabled = show;
            if (!show) return;
            bool pinned = HUDFunctions.PinToScreenEdge(world, out Vector3 point, out _);
            marker.transform.position = point;
            label.transform.position = point - (pinned ? point.normalized * 50f : Vector3.up * 20f);
        }
    }
}
