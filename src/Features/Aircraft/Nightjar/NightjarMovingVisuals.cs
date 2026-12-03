using System;
using System.Linq;
using UnityEngine;

namespace BoscaliSummer.Features.Nightjar
{
    internal sealed class NightjarControlSurface : MonoBehaviour
    {
        [SerializeField] private Transform source;
        [SerializeField] private Quaternion sourceRest, rest;
        [SerializeField] private Vector3 axis;
        [SerializeField] private float limit;

        internal void Bind(Transform lift, Vector3 hingeAxis, float maxAngle)
        {
            source = lift;
            sourceRest = source.localRotation;
            rest = transform.localRotation;
            axis = hingeAxis;
            limit = maxAngle;
        }

        private void LateUpdate()
        {
            if (source == null) return;
            // The game's ControlSurfaceJob applies all three inputs as a local X rotation.
            Quaternion delta = Quaternion.Inverse(sourceRest) * source.localRotation;
            float angle = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(delta.x, delta.w) * Mathf.Rad2Deg);
            transform.localRotation = rest * Quaternion.AngleAxis(Mathf.Clamp(angle, -limit, limit), axis);
        }
    }

    internal sealed class NightjarMovingVisuals : MonoBehaviour
    {
        [SerializeField] private Aircraft aircraft;
        [SerializeField] private Renderer[] crew, gear, ejectionSeat;
        private bool? crewHidden, gearHidden, seatHidden;

        internal static void Install(Aircraft aircraft)
        {
            var visibility = aircraft.gameObject.AddComponent<NightjarMovingVisuals>();
            visibility.aircraft = aircraft;
            Renderer[] renderers = aircraft.GetComponentsInChildren<Renderer>(true);
            visibility.crew = aircraft.GetComponentsInChildren<Pilot>(true)
                .Select(p => (Renderer)p.skinnedMeshRenderer).Where(r => r != null).Distinct().ToArray();
            visibility.ejectionSeat = renderers.Where(r => r.name == "EjectionSeat").ToArray();
            visibility.gear = renderers.OfType<MeshRenderer>().Where(r =>
                r.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null && (
                r.name.StartsWith("Nightjar wheel_", StringComparison.Ordinal) ||
                r.name.StartsWith("Nightjar gear_", StringComparison.Ordinal) ||
                r.name.StartsWith("gear_arm_", StringComparison.Ordinal) ||
                r.name.StartsWith("gear_", StringComparison.Ordinal) && r.name.EndsWith("_arm", StringComparison.Ordinal) ||
                r.name.StartsWith("gearLight_", StringComparison.Ordinal))).Cast<Renderer>().ToArray();
        }

        private void LateUpdate()
        {
            CameraStateManager camera = SceneSingleton<CameraStateManager>.i;
            bool inside = camera != null && camera.currentState == camera.cockpitState && camera.followingUnit == aircraft;
            // The seated Ifrit crew and folded wheels extend above the Nightjar outer skin.
            // The native renderer.enabled flags still handle cockpit view, LODs and ejection.
            bool ejected = aircraft.HasEjected();
            Apply(crew, !inside && !ejected, ref crewHidden);
            // The Nightjar pressure cell supplies its own seat while occupied.
            Apply(ejectionSeat, !ejected, ref seatHidden);
            Apply(gear, aircraft.gearState == LandingGear.GearState.LockedRetracted, ref gearHidden);
        }

        private static void Apply(Renderer[] renderers, bool hidden, ref bool? previous)
        {
            if (previous == hidden) return;
            foreach (Renderer renderer in renderers) if (renderer != null) renderer.forceRenderingOff = hidden;
            previous = hidden;
        }
    }
}
