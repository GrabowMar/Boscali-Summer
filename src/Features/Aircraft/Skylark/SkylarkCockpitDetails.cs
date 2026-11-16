using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Skylark
{
    internal sealed class SkylarkCockpitDetails : MonoBehaviour
    {
        // EV, coil, C2 and gear already show on the dial, charge bar, TX lamp and gear lamps, so the block keeps only these four.
        private static readonly string[] AnnunciatorLabels = { "BST", "BAT", "FUL", "CNP" };
        private static readonly string[] KeypadLegends = { "1", "2", "3", "CLR", "4", "5", "6", "ENT", "7", "8", "9", "0" };
        private static readonly Color LedOff = new Color(.04f, .05f, .055f);
        private static readonly Color LedGreen = new Color(.14f, .95f, .34f);
        private static readonly Color LedAmber = new Color(1f, .62f, .12f);
        private static readonly Color LedRed = new Color(1f, .18f, .14f);
        private static readonly Color LedCyan = new Color(.18f, .86f, 1f);
        private static readonly Color LegendOnLamp = new Color(.03f, .04f, .04f);
        private static readonly Color LegendPowered = new Color(.64f, .72f, .74f);
        private static readonly Color LegendDark = new Color(.45f, .50f, .52f);
        private static readonly Color KeyBacklight = new Color(.40f, .72f, .54f);

        // Faces the parts sit on: cheek plates stand 3 mm proud of the fascia, deck and wall plates stand proud of the pack surfaces.
        private const float CheekFace = -.003f, DeckFace = -.003f, WallFace = -.0045f;
        // Lower dash fascia under the display, fitted to the pack's bezel lip (Cockpit_Interior): the lip edge runs at y .15 from
        // z 1.81 at x .50 to 1.869 at x .30, and every facet slopes along FasciaSlope, parallel to the flight strip's back plane.
        private static readonly Vector3 FasciaSlope = new Vector3(0f, -.135f, -.0844f);
        private const float FasciaDepth = .13f, FasciaSkirt = -.05f;
        private static readonly Vector3 Eye = SkylarkCockpit.EyePoint;
        // Pack side-console decks (Cockpit_Interior): y = -.057 + (|x| - .44) * .25, the aft decks .008 higher; walls x = .597 - .125 (z - 1.22).
        private const float DeckRoll = 14.04f, WallYaw = 82.87f;

        [SerializeField] private Aircraft aircraft;
        [SerializeField] private UnitPart cockpitPart;
        [SerializeField] private Transform gearLever, modeSwitch, driveKnob, mastGuard, mastSwitch, armSwitch;
        [SerializeField] private Transform canopyLockHandle, thumbwheel, ecsToggle, navToggle, driveToggle, masterArmGuard, masterArmToggle;
        [SerializeField] private Transform pedalL, pedalR, pedalPlateL, pedalPlateR;
        [SerializeField] private Renderer gearKnobLed, hoverLed, landingLed, modeDrnLed, modePlnLed, c2TxLed, linkLed, coilReadyLed, coilLowLed;
        [SerializeField] private Renderer[] gearWheelLeds;
        [SerializeField] private Renderer[] coilChargeLeds;
        [SerializeField] private Renderer[] annunciatorLeds;
        [SerializeField] private Renderer[] legendLamps;
        [SerializeField] private TextMeshPro[] legendTexts;
        [SerializeField] private TextMeshPro[] keypadTexts;
        [SerializeField] private Light[] consoleFloods;
        private readonly List<Renderer> buildLamps = new List<Renderer>();
        private readonly List<TextMeshPro> buildLegends = new List<TextMeshPro>();
        private Dictionary<Renderer, TextMeshPro> lampLegends;
        private Vector3 pedalRestL, pedalRestR;
        private Quaternion plateRestL, plateRestR, thumbRest;
        private LandingGear[] gears;
        private NavLights navLights;
        private Renderer navSourceLens, landingLens;
        private Canopy canopy;
        private SkylarkFlightMode flight;
        private SkylarkDrive drive;
        private SkylarkMast mast;
        private SkylarkTurret turret;
        private ControlInputs inputs;
        private MaterialPropertyBlock mpb;
        private float gearPos, modePos, driveAngle, mastPos, armPos, canopyPos, shotFlash;
        private int lastShots = -1;
        private float nextSlow;
        private bool powered;

        internal static SkylarkCockpitDetails Install(Aircraft aircraft, UnitPart cockpitPart, Dictionary<string, Transform> nodes, int cockpitLayer)
        {
            Transform cockpitRoot = nodes["Cockpit"];
            float size = SkylarkTemplate.Scale / 1.15f;
            var host = new GameObject("SkylarkCockpitDetails") { layer = cockpitLayer };
            host.transform.SetParent(cockpitRoot, false);
            host.transform.SetPositionAndRotation(aircraft.transform.position, aircraft.transform.rotation);
            host.transform.localScale = Vector3.one * size;

            var details = host.AddComponent<SkylarkCockpitDetails>();
            details.aircraft = aircraft;
            details.cockpitPart = cockpitPart;
            details.BuildAll(aircraft, nodes, host.transform, cockpitLayer, size);
            return details;
        }

        private void BuildAll(Aircraft owner, Dictionary<string, Transform> nodes, Transform root, int layer, float size)
        {
            TMP_FontAsset font = AvType.Face(AvFace.Mono);

            BuildHud(root, layer);
            BuildFascia(root, layer);
            BuildLeftCheek(font, root, layer);
            BuildRightCheek(font, root, layer);
            BuildThrottleQuadrant(font, root, layer);
            BuildPedestal(font, root, layer);
            BuildLeftConsole(font, root, layer);
            BuildRightConsole(font, root, layer);

            Transform eject = Frame("EjectionHandle", root, new Vector3(0f, -.365f, 1.38f), Quaternion.Euler(-20f, 0f, 0f), layer);
            var ejYel = new SkylarkMeshKit.Builder();
            ejYel.HollowRing(Vector3.zero, Vector3.right, .032f, .044f, .016f, 24);
            ejYel.Attach("EjectPullLoop", eject, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HazardYellow, layer, false);
            var ejBlk = new SkylarkMeshKit.Builder();
            ejBlk.Box(new Vector3(0f, .036f, 0f), new Vector3(.018f, .014f, .022f));
            ejBlk.Box(new Vector3(0f, -.036f, 0f), new Vector3(.018f, .014f, .022f));
            ejBlk.Attach("EjectPullStripes", eject, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer, false);

            // The pilot rig rests its ankles at z 1.70, y -.53, x +-.14, so the pedals stand 13 cm ahead of them (toe reach) at x +-.15.
            // Rails sit on feet down to the footwell floor (y = -.603 + (z - 1.735) * .078) instead of hanging above it.
            var rails = new SkylarkMeshKit.Builder();
            var railFeet = new SkylarkMeshKit.Builder();
            foreach (float sx in new[] { -.15f, .15f })
                foreach (float rx in new[] { sx - .04f, sx + .04f })
                {
                    rails.Cylinder(new Vector3(rx, -.52f, 1.68f), new Vector3(rx, -.52f, 1.98f), .009f, .009f, 12);
                    railFeet.Box(new Vector3(rx, -.5645f, 1.695f), new Vector3(.022f, .089f, .02f));
                    railFeet.Box(new Vector3(rx, -.554f, 1.965f), new Vector3(.022f, .068f, .02f));
                }
            rails.Attach("PedalRails", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer, false);
            railFeet.Attach("PedalRailFeet", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);

            (Transform carriage, Transform plate) BuildPedal(string name, float sx)
            {
                Transform carriage = Frame(name + "Carriage", root, new Vector3(sx, -.51f, 1.83f), Quaternion.identity, layer);
                var cMesh = new SkylarkMeshKit.Builder();
                cMesh.Box(new Vector3(0f, .0125f, 0f), new Vector3(.096f, .028f, .06f));
                cMesh.Attach(name + "Base", carriage, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
                Transform plate = Frame(name + "Plate", carriage, new Vector3(0f, .0305f, 0f), Quaternion.Euler(-16f, 0f, 0f), layer);
                var pMesh = new SkylarkMeshKit.Builder();
                pMesh.Box(new Vector3(0f, .055f, 0f), new Vector3(.10f, .11f, .014f));
                pMesh.Box(new Vector3(0f, .005f, -.016f), new Vector3(.10f, .016f, .030f));
                pMesh.Attach(name + "Face", plate, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer, false);
                return (carriage, plate);
            }
            (pedalL, pedalPlateL) = BuildPedal("RudderPedalL", -.15f);
            (pedalR, pedalPlateR) = BuildPedal("RudderPedalR", .15f);

            if (nodes.TryGetValue("Throttle", out Transform throttleNode))
            {
                thumbwheel = new GameObject("ThrottleFanThumbwheel") { layer = layer }.transform;
                thumbwheel.SetParent(throttleNode, false);
                thumbwheel.SetLocalPositionAndRotation(new Vector3(-.02f, .02f, .09f), Quaternion.identity);
                var wheelMesh = new SkylarkMeshKit.Builder();
                wheelMesh.Cylinder(new Vector3(-.012f, 0f, 0f), new Vector3(.012f, 0f, 0f), .016f, .016f, 20);
                wheelMesh.Box(new Vector3(0f, .014f, 0f), new Vector3(.014f, .010f, .006f));
                wheelMesh.Attach("ThumbwheelGrip", thumbwheel, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
            }

            if (nodes.TryGetValue("Canopy_Frame_Int", out Transform bowInt))
            {
                Transform bowFrame = new GameObject("SkylarkBowDetails") { layer = layer }.transform;
                bowFrame.SetParent(bowInt, false);
                bowFrame.SetPositionAndRotation(owner.transform.position, owner.transform.rotation);
                bowFrame.localScale = Vector3.one * size;

                var bowKit = new SkylarkMeshKit.Builder();
                foreach (float hx in new[] { -.49f, .49f })
                {
                    bowKit.Cylinder(new Vector3(hx, .42f, 1.38f), new Vector3(hx, .42f, 1.56f), .011f, .011f, 12);
                    bowKit.Box(new Vector3(hx, .39f, 1.38f), new Vector3(.024f, .045f, .022f));
                    bowKit.Box(new Vector3(hx, .39f, 1.56f), new Vector3(.024f, .045f, .022f));
                    bowKit.Box(new Vector3(hx * 1.06f, .29f, 1.15f), new Vector3(.022f, .028f, .042f));
                }
                // Matte black: in metal the grab bars caught sky and flood highlights and became the brightest thing in the cockpit.
                bowKit.Attach("CanopyBowHardware", bowFrame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer, false);
            }

            // Dim warm floods: one per side console and one under the glareshield over the fascia and knee well, so the dash keeps
            // its shape at night instead of leaving the lit plates floating in black.
            // The centre one sits under the glareshield lip, below the HUD lens, so the lens shows no hot spot from it.
            Vector3[] floodAt = { new Vector3(-.30f, .16f, 1.46f), new Vector3(.30f, .16f, 1.46f), new Vector3(0f, .10f, 1.58f) };
            consoleFloods = new Light[floodAt.Length];
            for (int i = 0; i < floodAt.Length; i++)
            {
                var lgo = new GameObject("SkylarkConsoleFlood_" + i) { layer = layer };
                lgo.transform.SetParent(root, false);
                lgo.transform.localPosition = floodAt[i];
                Light flood = lgo.AddComponent<Light>();
                flood.type = LightType.Point;
                flood.range = .75f * size;
                flood.color = new Color(1f, .58f, .42f);
                flood.intensity = i < 2 ? .14f : .05f; // the centre one is only ~.2 from the fascia
                flood.shadows = LightShadows.None;
                flood.cullingMask = 1 << layer;
                flood.enabled = false;
                consoleFloods[i] = flood;
            }

            legendLamps = buildLamps.ToArray();
            legendTexts = buildLegends.ToArray();
        }

        private static void BuildHud(Transform root, int layer)
        {
            Transform hud = Frame("HudProjector", root, new Vector3(0f, .435f, 2.09f), Quaternion.Euler(12f, 0f, 0f), layer);
            // Combiner like the base-game jets: a low projector body sunk into the glareshield and .18 of glass raked 25 deg aft, carried
            // on two thin posts so the over-nose view stays open under it. From the eye (SkylarkCockpit.EyePoint) the glass spans about
            // -8..+4 deg, so the boresight sits in its upper third.
            const float glassH = .18f, glassLift = .11f, bodyTop = .030f, chamfer = .012f;
            Quaternion rake = Quaternion.Euler(-25f, 0f, 0f);
            Vector3 glassUp = rake * Vector3.up;
            Vector3 glassBase = new Vector3(0f, .008f, .010f);
            Vector3 glassCentre = glassBase + glassUp * (glassLift + glassH * .5f);

            // Body -z (toward the pilot) gets a chamfered top edge; the posts start inside it.
            var hudBox = new SkylarkMeshKit.Builder();
            hudBox.Box(new Vector3(0f, (bodyTop - chamfer - .018f) * .5f, 0f), new Vector3(.236f, bodyTop - chamfer + .018f, .11f));
            hudBox.Slab(new Vector3(-.118f, bodyTop - chamfer, -.055f), new Vector3(-.118f, bodyTop - chamfer, .055f),
                new Vector3(-.118f, bodyTop, .055f), new Vector3(-.118f, bodyTop, -.055f + chamfer), new Vector3(.236f, 0f, 0f));
            float postLen = glassLift + glassH;
            foreach (float cx in new[] { -.103f, .103f })
                hudBox.Box(glassBase + glassUp * (postLen * .5f) + new Vector3(cx, 0f, 0f), new Vector3(.008f, postLen + .006f, .012f), rake);
            hudBox.Box(glassCentre + glassUp * (glassH * .5f + .002f), new Vector3(.214f, .005f, .009f), rake);
            hudBox.Box(glassCentre - glassUp * (glassH * .5f + .002f), new Vector3(.214f, .005f, .009f), rake);
            hudBox.FaceUvs();
            hudBox.Attach("HudCollimatorBody", hud, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer, false);

            var hudLens = new SkylarkMeshKit.Builder();
            hudLens.Cylinder(new Vector3(0f, bodyTop - .002f, .018f), new Vector3(0f, bodyTop + .002f, .018f), .034f, .034f, 24);
            hudLens.Attach("HudCombinerLens", hud, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Optical, layer, false);
            var glass = new SkylarkMeshKit.Builder();
            glass.Box(glassCentre, new Vector3(.196f, glassH, .004f), rake);
            glass.Attach("HudCombinerGlass", hud, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HudGlass, layer, false);
            // Faint green edge light along the glass foot, so the combiner reads as glass and not an empty frame.
            var edge = new SkylarkMeshKit.Builder();
            edge.Box(glassCentre - glassUp * (glassH * .5f - .002f), new Vector3(.196f, .003f, .005f), rake);
            Renderer edgeLit = edge.Attach("HudCombinerEdge", hud, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.LampBase, layer, false).GetComponent<Renderer>();
            SkylarkMeshKit.SetLamp(edgeLit, new MaterialPropertyBlock(), new Color(.05f, .12f, .08f), new Color(.10f, .55f, .30f));

            var hudKnobs = new SkylarkMeshKit.Builder();
            hudKnobs.Cylinder(new Vector3(-.131f, .004f, -.03f), new Vector3(-.118f, .004f, -.03f), .009f, .009f, 16);
            hudKnobs.Cylinder(new Vector3(.118f, .004f, -.03f), new Vector3(.131f, .004f, -.03f), .009f, .009f, 16);
            // Cooling vents across the body top, either side of the projector lens.
            for (int i = 0; i < 4; i++)
                foreach (float vx in new[] { -1f, 1f })
                    hudKnobs.Box(new Vector3(vx * (.056f + i * .012f), bodyTop + .0004f, .012f), new Vector3(.005f, .001f, .056f));
            hudKnobs.Attach("HudKnobs", hud, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer, false);
        }

        private static Vector3 CheekTopOut(float side) => new Vector3(side * .50f, .15f, 1.81f);
        private static Vector3 CheekTopIn(float side) => new Vector3(side * .30f, .15f, 1.869f);

        // The fascia closes the gap between the bezel lip and the knee blocks: a centre facet behind the flight strip and a cheek
        // facet each side that turns toward the pilot, with a skirt down into the knee block. Hidden faces run inside the pack dash.
        // A lower skirt under the centre facet is the knee well's back wall, joined to the cheek skirts in one plane.
        // Every facet maps the DashTrim panel border, which draws the panel lines along the facet joins.
        private static void BuildFascia(Transform root, int layer)
        {
            var body = new SkylarkMeshKit.Builder();
            Vector3 back = new Vector3(0f, 0f, FasciaDepth);
            foreach (float side in new[] { -1f, 1f })
            {
                Vector3 to = CheekTopOut(side), ti = CheekTopIn(side), bo = to + FasciaSlope, bi = ti + FasciaSlope;
                body.Slab(to, ti, bi, bo, back);
                body.Slab(bo, bi, new Vector3(bi.x, FasciaSkirt, bi.z), new Vector3(bo.x, FasciaSkirt, bo.z), back);
            }
            Vector3 tl = CheekTopIn(-1f), tr = CheekTopIn(1f);
            Vector3 bl = tl + FasciaSlope, br = tr + FasciaSlope;
            body.Slab(tl, tr, br, bl, back);
            body.Slab(bl, br, new Vector3(br.x, FasciaSkirt, br.z), new Vector3(bl.x, FasciaSkirt, bl.z), back);
            body.FaceUvs();
            body.Attach("DashFascia", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DashTrim, layer);
        }

        // Cheek frame: origin on the facet centre, local -z toward the pilot, local y up the slope, local x to the pilot's right.
        private static Panel CheekPanel(string name, Transform root, float side, int layer)
        {
            Vector3 to = CheekTopOut(side), ti = CheekTopIn(side), bo = to + FasciaSlope, bi = ti + FasciaSlope;
            Vector3 centre = (to + ti + bo + bi) * .25f;
            Vector3 normal = Vector3.Cross(ti - to, bo - to).normalized;
            if (Vector3.Dot(normal, Eye - centre) < 0f) normal = -normal;
            Quaternion facing = Quaternion.LookRotation(-normal, -FasciaSlope.normalized);
            // The bezel's corner post overhangs the facet's top outboard corner, so the plate sits 2 cm inboard and 1.2 cm down.
            Vector3 inset = facing * new Vector3(-side * .020f, -.012f, 0f);
            Transform frame = Frame(name, root, centre + inset, facing, layer);
            var panel = new Panel(name, frame, CheekFace, layer);
            const float w = .152f, h = .112f, rim = .006f;
            panel.Plate(w, h, .001f);
            // Raised surround in the fascia finish, so the plate reads as a switch panel set into the dash.
            var surround = new SkylarkMeshKit.Builder();
            surround.Box(new Vector3(0f, (h + rim) * .5f, -.0035f), new Vector3(w + 2f * rim, rim, .007f));
            surround.Box(new Vector3(0f, -(h + rim) * .5f, -.0035f), new Vector3(w + 2f * rim, rim, .007f));
            surround.Box(new Vector3(-(w + rim) * .5f, 0f, -.0035f), new Vector3(rim, h, .007f));
            surround.Box(new Vector3((w + rim) * .5f, 0f, -.0035f), new Vector3(rim, h, .007f));
            surround.Attach(name + "Surround", frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DashTrim, layer);
            return panel;
        }

        // Left cheek: gear handle with its N/L/R lamps, landing-light and hover lamps, the vector-mode toggle and the drive dial.
        private void BuildLeftCheek(TMP_FontAsset font, Transform root, int layer)
        {
            Panel panel = CheekPanel("LeftCheekPanel", root, -1f, layer);
            Transform frame = panel.Frame;
            float f = panel.Face;

            // Gear handle in a gated slot (UP above, DN below): a short chrome lever ending in a dull off-white wheel; only the small
            // red lens in its hub lights, while the gear is in transit. Short and inboard so the wheel stays over the plate from the eye.
            const float gx = -.045f;
            panel.Black.Box(new Vector3(gx, 0f, f - .0003f), new Vector3(.007f, .058f, .001f));
            foreach (float rx in new[] { -.0065f, .0065f })
                panel.Hardware.Box(new Vector3(gx + rx, 0f, f - .003f), new Vector3(.004f, .062f, .006f));
            gearLever = Frame("GearHandle", frame, new Vector3(gx, .000f, f - .003f), Quaternion.identity, layer);
            var leverMesh = new SkylarkMeshKit.Builder();
            leverMesh.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.025f), .0045f, .0045f, 12);
            leverMesh.Attach("GearShaft", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, layer);
            var wheel = new SkylarkMeshKit.Builder();
            wheel.HollowRing(new Vector3(0f, 0f, -.031f), Vector3.forward, .006f, .012f, .010f, 20);
            wheel.Attach("GearWheel", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HandleWhite, layer);
            var hub = new SkylarkMeshKit.Builder();
            hub.Cylinder(new Vector3(0f, 0f, -.025f), new Vector3(0f, 0f, -.0345f), .0065f, .0065f, 20);
            hub.Attach("GearWheelHub", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer);
            var lamp = new SkylarkMeshKit.Builder();
            lamp.Cylinder(new Vector3(0f, 0f, -.0343f), new Vector3(0f, 0f, -.0357f), .0045f, .0045f, 16);
            gearKnobLed = lamp.Attach("GearKnob", gearLever, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.LampBase, layer, false).GetComponent<Renderer>();
            panel.Caption(font, "UP", new Vector2(gx, .040f), .00055f);
            panel.Caption(font, "DN", new Vector2(gx, -.040f), .00055f);

            gearWheelLeds = new Renderer[3];
            Vector2[] wheelAt = { new Vector2(-.020f, .029f), new Vector2(-.027f, .015f), new Vector2(-.013f, .015f) };
            string[] wheelNames = { "N", "L", "R" };
            for (int i = 0; i < 3; i++)
                gearWheelLeds[i] = MakeLed("GearLed_" + i, panel, wheelAt[i], new Vector2(.012f, .010f), font, wheelNames[i], .00050f);
            landingLed = MakeLed("LandingLightLed", panel, new Vector2(-.020f, -.010f), new Vector2(.022f, .011f), font, "LDG", .00050f);
            hoverLed = MakeLed("HoverLed", panel, new Vector2(-.020f, -.028f), new Vector2(.022f, .011f), font, "HVR", .00050f);
            panel.Hardware.Box(new Vector3(.002f, 0f, f - .0005f), new Vector3(.0015f, .096f, .001f));

            // Vector mode: the bat stands up for PLANE and down for DRONE, so the PLN lamp sits above it and DRN below.
            modeSwitch = MakeToggle("ModeSwitch", panel, new Vector2(.019f, .004f));
            modePlnLed = MakeLed("ModePlnLed", panel, new Vector2(.019f, .029f), new Vector2(.020f, .010f), font, "PLN", .00048f);
            modeDrnLed = MakeLed("ModeDrnLed", panel, new Vector2(.019f, -.021f), new Vector2(.020f, .010f), font, "DRN", .00048f);

            driveKnob = Frame("DriveDial", frame, new Vector3(.052f, .000f, f + .0005f), Quaternion.identity, layer);
            var dialMesh = new SkylarkMeshKit.Builder();
            dialMesh.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.018f), .016f, .014f, 20);
            dialMesh.Attach("DriveDialKnob", driveKnob, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer);
            var dialMark = new SkylarkMeshKit.Builder();
            dialMark.Box(new Vector3(0f, .008f, -.0185f), new Vector3(.003f, .012f, .002f));
            dialMark.Attach("DriveDialPointer", driveKnob, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleWhite, layer, false);

            panel.Caption(font, "GEAR", new Vector2(-.022f, .047f), .00072f);
            panel.Caption(font, "VEC", new Vector2(.019f, -.045f), .00072f);
            panel.Caption(font, "DRIVE", new Vector2(.052f, -.045f), .00066f);
            panel.Caption(font, "AUTO", new Vector2(.036f, .022f), .00048f);
            panel.Caption(font, "EV", new Vector2(.052f, .029f), .00048f);
            panel.Caption(font, "HYB", new Vector2(.069f, .022f), .00048f);
            panel.Finish();
        }

        // Right cheek: weapon arm toggle and coil charge bar, the guarded C2 mast switch with its TX lamp, and the annunciator block.
        private void BuildRightCheek(TMP_FontAsset font, Transform root, int layer)
        {
            Panel panel = CheekPanel("RightCheekPanel", root, 1f, layer);

            armSwitch = MakeToggle("HalberdArmSwitch", panel, new Vector2(-.060f, .018f));
            // Coil charge bar: five segments in one dark bezel.
            panel.Black.Box(new Vector3(-.021f, .018f, panel.Face - .0006f), new Vector3(.054f, .021f, .0012f));
            coilChargeLeds = new Renderer[5];
            for (int i = 0; i < 5; i++)
                coilChargeLeds[i] = MakeLed("CoilCapLed_" + i, panel, new Vector2(-.040f + i * .0095f, .018f), new Vector2(.0078f, .013f));
            panel.Caption(font, "ARM", new Vector2(-.060f, .045f), .00072f);
            panel.Caption(font, "COIL CHG", new Vector2(-.021f, .045f), .00066f);

            mastSwitch = MakeToggle("C2MastSwitch", panel, new Vector2(.032f, .014f));
            mastGuard = MakeGuard("C2MastGuard", panel, new Vector2(.032f, .014f), SkylarkMeshKit.SwitchRed);
            c2TxLed = MakeLed("C2TxLed", panel, new Vector2(.061f, .014f), new Vector2(.018f, .011f), font, "TX", .00050f);
            panel.Caption(font, "C2 MAST", new Vector2(.046f, .045f), .00066f);

            annunciatorLeds = new Renderer[AnnunciatorLabels.Length];
            for (int i = 0; i < AnnunciatorLabels.Length; i++)
                annunciatorLeds[i] = MakeLed("Ann_" + AnnunciatorLabels[i], panel, new Vector2(-.054f + i * .036f, -.033f), new Vector2(.032f, .018f),
                    font, AnnunciatorLabels[i], .00072f);
            panel.Hardware.Box(new Vector3(0f, -.011f, panel.Face - .0005f), new Vector3(.140f, .0015f, .001f));
            panel.Finish();
        }

        // Throttle quadrant over the lever's whole travel (rest z 1.22-1.28 after Refit's -.08 shift, full 1.38-1.44): the pack's
        // base block is only z 1.30-1.39, so without it the lever foot pierces the deck at both ends of the slot.
        private static void BuildThrottleQuadrant(TMP_FontAsset font, Transform root, int layer)
        {
            Transform quad = Frame("ThrottleQuadrant", root, new Vector3(-.4725f, -.012f, 1.33f), Quaternion.Euler(90f, 0f, 0f), layer);
            var panel = new Panel("ThrottleQuadrant", quad, 0f, layer);
            var housing = new SkylarkMeshKit.Builder();
            housing.Box(new Vector3(0f, 0f, .024f), new Vector3(.134f, .28f, .048f));
            housing.Attach("ThrottleQuadrantHousing", quad, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer);
            // Slot along the lever line (x -.448) with brush strips either side; tick marks at idle, mid and full travel.
            panel.Black.Box(new Vector3(.0245f, 0f, -.0004f), new Vector3(.012f, .25f, .001f));
            panel.Hardware.Box(new Vector3(.0165f, 0f, -.0008f), new Vector3(.004f, .25f, .0016f));
            panel.Hardware.Box(new Vector3(.0325f, 0f, -.0008f), new Vector3(.004f, .25f, .0016f));
            foreach (float tick in new[] { -.078f, .002f, .082f })
                panel.White.Box(new Vector3(-.012f, tick, -.0006f), new Vector3(.018f, .0025f, .0012f));
            panel.Caption(font, "IDLE", new Vector2(-.040f, -.078f), .00045f);
            panel.Caption(font, "MAX", new Vector2(-.040f, .082f), .00045f);
            panel.Caption(font, "THR", new Vector2(-.040f, .002f), .00045f);
            panel.Finish();
        }

        private void BuildPedestal(TMP_FontAsset font, Transform root, int layer)
        {
            Transform ped = Frame("CenterPedestal", root, new Vector3(0f, -.175f, 1.63f), Quaternion.Euler(38f, 0f, 0f), layer);
            var pedBox = new SkylarkMeshKit.Builder();
            pedBox.Box(Vector3.zero, new Vector3(.18f, .24f, .08f));
            pedBox.Attach("PedestalHousing", ped, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer);
            // Stem from the housing underside to the floor (-.611 at z 1.6), so the pedestal no longer floats between the knees.
            var stem = new SkylarkMeshKit.Builder();
            stem.Box(new Vector3(0f, -.4275f, 1.595f), new Vector3(.10f, .375f, .06f));
            stem.Attach("PedestalStem", root, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleDark, layer);

            // Data-entry keypad: unlit black stepped caps; only the legends are backlit, dimly, when the jet has power.
            var keys = new SkylarkMeshKit.Builder();
            keypadTexts = new TextMeshPro[KeypadLegends.Length];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 4; c++)
                {
                    var at = new Vector3((c - 1.5f) * .028f, .055f - r * .025f, 0f);
                    keys.Box(at + new Vector3(0f, 0f, -.0415f), new Vector3(.019f, .016f, .003f));
                    keys.Box(at + new Vector3(0f, 0f, -.04425f), new Vector3(.016f, .013f, .0025f));
                    keypadTexts[r * 4 + c] = AddCaption(font, ped, KeypadLegends[r * 4 + c], at + new Vector3(0f, 0f, -.0460f), .00050f, layer);
                }
            keys.Attach("UfcKeys", ped, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, layer);

            var tHandle = new SkylarkMeshKit.Builder();
            tHandle.Cylinder(new Vector3(.055f, -.05f, -.042f), new Vector3(.055f, -.05f, -.068f), .005f, .005f, 12);
            tHandle.Box(new Vector3(.055f, -.05f, -.072f), new Vector3(.042f, .012f, .012f));
            tHandle.Attach("EmergencyGearHandle", ped, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HazardYellow, layer);
        }

        // Left (throttle) console: plates on the deck band |x| .40-.545, clear of the throttle base (x -.542..-.405, z 1.30-1.39),
        // the throttle rod (z up to 1.445 at full travel) and the grip (above y .05).
        private void BuildLeftConsole(TMP_FontAsset font, Transform root, int layer)
        {
            const float side = -1f, across = .4725f;

            Panel lights = DeckPanel("ConsoleLights", root, side, across, .90f, true, .140f, .110f, layer);
            navToggle = MakeToggle("NavLightsToggle", lights, new Vector2(-.045f, .008f));
            MakeToggle("StrobeToggle", lights, new Vector2(-.015f, .008f)).localRotation = Quaternion.Euler(-24f, 0f, 0f);
            MakeToggle("FloodToggle", lights, new Vector2(.015f, .008f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
            Knob(lights, new Vector2(.050f, .006f), .010f);
            lights.Caption(font, "LIGHTS", new Vector2(0f, .042f), .00060f);
            lights.Caption(font, "NAV", new Vector2(-.045f, -.022f), .00038f);
            lights.Caption(font, "STRB", new Vector2(-.015f, -.022f), .00038f);
            lights.Caption(font, "FLOOD", new Vector2(.015f, -.022f), .00038f);
            lights.Caption(font, "PNL", new Vector2(.050f, -.022f), .00038f);
            lights.Finish();

            Panel fans = DeckPanel("ConsoleFans", root, side, across, 1.05f, true, .140f, .100f, layer);
            string[] fanNames = { "FL", "FR", "RL", "RR" };
            for (int i = 0; i < 4; i++)
            {
                float x = -.048f + i * .032f;
                MakeToggle("FanToggle" + fanNames[i], fans, new Vector2(x, 0f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
                fans.Caption(font, fanNames[i], new Vector2(x, -.026f), .00040f);
            }
            for (int i = 0; i < 5; i++)
                fans.Hardware.Box(new Vector3(-.064f + i * .032f, 0f, fans.Face - .009f), new Vector3(.002f, .026f, .019f));
            fans.Caption(font, "FANS", new Vector2(0f, .036f), .00060f);
            fans.Finish();

            // Forward of the throttle: the deck carries a 5 mm pad up to z 1.49 and an edge lip at x -.54, z 1.59-1.61; plates fit around both.
            Panel display = DeckPanel("ConsoleDisplay", root, side, across, 1.535f, false, .140f, .060f, layer);
            Knob(display, new Vector2(-.050f, -.004f), .009f);
            Knob(display, new Vector2(.005f, -.004f), .009f);
            display.Caption(font, "DISPLAY", new Vector2(-.020f, .019f), .00045f);
            display.Caption(font, "HUD", new Vector2(-.028f, -.004f), .00038f);
            display.Caption(font, "MFD", new Vector2(.027f, -.004f), .00038f);
            display.Finish();

            Panel driveDeck = DeckPanel("ConsoleDrive", root, side, .4625f, 1.62f, false, .120f, .100f, layer);
            driveToggle = MakeToggle("DriveModeToggle", driveDeck, new Vector2(-.045f, .006f));
            ecsToggle = MakeToggle("EcsToggle", driveDeck, new Vector2(-.012f, .006f));
            MakeToggle("CoilPrechargeToggle", driveDeck, new Vector2(.030f, .006f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
            MakeGuard("CoilPrechargeGuard", driveDeck, new Vector2(.030f, .006f), SkylarkMeshKit.HazardYellow);
            driveDeck.Caption(font, "DRIVE", new Vector2(0f, .038f), .00060f);
            driveDeck.Caption(font, "EV/HYB", new Vector2(-.045f, -.024f), .00038f);
            driveDeck.Caption(font, "ECS", new Vector2(-.012f, -.024f), .00038f);
            driveDeck.Caption(font, "COIL", new Vector2(.030f, -.024f), .00038f);
            driveDeck.Finish();

            // Canopy lock: a fore-aft lever on the outboard deck edge aft of the throttle base; it lifts its front end when the canopy opens.
            float lockAcross = .556f;
            Transform lockFrame = Frame("CanopyLock", root, new Vector3(side * lockAcross, -.057f + (lockAcross - .44f) * .25f, 1.17f),
                Quaternion.Euler(0f, 0f, side * DeckRoll) * Quaternion.Euler(90f, 0f, 0f), layer);
            var hinge = new SkylarkMeshKit.Builder();
            hinge.Box(new Vector3(0f, 0f, -.006f), new Vector3(.020f, .016f, .013f));
            hinge.Attach("CanopyLockHinge", lockFrame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, layer, false);
            canopyLockHandle = Frame("CanopyLockHandle", lockFrame, Vector3.zero, Quaternion.identity, layer);
            var lockMesh = new SkylarkMeshKit.Builder();
            lockMesh.Box(new Vector3(0f, .045f, -.007f), new Vector3(.012f, .09f, .014f));
            lockMesh.Box(new Vector3(0f, .085f, -.009f), new Vector3(.018f, .016f, .018f));
            lockMesh.Attach("CanopyLockBar", canopyLockHandle, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.HazardYellow, layer, false);

            // Wall plates fill the frame bay between the pack's wall ribs at z 1.24-1.26 and 1.59-1.61.
            Panel breakers = WallPanel("WallBreakers", root, side, 1.425f, .09f, .29f, .12f, layer);
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 6; c++)
                    Breaker(breakers, new Vector2(-.1125f + c * .045f, .018f - r * .040f));
            breakers.Caption(font, "CIRCUIT BREAKERS", new Vector2(0f, .048f), .00060f);
            breakers.Finish();
        }

        // Right (stick) console: deck band |x| .44-.545 outboard of the arm rest (x .34-.43, z .96-1.36);
        // the ARM plate keeps x > .473, clear of the stick base (x .343-.456, z 1.49-1.59), and stands 9 mm proud over the deck's 5 mm pad there.
        private void BuildRightConsole(TMP_FontAsset font, Transform root, int layer)
        {
            const float side = 1f, across = .4925f;

            Panel gear = DeckPanel("ConsoleGear", root, side, across, .84f, true, .100f, .110f, layer);
            MakeToggle("SteerToggle", gear, new Vector2(-.022f, .008f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
            MakeToggle("ParkBrakeToggle", gear, new Vector2(.022f, .008f)).localRotation = Quaternion.Euler(-24f, 0f, 0f);
            gear.Caption(font, "GEAR", new Vector2(0f, .040f), .00060f);
            gear.Caption(font, "STEER", new Vector2(-.022f, -.022f), .00038f);
            gear.Caption(font, "BRAKE", new Vector2(.022f, -.022f), .00038f);
            gear.Finish();

            Panel elec = DeckPanel("ConsoleElec", root, side, across, .975f, true, .100f, .100f, layer);
            string[] elecNames = { "BATT", "GEN", "BUS" };
            for (int i = 0; i < 3; i++)
            {
                MakeToggle("Elec" + elecNames[i] + "Toggle", elec, new Vector2(-.030f + i * .030f, .006f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
                elec.Caption(font, elecNames[i], new Vector2(-.030f + i * .030f, -.022f), .00038f);
            }
            elec.Caption(font, "ELEC", new Vector2(0f, .036f), .00060f);
            elec.Finish();

            Panel coil = DeckPanel("ConsoleCoil", root, side, across, 1.25f, false, .100f, .220f, layer);
            MakeToggle("CoilChargeToggle", coil, new Vector2(-.020f, .045f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
            MakeGuard("CoilChargeGuard", coil, new Vector2(-.020f, .045f), SkylarkMeshKit.HazardYellow);
            MakeToggle("CoilDumpToggle", coil, new Vector2(.022f, .045f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
            MakeGuard("CoilDumpGuard", coil, new Vector2(.022f, .045f), SkylarkMeshKit.SwitchRed);
            Knob(coil, new Vector2(0f, -.020f), .012f);
            coilReadyLed = MakeLed("CoilReadyLed", coil, new Vector2(-.018f, -.075f), new Vector2(.018f, .009f), font, "RDY", .00030f);
            coilLowLed = MakeLed("CoilLowLed", coil, new Vector2(.018f, -.075f), new Vector2(.018f, .009f), font, "LOW", .00030f);
            coil.Caption(font, "COIL", new Vector2(0f, .095f), .00060f);
            coil.Caption(font, "CHG", new Vector2(-.020f, .014f), .00038f);
            coil.Caption(font, "DUMP", new Vector2(.022f, .014f), .00038f);
            coil.Caption(font, "RATE", new Vector2(0f, -.045f), .00038f);
            coil.Finish();

            Panel arm = DeckPanel("ConsoleArm", root, side, .505f, 1.54f, false, .066f, .220f, layer, .006f);
            masterArmToggle = MakeToggle("MasterArmToggle", arm, new Vector2(0f, .050f));
            masterArmGuard = MakeGuard("MasterArmGuard", arm, new Vector2(0f, .050f), SkylarkMeshKit.SwitchRed);
            MakeToggle("JettisonToggle", arm, new Vector2(0f, -.035f)).localRotation = Quaternion.Euler(26f, 0f, 0f);
            MakeGuard("JettisonGuard", arm, new Vector2(0f, -.035f), SkylarkMeshKit.HazardYellow);
            arm.Caption(font, "ARM", new Vector2(0f, .095f), .00060f);
            arm.Caption(font, "MASTER", new Vector2(0f, .020f), .00038f);
            arm.Caption(font, "JETT", new Vector2(0f, -.065f), .00038f);
            arm.Finish();

            Panel link = WallPanel("WallC2Link", root, side, 1.425f, .09f, .26f, .10f, layer);
            Knob(link, new Vector2(-.090f, -.004f), .013f);
            Knob(link, new Vector2(-.045f, -.004f), .013f);
            MakeToggle("C2XmitToggle", link, new Vector2(.010f, -.004f)).localRotation = Quaternion.Euler(24f, 0f, 0f);
            MakeToggle("C2SquelchToggle", link, new Vector2(.045f, -.004f)).localRotation = Quaternion.Euler(-24f, 0f, 0f);
            linkLed = MakeLed("C2LinkLed", link, new Vector2(.095f, -.004f), new Vector2(.022f, .012f), font, "LINK", .00038f);
            link.Caption(font, "C2 LINK", new Vector2(0f, .038f), .00060f);
            link.Caption(font, "CHAN", new Vector2(-.090f, -.034f), .00038f);
            link.Caption(font, "VOL", new Vector2(-.045f, -.034f), .00038f);
            link.Caption(font, "XMIT", new Vector2(.010f, -.034f), .00038f);
            link.Caption(font, "SQL", new Vector2(.045f, -.034f), .00038f);
            link.Finish();
        }

        private static Panel DeckPanel(string name, Transform root, float side, float across, float z, bool aftDeck, float width, float length, int layer, float raise = 0f)
        {
            float y = -.057f + (across - .44f) * .25f + (aftDeck ? .008f : 0f);
            Transform frame = Frame(name, root, new Vector3(side * across, y, z), Quaternion.Euler(0f, 0f, side * DeckRoll) * Quaternion.Euler(90f, 0f, 0f), layer);
            var panel = new Panel(name, frame, DeckFace - raise, layer);
            panel.Plate(width, length, .001f);
            return panel;
        }

        private static Panel WallPanel(string name, Transform root, float side, float z, float y, float width, float height, int layer)
        {
            float x = .597f - .125f * (z - 1.22f);
            Transform frame = Frame(name, root, new Vector3(side * x, y, z), Quaternion.Euler(0f, side * WallYaw, 0f), layer);
            var panel = new Panel(name, frame, WallFace, layer);
            panel.Plate(width, height, .0025f);
            return panel;
        }

        private static Transform Frame(string name, Transform parent, Vector3 localPos, Quaternion localRot, int layer)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(localPos, localRot);
            return go.transform;
        }

        // Lamp: a lens recessed 1.25 mm inside a dark bezel; only the lens is emissive, and an optional legend sits on it.
        private Renderer MakeLed(string name, Panel panel, Vector2 at, Vector2 size, TMP_FontAsset font = null, string legend = null, float legendScale = 0f)
        {
            const float rim = .0015f;
            float z = panel.Face - .001f;
            panel.Hardware.Box(new Vector3(at.x, at.y + (size.y + rim) * .5f, z), new Vector3(size.x + 2f * rim, rim, .003f));
            panel.Hardware.Box(new Vector3(at.x, at.y - (size.y + rim) * .5f, z), new Vector3(size.x + 2f * rim, rim, .003f));
            panel.Hardware.Box(new Vector3(at.x - (size.x + rim) * .5f, at.y, z), new Vector3(rim, size.y, .003f));
            panel.Hardware.Box(new Vector3(at.x + (size.x + rim) * .5f, at.y, z), new Vector3(rim, size.y, .003f));
            var lens = new SkylarkMeshKit.Builder();
            lens.Box(Vector3.zero, new Vector3(size.x, size.y, .0015f));
            Renderer renderer = lens.Attach(name, panel.Frame, new Vector3(at.x, at.y, panel.Face - .0005f), Quaternion.identity, Vector3.one,
                SkylarkMeshKit.LampBase, panel.Layer, false).GetComponent<Renderer>();
            if (legend != null)
            {
                TextMeshPro text = AddCaption(font, panel.Frame, legend, new Vector3(at.x, at.y, panel.Face - .0018f), legendScale, panel.Layer);
                if (text != null)
                {
                    buildLamps.Add(renderer);
                    buildLegends.Add(text);
                }
            }
            return renderer;
        }

        private static Transform MakeToggle(string name, Panel panel, Vector2 at)
        {
            panel.Hardware.Cylinder(new Vector3(at.x, at.y, panel.Face + .0005f), new Vector3(at.x, at.y, panel.Face - .0075f), .007f, .0065f, 12);
            Transform pivot = Frame(name + "Pivot", panel.Frame, new Vector3(at.x, at.y, panel.Face - .0055f), Quaternion.identity, panel.Layer);
            var batMesh = new SkylarkMeshKit.Builder();
            batMesh.Cylinder(Vector3.zero, new Vector3(0f, 0f, -.022f), .0025f, .004f, 12);
            batMesh.Attach(name + "Bat", pivot, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.Chrome, panel.Layer);
            return pivot;
        }

        // Flip guard over a toggle at `at`: hinged 18 mm above it, a thin U-cover (two cheeks down to the plate and a top frame open
        // in the middle) clears the bat tip (z face-.034), so the switch stays visible through the cover.
        private static Transform MakeGuard(string name, Panel panel, Vector2 at, Material material)
        {
            float hingeZ = panel.Face - .001f;
            panel.Hardware.Cylinder(new Vector3(at.x - .012f, at.y + .018f, hingeZ - .002f), new Vector3(at.x + .012f, at.y + .018f, hingeZ - .002f), .0025f, .0025f, 12);
            Transform hinge = Frame(name, panel.Frame, new Vector3(at.x, at.y + .018f, hingeZ), Quaternion.identity, panel.Layer);
            var guard = new SkylarkMeshKit.Builder();
            foreach (float sx in new[] { -1f, 1f })
            {
                guard.Box(new Vector3(sx * .0085f, -.018f, -.015f), new Vector3(.002f, .034f, .034f));
                guard.Box(new Vector3(sx * .0075f, -.018f, -.032f), new Vector3(.005f, .034f, .003f));
            }
            guard.Box(new Vector3(0f, -.0015f, -.032f), new Vector3(.020f, .003f, .003f));
            guard.Box(new Vector3(0f, -.0335f, -.032f), new Vector3(.020f, .003f, .003f));
            guard.Attach(name + "Cap", hinge, Vector3.zero, Quaternion.identity, Vector3.one, material, panel.Layer);
            return hinge;
        }

        private static void Knob(Panel panel, Vector2 at, float radius)
        {
            float f = panel.Face;
            panel.Black.Cylinder(new Vector3(at.x, at.y, f + .0005f), new Vector3(at.x, at.y, f - .004f), radius * 1.2f, radius * 1.2f, 20);
            panel.Black.Cylinder(new Vector3(at.x, at.y, f - .004f), new Vector3(at.x, at.y, f - .013f), radius, radius * .9f, 20);
            panel.White.Box(new Vector3(at.x, at.y + radius * .45f, f - .0135f), new Vector3(.0022f, radius * .8f, .0015f));
        }

        private static void Breaker(Panel panel, Vector2 at)
        {
            float f = panel.Face;
            panel.Black.Cylinder(new Vector3(at.x, at.y, f + .0005f), new Vector3(at.x, at.y, f - .013f), .0055f, .005f, 12);
            panel.White.HollowRing(new Vector3(at.x, at.y, f - .0045f), Vector3.forward, .0055f, .0072f, .003f, 12);
        }

        private static TextMeshPro AddCaption(TMP_FontAsset font, Transform parent, string textValue, Vector3 localPos, float scale, int layer)
        {
            if (font == null) return null;
            var go = new GameObject("Lbl_" + textValue, typeof(RectTransform), typeof(TextMeshPro)) { layer = layer };
            var tmp = go.GetComponent<TextMeshPro>();
            tmp.rectTransform.SetParent(parent, false);
            tmp.rectTransform.SetLocalPositionAndRotation(localPos, Quaternion.identity);
            tmp.rectTransform.localScale = Vector3.one * scale;
            tmp.rectTransform.sizeDelta = new Vector2(80f, 18f);
            tmp.font = font;
            tmp.fontSize = 14f;
            tmp.isOrthographic = true;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.color = new Color(.68f, .76f, .78f);
            tmp.text = textValue;
            tmp.renderer.shadowCastingMode = ShadowCastingMode.Off;
            return tmp;
        }

        private void Awake()
        {
            mpb = new MaterialPropertyBlock();
            lampLegends = new Dictionary<Renderer, TextMeshPro>();
            if (legendLamps != null && legendTexts != null)
                for (int i = 0; i < legendLamps.Length && i < legendTexts.Length; i++)
                    if (legendLamps[i] != null) lampLegends[legendLamps[i]] = legendTexts[i];
            if (pedalL != null) pedalRestL = pedalL.localPosition;
            if (pedalR != null) pedalRestR = pedalR.localPosition;
            if (pedalPlateL != null) plateRestL = pedalPlateL.localRotation;
            if (pedalPlateR != null) plateRestR = pedalPlateR.localRotation;
            if (thumbwheel != null) thumbRest = thumbwheel.localRotation;
            if (aircraft == null) return;
            LandingGear[] allGears = aircraft.GetComponentsInChildren<LandingGear>(true);
            gears = new LandingGear[3];
            foreach (LandingGear g in allGears)
            {
                if (g.steering) gears[0] = g;
                else if (g.name.Contains("_L_") || g.name.Contains("_L")) gears[1] = g;
                else gears[2] = g;
            }
            Canopy[] canopies = aircraft.canopies;
            if (canopies != null && canopies.Length > 0) canopy = canopies[0];
            flight = aircraft.GetComponent<SkylarkFlightMode>();
            drive = aircraft.GetComponent<SkylarkDrive>();
            mast = aircraft.GetComponent<SkylarkMast>();
            turret = aircraft.GetComponent<SkylarkTurret>();
            navLights = aircraft.GetComponentInChildren<NavLights>(true);
            if (navLights != null)
            {
                NavLights.NavLight[] navArr = navLights.navLights;
                if (navArr != null && navArr.Length > 0) navSourceLens = navArr[0].renderer;
                // SkylarkLights binds the gear-mounted landing lamp as record 3.
                if (navArr != null && navArr.Length > 3) landingLens = navArr[3].renderer;
            }
            inputs = aircraft.GetInputs();
        }

        private void LateUpdate()
        {
            if (aircraft == null || gearKnobLed == null) return;
            bool visible = gearKnobLed.enabled && gearKnobLed.gameObject.activeInHierarchy;
            if (consoleFloods != null)
            {
                // Night only: by day the warm floods only tinted the whole cockpit.
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                bool night = level != null && WeatherViewSample.IsNightHour(Mathf.Repeat(level.timeOfDay, 24f));
                bool floodOn = night && visible && !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();
                for (int i = 0; i < consoleFloods.Length; i++)
                    if (consoleFloods[i] != null && consoleFloods[i].enabled != floodOn) consoleFloods[i].enabled = floodOn;
            }
            if (!visible) return;

            float dt = Time.deltaTime;
            bool hasPower = !aircraft.disabled && aircraft.Ignition && cockpitPart != null && !cockpitPart.IsDetached();

            bool gearDown = aircraft.gearState == LandingGear.GearState.LockedExtended || aircraft.gearState == LandingGear.GearState.Extending;
            gearPos = Mathf.MoveTowards(gearPos, gearDown ? 1f : 0f, dt * 6f);
            // +x tips the lever up the plate, so gear down (gearPos 1) puts the wheel low, as on every gear handle.
            if (gearLever != null) gearLever.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, gearPos), 0f, 0f);

            bool plane = flight != null && flight.Mode == VectorMode.Plane;
            modePos = Mathf.MoveTowards(modePos, plane ? 1f : 0f, dt * 8f);
            if (modeSwitch != null) modeSwitch.localRotation = Quaternion.Euler(Mathf.Lerp(-26f, 26f, modePos), 0f, 0f);

            float targetDial = drive == null ? 0f : drive.Mode == DriveMode.Auto ? -42f : drive.Mode == DriveMode.Ev ? 0f : 42f;
            driveAngle = Mathf.MoveTowards(driveAngle, targetDial, dt * 240f);
            if (driveKnob != null) driveKnob.localRotation = Quaternion.Euler(0f, 0f, -driveAngle);

            bool mastUp = mast != null && mast.Deployed;
            mastPos = Mathf.MoveTowards(mastPos, mastUp ? 1f : 0f, dt * 7f);
            if (mastGuard != null) mastGuard.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 72f, mastPos), 0f, 0f);
            if (mastSwitch != null) mastSwitch.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, mastPos), 0f, 0f);

            bool armed = aircraft.weaponStations.Count > 0 && aircraft.weaponManager.currentWeaponStation == aircraft.weaponStations[0];
            armPos = Mathf.MoveTowards(armPos, armed ? 1f : 0f, dt * 8f);
            if (armSwitch != null) armSwitch.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, armPos), 0f, 0f);
            if (masterArmGuard != null) masterArmGuard.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 72f, armPos), 0f, 0f);
            if (masterArmToggle != null) masterArmToggle.localRotation = Quaternion.Euler(Mathf.Lerp(26f, -26f, armPos), 0f, 0f);

            float openAmt = canopy != null ? canopy.openAmount : 0f;
            canopyPos = Mathf.MoveTowards(canopyPos, openAmt > .05f ? 1f : 0f, dt * 5f);
            if (canopyLockHandle != null) canopyLockHandle.localRotation = Quaternion.Euler(canopyPos * -30f, 0f, 0f);
            if (ecsToggle != null) ecsToggle.localRotation = Quaternion.Euler(aircraft.Ignition ? 24f : -24f, 0f, 0f);
            if (driveToggle != null) driveToggle.localRotation = Quaternion.Euler(drive != null && drive.Electric ? 24f : -24f, 0f, 0f);
            if (navToggle != null)
            {
                bool navOn = navSourceLens != null && navSourceLens.sharedMaterial != null && navSourceLens.sharedMaterial.name.Contains("Lit");
                navToggle.localRotation = Quaternion.Euler(navOn ? 24f : -24f, 0f, 0f);
            }

            if (inputs != null)
            {
                // Right rudder (positive yaw) pushes the right pedal forward (+z) and brings the left one back.
                if (pedalL != null) pedalL.localPosition = pedalRestL + new Vector3(0f, 0f, -inputs.yaw * .05f);
                if (pedalR != null) pedalR.localPosition = pedalRestR + new Vector3(0f, 0f, inputs.yaw * .05f);
                Quaternion toe = Quaternion.Euler(inputs.brake * 18f, 0f, 0f);
                if (pedalPlateL != null) pedalPlateL.localRotation = plateRestL * toe;
                if (pedalPlateR != null) pedalPlateR.localRotation = plateRestR * toe;
            }
            if (thumbwheel != null && flight != null)
                thumbwheel.localRotation = thumbRest * Quaternion.Euler(flight.Angle, 0f, 0f);

            if (turret != null)
            {
                if (lastShots >= 0 && turret.Shots > lastShots) shotFlash = .08f;
                lastShots = turret.Shots;
                if (shotFlash > 0f) shotFlash = Mathf.Max(0f, shotFlash - dt);
            }

            if (Time.unscaledTime < nextSlow && shotFlash <= 0f) return;
            nextSlow = Time.unscaledTime + .10f;

            if (!hasPower)
            {
                SetAllDark();
                return;
            }
            powered = true;

            bool blink = Mathf.FloorToInt(Time.unscaledTime * 3.5f) % 2 == 0;
            bool transit = aircraft.gearState == LandingGear.GearState.Extending || aircraft.gearState == LandingGear.GearState.Retracting;
            SetLed(gearKnobLed, transit ? LedRed : LedOff, transit ? 1.2f : 0f);

            if (gearWheelLeds != null)
            {
                for (int i = 0; i < gearWheelLeds.Length; i++)
                {
                    bool missing = gears == null || i >= gears.Length || gears[i] == null || !gears[i].enabled && gearDown;
                    Color col = missing ? LedRed : transit ? (blink ? LedAmber : LedOff) : gearDown ? LedGreen : LedOff;
                    float mul = missing ? 1.1f : transit ? (blink ? 1.1f : 0f) : gearDown ? 1.1f : 0f;
                    SetLed(gearWheelLeds[i], col, mul);
                }
            }
            bool hover = flight != null && flight.Angle >= 85f;
            SetLed(hoverLed, hover ? LedCyan : LedOff, hover ? .95f : 0f);
            bool landingLit = landingLens != null && landingLens.sharedMaterial != null && landingLens.sharedMaterial.name.Contains("Lit");
            SetLed(landingLed, landingLit ? LedGreen : LedOff, landingLit ? 1.0f : 0f);
            SetLed(modeDrnLed, !plane ? LedCyan : LedOff, !plane ? 1.0f : 0f);
            SetLed(modePlnLed, plane ? LedGreen : LedOff, plane ? 1.0f : 0f);
            SetLed(c2TxLed, mastUp ? (blink ? LedAmber : LedAmber * .35f) : LedOff, mastUp ? 1.1f : 0f);
            SetLed(linkLed, mastUp ? LedGreen : LedOff, mastUp ? .9f : 0f);

            float charge = drive != null ? drive.Charge : 0f;
            bool lowCoil = charge < SkylarkDrive.Floor;
            SetLed(coilReadyLed, lowCoil ? LedOff : LedCyan, lowCoil ? 0f : .8f);
            SetLed(coilLowLed, lowCoil && blink ? LedRed : LedOff, lowCoil && blink ? 1.1f : 0f);
            if (coilChargeLeds != null)
            {
                for (int i = 0; i < coilChargeLeds.Length; i++)
                {
                    bool segLit = charge >= (i + .5f) / coilChargeLeds.Length;
                    Color c = lowCoil ? (i == 0 && blink ? LedRed : LedOff)
                        : segLit ? (shotFlash > 0f ? LedCyan * 1.4f : (drive != null && drive.Electric ? LedCyan * .65f : LedCyan))
                        : LedOff;
                    float mul = lowCoil ? (i == 0 && blink ? 1.2f : 0f) : segLit ? (shotFlash > 0f ? 1.6f : 1.0f) : 0f;
                    SetLed(coilChargeLeds[i], c, mul);
                }
            }

            bool boost = drive != null && drive.Boost;
            bool battLow = charge < .15f;
            bool dry = drive != null && drive.Dry;
            bool canopyOpen = openAmt > .05f;
            // Same order as AnnunciatorLabels: BST, BAT, FUL, CNP.
            Color[] annCols =
            {
                boost ? LedAmber : LedOff,
                battLow ? (blink ? LedAmber : LedOff) : LedOff,
                dry ? LedAmber : LedOff,
                canopyOpen ? LedRed : LedOff
            };
            if (annunciatorLeds != null)
                for (int i = 0; i < annunciatorLeds.Length; i++)
                    SetLed(annunciatorLeds[i], annCols[i], annCols[i] != LedOff ? 1.05f : 0f);
            SetKeypad(KeyBacklight);
        }

        private void SetAllDark()
        {
            powered = false;
            SetLed(gearKnobLed, LedOff, 0f);
            SetLed(hoverLed, LedOff, 0f);
            SetLed(landingLed, LedOff, 0f);
            SetLed(modeDrnLed, LedOff, 0f);
            SetLed(modePlnLed, LedOff, 0f);
            SetLed(c2TxLed, LedOff, 0f);
            SetLed(linkLed, LedOff, 0f);
            SetLed(coilReadyLed, LedOff, 0f);
            SetLed(coilLowLed, LedOff, 0f);
            if (gearWheelLeds != null) foreach (Renderer r in gearWheelLeds) SetLed(r, LedOff, 0f);
            if (coilChargeLeds != null) foreach (Renderer r in coilChargeLeds) SetLed(r, LedOff, 0f);
            if (annunciatorLeds != null) foreach (Renderer r in annunciatorLeds) SetLed(r, LedOff, 0f);
            SetKeypad(LegendDark);
        }

        private void SetKeypad(Color legend)
        {
            if (keypadTexts == null) return;
            foreach (TextMeshPro key in keypadTexts)
                if (key != null && key.color != legend) key.color = legend;
        }

        private void SetLed(Renderer renderer, Color color, float emissionMultiplier)
        {
            if (renderer == null) return;
            SkylarkMeshKit.SetLamp(renderer, mpb, color == LedOff ? LedOff : color * .45f, color * emissionMultiplier);
            if (lampLegends != null && lampLegends.TryGetValue(renderer, out TextMeshPro legend) && legend != null)
                legend.color = color != LedOff ? LegendOnLamp : powered ? LegendPowered : LegendDark;
        }

        // One panel's shared meshes: plate, then dark hardware (screws, bezels, toggle bases), black knobs and white marks.
        private sealed class Panel
        {
            internal readonly Transform Frame;
            internal readonly float Face;
            internal readonly int Layer;
            internal readonly SkylarkMeshKit.Builder Hardware = new SkylarkMeshKit.Builder();
            internal readonly SkylarkMeshKit.Builder Black = new SkylarkMeshKit.Builder();
            internal readonly SkylarkMeshKit.Builder White = new SkylarkMeshKit.Builder();
            private readonly string name;

            internal Panel(string name, Transform frame, float face, int layer)
            {
                this.name = name;
                Frame = frame;
                Face = face;
                Layer = layer;
            }

            // Plate from `back` (sunk into the host surface) to the face, with a screw head in each corner.
            internal void Plate(float width, float height, float back)
            {
                var plate = new SkylarkMeshKit.Builder();
                plate.Box(new Vector3(0f, 0f, (Face + back) * .5f), new Vector3(width, height, back - Face));
                plate.Attach(name + "Plate", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.PanelGrey, Layer);
                foreach (float sx in new[] { -1f, 1f })
                    foreach (float sy in new[] { -1f, 1f })
                    {
                        var at = new Vector3(sx * (width * .5f - .006f), sy * (height * .5f - .006f), 0f);
                        Hardware.Cylinder(at + new Vector3(0f, 0f, Face + .0005f), at + new Vector3(0f, 0f, Face - .0012f), .0022f, .0022f, 8);
                    }
            }

            internal void Caption(TMP_FontAsset font, string text, Vector2 at, float scale) =>
                AddCaption(font, Frame, text, new Vector3(at.x, at.y, Face - .0005f), scale, Layer);

            internal void Finish()
            {
                if (!Hardware.IsEmpty) Hardware.Attach(name + "Hardware", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.DarkAlloy, Layer);
                if (!Black.IsEmpty) Black.Attach(name + "Knobs", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.KnobBlack, Layer);
                if (!White.IsEmpty) White.Attach(name + "Marks", Frame, Vector3.zero, Quaternion.identity, Vector3.one, SkylarkMeshKit.ConsoleWhite, Layer, false);
            }
        }
    }
}
