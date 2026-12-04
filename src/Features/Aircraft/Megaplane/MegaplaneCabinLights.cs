using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Megaplane
{
    [DefaultExecutionOrder(1000)]
    internal sealed class MegaplaneCabinLights : MonoBehaviour
    {
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        [SerializeField] private Aircraft carrier;
        [SerializeField] private AeroPart bridge;
        [SerializeField] private Light[] lamps;
        [SerializeField] private MeshRenderer liner;
        [SerializeField] private MeshRenderer cargoFloor;
        [SerializeField] private int lensSlot = -1;
        private MaterialPropertyBlock lensBlock;
        private MegaplaneReactor plant;
        private bool lit;
        private float nextCheck;

        internal static void InstallHold(Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            if (GameManager.IsHeadless || !nodes.TryGetValue("Hold_Floor", out Transform floor) ||
                !floor.TryGetComponent(out MeshRenderer deck)) return;
            var fixtures = new List<Light>(4);
            foreach (var node in nodes)
            {
                if (!node.Key.StartsWith("Detail_Bay_WorkLight_", System.StringComparison.Ordinal)) continue;
                fixtures.Add(MakeLamp(node.Value, Vector3.down, new Color(1f, .87f, .73f), 2f, 13f, 120f, 80f));
            }
            if (fixtures.Count == 0) return;
            var hold = floor.gameObject.AddComponent<MegaplaneCabinLights>();
            hold.carrier = aircraft;
            hold.bridge = floor.GetComponentInParent<AeroPart>(true);
            hold.cargoFloor = deck;
            hold.lamps = fixtures.ToArray();
        }

        internal static void Install(Aircraft aircraft, AeroPart section, Dictionary<string, Transform> nodes)
        {
            if (GameManager.IsHeadless ||
                !nodes.TryGetValue("FlightDeck_LampForward", out Transform front) ||
                !nodes.TryGetValue("FlightDeck_LampMid", out Transform mid) ||
                !nodes.TryGetValue("FlightDeck_LampAft", out Transform aft)) return;

            var cabin = mid.gameObject.AddComponent<MegaplaneCabinLights>();
            cabin.carrier = aircraft;
            cabin.bridge = section;
            if (nodes.TryGetValue("FlightDeck_CabinLiner", out Transform shell) &&
                shell.TryGetComponent(out cabin.liner))
                cabin.lensSlot = System.Array.FindIndex(cabin.liner.sharedMaterials, m => m.name == "BS_Megaplane_CrewDome_Emit");
            var fixtures = new List<Light>(8)
            {
                // Instrument flood: thrown forward-down (45 deg) from behind the seats onto the panel faces and glareshield
                // 1.7-2.5 m ahead (33-40 deg below the lamp, inside the inner cone). The 72 deg cone tops out ~9 deg below
                // horizontal so it stops short of the windscreen (~8 deg below); the mid lamp covers the floor.
                MakeLamp(front, new Vector3(0f, -1.4f, 1.4f), new Color(1f, .89f, .76f), 4.2f, 5.6f, 72f, 52f),
                MakeLamp(mid, Vector3.down, new Color(1f, .86f, .68f), 3.75f, 5.1f, 140f, 112f),
                MakeLamp(aft, Vector3.down, new Color(1f, .81f, .60f), 3.65f, 5.1f, 140f, 112f)
            };
            // Panel flood behind the overhead: a warm fill down the main panel, pedestal and side consoles (~1.3 m
            // away). The backlit legends and displays carry the night picture; brighter, it washes the deck out.
            if (nodes.TryGetValue("FlightDeck_LampPanel", out Transform flood))
            {
                fixtures.Add(MakeLamp(flood, new Vector3(0f, -1.1f, .52f), new Color(1f, .8f, .6f), .95f, 2.6f, 100f, 70f));
                // Soft upward/forward cockpit bounce fill so the overhead console, sunvisors, and brow pad hold tonal
                // modeling in daylight instead of crushing to black, without washing out the lower panel at night.
                Transform bounce = new GameObject("Cabin brow bounce").transform;
                bounce.SetParent(flood, false);
                bounce.localPosition = new Vector3(0f, -.55f, -.15f);
                fixtures.Add(MakeLamp(bounce, new Vector3(0f, 1.0f, 1.35f), new Color(.86f, .91f, 1f), 1.1f, 3.6f, 148f, 105f));
            }
            foreach (string role in new[] { "Nav", "Comms", "Engineering", "Cargo" })
            {
                if (!nodes.TryGetValue("FlightDeck_TaskLamp_" + role, out Transform lens)) continue;
                float side = role == "Nav" || role == "Engineering" ? -1f : 1f;

                fixtures.Add(MakeLamp(lens, new Vector3(.42f * side, -1f, .16f),
                    new Color(.91f, .96f, 1f), 5f, 3.7f, 125f, 90f));
            }
            cabin.lamps = fixtures.ToArray();
        }

        private static Light MakeLamp(Transform lens, Vector3 direction, Color tint, float intensity,
            float range, float outerAngle, float innerAngle)
        {
            var lamp = new GameObject("Cabin downlight").AddComponent<Light>();
            lamp.transform.SetParent(lens, false);
            lamp.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, direction);
            lamp.type = LightType.Spot;
            lamp.spotAngle = outerAngle;
            lamp.innerSpotAngle = innerAngle;
            lamp.range = range;
            lamp.color = tint;
            lamp.intensity = intensity;
            lamp.shadows = LightShadows.None;
            lamp.enabled = false;
            return lamp;
        }

        private void Start()
        {
            plant = carrier.GetComponent<MegaplaneReactor>();
            if (lensSlot < 0) return;
            lensBlock = new MaterialPropertyBlock();
            SetLens(false);
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + .15f;
            var view = SceneSingleton<CameraStateManager>.i;
            bool powered = carrier != null && !carrier.disabled && bridge != null && !bridge.IsDetached() &&
                           (plant == null || plant.AvailablePower > .04f);
            if (!powered || view == null || view.mainCamera == null) { SetLit(false); return; }

            Vector3 cameraPosition = view.mainCamera.transform.position;
            if (cargoFloor != null)
            {
                SetLit(cargoFloor.isVisible && cargoFloor.bounds.SqrDistance(cameraPosition) < 25f * 25f);
                return;
            }
            Vector3 eye = transform.InverseTransformPoint(cameraPosition);
            SetLit(Mathf.Abs(eye.x) < 4.6f && eye.y > -2.95f && eye.y < .65f && eye.z > -4.8f && eye.z < 6.9f);
        }

        private void SetLit(bool value)
        {
            if (lit == value) return;
            lit = value;
            foreach (Light lamp in lamps)
                if (lamp != null) lamp.enabled = value;
            SetLens(value);
        }

        private void SetLens(bool on)
        {
            if (liner == null || lensBlock == null) return;
            liner.GetPropertyBlock(lensBlock, lensSlot);
            lensBlock.SetColor(Emission, on ? new Color(.42f, .40f, .34f) : Color.black);
            liner.SetPropertyBlock(lensBlock, lensSlot);
        }

        private void OnDisable() => SetLit(false);
    }
}
