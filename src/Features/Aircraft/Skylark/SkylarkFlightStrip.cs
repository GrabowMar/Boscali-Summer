using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Skylark
{
    internal sealed class SkylarkFlightStrip : MonoBehaviour
    {
        private static Material glassMaterial, bezelMaterial;
        private static Mesh glassMesh;

        private static readonly Color Normal = new Color(.66f, .84f, .83f);
        private static readonly Color Standby = new Color(.63f, .72f, .76f);
        private static readonly Color Caution = new Color(1f, .68f, .31f);
        private static readonly string[] Headers = { "FLIGHT", "FANS DEG", "DRIVE / PACK", "C2 MAST" };

        [SerializeField] private Aircraft aircraft;
        [SerializeField] private UnitPart cockpit;
        [SerializeField] private MeshRenderer housing;
        [SerializeField] private TextMeshPro[] readouts;
        [SerializeField] private Transform batteryBar;
        [SerializeField] private MeshRenderer batteryBarRenderer;
        private MaterialPropertyBlock barBlock;
        private SkylarkFlightMode flight;
        private SkylarkDrive drive;
        private SkylarkMast mast;
        private float nextSample;
        private int angleShown = -1, chargeShown = -1, mastShown = -1;
        private string modeShown, driveShown;
        private bool dark, cautionShown;

        internal static void Install(Aircraft aircraft, UnitPart cockpit, Transform screen)
        {
            if (GameManager.IsHeadless || !screen.TryGetComponent(out MeshFilter screenMesh) || screenMesh.sharedMesh == null) return;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            TMP_FontAsset font = AvType.Face(AvFace.Mono);
            if (lit == null || font == null) return;

            Bounds bounds = screenMesh.sharedMesh.bounds;

            float size = bounds.size.x / .98139f;
            var panel = new GameObject("SkylarkFlightStrip", typeof(MeshFilter), typeof(MeshRenderer), typeof(SkylarkFlightStrip));
            Transform mount = panel.transform;
            mount.SetParent(screen, false);
            mount.SetLocalPositionAndRotation(bounds.center + new Vector3(0f, -.103f, -.196f) * size, Quaternion.LookRotation(new Vector3(0f, .848f, -.53f), new Vector3(0f, .53f, .848f)));
            mount.localScale = Vector3.one * (.92f * size);
            panel.GetComponent<MeshFilter>().sharedMesh = MakeGlass();
            var surface = panel.GetComponent<MeshRenderer>();
            if (glassMaterial == null) glassMaterial = Finish(lit, "Skylark anti-glare instrument glass", new Color(.018f, .029f, .033f), .55f);
            if (bezelMaterial == null) bezelMaterial = Finish(lit, "Skylark graphite bezel", new Color(.09f, .105f, .112f), .24f);
            surface.sharedMaterial = glassMaterial;
            surface.shadowCastingMode = ShadowCastingMode.Off;
            var bezel = new SkylarkMeshKit.Builder();
            bezel.Bezel(new Vector3(0f, 0f, -.0015f), new Vector2(.620f, .072f), new Vector2(.596f, .054f), .027f, .010f, .002f, 5);
            bezel.Attach("FlightStripBezel", mount, Vector3.zero, Quaternion.identity, Vector3.one,
                bezelMaterial, mount.gameObject.layer, castShadows: false);

            var strip = panel.GetComponent<SkylarkFlightStrip>();
            strip.aircraft = aircraft;
            strip.cockpit = cockpit;
            strip.housing = surface;
            strip.readouts = new TextMeshPro[Headers.Length];
            for (int i = 0; i < strip.readouts.Length; i++)
            {
                var field = new GameObject(Headers[i], typeof(RectTransform), typeof(TextMeshPro));
                var text = field.GetComponent<TextMeshPro>();
                text.rectTransform.SetParent(mount, false);
                text.rectTransform.localPosition = new Vector3((i - 1.5f) * .151f, .001f, -.013f);
                text.rectTransform.localScale = Vector3.one * .00155f;
                text.rectTransform.sizeDelta = new Vector2(94f, 38f);
                text.font = font;
                text.fontSize = 17f;
                text.isOrthographic = true;
                text.alignment = TextAlignmentOptions.Center;
                text.enableWordWrapping = false;
                text.color = Normal;
                text.text = string.Empty;
                text.renderer.shadowCastingMode = ShadowCastingMode.Off;
                strip.readouts[i] = text;
            }

            var trim = new SkylarkMeshKit.Builder();
            for (int d = 0; d < 3; d++)
                trim.Box(new Vector3((d - 1f) * .151f, 0f, -.0126f), new Vector3(.0022f, .048f, .002f));
            foreach (float cx in new[] { -.298f, .298f })
                foreach (float cy in new[] { -.024f, .024f })
                    trim.Cylinder(new Vector3(cx, cy, -.016f), new Vector3(cx, cy, -.013f), .004f, .004f, 12);
            trim.Attach("FlightStripTrim", mount, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, mount.gameObject.layer, castShadows: false);

            var barMesh = new SkylarkMeshKit.Builder();
            barMesh.Box(new Vector3(.052f, 0f, 0f), new Vector3(.104f, .0045f, .0018f));
            Transform bar = barMesh.Attach("FlightStripBattBar", mount, new Vector3(1.5f * .151f - .203f, -.0275f, -.0132f), Quaternion.identity, Vector3.one, SkylarkMeshKit.LampBase, mount.gameObject.layer, castShadows: false);
            strip.batteryBar = bar;
            strip.batteryBarRenderer = bar.GetComponent<MeshRenderer>();
        }

        private static Material Finish(Shader shader, string name, Color color, float smoothness)
        {
            var material = new Material(shader) { name = name, hideFlags = HideFlags.DontUnloadUnusedAsset };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            return material;
        }

        // Glass face only, set back 3 mm behind the bezel lip and a little larger than its opening; this renderer is the
        // strip's visibility probe, so it stays on the SkylarkFlightStrip object.
        private static Mesh MakeGlass()
        {
            if (glassMesh != null) return glassMesh;
            const float x = .301f, y = .029f, z = -.012f;
            glassMesh = new Mesh
            {
                name = "Skylark flight strip glass",
                hideFlags = HideFlags.DontUnloadUnusedAsset,
                vertices = new[] { new Vector3(-x, -y, z), new Vector3(x, -y, z), new Vector3(x, y, z), new Vector3(-x, y, z) },
                normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
                triangles = new[] { 0, 3, 2, 0, 2, 1 }
            };
            glassMesh.RecalculateTangents();
            return glassMesh;
        }

        private void Start()
        {
            if (aircraft == null) return;
            flight = aircraft.GetComponent<SkylarkFlightMode>();
            drive = aircraft.GetComponent<SkylarkDrive>();
            mast = aircraft.GetComponent<SkylarkMast>();
            barBlock = new MaterialPropertyBlock();
        }

        private void LateUpdate()
        {
            if (housing == null || !housing.enabled || Time.unscaledTime < nextSample) return;
            nextSample = Time.unscaledTime + .15f;
            bool offline = aircraft == null || cockpit == null || flight == null || drive == null || mast == null
                || aircraft.disabled || !aircraft.Ignition || cockpit.IsDetached();
            if (offline)
            {
                if (!dark)
                {
                    foreach (TextMeshPro readout in readouts) readout.text = string.Empty;
                    SkylarkMeshKit.SetLamp(batteryBarRenderer, barBlock, new Color(.03f, .04f, .04f), Color.black);
                }
                dark = true;
                return;
            }

            string modeText = flight.Holding ? "HOLD" : flight.DroneArmed ? "ARM" : SkylarkFlightMode.Name(flight.Mode);
            int angle = Mathf.RoundToInt(flight.Angle);
            int charge = Mathf.RoundToInt(drive.Charge * 100f);
            string power = drive.Electric ? "EV" : drive.Dry ? "DRY" : drive.Boost ? "BST" : "HYB";
            bool caution = drive.Boost || drive.Charge <= SkylarkDrive.Floor;
            int mastState = mast.Deployed ? 1 : 0;
            if (dark || modeShown != modeText) Write(0, modeText, Normal);
            if (dark || angleShown != angle) Write(1, angle.ToString("00"), Standby);
            if (dark || chargeShown != charge || driveShown != power || cautionShown != caution)
            {
                Write(2, power + " " + charge + "%", caution ? Caution : Normal);
                if (batteryBar != null)
                {
                    batteryBar.localScale = new Vector3(Mathf.Max(.04f, drive.Charge), 1f, 1f);
                    Color barColor = caution ? Caution : Normal;
                    SkylarkMeshKit.SetLamp(batteryBarRenderer, barBlock, barColor * .35f, barColor * .95f);
                }
            }
            if (dark || mastShown != mastState) Write(3, mast.Deployed ? "DEPLOYED" : "STOWED", mast.Deployed ? Caution : Standby);
            modeShown = modeText;
            angleShown = angle;
            chargeShown = charge;
            driveShown = power;
            mastShown = mastState;
            cautionShown = caution;
            dark = false;
        }

        private void Write(int index, string value, Color color)
        {
            readouts[index].color = color;
            readouts[index].text = "<size=62%>" + Headers[index] + "</size>\n" + value;
        }

    }
}
