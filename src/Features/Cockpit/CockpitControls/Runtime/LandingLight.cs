using UnityEngine;
using BoscaliSummer.Core.Lifecycle;

namespace BoscaliSummer.Features.CockpitControls.Runtime
{
    internal enum LandingLightMode : byte { Off, On, Auto }

    internal sealed class LandingLight : MonoBehaviour, ISceneService
    {
        private const float Range = 1400f;
        private const float SpotAngle = 34f;
        private const float InnerSpotAngle = 18f;
        private const float Intensity = 9f;
        private const float PitchDownDeg = 7f;
        private static readonly Color Warm = new Color(1f, 0.95f, 0.84f);

        private Light lamp;
        private Aircraft owner;

        public static LandingLight Instance { get; private set; }

        public LandingLightMode Mode { get; private set; }

        public void Cycle() => Mode = (LandingLightMode)(((int)Mode + 1) % 3);

        public void SwitchOff() => Mode = LandingLightMode.Off;

        public void ResetForScene()
        {
            if (Mode == LandingLightMode.On) Mode = LandingLightMode.Off;
            Drop();
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            Drop();
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            if (Mode == LandingLightMode.Off)
            {
                if (lamp != null && lamp.enabled) lamp.enabled = false;
                return;
            }

            bool haveAircraft = GameManager.GetLocalAircraft(out Aircraft aircraft) && aircraft != null && !aircraft.disabled;
            bool want = haveAircraft && (Mode == LandingLightMode.On || (Mode == LandingLightMode.Auto && GearDown(aircraft)));
            if (!want)
            {
                if (lamp != null && lamp.enabled) lamp.enabled = false;
                return;
            }

            if (lamp == null || owner != aircraft) Build(aircraft);
            if (lamp != null && !lamp.enabled) lamp.enabled = true;
        }

        private static bool GearDown(Aircraft aircraft) =>
            aircraft.gearState == LandingGear.GearState.LockedExtended ||
            aircraft.gearState == LandingGear.GearState.Extending;

        private void Build(Aircraft aircraft)
        {
            Drop();
            owner = aircraft;
            var go = new GameObject("Boscali / Landing Light");
            go.transform.SetParent(aircraft.transform, false);
            go.transform.localPosition = new Vector3(0f, -0.8f, 3f);
            go.transform.localRotation = Quaternion.Euler(PitchDownDeg, 0f, 0f);
            lamp = go.AddComponent<Light>();
            lamp.type = LightType.Spot;
            lamp.range = Range;
            lamp.spotAngle = SpotAngle;
            lamp.innerSpotAngle = InnerSpotAngle;
            lamp.intensity = Intensity;
            lamp.color = Warm;
            lamp.shadows = LightShadows.None;
            lamp.renderMode = LightRenderMode.ForcePixel;
            lamp.bounceIntensity = 0f;
        }

        private void Drop()
        {
            if (lamp != null) Destroy(lamp.gameObject);
            lamp = null;
            owner = null;
        }
    }
}
