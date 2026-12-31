using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// The HUD while the player controls a vehicle, ship or gun, drawn as the aircraft's: weapon in the top right corner, hull and throttle
    /// as the two curved gauges, speed and range between them, map bottom left. What only a unit has stands at the bottom:
    /// hull and turret seen from above on the right, a ship's helm in the middle.
    /// </summary>
    internal sealed class UnitControlHud
    {
        private const float ReadoutInterval = 0.08f, FontRetry = 1.5f, HintSeconds = 12f, AlignedPx = 10f;
        private const float WeaponW = HudZones.WeaponW, VehicleW = 292f, Gap = 8f, ArtX = 24f, ArtW = 272f, CountX = 374f, GaugeY = 63f;
        private const float TapeSpanDeg = 38f, TapePxPerDeg = 5f, GaugeR = 360f, GaugeSpan = 17f;
        private const float SightWidth = 400f, SightHeight = 300f, DialR = 84f, HelmR = 520f, HelmSpan = 15f;

        private AvHudHost host;
        private CanvasGroup mainGroup, transitGroup;
        private RectTransform main, moving, header;
        private GlassPen veil, weapon, vehicle, middle, dial, helm, ex3, notice, motion, transit;
        private UnitMinimap minimap;
        private UnitMarkers markers;
        private RawImage art;

        private TMP_FontAsset font;
        private float nextFontTry, nextReadout, hintUntil, ex3HintUntil, missileSince;
        private bool missileShown, boardMenuOpen, ex3HintStarted, lastEx3Valid;

        private readonly char[] chars = new char[64];
        private readonly UnitHudSnapshot beastSnapshot = new UnitHudSnapshot();
        private int length;

        /// <summary>Art of the selected weapon; the snapshot itself stays free of Unity types.</summary>
        public Sprite WeaponIcon { get; set; }

        public void Render(Transform hostParent, UnitHudSnapshot snapshot, UnitControlSettings settings, UnitControlCameraState camera,
            float hitmarkerTimer, bool hitmarkerIsKill, bool menuOpen)
        {
            float transitAlpha = camera.InWreck ? 1f : camera.Transit.Overhead01, reveal = camera.HudRevealAlpha;
            bool cinematic = PlayerSettings.cinematicMode;
            bool showTransit = !cinematic && transitAlpha > 0.01f;
            bool showMain = !cinematic && !DynamicMap.mapMaximized && snapshot != null && snapshot.Active && reveal > 0.01f;
            float now = Time.unscaledTime;
            if (!showTransit && !showMain || !Build(hostParent, now))
            {
                Hide();
                return;
            }

            host.SetVisible(true);
            host.RefreshLikeGlass();

            AvBind.Active(transitGroup, showTransit);
            if (showTransit)
            {
                AvBind.Alpha(transitGroup, transitAlpha);
                PaintTransit(camera);
            }

            AvBind.Active(mainGroup, showMain);
            if (!showMain) return;
            AvBind.Alpha(mainGroup, reveal);

            bool exoValid = Ex3ControlState.TryGetTelemetry(snapshot.UnitPersistentId, out Ex3Telemetry exo) && exo.Valid;

            // In the exo's seat its displays, right below the view, say what the dial says; its strip goes above them.
            bool seated = exoValid && camera.Interior != null;

            // With the menu open the middle of the screen belongs to it: the gauges, reticle and lock step aside.
            if (now >= nextReadout || menuOpen != boardMenuOpen || exoValid != lastEx3Valid)
            {
                nextReadout = now + ReadoutInterval;
                boardMenuOpen = menuOpen;
                lastEx3Valid = exoValid;
                PaintVeil();
                PaintWeapon(snapshot);
                PaintVehicle(snapshot);
                PaintMiddle(snapshot, menuOpen);
                PaintDial(snapshot);
                PaintHelm(snapshot);
                PaintEx3(in exo, exoValid, menuOpen, seated);
                if (seated) dial.Show(0f);
                PaintNotice(snapshot, settings, exoValid, now);
            }

            Camera eye = SceneSingleton<CameraStateManager>.i != null ? SceneSingleton<CameraStateManager>.i.mainCamera : null;
            Start(motion);
            PaintTape(snapshot);
            if (!menuOpen) PaintThreats(snapshot, now);
            else missileShown = false;
            if (eye != null)
            {
                if (!menuOpen)
                {
                    PaintLock(eye, snapshot);
                    PaintReticle(eye, snapshot);
                    PaintHitmarker(Mathf.Max(hitmarkerTimer, snapshot.HitmarkerTimer), hitmarkerTimer > 0f ? hitmarkerIsKill : snapshot.HitmarkerIsKill);
                }
                float halfFov = Mathf.Atan(Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * eye.aspect) * Mathf.Rad2Deg;
                // The HUD comes back a moment before the switch ends: its map is the new unit's already.
                Unit own = camera.IsTransitioning ? camera.TransitTarget : camera.ControlledUnit;
                if (menuOpen || own == null) markers.Hide();
                else markers.Render(eye, own, own.NetworkHQ, DimHidden(settings), now);
                if (own != null)
                    minimap.Render(own, own.GlobalPosition(), own.NetworkHQ, snapshot, halfFov, Units, now, VanillaHudStyle.Tokens);
            }
            motion.End();
        }

        private static bool DimHidden(UnitControlSettings settings) => settings != null && settings.DimOccludedGroundMarkers.Value;

        public void Hide()
        {
            if (host != null) host.SetVisible(false);
        }

        public void Dispose()
        {
            if (host != null) host.Destroy();
            host = null;
            font = null;
            nextFontTry = 0f;
            hintUntil = 0f;
            ex3HintUntil = 0f;
            ex3HintStarted = false;
            lastEx3Valid = false;
        }

        // ---- Build -------------------------------------------------------------------------------------------------

        internal static AvUnits Units =>
            PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? AvUnits.Metric : AvUnits.Imperial;

        internal static float Speed(UnitHudSnapshot s) =>
            Mathf.Abs(s.SpeedMps) * (Units == AvUnits.Metric ? 3.6f : s.Kind == SurfaceUnitKind.Ship ? 1.94384f : 2.23694f);

        internal static string SpeedUnit(UnitHudSnapshot s) =>
            Units == AvUnits.Metric ? "KM/H" : s.Kind == SurfaceUnitKind.Ship ? "KT" : "MPH";

        private bool Build(Transform hostParent, float now)
        {
            bool alive = host != null && host.Root != null;
            TMP_FontAsset found = null;
            Material material = null;
            if (font == null && now >= nextFontTry)
            {
                nextFontTry = now + FontRetry;
                VanillaHudStyle.TryHudFont(out found, out material);
            }
            // The game's HUD font only exists once its combat HUD does, so the first build may use the stand-in face.
            if (alive && found == null) return true;
            if (found == null && font != null) VanillaHudStyle.TryHudFont(out found, out material);
            if (host != null) host.Destroy();
            font = found;
            TMP_FontAsset face = found != null ? found : AvType.Face(AvFace.Mono);
            if (face == null) { host = null; return false; }
            if (material == null) material = face.material;

            host = AvHudHost.Create("BoscaliUnitControlHud", hostParent, sortingOrder: 12);
            main = Layer(host.Data, "Main", out mainGroup);
            header = Layer(host.Alerts, "Transit", out transitGroup);
            markers = new UnitMarkers(main);
            minimap = new UnitMinimap(main, face, material, GlassType.Label);
            moving = AvLay.Child(main, "Motion");
            AvLay.Fill(moving);
            AvLay.Nest(moving, false);
            veil = GlassPen.On(main, "Veil", flat: true);
            weapon = GlassPen.On(main, "Weapon", flat: true);
            vehicle = GlassPen.On(main, "Vehicle", flat: true);
            middle = GlassPen.On(main, "Gauges", flat: true);
            dial = GlassPen.On(main, "Turret", flat: true);
            helm = GlassPen.On(main, "Helm", flat: true);
            ex3 = GlassPen.On(main, "Ex3", flat: true);
            notice = GlassPen.On(main, "Notice", flat: true);
            motion = GlassPen.On(moving, "Marks", flat: true);
            transit = GlassPen.On(header, "Transit", flat: true);
            art = weapon.Picture("WeaponArt");
            // The game's weapon art is light on black, drawn additively; its own material makes the black vanish.
            Image gameArt = SceneSingleton<CombatHUD>.i != null && SceneSingleton<CombatHUD>.i.weaponStatus != null ? SceneSingleton<CombatHUD>.i.weaponStatus.weaponImage : null;
            if (gameArt != null) art.material = gameArt.material;
            nextReadout = 0f;
            return true;
        }

        private static RectTransform Layer(RectTransform parent, string name, out CanvasGroup group)
        {
            RectTransform layer = AvLay.Child(parent, name);
            AvLay.Fill(layer);
            group = layer.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            return layer;
        }

        // The start-up of an aircraft's instruments is not this display's.
        private static void Start(GlassPen pen)
        {
            pen.Begin();
            pen.Draw = 1f;
        }

        // ---- Text helpers ------------------------------------------------------------------------------------------

        private ReadOnlySpan<char> Line => chars.AsSpan(0, length);
        private void Write(string text) => length = AvNumFormat.Append(chars, 0, text);
        private void Add(string text) => length = AvNumFormat.Append(chars, length, text);
        private void Add(double value, int decimals = 0) => length = AvNumFormat.Write(chars, length, value, decimals);
        private void AddDistance(float metres) => length = AvUnitTable.DistanceReading(chars, length, metres, Units);

        private void WriteUpper(string text)
        {
            Write(text);
            for (int i = 0; i < length; i++) chars[i] = char.ToUpperInvariant(chars[i]);
        }

        // ---- The top right corner ----------------------------------------------------------------------------------

        private static float View => HudGlass.View.x;

        // The soft dusk the aircraft has in this corner, so the words read on a bright sky.
        private void PaintVeil()
        {
            const int cols = 12, rows = 6;
            const float w = WeaponW + Gap + VehicleW + 150f, h = HudZones.RowH + 120f, dx = w / cols, dy = h / rows;
            veil.Place(View - w * HudGlass.K, 0f, HudGlass.K);
            Start(veil);
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++) veil.Dusk(c * dx, r * dy, dx, dy, Dusk(c, r), Dusk(c + 1, r), Dusk(c + 1, r + 1), Dusk(c, r + 1));
            veil.End();

            float Dusk(int c, int r) => 0.54f * Mathf.SmoothStep(0f, 1f, c * dx / 150f) * Mathf.SmoothStep(0f, 1f, 1f - r / (float)rows);
        }

        private void PaintWeapon(UnitHudSnapshot s)
        {
            bool armed = s.SelectedGroupIndex >= 0 && s.SelectedGroupIndex < s.WeaponSlotCount;
            weapon.Show(armed ? 1f : 0f);
            if (!armed) return;

            float k = HudGlass.K;
            weapon.Place(View - WeaponW * k, 0f, k);
            Start(weapon);
            weapon.Cap(0f, WeaponW);
            ref WeaponGroupHudSlot slot = ref s.WeaponSlots[s.SelectedGroupIndex];
            bool energy = slot.Category == WeaponGroupCategory.Laser, dry = !energy && slot.Ammo <= 0, blind = slot.RequiresRadar && !slot.RadarLinked;
            bool low = !energy && slot.MaxAmmo > 0 && slot.Ammo <= slot.MaxAmmo * 0.2f, wait = dry || slot.Reloading;
            const float right = ArtX + ArtW, nameY = 19f, lineY = 74f;

            Write(string.Empty);
            Add(energy ? Mathf.Round(slot.Reload01 * 100f) : slot.Ammo);
            weapon.Text(Line, CountX, 40f, length <= 3 ? GlassType.Count : GlassType.Alert, wait || low ? ScopeTone.Amber : ScopeTone.White, HudAlign.Center);
            Write(energy ? "%" : "/");
            if (!energy) Add(slot.MaxAmmo);
            if (energy || slot.MaxAmmo > 0) weapon.Text(Line, CountX, 90f, GlassType.Body, ScopeTone.Ink, HudAlign.Center);

            float used = blind ? weapon.Chip("NO RADAR", right, nameY, ScopeTone.Red, false, HudAlign.Right)
                : dry ? weapon.Chip("EMPTY", right, nameY, ScopeTone.Amber, false, HudAlign.Right)
                : slot.Reloading ? weapon.Chip("RELOAD", right, nameY, ScopeTone.Amber, false, HudAlign.Right) : 0f;
            float room = ArtW - (used > 0f ? used + 10f : 0f);
            WriteUpper(string.IsNullOrEmpty(slot.Name) ? "WEAPON" : slot.Name);
            weapon.Fit(Line, ArtX, nameY, room, weapon.Width(length, GlassType.Name) <= room ? GlassType.Name : GlassType.Body, dry ? ScopeTone.Dim : ScopeTone.White);
            Art();

            // The rounds left as a lying gauge; its end leads to the count.
            ScopeTone rim = wait || low ? ScopeTone.Amber : ScopeTone.Ink;
            float left = energy ? slot.Reload01 : slot.MaxAmmo > 0 ? Mathf.Clamp01(slot.Ammo / (float)slot.MaxAmmo) : 1f, full = (ArtW - 8f) * left;
            weapon.Line(ArtX, GaugeY + 5f, right, GaugeY + 5f, rim, 0.8f, GlassType.Thin);
            weapon.Line(ArtX, GaugeY - 6f, ArtX, GaugeY + 5f, rim, 0.8f, GlassType.Thin);
            weapon.Line(right, GaugeY - 6f, right, GaugeY + 5f, rim, 0.8f, GlassType.Thin);
            weapon.Fill(ArtX + 4f, GaugeY - 5f, full, 6f, rim);
            if (left > 0f) weapon.Fill(ArtX + 2.5f + full, GaugeY - 8f, 3f, 11f, ScopeTone.White);
            weapon.Line(right, GaugeY, right + 8f, GaugeY, rim);
            weapon.Line(right + 8f, GaugeY, right + 18f, lineY, rim);
            weapon.Line(right + 18f, lineY, WeaponW + 16f, lineY, rim);

            // Every group: its key, and under it what it has left. The one in hand stands in brackets.
            const float pitch = 34f, y = 88f;
            for (int i = 0; i < s.WeaponSlotCount && i < 8; i++)
            {
                ref WeaponGroupHudSlot g = ref s.WeaponSlots[i];
                bool held = i == s.SelectedGroupIndex;
                float x = ArtX + 13f + i * pitch, rest = g.MaxAmmo > 0 ? Mathf.Clamp01(g.Ammo / (float)g.MaxAmmo) : 1f;
                Write(string.Empty);
                Add(i + 1);
                weapon.Text(Line, x, y, GlassType.Body, held ? ScopeTone.White : rest > 0f ? ScopeTone.Ink : ScopeTone.Faint, HudAlign.Center);
                weapon.Fill(x - 8f, y + 13f, 16f * rest, 2f, held ? ScopeTone.White : ScopeTone.Ink);
                if (rest <= 0f) weapon.Line(x - 8f, y + 6f, x + 8f, y - 6f, ScopeTone.Dim);
                if (!held) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    float at = x + side * 13f;
                    weapon.Line(at, y - 12f, at, y + 16f, ScopeTone.White); weapon.Line(at, y - 12f, at - side * 5f, y - 12f, ScopeTone.White); weapon.Line(at, y + 16f, at - side * 5f, y + 16f, ScopeTone.White);
                }
            }
            weapon.End();
        }

        private void Art()
        {
            AvBind.Active(art, WeaponIcon != null);
            if (WeaponIcon == null) return;
            Texture2D texture = WeaponIcon.texture;
            Rect cut = WeaponIcon.textureRect;
            if (art.texture != texture) art.texture = texture;
            art.uvRect = new Rect(cut.x / texture.width, cut.y / texture.height, cut.width / texture.width, cut.height / texture.height);
            float size = Mathf.Min(ArtW / cut.width, 24f / cut.height);
            weapon.Put(art, ArtX, 43f - cut.height * size * 0.5f, cut.width * size, cut.height * size, weapon.Paint(ScopeTone.Ink));
        }

        private float lampX;

        // Left of the weapon; on a narrow screen, where the bearing needs the room, below it.
        private void PaintVehicle(UnitHudSnapshot s)
        {
            float k = HudGlass.K, w = View;
            bool below = (WeaponW + Gap + VehicleW) * k > w * 0.5f - TapeSpanDeg * TapePxPerDeg - 10f;
            vehicle.Place(w - (below ? WeaponW : WeaponW + Gap + VehicleW) * k, below ? HudZones.RowH * k + 12f : 0f, k);
            Start(vehicle);
            if (!below) vehicle.Cap(0f, VehicleW);
            float x = below ? ArtX : 12f;
            WriteUpper(!string.IsNullOrEmpty(s.UnitTypeName) ? s.UnitTypeName : s.Callsign);
            vehicle.Fit(Line, x, 19f, VehicleW - 12f, GlassType.Body, ScopeTone.White);

            lampX = x;
            if (s.HasOnboardRadar || s.HasLinkedRadar) Lamp(AvIcon.RadarDish, s.RadarJammed ? "JAM" : s.HasOnboardRadar ? null : "LINK", s.RadarActive, s.RadarJammed);
            if (s.CanDeploy) Lamp(s.IsDeployed ? AvIcon.ArrowDown : AvIcon.ArrowUp, "DEP", s.IsDeployed, s.IsDeployTransitioning);
            if (s.CanDeployCargo || s.CargoDeploying)
            {
                Write(string.Empty);
                Add(s.CargoCount);
                Lamp(AvIcon.Stack2, Line, s.CargoCount > 0, s.CargoDeploying);
            }
            if (s.WeaponSlotCount > 1)
                Lamp(AvIcon.Shield, s.UnselectedStance == TurretAiStance.Engage ? "ENG" : s.UnselectedStance == TurretAiStance.Hold ? "HOLD" : "DEF", s.UnselectedStance != TurretAiStance.Hold, false);
            Lamp(AvIcon.Eye, "NVG", s.Camera.NightVisionActive, false);

            if (s.HomeAircraft != HomeAircraftStatus.None)
            {
                WriteUpper(s.HomeAircraftLabel);
                vehicle.Fit(Line, x, 84f, VehicleW - 12f, GlassType.Label, s.HomeAircraft == HomeAircraftStatus.Destroyed ? ScopeTone.Red : ScopeTone.Ink);
            }
            vehicle.End();
        }

        // A sign and a short word; what is on has a line under it.
        private void Lamp(AvIcon icon, ReadOnlySpan<char> word, bool lit, bool caution)
        {
            const float y = 50f;
            ScopeTone tone = caution ? ScopeTone.Amber : lit ? ScopeTone.White : ScopeTone.Ink;
            vehicle.Icon(icon, lampX + 10f, y, 20f, tone);
            float w = 20f;
            if (!word.IsEmpty) w += 5f + vehicle.Text(word, lampX + 25f, y, GlassType.Label, tone);
            if (lit || caution) vehicle.Fill(lampX, y + 14f, w, 2f, tone);
            lampX += w + 14f;
        }

        // ---- Gauges beside the reticle -----------------------------------------------------------------------------

        private void PaintMiddle(UnitHudSnapshot s, bool hidden)
        {
            middle.Show(hidden ? 0f : 1f);
            if (hidden) return;
            Start(middle);
            float k = middle.K, wide = View * 0.5f;
            // The two curves keep clear of the edges of a narrow screen.
            float r = Mathf.Min(GaugeR, wide - 130f * k);

            float hull = Mathf.Clamp01(s.HullHealth01), throttle = s.Kind != SurfaceUnitKind.Emplacement ? Mathf.Abs(s.NormalizedThrottle) : 1f;
            // Near empty the figure stands where the name would; then both names step down together.
            float under = Mathf.Min(hull, throttle) < 0.12f ? 40f : 20f;
            ScopeTone state = hull <= 0.28f ? ScopeTone.Red : hull <= 0.55f ? ScopeTone.Amber : ScopeTone.Ink;
            Gauge(-1, r, hull, Mathf.Ceil(hull * 100f), "HULL", state, under);

            if (s.Kind != SurfaceUnitKind.Emplacement)
            {
                bool metric = Units == AvUnits.Metric, ship = s.Kind == SurfaceUnitKind.Ship;
                Write(string.Empty);
                Add(Mathf.Abs(s.SpeedMps) * (metric ? 3.6f : ship ? 1.94384f : 2.23694f));
                float x = -(r - 58f), mark = x + middle.Text(Line, x, -20f * k, GlassType.Title, ScopeTone.White) + 6f * k;
                middle.Text(metric ? "km/h" : ship ? "kt" : "mph", mark, -14f * k, GlassType.Label, ScopeTone.Ink);
                string drive = DriveWord(s, out bool caution);
                middle.Text(drive, x, 14f * k, GlassType.Label, caution ? ScopeTone.Amber : ScopeTone.Ink);
                if (s.CanDive)
                {
                    Write(MfdStrings.Submarine.Depth);
                    Add(" ");
                    AddDistance(s.KeelDepthMeters);
                    middle.Text(Line, x, 40f * k, GlassType.Label, s.IsDived ? ScopeTone.White : ScopeTone.Ink);
                }
                Gauge(1, r, throttle, Mathf.Round(throttle * 100f), "THROTTLE", s.NormalizedThrottle < -0.01f ? ScopeTone.Amber : ScopeTone.Ink, under);
            }

            // Locked, the reading is the target's: its name on top, its distance as the range.
            if (s.HasLockedTarget)
            {
                WriteUpper(string.IsNullOrEmpty(s.LockedTargetName) ? "TARGET" : s.LockedTargetName);
                middle.Fit(Line, r - 58f, -50f * k, 230f * k, GlassType.Label, ScopeTone.Red, HudAlign.Right);
            }
            if (s.WeaponSlotCount > 0)
            {
                float metres = s.HasLockedTarget ? s.LockedTargetRangeMeters : s.ImpactRangeMeters;
                Write("--");
                if (metres > 5f) { Write(string.Empty); AddDistance(metres); }
                middle.Text(Line, r - 58f, -20f * k, GlassType.Value, ScopeTone.White, HudAlign.Right);
                if (metres > 5f && s.FlightTimeSeconds > 0.15f)
                {
                    Write(string.Empty);
                    Add(s.FlightTimeSeconds, 1);
                    Add("s");
                    middle.Text(Line, r - 58f, 14f * k, GlassType.Label, ScopeTone.Ink, HudAlign.Right);
                }
            }
            middle.End();
        }

        // The curve of the fuel and throttle gauges: a thin rim closed at both ends, the bar over it, a white tick at the value and the figure on a bent line.
        private void Gauge(int side, float r, float value, float percent, string name, ScopeTone tone, float under)
        {
            float k = middle.K, middleDeg = side * 90f, low = middleDeg + side * GaugeSpan, high = middleDeg - side * GaugeSpan, at = Mathf.Lerp(low, high, value);
            middle.Arc(0f, 0f, r + 5f, low, high, tone, 0.8f, GlassType.Thin);
            Tick(middle, low, r - 5f, r + 5f, tone, GlassType.Thin);
            Tick(middle, high, r - 5f, r + 5f, tone, GlassType.Thin);
            if (value > 0.005f) middle.Arc(0f, 0f, r - 1f, low, at, tone, 1f, 5f);
            Tick(middle, at, r - 7f, r + 9f, ScopeTone.White, 3f);
            GlassPen.Polar(at, r + 9f, out float x, out float y);
            Write(string.Empty);
            Add(percent);
            Add("%");
            middle.Callout(x, y, side, Line, GlassType.Body, tone, tone == ScopeTone.Ink ? ScopeTone.White : tone);
            GlassPen.Polar(low, r, out x, out y);
            middle.Text(name, x, y + under * k, GlassType.Label, ScopeTone.Ink, HudAlign.Center);
        }

        private static void Tick(GlassPen pen, float deg, float from, float to, ScopeTone tone, float width, float cy = 0f)
        {
            GlassPen.Polar(deg, from, out float ax, out float ay);
            GlassPen.Polar(deg, to, out float bx, out float by);
            pen.Line(ax, cy + ay, bx, cy + by, tone, 1f, width);
        }

        internal static string DriveWord(UnitHudSnapshot s, out bool caution)
        {
            caution = true;
            if (s.AutoStopActive) return "EMERGENCY STOP";
            if (s.IsDeployTransitioning) return s.IsDeployed ? "DEPLOYING" : "PACKING UP";
            if (s.BrakeActive) return "BRAKE";
            caution = false;
            if (s.Kind == SurfaceUnitKind.Ship) return ShipHelmMath.TelegraphLabel(s.Telegraph);
            if (s.IsDeployed) return "DEPLOYED";
            if (s.CruiseControlActive) return "CRUISE";
            return s.NormalizedThrottle < -0.05f ? "REVERSE" : s.NormalizedThrottle > 0.05f ? "DRIVE" : "IDLE";
        }

        // ---- The bottom --------------------------------------------------------------------------------------------

        private static readonly float[] VehicleHull = { -0.55f, -0.8f, -0.35f, -1f, 0.35f, -1f, 0.55f, -0.8f, 0.55f, 1f, -0.55f, 1f };
        private static readonly float[] ShipHull = { 0f, -1.15f, 0.28f, -0.6f, 0.32f, 0.8f, 0.22f, 1f, -0.22f, 1f, -0.32f, 0.8f, -0.28f, -0.6f };
        private static readonly float[] GunBase = { -0.7f, -0.7f, 0.7f, -0.7f, 0.7f, 0.7f, -0.7f, 0.7f };

        // Hull and turret from above, up is where the camera looks, as on the map. Beside it how high the gun points.
        private void PaintDial(UnitHudSnapshot s)
        {
            dial.Show(s.HasTurret ? 1f : 0f);
            if (!s.HasTurret) return;
            float k = HudGlass.K, yaw = s.Camera.CameraYawDeg, hull = Scalar.Wrap180(s.HeadingDeg - yaw);
            dial.Place(View - 104f * k, HudGlass.Height - 104f * k, k);
            Start(dial);
            dial.Ring(0f, 0f, DialR, ScopeTone.Ink, 0.8f, GlassType.Thin);
            for (int i = 0; i < 12; i++) Tick(dial, i * 30f, DialR, DialR + (i % 3 == 0 ? 8f : 4f), ScopeTone.Ink, GlassType.Thin);
            dial.Shape(s.Kind == SurfaceUnitKind.Ship ? ShipHull : s.Kind == SurfaceUnitKind.Emplacement ? GunBase : VehicleHull, 0f, 0f, 44f, 44f, hull, ScopeTone.Ink);

            float gun = Scalar.Wrap180(Vec3.HeadingDeg(new Vec3(s.BoreDirection.X, 0f, s.BoreDirection.Z)) - yaw);
            dial.Ring(0f, 0f, 13f, ScopeTone.White);
            Tick(dial, gun, 13f, DialR - 6f, ScopeTone.White, GlassType.Bold);
            Tick(dial, gun, DialR - 4f, DialR + 10f, ScopeTone.White, GlassType.Bold);

            const float px = -186f, py = 62f, reach = 52f;
            dial.Arc(px, py, reach, 0f, 100f, ScopeTone.Ink, 0.8f, GlassType.Thin);
            dial.Line(px, py, px + reach, py, ScopeTone.Ink, 0.45f, GlassType.Thin);
            GlassPen.Polar(90f - Mathf.Clamp(s.TurretElevationDeg, -10f, 90f), reach + 6f, out float ex, out float ey);
            dial.Line(px, py, px + ex, py + ey, ScopeTone.White, 1f, GlassType.Bold);
            Write(s.TurretElevationDeg >= 0f ? "+" : string.Empty);
            Add(Mathf.Round(s.TurretElevationDeg));
            dial.Text(Line, px - 8f, py, GlassType.Body, ScopeTone.White, HudAlign.Right);
            dial.End();
        }

        // A curve like the edge of a wheel: the bright part is what the helm may use, the white mark is the rudder, the bar over it how fast she turns.
        private void PaintHelm(UnitHudSnapshot s)
        {
            bool ship = s.Kind == SurfaceUnitKind.Ship;
            helm.Show(ship ? 1f : 0f);
            if (!ship) return;
            const float fullTurn = 3f;
            float k = HudGlass.K, limit = Mathf.Clamp01(s.AllowedSteerRate);
            bool limited = limit < 0.5f;
            helm.Place(View * 0.5f, HudGlass.Height - 104f * k, k);
            Start(helm);
            ScopeTone rim = limited ? ScopeTone.Amber : ScopeTone.Ink;
            helm.Arc(0f, HelmR, HelmR, -HelmSpan, HelmSpan, ScopeTone.Ink, 0.45f, GlassType.Thin);
            helm.Arc(0f, HelmR, HelmR, -HelmSpan * limit, HelmSpan * limit, rim, 1f, GlassType.Bold);
            for (int i = -4; i <= 4; i++) Tick(helm, HelmSpan * i / 4f, HelmR, HelmR + (i == 0 ? 12f : 6f), ScopeTone.Ink, GlassType.Thin, HelmR);
            Tick(helm, -HelmSpan * limit, HelmR - 8f, HelmR + 8f, rim, GlassType.Line, HelmR);
            Tick(helm, HelmSpan * limit, HelmR - 8f, HelmR + 8f, rim, GlassType.Line, HelmR);
            float turn = Mathf.Clamp(s.RateOfTurnDegPerSec / fullTurn, -1f, 1f) * HelmSpan;
            if (Mathf.Abs(turn) > 0.1f) helm.Arc(0f, HelmR, HelmR + 14f, 0f, turn, ScopeTone.Ink, 1f, 6f);
            float rudder = Mathf.Clamp(s.RudderNormalized, -1f, 1f) * HelmSpan;
            GlassPen.Polar(rudder, HelmR - 13f, out float x, out float y);
            helm.Shape(GlassShapes.Triangle, x, HelmR + y, 9f, 9f, rudder, ScopeTone.White, fill: true);

            if (s.HeadingHoldActive)
            {
                Write("HOLD ");
                Add(Mathf.Round(Scalar.Wrap360(s.HeadingHoldTargetDeg)) % 360f);
            }
            else
            {
                Write(string.Empty);
                Add(Mathf.Abs(s.RateOfTurnDegPerSec), 1);
                Add(s.RateOfTurnDegPerSec < -0.05f ? "/s PORT" : s.RateOfTurnDegPerSec > 0.05f ? "/s STBD" : "/s");
            }
            helm.Text(Line, 0f, 44f, GlassType.Body, s.HeadingHoldActive ? ScopeTone.White : ScopeTone.Ink, HudAlign.Center);
            if (limited) helm.Text("FLIGHT OPS", 0f, -30f, GlassType.Label, ScopeTone.Amber, HudAlign.Center);
            helm.End();
        }

        private void PaintEx3(in Ex3Telemetry exo, bool exoValid, bool hidden, bool seated)
        {
            ex3.Show(exoValid && !hidden ? 1f : 0f);
            if (!exoValid || hidden) return;

            float k = HudGlass.K;
            ex3.Place(0f, 0f, k);
            Start(ex3);

            const float barW = 144f, barH = 6f, gap = 20f;
            const float pipW = 28f, pipH = 6f, pipGap = 8f;
            float cx = View * 0.5f / k;
            float bottom = HudGlass.Height / k * (seated ? 0.70f : 1f);        // in the cab: over the windscreen's sill
            float leftX = cx - gap * 0.5f - barW;
            float rightX = cx + gap * 0.5f;
            float topRowY = bottom - 110f;
            float barY = bottom - 96f;
            float labelRowY = bottom - 78f;
            float pipY = bottom - 78f;
            float dashLabelY = bottom - 60f;

            string mode = Ex3HudMath.ModeLabel(exo.Mode, exo.Overheated, out bool modeCaution);
            ex3.Text(mode, leftX, topRowY, GlassType.Label, exo.Overheated ? ScopeTone.Red : modeCaution ? ScopeTone.Amber : ScopeTone.White);

            Write("AGL ");
            Add(Mathf.Max(0f, exo.AglMeters));
            Add("M");
            ex3.Text(Line, cx, topRowY, GlassType.Label, exo.Grounded ? ScopeTone.Dim : ScopeTone.Ink, HudAlign.Center);

            string deflect = Ex3HudMath.DeflectState(exo.DeflectorActive, exo.DeflectorCooldown01, out bool defReady, out bool defCaution, out int defPct);
            if (defReady || defCaution)
            {
                ex3.Text(deflect, rightX + barW, topRowY, GlassType.Label, defCaution ? ScopeTone.Amber : ScopeTone.White, HudAlign.Right);
            }
            else
            {
                Write(deflect);
                Add(defPct);
                Add("%");
                ex3.Text(Line, rightX + barW, topRowY, GlassType.Label, ScopeTone.Dim, HudAlign.Right);
            }

            bool lowFuel = Ex3HudMath.IsFuelLow(exo.Fuel01);
            PaintEx3Bar(leftX, barY, barW, barH, exo.Fuel01, lowFuel ? ScopeTone.Amber : ScopeTone.White);
            Write("FUEL ");
            Add(Mathf.Round(Mathf.Clamp01(exo.Fuel01) * 100f));
            Add("%");
            ex3.Text(Line, leftX, labelRowY, GlassType.Label, lowFuel ? ScopeTone.Amber : ScopeTone.Ink);

            bool highHeat = Ex3HudMath.IsHeatHigh(exo.Heat01, exo.Overheated);
            PaintEx3Bar(rightX, barY, barW, barH, exo.Heat01, exo.Overheated ? ScopeTone.Red : highHeat ? ScopeTone.Amber : ScopeTone.Ink);
            Write(exo.Overheated ? "HOT " : "HEAT ");
            Add(Mathf.Round(Mathf.Clamp01(exo.Heat01) * 100f));
            Add("%");
            ex3.Text(Line, rightX + barW, labelRowY, GlassType.Label, exo.Overheated ? ScopeTone.Red : highHeat ? ScopeTone.Amber : ScopeTone.Ink, HudAlign.Right);

            int pipCount = exo.MaxDashCharges > 0 ? Math.Min((int)exo.MaxDashCharges, 4) : 2;
            float totalPipW = pipCount * pipW + (pipCount - 1) * pipGap;
            float pipStartX = cx - totalPipW * 0.5f;
            for (int i = 0; i < pipCount; i++)
            {
                float px = pipStartX + i * (pipW + pipGap);
                float fill = Ex3HudMath.DashPipFill(i, exo.DashCharges, exo.DashCooldown01);
                bool full = i < exo.DashCharges;
                ex3.Line(px, pipY + pipH, px + pipW, pipY + pipH, ScopeTone.Ink, 0.55f, GlassType.Thin);
                if (fill > 0.01f)
                    ex3.Fill(px + 1f, pipY + 1f, (pipW - 2f) * fill, pipH - 2f, full ? ScopeTone.White : ScopeTone.Dim);
            }
            ex3.Text("DASH", cx, dashLabelY, GlassType.Label, exo.DashCharges > 0 ? ScopeTone.Ink : ScopeTone.Dim, HudAlign.Center);
            ex3.End();
        }

        private void PaintEx3Bar(float x, float y, float width, float height, float fill, ScopeTone tone)
        {
            ex3.Line(x, y + height, x + width, y + height, ScopeTone.Ink, 0.65f, GlassType.Thin);
            ex3.Fill(x + 1f, y + 1f, (width - 2f) * Mathf.Clamp01(fill), height - 2f, tone);
            for (int i = 0; i < 5; i++)
            {
                float tx = x + width * i / 4f;
                float arm = i == 0 || i == 4 ? 3f : 2f;
                ex3.Line(tx, y - arm, tx, y + height + arm, ScopeTone.Ink, 0.55f, GlassType.Thin);
            }
        }

        private void PaintNotice(UnitHudSnapshot s, UnitControlSettings settings, bool exoValid, float now)
        {
            // The keys are said once a mission, not again on every hop to the next unit.
            bool hint;
            if (exoValid)
            {
                if (!ex3HintStarted)
                {
                    ex3HintStarted = true;
                    ex3HintUntil = now + HintSeconds;
                }
                hint = now < ex3HintUntil && settings != null && settings.ShowControlHints.Value;
            }
            else
            {
                if (hintUntil == 0f) hintUntil = now + HintSeconds;
                hint = now < hintUntil && settings != null && settings.ShowControlHints.Value;
            }
            bool banner = !string.IsNullOrEmpty(s.StatusBanner);
            notice.Show(banner || hint ? 1f : 0f);
            if (!banner && !hint) return;
            float k = HudGlass.K;
            notice.Place(0f, 0f, k);
            Start(notice);
            if (banner)
            {
                const float y = 380f;
                notice.Rail(0f, y - 17f, 34f, ScopeTone.Amber);
                notice.Shape(GlassShapes.Triangle, 24f, y + 1f, 9f, 9f, 0f, ScopeTone.Amber);
                notice.Fit(s.StatusBanner, 44f, y, 520f, GlassType.Body, ScopeTone.Amber);
            }
            if (hint)
            {
                if (exoValid)
                {
                    notice.Text(Ex3HudMath.ControlHint, View * 0.5f / k, HudGlass.Height / k - 20f, GlassType.Label, ScopeTone.Dim, HudAlign.Center);
                }
                else
                {
                    Write(settings.MenuKey.ToString());
                    Add(" MENU   ");
                    Add(settings.ReleaseControlKey.Value.ToString());
                    Add(" LEAVE");
                    for (int i = 0; i < length; i++) chars[i] = char.ToUpperInvariant(chars[i]);
                    notice.Text(Line, View * 0.5f / k, HudGlass.Height / k - 20f, GlassType.Label, ScopeTone.Dim, HudAlign.Center);
                }
            }
            notice.End();
        }

        // ---- Moving parts, counted from the middle of the screen ---------------------------------------------------

        private void PaintTape(UnitHudSnapshot s)
        {
            const float half = TapeSpanDeg * TapePxPerDeg;
            float yaw = s.Camera.CameraYawDeg, y = -HudGlass.Height * 0.5f + 66f;
            for (int d = Mathf.CeilToInt((yaw - TapeSpanDeg) / 5f) * 5; d <= yaw + TapeSpanDeg; d += 5)
            {
                float dx = (d - yaw) * TapePxPerDeg, fade = 1f - Mathf.Abs(dx) / half * 0.75f;
                bool major = d % 15 == 0;
                motion.Line(dx, y, dx, y - (major ? 14f : 7f), ScopeTone.Ink, fade, GlassType.Line);
                if (!major) continue;
                int bearing = (d % 360 + 360) % 360;
                Write(bearing == 0 ? "N" : bearing == 90 ? "E" : bearing == 180 ? "S" : bearing == 270 ? "W" : string.Empty);
                if (length == 0) Add(bearing);
                motion.Text(Line, dx, y - 28f, GlassType.Label, bearing % 90 == 0 ? ScopeTone.White : ScopeTone.Ink, HudAlign.Center, fade);
            }

            // Where the hull points and where the locked target lies, on the same scale.
            float hull = Scalar.Wrap180(s.HeadingDeg - yaw) * TapePxPerDeg, target = Scalar.Wrap180(s.LockedTargetBearingDeg - yaw) * TapePxPerDeg;
            if (s.Kind != SurfaceUnitKind.Emplacement && Mathf.Abs(hull) < half) motion.Fill(hull - 9f, y + 2f, 18f, 3f, ScopeTone.White);
            if (s.HasLockedTarget && Mathf.Abs(target) < half) motion.Diamond(target, y, 7f, ScopeTone.Red);
            motion.Shape(GlassShapes.Triangle, 0f, y + 15f, 7f, 7f, 0f, ScopeTone.White, 1f, 0f, fill: true);
            Write(string.Empty);
            Add(Mathf.Round(Scalar.Wrap360(yaw)) % 360f);
            motion.Text(Line, 0f, y + 36f, GlassType.Name, ScopeTone.White, HudAlign.Center);
        }

        private void PaintReticle(Camera eye, UnitHudSnapshot s)
        {
            string problem = Problem(s);
            float ringX = 0f, ringY = 0f;
            bool boreSeen = !s.HasBorePoint;
            if (s.HasBorePoint && Project(eye, new Vector3(s.BorePoint.X, s.BorePoint.Y, s.BorePoint.Z), out float bx, out float by))
            {
                ringX = bx;
                ringY = by;
                boreSeen = true;
            }
            bool aligned = boreSeen && ringX * ringX + ringY * ringY < AlignedPx * AlignedPx, loaded = s.ReloadProgress01 > 0.99f;
            ScopeTone aim = problem != null ? ScopeTone.Amber : aligned && loaded ? ScopeTone.White : ScopeTone.Ink;

            if (s.Camera.Mode == SurfaceCameraMode.Optic || s.Camera.Mode == SurfaceCameraMode.Binoculars) PaintSight(s, aim);
            else Cross(8f, 18f, aim);
            motion.Fill(-1.5f, -1.5f, 3f, 3f, aim);

            // The ring is the gun: where it points, and closed once it is loaded.
            if (boreSeen && s.WeaponSlotCount > 0)
            {
                if (loaded) motion.Ring(ringX, ringY, 13f, aligned ? ScopeTone.White : ScopeTone.Ink);
                else
                {
                    motion.Ring(ringX, ringY, 13f, ScopeTone.Ink, 0.45f, GlassType.Thin);
                    motion.Arc(ringX, ringY, 13f, 0f, 360f * Mathf.Clamp01(s.ReloadProgress01), ScopeTone.Amber, 1f, GlassType.Bold);
                }
            }

            if (s.HasLockedTarget && s.HasLeadPoint && Project(eye, new Vector3(s.LeadPoint.X, s.LeadPoint.Y, s.LeadPoint.Z), out float lx, out float ly))
                motion.Diamond(lx, ly, 8f, ScopeTone.White);

            if (problem == null) return;
            Write(problem);
            if (s.BallisticStatus == BallisticStatus.Blocked && s.BlockedDistanceMeters > 1f)
            {
                Add(" ");
                AddDistance(s.BlockedDistanceMeters);
            }
            motion.Text(Line, 0f, 48f, GlassType.Body, ScopeTone.Amber, HudAlign.Center);
        }

        internal static string Problem(UnitHudSnapshot s) => s.WeaponSlotCount == 0 ? null : s.BallisticStatus switch
        {
            BallisticStatus.Blocked => "BLOCKED",
            BallisticStatus.OutOfRange => "OUT OF RANGE",
            BallisticStatus.ElevationLimit => "GUN LIMIT",
            BallisticStatus.Stowed => "STOWED",
            BallisticStatus.NoAmmo => "NO AMMO",
            _ => null,
        };

        private void Cross(float inner, float outer, ScopeTone tone)
        {
            motion.Line(-outer, 0f, -inner, 0f, tone);
            motion.Line(inner, 0f, outer, 0f, tone);
            motion.Line(0f, -outer, 0f, -inner, tone);
            motion.Line(0f, inner, 0f, outer, tone);
        }

        private void PaintSight(UnitHudSnapshot s, ScopeTone aim)
        {
            Cross(16f, 96f, aim);
            for (int i = 1; i <= 4; i++)
            {
                float at = 16f + i * 20f, arm = i % 2 == 0 ? 7f : 4f;
                motion.Line(-at, -arm, -at, arm, aim, 0.6f, GlassType.Thin);
                motion.Line(at, -arm, at, arm, aim, 0.6f, GlassType.Thin);
                motion.Line(-arm, at, arm, at, aim, 0.6f, GlassType.Thin);
            }
            motion.Brackets(-SightWidth * 0.5f, -SightHeight * 0.5f, SightWidth, SightHeight, 22f, ScopeTone.Ink, 0.8f);
            float power = s.Camera.ZoomMagnification;
            Write(string.Empty);
            Add(power, Mathf.Abs(power - Mathf.Round(power)) < 0.05f ? 0 : 1);
            Add("x");
            motion.Text(Line, SightWidth * 0.5f - 10f, -SightHeight * 0.5f + 18f, GlassType.Body, ScopeTone.White, HudAlign.Right);
        }

        /// <summary>The bracket on the locked target, or an arrow toward it at the edge; its name and range stand with the range.</summary>
        private void PaintLock(Camera eye, UnitHudSnapshot s)
        {
            Unit target = null;
            if (s.HasLockedTarget) new PersistentID { Id = s.LockedTargetId }.TryGetUnit(out target);
            if (target == null || target.disabled) return;

            Vector3 at = target.transform.position;
            float halfW = View * 0.5f, halfH = HudGlass.Height * 0.5f;
            bool ahead = Project(eye, at, out float x, out float y);
            if (!ahead || Mathf.Abs(x) > halfW - 18f || Mathf.Abs(y) > halfH - 18f)
            {
                Vector3 local = eye.transform.InverseTransformPoint(at);
                float deg = Mathf.Atan2(local.x, local.y) * Mathf.Rad2Deg;
                GlassPen.Polar(deg, 1f, out float dx, out float dy);
                motion.Arrow(dx * 300f, dy * 250f, deg, 14f, ScopeTone.Red, 1f, GlassType.Bold);
                return;
            }

            float distance = Mathf.Max(1f, Vector3.Distance(eye.transform.position, at));
            float size = Mathf.Clamp(target.maxRadius / (distance * Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad)) * halfH, 16f, 160f);
            motion.Brackets(x - size, y - size, size * 2f, size * 2f, Mathf.Min(10f, size * 0.5f), ScopeTone.Red, 1f, GlassType.Bold);
        }

        private void PaintThreats(UnitHudSnapshot s, float now)
        {
            float yaw = s.Camera.CameraYawDeg;
            if (s.HitDirectionTimer > 0.01f)
            {
                float from = Scalar.Wrap180(s.HitDirectionBearingDeg - yaw);
                motion.Arc(0f, 0f, 118f, from - 16f, from + 16f, ScopeTone.Red, Mathf.Clamp01(s.HitDirectionTimer / 1.2f), 5f);
            }

            bool missile = s.IncomingThreatCount > 0 && s.HasThreatBearing;
            if (missile && !missileShown) missileSince = now;
            missileShown = missile;
            if (!missile) return;

            // The aircraft's missile dart: it stands on the side the missile comes from and points at it.
            // shortcut: closing speed is taken as 700 m/s for the last-seconds flash; read the missile's speed if the timing matters.
            float bearing = Scalar.Wrap180(s.ClosestThreatBearingDeg - yaw), flash = HudFlash.FrameAlpha(now - missileSince, s.ClosestThreatRangeMeters / 700f);
            GlassPen.Polar(bearing, 176f, out float x, out float y);
            motion.Arc(0f, 0f, 146f, bearing - 12f, bearing + 12f, ScopeTone.Red, 1f, GlassType.Bold);
            motion.Shape(GlassShapes.Dart, x, y, 22f, 22f, bearing, ScopeTone.Red, flash, GlassType.Bold);
            Write(string.Empty);
            AddDistance(s.ClosestThreatRangeMeters);
            if (s.IncomingThreatCount > 1) { Add(" x"); Add(s.IncomingThreatCount); }
            int side = x >= 0f ? 1 : -1;
            motion.Callout(x + side * 26f, y, side, Line, GlassType.Name, ScopeTone.Red);
        }

        private void PaintHitmarker(float timer, bool kill)
        {
            if (timer <= 0.001f) return;
            float inner = 8f, outer = kill ? 20f : 15f, alpha = Mathf.Clamp01(timer / (kill ? 0.34f : 0.22f));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    motion.Line(sx * inner, sy * inner, sx * outer, sy * outer, kill ? ScopeTone.Red : ScopeTone.White, alpha, GlassType.Bold);
        }

        private void PaintTransit(UnitControlCameraState camera)
        {
            Start(transit);
            float k = transit.K, top = -HudGlass.Height * 0.5f, y = top + 126f, done = 0f;
            if (camera.InWreck)
            {
                // The moment on a lost unit: what was lost, and the line running out until the camera moves on.
                done = Mathf.Clamp01((Time.unscaledTime - camera.WreckSince) / UnitControlCameraState.WreckSeconds);
                SurfaceUnitKind kind = camera.ControlledKind;
                transit.Text(kind == SurfaceUnitKind.Ship ? "SHIP LOST" : kind == SurfaceUnitKind.Emplacement ? "POSITION LOST" : "VEHICLE LOST", 0f, y - 24f * k, GlassType.Title, ScopeTone.Red, HudAlign.Center);
                Unit lost = camera.ControlledUnit;
                WriteUpper(lost != null && !string.IsNullOrEmpty(lost.unitName) ? lost.unitName : string.Empty);
            }
            else
            {
                PaintSatellite(camera);
                transit.End();
                return;
            }
            transit.Text(Line, 0f, y + 26f * k, GlassType.Name, ScopeTone.Ink, HudAlign.Center);
            transit.Line(-150f, y + 4f, 150f, y + 4f, ScopeTone.Ink, 0.8f, GlassType.Thin);
            transit.Fill(-150f, y - 2f, 300f * done, 5f, ScopeTone.White);
            transit.End();
        }

        /// <summary>The satellite's picture during a unit switch: frame, cross, height, scale, north, and the new unit in a closing bracket.</summary>
        private void PaintSatellite(UnitControlCameraState camera)
        {
            const float side = 96f, top = 84f, inset = 20f;
            CameraStateManager mgr = SceneSingleton<CameraStateManager>.i;
            Camera eye = mgr != null ? mgr.mainCamera : null;
            Unit target = camera.TransitTarget;
            if (eye == null || target == null) return;
            ref readonly SwitchTransitionSample view = ref camera.Transit;
            Vector2 size = HudGlass.View;
            float right = size.x * 0.5f - side, bottom = size.y * 0.5f - top, left = -right, k = transit.K;

            transit.Brackets(left, -bottom, right * 2f, bottom * 2f, 44f, line: GlassType.Bold);
            for (int s = -1; s <= 1; s += 2)
            {
                transit.Line(s * 14f, 0f, s * 44f, 0f, ScopeTone.Ink, 0.8f, GlassType.Thin);
                transit.Line(0f, s * 14f, 0f, s * 44f, ScopeTone.Ink, 0.8f, GlassType.Thin);
            }

            transit.Text("SATELLITE", left + inset, 34f * k - bottom, GlassType.Title, ScopeTone.White);
            Write("HEIGHT ");
            AddDistance(view.ViewDistance);
            transit.Text(Line, left + inset, 72f * k - bottom, GlassType.Name);

            // Scale: the longest round length that fits.
            float metresPerUnit = 2f * view.ViewDistance * Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) / size.y;
            float metres = SwitchTransitionMath.RoundLength(200f * metresPerUnit), length = metres / metresPerUnit, foot = bottom - 24f;
            transit.Line(left + inset, foot, left + inset + length, foot, w: GlassType.Bold);
            for (int i = 0; i <= 2; i++)
                transit.Line(left + inset + length * i * 0.5f, foot, left + inset + length * i * 0.5f, foot - (i == 1 ? 6f : 10f));
            Write(string.Empty);
            AddDistance(metres);
            transit.Text(Line, left + inset, foot - 26f * k, GlassType.Name);

            // North on the picture, and where on the map the middle of it lies.
            float nx = right - 48f, ny = 52f - bottom;
            GlassPen.Polar(-view.YawDeg, 1f, out float dx, out float dy);
            transit.Line(nx - dx * 18f, ny - dy * 18f, nx + dx * 8f, ny + dy * 8f);
            transit.Arrow(nx + dx * 14f, ny + dy * 14f, -view.YawDeg, 8f, ScopeTone.White);
            transit.Text("N", nx + dx * 36f, ny + dy * 36f, GlassType.Name, ScopeTone.White, HudAlign.Center);
            GlobalPosition at = eye.transform.GlobalPosition();
            Write("X ");
            Add(at.x * 0.001f, 2);
            Add("  Z ");
            Add(at.z * 0.001f, 2);
            transit.Text(Line, right - inset, foot, GlassType.Name, align: HudAlign.Right);

            // The bracket closes on the new unit with each cut.
            if (!Project(eye, target.transform.position, out float x, out float y) || x < left || x > right || y < -bottom || y > bottom) return;
            float half = Mathf.Clamp(target.maxRadius / metresPerUnit * 1.2f, 22f, 260f) + 46f * view.Flash01;
            transit.Brackets(x - half, y - half, half * 2f, half * 2f, half * 0.45f, ScopeTone.White, 1f, GlassType.Bold);
            WriteUpper(string.IsNullOrEmpty(camera.TransitCallsign) ? "UNIT" : camera.TransitCallsign);
            transit.Text(Line, x, y + half + 30f * k, GlassType.Title, ScopeTone.White, HudAlign.Center);
            GlobalPosition goal = target.GlobalPosition();
            float ex = at.x - goal.x, ez = at.z - goal.z, range = Mathf.Sqrt(ex * ex + ez * ez);
            if (range < 100f) return;
            Write(string.Empty);
            AddDistance(range);
            transit.Text(Line, x, y + half + 62f * k, GlassType.Name, ScopeTone.Ink, HudAlign.Center);
        }

        internal static bool Project(Camera eye, Vector3 world, out float x, out float y)
        {
            Vector3 screen = eye.WorldToScreenPoint(world);
            float unit = HudGlass.Height / Mathf.Max(1, Screen.height);
            x = (screen.x - Screen.width * 0.5f) * unit;
            y = (Screen.height * 0.5f - screen.y) * unit;
            return screen.z > 0.1f;
        }

        // ---- A beast instead of a unit -----------------------------------------------------------------------------

        public void RenderBeast(Transform hostParent, BeastHud shown, HomeAircraftStatus home, UnitControlSettings settings)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (PlayerSettings.cinematicMode || DynamicMap.mapMaximized || cam == null || cam.mainCamera == null)
            {
                Hide();
                return;
            }
            float now = Time.unscaledTime;
            if (!Build(hostParent, now))
            {
                Hide();
                return;
            }
            host.SetVisible(true);
            host.RefreshLikeGlass();
            AvBind.Active(transitGroup, false);
            AvBind.Active(art, false);
            AvBind.Active(mainGroup, true);
            AvBind.Alpha(mainGroup, 1f);
            Camera eye = cam.mainCamera;

            UnitHudSnapshot s = beastSnapshot;
            s.Kind = SurfaceUnitKind.GroundVehicle;
            s.SpeedMps = shown.SpeedMps;
            s.HeadingDeg = shown.HeadingDeg;
            s.Camera.CameraYawDeg = shown.CameraYawDeg;
            s.HullHealth01 = shown.Core01;
            s.NormalizedThrottle = Mathf.Clamp01(shown.Heat01);
            s.ImpactRangeMeters = shown.AimRange;
            s.WeaponSlotCount = 1;
            s.ReloadProgress01 = 1f;
            s.HomeAircraft = home;
            Unit target = shown.Target;
            s.HasLockedTarget = target != null && !target.disabled;
            if (s.HasLockedTarget)
            {
                Vector3 to = target.transform.position - shown.Position.ToLocalPosition();
                s.LockedTargetId = target.persistentID.Id;
                s.LockedTargetName = target.unitName;
                s.LockedTargetRangeMeters = to.magnitude;
                s.LockedTargetBearingDeg = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            }

            if (now >= nextReadout)
            {
                nextReadout = now + ReadoutInterval;
                PaintVeil();
                PaintBeastAttacks(shown);
                PaintBeastStatus(shown, home);
                PaintMiddle(s, false);
                dial.Show(0f);
                helm.Show(0f);
                PaintBeastHint(shown.Hint, settings, now);
            }

            Start(motion);
            PaintTape(s);
            PaintLock(eye, s);
            PaintReticle(eye, s);
            if (shown.Landing.HasValue && Project(eye, shown.Landing.Value, out float lx, out float ly))
                motion.Brackets(lx - 45f, ly - 45f, 90f, 90f, 12f, ScopeTone.Amber, 1f, GlassType.Bold);
            float halfFov = Mathf.Atan(Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * eye.aspect) * Mathf.Rad2Deg;
            markers.Render(eye, null, shown.Side, DimHidden(settings), now);
            minimap.Render(null, shown.Position, shown.Side, s, halfFov, Units, now, VanillaHudStyle.Tokens);
            motion.End();
        }

        private void PaintBeastAttacks(BeastHud shown)
        {
            float k = HudGlass.K, w = View;
            weapon.Show(1f);
            weapon.Place(w - WeaponW * k, 0f, k);
            Start(weapon);
            weapon.Cap(0f, WeaponW);
            weapon.Fit(shown.HeatNote ?? string.Empty, ArtX, 19f, ArtW, GlassType.Body, shown.Molten ? ScopeTone.Amber : shown.Cold ? ScopeTone.Dim : ScopeTone.White);
            for (int i = 0; i < shown.Attacks.Length; i++)
            {
                BeastHud.Attack a = shown.Attacks[i];
                float y = 43f + i * 22f;
                ScopeTone tone = a.Lost ? ScopeTone.Red : a.Active ? ScopeTone.White : a.Wait > 0 ? ScopeTone.Dim : ScopeTone.Ink;
                weapon.Text(a.Key ?? string.Empty, ArtX, y, GlassType.Label, a.Active ? ScopeTone.White : ScopeTone.Dim);
                weapon.Text(a.Name ?? string.Empty, ArtX + 54f, y, GlassType.Label, tone);
                Write(a.Lost ? "LOST" : string.Empty);
                if (!a.Lost && a.Wait > 0) { Add(a.Wait); Add(" S"); }
                if (length > 0) weapon.Text(Line, ArtX + ArtW, y, GlassType.Label, tone, HudAlign.Right);
            }
            weapon.End();
        }

        private void PaintBeastStatus(BeastHud shown, HomeAircraftStatus home)
        {
            float k = HudGlass.K, w = View;
            bool below = (WeaponW + Gap + VehicleW) * k > w * 0.5f - TapeSpanDeg * TapePxPerDeg - 10f;
            vehicle.Show(1f);
            vehicle.Place(w - (below ? WeaponW : WeaponW + Gap + VehicleW) * k, below ? HudZones.RowH * k + 12f : 0f, k);
            Start(vehicle);
            if (!below) vehicle.Cap(0f, VehicleW);
            float x = below ? ArtX : 12f;
            WriteUpper(shown.Name ?? string.Empty);
            vehicle.Fit(Line, x, 19f, VehicleW - 12f, GlassType.Body, ScopeTone.White);
            lampX = x;
            Lamp(AvIcon.Shield, shown.CoreOpen ? "CORE OPEN" : "CORE SHUT", false, shown.CoreOpen);
            float y = 78f;
            if (home != HomeAircraftStatus.None)
            {
                WriteUpper(UnitHudSnapshot.FormatHomeAircraftLabel(home));
                vehicle.Fit(Line, x, y, VehicleW - 12f, GlassType.Label, home == HomeAircraftStatus.Destroyed ? ScopeTone.Red : ScopeTone.Dim);
                y += 18f;
            }
            for (int i = 0; i < shown.Plates.Length; i++)
            {
                if (!shown.Broken[i]) continue;
                Write(shown.Plates[i] ?? string.Empty);
                Add(" BROKEN");
                vehicle.Fit(Line, x, y, VehicleW - 12f, GlassType.Label, ScopeTone.Red);
                y += 18f;
            }
            vehicle.End();
        }

        private void PaintBeastHint(string hintText, UnitControlSettings settings, float now)
        {
            if (hintUntil == 0f) hintUntil = now + HintSeconds;
            bool hint = !string.IsNullOrEmpty(hintText) && now < hintUntil && settings != null && settings.ShowControlHints.Value;
            notice.Show(hint ? 1f : 0f);
            if (!hint) return;
            float k = HudGlass.K;
            notice.Place(0f, 0f, k);
            Start(notice);
            notice.Text(hintText, View * 0.5f / k, HudGlass.Height / k - 20f, GlassType.Label, ScopeTone.Dim, HudAlign.Center);
            notice.End();
        }
    }
}
