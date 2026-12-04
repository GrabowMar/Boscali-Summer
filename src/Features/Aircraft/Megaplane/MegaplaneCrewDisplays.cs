using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplaneCrewDisplays : MonoBehaviour
    {
        private static readonly int BaseTransform = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int MainTransform = Shader.PropertyToID("_MainTex_ST");
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        private static readonly Vector4 Artwork = new Vector4(1f, 1f, 0f, 0f);
        [SerializeField] private Aircraft carrier;
        [SerializeField] private AeroPart bridge;
        [SerializeField] private MeshRenderer[] faces;
        private MegaplaneReactor plant;
        private MaterialPropertyBlock block;
        private bool? shownPower;
        private float nextSample;

        internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            if (GameManager.IsHeadless) return;
            string[] names = { "Nav", "Comms", "Engineering", "Cargo" };
            var screens = new MeshRenderer[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (!nodes.TryGetValue("FlightDeck_StationScreen_" + names[i], out Transform desk) ||
                    !desk.TryGetComponent(out screens[i])) return;
                screens[i].shadowCastingMode = ShadowCastingMode.Off;
                screens[i].receiveShadows = false;
            }
            var display = screens[0].gameObject.AddComponent<MegaplaneCrewDisplays>();
            display.faces = screens;
            display.bridge = screens[0].GetComponentInParent<AeroPart>(true);
            display.carrier = aircraft;
        }

        private void Start()
        {
            block = new MaterialPropertyBlock();
            plant = carrier.GetComponent<MegaplaneReactor>();
            UpdatePower();
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .2f;
            UpdatePower();
        }

        private void UpdatePower()
        {
            bool powered = carrier != null && !carrier.disabled && bridge != null && !bridge.IsDetached() &&
                           (plant == null || plant.AvailablePower > .04f);
            if (shownPower == powered) return;
            shownPower = powered;

            // The mesh UVs select a fixed image per station. The clamped black atlas corner is the unpowered state.
            Vector4 transform = powered ? Artwork : Vector4.zero;
            foreach (MeshRenderer screen in faces)
            {
                if (screen == null) continue;
                screen.GetPropertyBlock(block);
                block.SetVector(BaseTransform, transform);
                block.SetVector(MainTransform, transform);
                block.SetColor(Emission, powered ? Color.white : Color.black);
                screen.SetPropertyBlock(block);
            }
        }
    }
}
