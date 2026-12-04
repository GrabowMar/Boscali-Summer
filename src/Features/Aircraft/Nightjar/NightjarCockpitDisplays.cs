using System;
using System.Globalization;
using System.IO;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Util;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.Nightjar
{
    // Both repeaters are part of the pilot's instrument panel. Their pixels and
    // flight history belong to the occupied aircraft and follow its screen power.
    internal sealed class NightjarCockpitDisplays : MonoBehaviour
    {
        private const int Size = 512;
        private const int ProfileHeight = 320;
        private const int HistorySeconds = 60;
        internal const int DigitWidth = 64;
        internal const int DigitHeight = 96;
        internal const string Digits = "0123456789.+-";
        private static readonly Color32 White = new Color32(231, 242, 239, 255);
        private static readonly Color32 Cyan = new Color32(116, 225, 217, 255);
        private static readonly Color32 Amber = new Color32(255, 182, 99, 255);

        internal float AltitudeMetres { get; private set; }
        internal float VerticalSpeed { get; private set; }
        internal float ReserveSeconds { get; private set; }
        internal bool PackFitted { get; private set; }
        internal bool PackBurning { get; private set; }
        internal bool Powered { get; private set; }
        internal float DisplayBrightness { get; private set; }
        internal int LeftRpmPercent { get; private set; }
        internal int RightRpmPercent { get; private set; }
        internal int FuelPercent { get; private set; }
        internal int SamplesRendered { get; private set; }

        private Aircraft aircraft;
        private Texture2D profile, drive;
        private Material profileGlass, driveGlass, generatorLens, faceplateMaterial;
        private readonly Light[] panelFloods = new Light[2];
        private readonly Light[] windowSpill = new Light[2];
        private readonly Light[] consoleFills = new Light[2];
        private Light footwellBounce;
        private readonly Texture2D[] dialFaces = new Texture2D[3];
        private readonly Material[] dialFinishes = new Material[3];
        private NightjarStandbyHorizon standby;
        private readonly MeshRenderer[] lamps = new MeshRenderer[3];
        private MaterialPropertyBlock lampColors;
        private int shownLamps = -1;
        private Color32[] profileFace, driveFaces, glyphs;
        private readonly Color32[] profilePixels = new Color32[Size * ProfileHeight];
        private readonly Color32[] drivePixels = new Color32[Size * Size];
        private readonly float[] history = new float[HistorySeconds + 1];
        private int newest, historyCount, shownState = -1, shownSeconds = -1, shownBars = -1;
        private int shownLeftRpm = -2, shownRightRpm = -2, shownFuel = -1;
        private int lastSecond;
        private float nextSample;

        internal static void Bind(Aircraft aircraft, MeshRenderer[] screens)
        {
            if (GameManager.IsHeadless || screens == null || screens.Length < 2 ||
                screens[0] == null || screens[1] == null) return;
            GameObject owner = screens[0].gameObject;
            if (owner.TryGetComponent(out NightjarCockpitDisplays existing)) return;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) return;
            var display = owner.AddComponent<NightjarCockpitDisplays>();
            try
            {
                display.aircraft = aircraft;
                display.profileFace = ReadPlate("profile", Size, ProfileHeight);
                display.driveFaces = ReadPlate("drive", Size, Size * 4);
                display.glyphs = ReadPlate("glyphs", Digits.Length * DigitWidth, DigitHeight);
                FitGlass(screens[0], lit, "Flight path", out display.profile, out display.profileGlass, ProfileHeight);
                FitGlass(screens[1], lit, "Apogee", out display.drive, out display.driveGlass);
                Transform deck = screens[0].transform.parent;
                display.FitDial(deck, lit, 0, "DialVsiFace", "dial-vsi");
                display.FitDial(deck, lit, 1, "DialReserveFace", "dial-reserve");
                display.FitDial(deck, lit, 2, "DialBusFace", "dial-bus");
                Transform collar = deck.Find("CollarDisplay");
                if (collar != null && collar.TryGetComponent(out MeshRenderer attitudeFace))
                    display.standby = new NightjarStandbyHorizon(attitudeFace, lit, display.glyphs);
                string[] names = { "AnnunBus", "AnnunPack", "AnnunBurn" };
                for (int i = 0; i < names.Length; i++)
                {
                    Transform lens = deck.Find(names[i]);
                    if (lens != null) lens.TryGetComponent(out display.lamps[i]);
                }
                Transform gen = deck.Find("CautionGen");
                if (gen != null && gen.TryGetComponent(out MeshRenderer genFace))
                {
                    display.generatorLens = genFace.material;
                    display.generatorLens.EnableKeyword("_EMISSION");
                }
                foreach (MeshRenderer mr in deck.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterial != null && mr.sharedMaterial.name == "Nightjar cockpit Engraved faceplate")
                    {
                        display.faceplateMaterial = mr.sharedMaterial;
                        break;
                    }
                }
                display.lampColors = new MaterialPropertyBlock();
                display.FitPanelFloods(deck);
                display.Sample();
            }
            catch
            {
                display.enabled = false;
                Destroy(display);
                throw;
            }
        }

        internal static Color32[] ReadPlate(string name, int width, int height)
        {
            Texture2D image = LoadFace(name, width, height, false);
            try { return image.GetPixels32(); }
            finally { Destroy(image); }
        }

        private static Texture2D LoadFace(string name, int width, int height, bool mipmaps)
        {
            string key = "BoscaliSummer.Nightjar.nightjar-screen-" + name + ".png";
            byte[] data = EmbeddedResources.ReadAll(typeof(NightjarCockpitDisplays).Assembly, key, 1024 * 1024);
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, mipmaps, false)
            {
                name = "Nightjar " + name, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 4,
            };
            if (data != null && image.LoadImage(data, mipmaps) && image.width == width && image.height == height)
                return image;
            Destroy(image);
            throw new InvalidDataException("Invalid Nightjar cockpit artwork: " + name);
        }

        private void FitDial(Transform deck, Shader lit, int index, string part, string art)
        {
            Transform face = deck.Find(part);
            if (face == null || !face.TryGetComponent(out MeshRenderer renderer)) return;
            Texture2D texture = dialFaces[index] = LoadFace(art, 512, 512, true);
            var mat = dialFinishes[index] = new Material(lit) { name = "Nightjar printed " + art, mainTexture = texture };
            mat.SetColor("_BaseColor", new Color(.86f,.86f,.82f));
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", .14f);
            mat.SetTexture("_EmissionMap", texture);
            mat.SetColor("_EmissionColor", new Color(.22f,.22f,.16f));
            mat.EnableKeyword("_EMISSION");
            renderer.sharedMaterial = mat;
        }

        private void FitPanelFloods(Transform deck)
        {
            // Fixtures sit between the pilot and the coaming. Limit their reach
            // to the physical control faces when the pilot is in this cockpit.
            for (int i = 0; i < panelFloods.Length; i++)
            {
                var location = new Vector3(i == 0 ? -.19f : .19f, -.13f, .34f);
                panelFloods[i] = InteriorLight(deck, "Nightjar panel flood", location, 1.35f, new Color(1f, .78f, .60f));
                var fillLocation = new Vector3(i == 0 ? -.26f : .26f, -.22f, .05f);
                consoleFills[i] = InteriorLight(deck, "Nightjar console fill", fillLocation, 1.35f, new Color(.65f, .90f, 1f));

                // The cockpit is drawn with its own camera. Approximate the diffuse
                // skylight entering each real pane just inside the retaining rail.
                Transform pane = deck.Find(i == 0 ? "PortGlazing" : "StarboardGlazing");
                Vector3 center = pane.GetComponent<MeshFilter>().sharedMesh.bounds.center;
                Vector3 inside = Vector3.Lerp(center, new Vector3(0f, -.10f, .08f), .46f);
                windowSpill[i] = InteriorLight(deck, "Nightjar window light", inside, 1.45f, new Color(.86f, .92f, 1f));
            }
            footwellBounce = InteriorLight(deck, "Nightjar footwell bounce", new Vector3(0f, -.25f, .35f), 1.20f, new Color(.86f, .92f, 1f));
        }

        private Light InteriorLight(Transform deck, string name, Vector3 position, float range, Color color)
        {
            var mount = new GameObject(name) { layer = gameObject.layer };
            mount.transform.SetParent(deck, false);
            mount.transform.localPosition = position;
            var light = mount.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = range;
            light.color = color;
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << gameObject.layer;
            light.enabled = false;
            return light;
        }

        private void PanelLighting(bool online)
        {
            LevelInfo level = LevelInfo.i;
            float ambient = level != null ? level.GetAmbientLight() : 1f;
            float daylight = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.014f, .20f, ambient));
            float brightness = online ? Mathf.Lerp(.17f, 1f, daylight) : 0f;
            if (!Mathf.Approximately(brightness, DisplayBrightness) || SamplesRendered == 0)
            {
                DisplayBrightness = brightness;
                Color ink = Color.white * brightness;
                profileGlass.SetColor("_EmissionColor", ink);
                driveGlass.SetColor("_EmissionColor", ink);
                standby?.SetBrightness(ink);
                if (faceplateMaterial != null && faceplateMaterial.HasProperty("_EmissionColor"))
                    faceplateMaterial.SetColor("_EmissionColor", Color.white * (online ? Mathf.Lerp(.92f, .16f, daylight) : 0f));
            }
            foreach (Light flood in panelFloods)
            {
                flood.intensity = .14f * (1f - daylight);
                flood.enabled = online && daylight < .99f;
            }
            foreach (Light fill in consoleFills)
            {
                if (fill == null) continue;
                fill.intensity = .09f * (1f - daylight);
                fill.enabled = online && daylight < .99f;
            }
            foreach (Light spill in windowSpill)
            {
                spill.intensity = .20f * Mathf.Clamp01((ambient - .014f) / .285f);
                spill.enabled = spill.intensity > .001f;
            }
            if (footwellBounce != null)
            {
                footwellBounce.intensity = .10f * Mathf.Clamp01((ambient - .014f) / .285f);
                footwellBounce.enabled = footwellBounce.intensity > .001f;
            }
        }

        internal static void FitGlass(MeshRenderer face, Shader shader, string title, out Texture2D texture, out Material glass, int height = Size, int width = Size)
        {
            texture = new Texture2D(width, height, TextureFormat.RGBA32, true, false)
            {
                name = "Nightjar " + title, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 4, mipMapBias = -.35f,
            };
            glass = new Material(shader) { name = title + " instrument glass" };
            glass.SetColor("_BaseColor", new Color(.015f, .022f, .025f));
            glass.SetFloat("_Smoothness", .14f);
            glass.SetFloat("_SpecularHighlights", 0f);
            glass.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            glass.SetTexture("_EmissionMap", texture);
            glass.SetColor("_EmissionColor", Color.white);
            glass.EnableKeyword("_EMISSION");
            face.sharedMaterial = glass;
            face.shadowCastingMode = ShadowCastingMode.Off;
            face.receiveShadows = false;
        }

        private void OnEnable()
        {
            historyCount = 0;
            nextSample = 0f;
        }

        private void LateUpdate()
        {
            if (drive == null) return;
            if (Time.unscaledTime >= nextSample) Sample();
            if (aircraft != null)
            {
                standby?.Tick(aircraft, Powered);
            }
        }

        private void Sample()
        {
            nextSample = Time.unscaledTime + .25f;
            bool online = aircraft != null && aircraft.rb != null && aircraft.Ignition && !aircraft.disabled;
            PanelLighting(online);
            if (!online)
            {
                if (Powered || SamplesRendered == 0)
                {
                    historyCount = 0;
                }
                Powered = false;
                UpdateLamps(0);
                if (generatorLens != null) generatorLens.SetColor("_EmissionColor", Color.black);
                return;
            }
            AltitudeMetres = aircraft.GlobalPosition().y;
            VerticalSpeed = aircraft.rb.velocity.y;
            PackFitted = NightjarBooster.IsFitted(aircraft);
            NightjarRocket rocket = PackFitted ? MountedPack() : null;
            ReserveSeconds = rocket != null ? rocket.SecondsRemaining : 0f;
            PackBurning = rocket != null && rocket.Burning;
            ReadEngines();
            if (generatorLens != null)
            {
                int runningRpm = Mathf.Max(LeftRpmPercent, RightRpmPercent);
                bool generatorStopped = runningRpm >= 0 && runningRpm < 8;
                generatorLens.SetColor("_EmissionColor", generatorStopped ? (Color)Amber * DisplayBrightness : Color.black);
            }
            FuelPercent = Mathf.RoundToInt(100f * AircraftReadout.Fuel(aircraft));
            if (!Powered)
            {
                shownState = -1;
            }
            Powered = true;
            UpdateLamps(1 | (PackFitted ? 2 : 0) | (PackBurning ? 4 : 0));
            PlotProfile();
            PlotDrive();
            SamplesRendered++;
        }

        private void ReadEngines()
        {
            LeftRpmPercent = RightRpmPercent = -1;
            foreach (IEngine engine in aircraft.engineStates)
            {
                if (engine == null || engine.transform == null) continue;
                float x = aircraft.transform.InverseTransformPoint(engine.transform.position).x;
                int percent = Mathf.RoundToInt(100f * Mathf.Clamp01(engine.GetRPMRatio()));
                if (x < 0f) LeftRpmPercent = percent;
                else RightRpmPercent = percent;
            }
        }

        private NightjarRocket MountedPack()
        {
            // Flight separation moves the hardpoint outside the aircraft transform.
            // The station also follows loadout changes and ground rearming.
            foreach (WeaponStation station in aircraft.weaponStations)
                foreach (Weapon store in station.Weapons)
                    if (store is NightjarRocket pack && pack != null && pack.IsAttached()) return pack;
            return null;
        }

        private void UpdateLamps(int state)
        {
            if (state == shownLamps) return;
            shownLamps = state;
            for (int i = 0; i < lamps.Length; i++)
            {
                MeshRenderer lens = lamps[i];
                if (lens == null) continue;
                bool on = (state & (1 << i)) != 0;
                Color tint = i == 2 ? (Color)Amber : i == 1 ? (Color)Cyan : (Color)White;
                lens.GetPropertyBlock(lampColors);
                lampColors.SetColor("_BaseColor", tint * (on ? .40f : .07f));
                lampColors.SetColor("_EmissionColor", on ? tint * .9f : Color.black);
                lens.SetPropertyBlock(lampColors);
            }
        }

        private void PlotProfile()
        {
            int second = Mathf.FloorToInt(Time.time);
            if (historyCount > 0 && (second < lastSecond || second - lastSecond > 1)) historyCount = 0;
            if (historyCount == 0 || second != lastSecond)
            {
                newest = (newest + 1) % history.Length;
                historyCount = Math.Min(historyCount + 1, history.Length);
            }
            lastSecond = second;
            history[newest] = VerticalSpeed;
            Array.Copy(profileFace, profilePixels, profilePixels.Length);
            float km = AltitudeMetres / 1000f;
            string format = Mathf.Abs(km) < 100f ? "0.00" : Mathf.Abs(km) < 1000f ? "0.0" : "0";
            var ink = NightjarInstrumentInk.Cyan;
            var green = NightjarInstrumentInk.Green;
            PlotDuctBar(92, LeftRpmPercent);
            PlotDuctBar(214, RightRpmPercent);
            NightjarInstrumentInk.Number(profilePixels, glyphs, 286, 52, km.ToString(format, CultureInfo.InvariantCulture), 26, ink, Size);
            string rateText = Mathf.RoundToInt(VerticalSpeed).ToString("+0;-0;0", CultureInfo.InvariantCulture);
            NightjarInstrumentInk.Number(profilePixels, glyphs, 286, 120, rateText, 22, green, Size);
            // Show the last minute at one-second intervals. Keep a minimum scale
            // for level flight and expand symmetrically for a rapid climb or descent.
            float range = 50f;
            for (int age = 0; age < historyCount; age++)
                range = Mathf.Max(range, Mathf.Abs(history[(newest - age + history.Length) % history.Length]));
            int previousX = 488, previousY = 220;
            for (int age = 0; age < historyCount; age++)
            {
                int x = 488 - Mathf.RoundToInt(206f * age / HistorySeconds);
                float rate = history[(newest - age + history.Length) % history.Length];
                int y = 220 - Mathf.RoundToInt(46f * rate / range);
                if (age == 0) previousY = y;
                NightjarInstrumentInk.Line(profilePixels, previousX, previousY, x, y, green, 2, Size);
                previousX = x;
                previousY = y;
            }
            Upload(profile, profilePixels);
        }

        private void PlotDuctBar(int yTop, int rpm)
        {
            int clamped = Mathf.Clamp(rpm, 0, 100);
            int width = clamped * 120 / 100;
            if (width > 0)
            {
                Color32 barColor = clamped > 88 ? NightjarInstrumentInk.Amber : NightjarInstrumentInk.Cyan;
                NightjarInstrumentInk.FillRect(profilePixels, 94, yTop, 94 + width, yTop + 10, barColor, Size);
            }
            string value = rpm < 0 ? "--" : rpm.ToString("00", CultureInfo.InvariantCulture);
            NightjarInstrumentInk.Number(profilePixels, glyphs, 222, yTop - 4, value, 16, White, Size);
        }

        private void PlotDrive()
        {
            int state = !PackFitted ? 0 : PackBurning ? 2 : ReserveSeconds <= 0f ? 3 : 1;
            int seconds = Mathf.CeilToInt(ReserveSeconds);
            int bars = Mathf.Clamp(Mathf.CeilToInt(20f * ReserveSeconds / NightjarRocket.Endurance), 0, 20);
            if (state == shownState && seconds == shownSeconds && bars == shownBars &&
                LeftRpmPercent == shownLeftRpm && RightRpmPercent == shownRightRpm && FuelPercent == shownFuel) return;
            shownState = state;
            shownSeconds = seconds;
            shownBars = bars;
            shownLeftRpm = LeftRpmPercent;
            shownRightRpm = RightRpmPercent;
            shownFuel = FuelPercent;
            Array.Copy(driveFaces, (3 - state) * Size * Size, drivePixels, 0, drivePixels.Length);
            Color32 color = PackBurning ? NightjarInstrumentInk.Amber : NightjarInstrumentInk.Green;
            NightjarInstrumentInk.Number(drivePixels, glyphs, 396, 310, PackFitted ? seconds.ToString("00", CultureInfo.InvariantCulture) : "--", 32, color, Size);
            PlotEngine(100, LeftRpmPercent);
            PlotEngine(412, RightRpmPercent);
            NightjarInstrumentInk.Number(drivePixels, glyphs, 376, 260, FuelPercent.ToString("000", CultureInfo.InvariantCulture), 20, NightjarInstrumentInk.Green, Size);
            for (int bar = 0; bar < bars; bar++)
            {
                int x = 96 + bar * 20;
                NightjarInstrumentInk.FillRect(drivePixels, x - 4, 454, x + 4, 476, color, Size);
            }
            Upload(drive, drivePixels);
        }

        private void PlotEngine(int x, int rpm)
        {
            string value = rpm < 0 ? "--" : rpm.ToString(CultureInfo.InvariantCulture);
            NightjarInstrumentInk.Number(drivePixels, glyphs, x - value.Length * 9, 184, value, 18, White, Size);
            if (rpm >= 0)
                NightjarInstrumentInk.Needle(drivePixels, x, 154, 46, -130f + 2.6f * rpm, NightjarInstrumentInk.Cyan, Size, 3);
        }

        private static void Upload(Texture2D target, Color32[] pixels)
        {
            target.SetPixels32(pixels);
            target.Apply(true, false);
        }

        private void OnDestroy()
        {
            foreach (Material mat in dialFinishes) Destroy(mat);
            foreach (Texture2D face in dialFaces) Destroy(face);
            foreach (Light flood in panelFloods) if (flood != null) Destroy(flood.gameObject);
            foreach (Light spill in windowSpill) if (spill != null) Destroy(spill.gameObject);
            foreach (Light fill in consoleFills) if (fill != null) Destroy(fill.gameObject);
            if (footwellBounce != null) Destroy(footwellBounce.gameObject);
            standby?.Release();
            Destroy(profileGlass);
            Destroy(driveGlass);
            Destroy(generatorLens);
            Destroy(profile);
            Destroy(drive);
        }
    }
}
