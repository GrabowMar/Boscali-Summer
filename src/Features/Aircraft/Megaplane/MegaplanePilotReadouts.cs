using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Megaplane
{
    internal sealed class MegaplanePilotReadouts : MonoBehaviour
    {
        private static readonly string[] Fields = { "speed", "heading", "altitude", "vertical" };
        private static readonly string[] Units = { " KM/H", "°", " M", " M/S" };
        private static readonly string[] Formats = { "0", "000", "0", "+0.0;-0.0;0.0" };
        private static readonly Color Ink = new Color(.57f, .82f, .86f);
        private static readonly Color[] HealthInk = { new Color(1f, .27f, .20f), new Color(1f, .65f, .24f), Ink };
        [SerializeField] private Aircraft aircraft;
        [SerializeField] private AeroPart bridge;
        [SerializeField] private TextMeshPro[] readouts;
        [SerializeField] private TextMeshPro[] podLenses;
        [SerializeField] private AeroPart[] pods;
        private readonly int[] last = new int[Fields.Length];
        private readonly int[] podStates = new int[8];
        private MegaplaneReactor reactor;
        private float nextSample;
        private bool powered;

        internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes, List<Renderer> cockpit, int layer)
        {
            if (GameManager.IsHeadless) return;
            TMP_FontAsset font = AvType.Face(AvFace.Mono);
            if (font == null) return;
            var mounts = new Transform[Fields.Length];
            for (int i = 0; i < mounts.Length; i++)
                if (!nodes.TryGetValue("FlightDeck_Readout_" + Fields[i], out mounts[i])) return;

            var instrument = mounts[0].gameObject.AddComponent<MegaplanePilotReadouts>();
            instrument.aircraft = aircraft;
            instrument.bridge = mounts[0].GetComponentInParent<AeroPart>(true);
            instrument.readouts = new TextMeshPro[mounts.Length];
            for (int i = 0; i < mounts.Length; i++)
                instrument.readouts[i] = MakeField(mounts[i], "GrozaReadout_" + Fields[i], font, 59f, 0f, layer, cockpit);

            instrument.podLenses = new TextMeshPro[instrument.podStates.Length];
            instrument.pods = new AeroPart[instrument.podStates.Length];
            for (int i = 0; i < instrument.pods.Length; i++)
            {
                bool port = i < 4;
                string pod = (port ? "L" : "R") + (i % 4 + 1);
                if (!nodes.TryGetValue("FlightDeck_PodLamp_" + pod, out Transform lens) ||
                    !nodes.TryGetValue("Pod_" + pod, out Transform engine)) continue;
                instrument.pods[i] = engine.GetComponentInParent<AeroPart>(true);
                // This is the sweep of the hood facet that carries the two banks.
                instrument.podLenses[i] = MakeField(lens, "GrozaPodLamp_" + pod, font, 16f, port ? -12.8f : 12.8f, layer, cockpit);
            }
        }

        private static TextMeshPro MakeField(Transform mount, string name, TMP_FontAsset font, float width,
            float yaw, int layer, List<Renderer> cockpit)
        {
            var pane = new GameObject(name, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
            var text = pane.GetComponent<TextMeshPro>();
            text.rectTransform.SetParent(mount, false);
            text.rectTransform.localScale = Vector3.one * .0012f;
            text.rectTransform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            text.rectTransform.sizeDelta = new Vector2(width, 16f);
            text.font = font;
            text.fontSize = 14f;
            text.isOrthographic = true;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.color = Ink;
            text.text = string.Empty;
            text.renderer.shadowCastingMode = ShadowCastingMode.Off;
            text.renderer.receiveShadows = false;
            text.renderer.enabled = false;
            cockpit.Add(text.renderer);
            return text;
        }

        private void Start() => reactor = aircraft.GetComponent<MegaplaneReactor>();

        private void LateUpdate()
        {
            if (!readouts[0].renderer.enabled || Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .12f;
            bool online = aircraft != null && aircraft.rb != null && !aircraft.disabled &&
                          bridge != null && !bridge.IsDetached() && (reactor == null || reactor.AvailablePower > .04f);
            if (online)
            {
                Write(0, Mathf.RoundToInt(aircraft.speed * 3.6f));
                Write(1, Mathf.RoundToInt(aircraft.transform.eulerAngles.y) % 360);
                Write(2, Mathf.RoundToInt(aircraft.GlobalPosition().y));
                Write(3, Mathf.RoundToInt(aircraft.rb.velocity.y * 10f));
                UpdatePodHealth();
            }
            else if (powered)
            {
                foreach (TextMeshPro text in readouts) text.text = string.Empty;
                foreach (TextMeshPro lens in podLenses)
                    if (lens != null) lens.text = string.Empty;
            }
            powered = online;
        }

        private void UpdatePodHealth()
        {
            for (int i = 0; i < podLenses.Length; i++)
            {
                if (podLenses[i] == null) continue;
                float health = MegaplaneFlight.PodHealth(pods[i]);
                int state = health <= 0f ? 0 : health < .99f ? 1 : 2;
                if (powered && state == podStates[i]) continue;
                podStates[i] = state;
                podLenses[i].text = (i % 4 + 1).ToString(CultureInfo.InvariantCulture);
                podLenses[i].color = HealthInk[state];
            }
        }

        private void Write(int index, int sample)
        {
            if (powered && sample == last[index]) return;
            last[index] = sample;
            float value = index == 3 ? sample / 10f : sample;
            readouts[index].text = value.ToString(Formats[index], CultureInfo.InvariantCulture) + Units[index];
        }
    }
}
