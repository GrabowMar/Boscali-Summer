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
        [SerializeField] private Aircraft carrier;
        [SerializeField] private AeroPart bridge;
        [SerializeField] private MeshRenderer[] faces;
        private MegaplaneReactor plant;
        private MegaplaneBay bay;
        private MegaplaneRailgun mount;
        private MaterialPropertyBlock block;
        private readonly int[] shown = { -2, -2, -2, -2 };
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
            bay = carrier.GetComponent<MegaplaneBay>();
            mount = carrier.GetComponent<MegaplaneRailgun>();
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .2f;
            bool visible = false;
            foreach (var face in faces)
                if (face != null && face.isVisible) { visible = true; break; }
            if (!visible) return;
            bool online = carrier != null && !carrier.disabled && bridge != null && !bridge.IsDetached();
            int sector = !online ? -1 : Mathf.FloorToInt((carrier.transform.eulerAngles.y + 22.5f) / 45f) % 8;
            Page(0, sector);
            Page(1, online ? 0 : -1);
            Page(2, online && plant != null ? MegaplaneSystemsDisplay.PlantPage(plant.State) : -1);
            Page(3, online ? CargoPage() : -1);
        }

        private int CargoPage()
        {
            if (bay == null || !bay.enabled) return mount == null || !mount.enabled ? -1 : mount.Door > .01f || mount.Lower > .001f ? 7 : 6;
            int front = bay.State[0], aft = bay.State[1];
            if (front == 4 || aft == 4) return 5;
            if (front == 3 || aft == 3) return 4;
            if (front == 1 || aft == 1) return 2;
            if (bay.Door > .01f) return 1;
            return front == 2 || aft == 2 ? 3 : 0;
        }

        private void Page(int desk, int row)
        {
            var screen = faces[desk];
            if (screen == null || shown[desk] == row) return;
            shown[desk] = row;
            screen.GetPropertyBlock(block);
            // A dark desk collapses onto the atlas corner texel (unpowered phosphor in every row): Unlit/Texture has
            // no colour tint, and a white _BaseColor would re-light the URP/Lit fallback.
            var offset = row < 0 ? new Vector4(0f, 0f, .5f / 2048f, .5f / 2048f) : new Vector4(1f, 1f, 0f, -row / 8f);
            block.SetVector(BaseTransform, offset);
            block.SetVector(MainTransform, offset);
            block.SetColor(Emission, row < 0 ? Color.black : Color.white);
            screen.SetPropertyBlock(block);
        }

    }
}
