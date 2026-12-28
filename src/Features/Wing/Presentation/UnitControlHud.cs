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
    /// The HUD while the player controls a vehicle, ship or gun, in the look of the Boscali visor HUD: floating text with no
    /// plates, "//" shelves, one cue per fact. View bearing on top, weapon and vehicle board top right, speed and range beside
    /// the reticle, map bottom left. Layout numbers are top-left pixels at 1080p.
    /// </summary>
    internal sealed class UnitControlHud
    {
        private const float ReadoutInterval = 0.08f, FontRetry = 1.5f, HintSeconds = 12f;
        private const float BoxCentre = 290f, BoxWidth = 120f, BarHeight = 84f;
        private const float SectionWidth = 240f, SectionGap = 26f, ShelfY = 28f;
        private const float TapeY = 46f, TapeSpanDeg = 40f, TapePxPerDeg = 5f;
        private const float SightWidth = 400f, SightHeight = 300f, AlignedPx = 10f;
        private const float RowPitch = 20f;
        private const int LampColumns = 3;

        private AvHudHost host;
        private CanvasGroup mainGroup, transitGroup;
        private AvVector board, motion, transit;
        private UnitMinimap minimap;
        private Image weaponImage;

        private readonly UnitHudTag[] tapeTags = new UnitHudTag[6], groupTags = new UnitHudTag[8], lampTags = new UnitHudTag[6];
        private UnitHudTag bearingTag;
        private UnitHudTag speedTitle, speedUnit, speedTag, driveTag, throttleTag;
        private UnitHudTag rangeTitle, rangeUnit, rangeTag, flightTag, hullTag;
        private UnitHudTag helmTag, nameTag, homeTag;
        private UnitHudTag ammoTag, ammoMaxTag, weaponTag, weaponStateTag;
        private UnitHudTag statusTag, zoomTag, lockNameTag, missileTag;
        // Only a beast shows these: the rows of its attacks (key, name, wait) and of its broken plates.
        private UnitHudTag[] attackTags, plateTags;
        private readonly UnitHudSnapshot beastSnapshot = new UnitHudSnapshot();
        private UnitHudTag noticeTag, hintTag, transitNameTag, transitDistanceTag;

        private TMP_FontAsset font;
        private float builtTextScale, nextFontTry, nextReadout;
        private float hintUntil, missileSince;
        private bool missileShown, boardMenuOpen;

        private readonly char[] chars = new char[96];
        private BeastHud beast;   // null for a unit of the game
        private int length, lampCount;

        /// <summary>Art of the selected weapon; the snapshot itself stays free of Unity types.</summary>
        public Sprite WeaponIcon { get; set; }

        public void Render(Transform hostParent, UnitHudSnapshot snapshot, UnitControlSettings settings, UnitControlCameraState camera,
            float hitmarkerTimer, bool hitmarkerIsKill, bool menuOpen)
        {
            float transitAlpha = camera.InWreck ? 1f : camera.TransitOverlayAlpha, reveal = camera.HudRevealAlpha;
            bool cinematic = PlayerSettings.cinematicMode;
            bool showTransit = !cinematic && transitAlpha > 0.01f;
            bool showMain = !cinematic && !DynamicMap.mapMaximized && snapshot != null && snapshot.Active && reveal > 0.01f;
            if (!showTransit && !showMain)
            {
                Hide();
                return;
            }

            float now = Time.unscaledTime;
            Build(hostParent, now);
            host.SetVisible(true);
            host.Refresh(1f);
            float scale = host.ScaleFactor, w = Screen.width / scale, h = Screen.height / scale;
            HudTokens tokens = VanillaHudStyle.Tokens;

            AvBind.Active(transitGroup, showTransit);
            if (showTransit)
            {
                AvBind.Alpha(transitGroup, transitAlpha);
                PaintTransit(w, h, camera, in tokens);
            }

            AvBind.Active(mainGroup, showMain);
            if (!showMain) return;
            AvBind.Alpha(mainGroup, reveal);

            // With the menu open the middle of the screen belongs to it: the boxes, reticle and lock step aside.
            if (now >= nextReadout || menuOpen != boardMenuOpen)
            {
                nextReadout = now + ReadoutInterval;
                boardMenuOpen = menuOpen;
                board.Buffer.Clear();
                PaintSpeedBox(board.Buffer, w, h, snapshot, menuOpen, in tokens);
                PaintRangeBox(board.Buffer, w, h, snapshot, menuOpen, in tokens);
                PaintHelm(board.Buffer, w, h, snapshot, in tokens);
                PaintWeapon(board.Buffer, w, h, snapshot, in tokens);
                PaintVehicle(board.Buffer, w, h, snapshot, in tokens);
                PaintNotice(board.Buffer, w, h, snapshot, settings, now, in tokens);
                board.Commit();
            }

            Camera eye = SceneSingleton<CameraStateManager>.i != null ? SceneSingleton<CameraStateManager>.i.mainCamera : null;
            AvQuadBuffer q = motion.Buffer;
            q.Clear();
            PaintTape(q, w, h, snapshot, in tokens);
            PaintThreats(q, w, h, snapshot, now, in tokens);
            if (eye != null)
            {
                if (!menuOpen) PaintLock(q, w, h, scale, eye, snapshot, in tokens);
                PaintReticle(q, w, h, scale, eye, snapshot, menuOpen, in tokens);
                if (!menuOpen)
                    PaintHitmarker(q, w, h, Mathf.Max(hitmarkerTimer, snapshot.HitmarkerTimer),
                        hitmarkerTimer > 0f ? hitmarkerIsKill : snapshot.HitmarkerIsKill, in tokens);
                float halfFov = Mathf.Atan(Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * eye.aspect) * Mathf.Rad2Deg;
                if (camera.ControlledUnit != null)
                    minimap.Render(camera.ControlledUnit, camera.ControlledUnit.GlobalPosition(), camera.ControlledUnit.NetworkHQ, snapshot, halfFov, Units, now, in tokens);
            }
            motion.Commit();
        }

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
        }

        // ---- Build -------------------------------------------------------------------------------------------------

        // The displays inside a vehicle (UnitCockpitInstruments) say the same things in the same words.
        internal static AvUnits Units =>
            PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? AvUnits.Metric : AvUnits.Imperial;

        internal static float Speed(UnitHudSnapshot s) =>
            Mathf.Abs(s.SpeedMps) * (Units == AvUnits.Metric ? 3.6f : s.Kind == SurfaceUnitKind.Ship ? 1.94384f : 2.23694f);

        internal static string SpeedUnit(UnitHudSnapshot s) =>
            Units == AvUnits.Metric ? "KM/H" : s.Kind == SurfaceUnitKind.Ship ? "KT" : "MPH";

        private void Build(Transform hostParent, float now)
        {
            float textScale = Mathf.Min(VanillaHudStyle.TextScale, NativeType.BoardTextMax);
            Material material = null;
            TMP_FontAsset found = null;
            bool alive = host != null && host.Root != null;
            if (font == null && now >= nextFontTry)
            {
                nextFontTry = now + FontRetry;
                VanillaHudStyle.TryHudFont(out found, out material);
            }
            // The game's HUD font only exists once its combat HUD does, so the first build may use the stand-in face.
            if (alive && found == null && Mathf.Approximately(textScale, builtTextScale)) return;

            if (found == null && font != null) VanillaHudStyle.TryHudFont(out found, out material);
            if (alive) host.Destroy();
            font = found;
            builtTextScale = textScale;
            TMP_FontAsset face = found != null ? found : AvType.Face(AvFace.Mono);
            if (material == null && face != null) material = face.material;

            host = AvHudHost.Create("BoscaliUnitControlHud", hostParent, sortingOrder: 12);
            RectTransform main = Layer(host.Data, "Main", out mainGroup), header = Layer(host.Alerts, "Transit", out transitGroup);
            board = AvVector.CreateHud(main, "Board", 512);
            minimap = new UnitMinimap(main, face, material, NativeType.Label * textScale);
            RectTransform moving = AvLay.Child(main, "Motion");
            AvLay.Fill(moving);
            AvLay.Nest(moving, false);
            motion = AvVector.CreateHud(moving, "Motion", 768);
            transit = AvVector.CreateHud(header, "Rule", 8);

            UnitHudTag Tag(RectTransform parent, string name, TextAlignmentOptions align, float size, bool bold = false) =>
                new UnitHudTag(parent, name, face, material, align, size * textScale, bold);
            const TextAlignmentOptions left = TextAlignmentOptions.Left, right = TextAlignmentOptions.Right, centre = TextAlignmentOptions.Center;

            for (int i = 0; i < tapeTags.Length; i++) tapeTags[i] = Tag(moving, "Tape" + i, centre, NativeType.Label);
            bearingTag = Tag(moving, "Bearing", centre, NativeType.Value, bold: true);

            speedTitle = Tag(main, "SpeedTitle", left, NativeType.Label, bold: true);
            speedUnit = Tag(main, "SpeedUnit", right, NativeType.Label);
            speedTag = Tag(main, "Speed", centre, NativeType.Emphasis, bold: true);
            driveTag = Tag(main, "Drive", centre, NativeType.Label);
            throttleTag = Tag(main, "Throttle", centre, NativeType.Label, bold: true);
            rangeTitle = Tag(main, "RangeTitle", left, NativeType.Label, bold: true);
            rangeUnit = Tag(main, "RangeUnit", right, NativeType.Label);
            rangeTag = Tag(main, "Range", centre, NativeType.Emphasis, bold: true);
            flightTag = Tag(main, "FlightTime", centre, NativeType.Label);
            hullTag = Tag(main, "Hull", centre, NativeType.Label, bold: true);
            helmTag = Tag(main, "Helm", centre, NativeType.Label);

            for (int i = 0; i < groupTags.Length; i++) groupTags[i] = Tag(main, "Group" + i, left, NativeType.Label, bold: true);
            ammoTag = Tag(main, "Ammo", left, NativeType.Emphasis, bold: true);
            ammoMaxTag = Tag(main, "AmmoMax", left, NativeType.Label);
            weaponTag = Tag(main, "Weapon", left, NativeType.Label);
            weaponStateTag = Tag(main, "WeaponState", right, NativeType.Label, bold: true);
            var art = new GameObject("WeaponArt", typeof(RectTransform));
            art.transform.SetParent(main, false);
            weaponImage = art.AddComponent<Image>();
            weaponImage.raycastTarget = false;
            weaponImage.preserveAspect = true;
            // The game's weapon art is light on black, drawn additively; its own material makes the black vanish.
            Image gameArt = SceneSingleton<CombatHUD>.i != null && SceneSingleton<CombatHUD>.i.weaponStatus != null ? SceneSingleton<CombatHUD>.i.weaponStatus.weaponImage : null;
            if (gameArt != null) weaponImage.material = gameArt.material;

            nameTag = Tag(main, "Name", left, NativeType.Label, bold: true);
            for (int i = 0; i < lampTags.Length; i++) lampTags[i] = Tag(main, "Lamp" + i, left, NativeType.Label);
            homeTag = Tag(main, "Home", left, NativeType.Label);
            if (beast != null)
            {
                attackTags = new UnitHudTag[beast.Attacks.Length * 3];
                for (int i = 0; i < attackTags.Length; i++) attackTags[i] = Tag(main, "Attack" + i, i % 3 == 2 ? right : left, NativeType.Label, bold: i % 3 == 1);
                plateTags = new UnitHudTag[beast.Plates.Length];
                for (int i = 0; i < plateTags.Length; i++) plateTags[i] = Tag(main, "Plate" + i, left, NativeType.Label);
            }

            statusTag = Tag(moving, "Status", centre, NativeType.Label, bold: true);
            zoomTag = Tag(moving, "Zoom", right, NativeType.Label, bold: true);
            lockNameTag = Tag(main, "LockName", centre, NativeType.Label, bold: true);
            missileTag = Tag(moving, "Missile", centre, NativeType.Value, bold: true);
            noticeTag = Tag(main, "Notice", left, NativeType.Body);
            hintTag = Tag(main, "Hint", centre, NativeType.Label);

            transitNameTag = Tag(header, "Name", centre, NativeType.Emphasis, bold: true);
            transitDistanceTag = Tag(header, "Distance", centre, NativeType.Value);
            nextReadout = 0f;
        }

        private static RectTransform Layer(RectTransform parent, string name, out CanvasGroup group)
        {
            RectTransform layer = AvLay.Child(parent, name);
            AvLay.Fill(layer);
            group = layer.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            return layer;
        }

        // ---- Text helpers ------------------------------------------------------------------------------------------

        private void Write(string text) => length = AvNumFormat.Append(chars, 0, text);
        private void Add(string text) => length = AvNumFormat.Append(chars, length, text);
        private void Add(double value, int decimals = 0) => length = AvNumFormat.Write(chars, length, value, decimals);
        private void AddDistance(float metres) => length = AvUnitTable.DistanceReading(chars, length, metres, Units);

        private void Show(UnitHudTag tag, Color colour)
        {
            for (int i = 0; i < length; i++) chars[i] = char.ToUpperInvariant(chars[i]);
            tag.Set(chars, length, colour);
        }

        private void Show(UnitHudTag tag, string text, Color colour)
        {
            Write(text);
            Show(tag, colour);
        }

        // ---- Boxes beside the reticle ------------------------------------------------------------------------------

        private void PaintSpeedBox(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, bool hidden, in HudTokens t)
        {
            bool moves = s.Kind != SurfaceUnitKind.Emplacement;
            float left = w * 0.5f - BoxCentre - BoxWidth * 0.5f, top = h * 0.5f - 24f;
            if (!moves || hidden)
            {
                speedTitle.Hide(); speedUnit.Hide(); speedTag.Hide(); driveTag.Hide(); throttleTag.Hide();
                return;
            }

            PaintBox(q, h, left, top, speedTitle, "SPD", speedUnit, SpeedUnit(s), in t);
            Write(string.Empty);
            Add(Speed(s));
            speedTag.At(left, top + 38f, BoxWidth);
            Show(speedTag, t.Hi);

            bool caution = false;
            string drive = beast != null ? beast.Pace : DriveWord(s, out caution);
            driveTag.At(left, top + 64f, BoxWidth);
            Show(driveTag, drive, caution ? t.Caution : t.Dim);

            float throttle = beast != null ? Mathf.Clamp01(beast.Heat01) : Mathf.Abs(s.NormalizedThrottle);
            PaintBar(q, h, left - 8f, top, throttle, s.NormalizedThrottle < -0.01f || beast != null && beast.Molten ? t.CautionRgba : t.InkRgba, in t);
            Write(beast != null ? "HEAT " : "THR ");
            Add(Mathf.Round(throttle * 100f));
            Add("%");
            throttleTag.At(left - 58f, top + BarHeight + 12f, 100f);
            Show(throttleTag, t.Ink);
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

        private void PaintRangeBox(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, bool hidden, in HudTokens t)
        {
            float left = w * 0.5f + BoxCentre - BoxWidth * 0.5f, top = h * 0.5f - 24f;
            if (hidden)
            {
                rangeTitle.Hide(); rangeUnit.Hide(); rangeTag.Hide(); flightTag.Hide(); hullTag.Hide(); lockNameTag.Hide();
                return;
            }
            // Locked, the box reads the target: its name on top, its distance as the range.
            bool locked = s.HasLockedTarget;
            if (locked)
            {
                lockNameTag.At(left - 50f, top - 12f, BoxWidth + 100f);
                Show(lockNameTag, string.IsNullOrEmpty(s.LockedTargetName) ? "TARGET" : s.LockedTargetName, t.Warning);
            }
            else lockNameTag.Hide();
            if (s.WeaponSlotCount > 0)
            {
                float metres = locked ? s.LockedTargetRangeMeters : s.ImpactRangeMeters;
                bool known = metres > 5f, metric = Units == AvUnits.Metric;
                float small = metres * (metric ? 1f : 1.09361f), large = metres * (metric ? 0.001f : 0.000539957f);
                bool near = small < 1000f;
                PaintBox(q, h, left, top, rangeTitle, "RNG", rangeUnit, near ? metric ? "M" : "YD" : metric ? "KM" : "NM", in t);
                Write(known ? string.Empty : "--");
                if (known) Add(near ? small : large, near ? 0 : large < 10f ? 2 : 1);
                rangeTag.At(left, top + 38f, BoxWidth);
                Show(rangeTag, t.Hi);

                if (known && s.FlightTimeSeconds > 0.15f)
                {
                    Write(string.Empty);
                    Add(s.FlightTimeSeconds, 1);
                    Add(" S");
                    flightTag.At(left, top + 64f, BoxWidth);
                    Show(flightTag, t.Dim);
                }
                else flightTag.Hide();
            }
            else
            {
                rangeTitle.Hide(); rangeUnit.Hide(); rangeTag.Hide(); flightTag.Hide();
            }

            float hull = Mathf.Clamp01(s.HullHealth01);
            bool bad = hull <= 0.28f, worn = hull <= 0.55f;
            PaintBar(q, h, left + BoxWidth + 8f, top, hull, bad ? t.WarningRgba : worn ? t.CautionRgba : t.InkRgba, in t);
            Write(beast != null ? "CORE " : "HULL ");
            Add(Mathf.Ceil(hull * 100f));
            Add("%");
            hullTag.At(left + BoxWidth - 42f, top + BarHeight + 12f, 100f);
            Show(hullTag, bad ? t.Warning : worn ? t.Caution : t.Ink);
        }

        private void PaintBox(AvQuadBuffer q, float h, float left, float top, UnitHudTag title, string name, UnitHudTag unit, string unitName, in HudTokens t)
        {
            title.At(left + 7f, top + 10f, BoxWidth - 14f);
            Show(title, name, t.Ink);
            unit.At(left + 7f, top + 10f, BoxWidth - 14f);
            Show(unit, unitName, t.Dim);
            AvStrokes.Line(q, left + 7f, h - top - 20f, left + BoxWidth - 7f, h - top - 20f, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineMid));
        }

        private static void PaintBar(AvQuadBuffer q, float h, float x, float top, float fill, Rgba colour, in HudTokens t)
        {
            float bottom = h - top - BarHeight;
            AvStrokes.Fill(q, x - 2f, bottom, 4f, BarHeight, HudInk.TextEdge.WithAlpha(0.55f));
            AvStrokes.Fill(q, x - 1.5f, bottom, 3f, BarHeight * Mathf.Clamp01(fill), colour);
            for (int i = 0; i < 5; i++)
            {
                float y = bottom + BarHeight * i / 4f, arm = i == 0 || i == 4 ? 6f : 4f;
                AvStrokes.Line(q, x - arm, y, x + arm, y, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineMid));
            }
        }

        private void PaintHelm(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, in HudTokens t)
        {
            if (s.Kind != SurfaceUnitKind.Ship)
            {
                helmTag.Hide();
                return;
            }

            const float half = 110f;
            float cx = w * 0.5f, y = 112f, limit = Mathf.Clamp01(s.AllowedSteerRate);
            bool limited = limit < 0.5f;
            AvStrokes.Line(q, cx - half, y, cx + half, y, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineMid));
            AvStrokes.Line(q, cx, y - 4f, cx, y + 4f, HudStroke.Hairline, t.InkRgba);
            for (int side = -1; side <= 1; side += 2)
                AvStrokes.Line(q, cx + side * half * limit, y - 6f, cx + side * half * limit, y + 6f, HudStroke.Standard, limited ? t.CautionRgba : t.InkRgba);
            AvStrokes.Chevron(q, cx + half * Mathf.Clamp(s.RudderNormalized, -1f, 1f), y + 9f, 8f, -90f, HudStroke.Heavy, t.HiRgba);

            if (s.HeadingHoldActive)
            {
                Write("HOLD ");
                Add(Mathf.Round(Scalar.Wrap360(s.HeadingHoldTargetDeg)) % 360f);
                Add("°");
            }
            else
            {
                Write("TURN ");
                Add(s.RateOfTurnDegPerSec, 1);
                Add("°/S");
            }
            if (limited) Add("  FLIGHT OPS");
            helmTag.At(cx - 160f, h - y + 18f, 320f);
            Show(helmTag, limited ? t.Caution : t.Dim);
        }

        // ---- Board, top right --------------------------------------------------------------------------------------

        /// <summary>The section rule of the Boscali HUD: a hairline ending in two slanted cuts.</summary>
        private static void Shelf(AvQuadBuffer q, float left, float right, float y, in HudTokens t)
        {
            const float pitch = 5f, rise = 2.5f;
            AvStrokes.Line(q, left, y, right - 3f * pitch, y, HudStroke.Hairline, t.DimRgba.WithAlpha(0.72f));
            Rgba ink = t.InkRgba.WithAlpha(0.75f);
            for (int i = 0; i < 2; i++)
            {
                float tip = right - i * pitch, foot = tip - rise;
                q.Add(foot - 1.5f, y - rise, foot, y - rise, tip, y + rise, tip - 1.5f, y + rise, ink, ink, ink, ink);
            }
        }

        private void PaintWeapon(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, in HudTokens t)
        {
            bool armed = s.SelectedGroupIndex >= 0 && s.SelectedGroupIndex < s.WeaponSlotCount;
            AvBind.Active(weaponImage, armed && WeaponIcon != null);
            if (!armed)
            {
                for (int i = 0; i < groupTags.Length; i++) groupTags[i].Hide();
                ammoTag.Hide(); ammoMaxTag.Hide(); weaponTag.Hide(); weaponStateTag.Hide();
                return;
            }

            float right = w - HudZones.Margin - SectionWidth - SectionGap, left = right - SectionWidth, pitch = SectionWidth / groupTags.Length;
            Shelf(q, left, right, h - ShelfY, in t);
            for (int i = 0; i < groupTags.Length; i++)
            {
                if (i >= s.WeaponSlotCount)
                {
                    groupTags[i].Hide();
                    continue;
                }
                bool selected = i == s.SelectedGroupIndex, empty = s.WeaponSlots[i].MaxAmmo > 0 && s.WeaponSlots[i].Ammo <= 0;
                Write(string.Empty);
                Add(i + 1);
                groupTags[i].At(left + i * pitch, 19f, pitch);
                Show(groupTags[i], selected ? t.Hi : empty ? Faint(t.Ink) : t.Dim);
                if (selected) AvStrokes.Fill(q, left + i * pitch - 2f, h - ShelfY - 1f, 14f, 2f, t.HiRgba);
            }

            ref WeaponGroupHudSlot slot = ref s.WeaponSlots[s.SelectedGroupIndex];
            bool energy = slot.Category == WeaponGroupCategory.Laser, dry = !energy && slot.Ammo <= 0;
            Color load = dry ? t.Warning : slot.Reloading ? t.Caution : t.Hi;
            Write(string.Empty);
            Add(energy ? Mathf.Round(slot.Reload01 * 100f) : slot.Ammo);
            if (energy) Add("%");
            ammoTag.At(left, 45f, 100f);
            Show(ammoTag, load);
            if (!energy && slot.MaxAmmo > 0)
            {
                Write("/");
                Add(slot.MaxAmmo);
                ammoMaxTag.At(left, 64f, 100f);
                Show(ammoMaxTag, t.Dim);
            }
            else ammoMaxTag.Hide();

            if (WeaponIcon != null)
            {
                if (weaponImage.sprite != WeaponIcon) weaponImage.sprite = WeaponIcon;
                AvBind.Color(weaponImage, t.Ink);
                AvBind.Place(weaponImage.rectTransform, left + 84f, 33f, SectionWidth - 90f, 40f);
            }

            weaponTag.At(left, 84f, SectionWidth);
            Show(weaponTag, string.IsNullOrEmpty(slot.Name) ? "WEAPON" : slot.Name, t.Ink);
            if (slot.RequiresRadar && !slot.RadarLinked)
            {
                weaponStateTag.At(left, 84f, SectionWidth);
                Show(weaponStateTag, "NO RADAR", t.Warning);
            }
            else weaponStateTag.Hide();
        }

        private static Color Faint(Color colour) => new Color(colour.r, colour.g, colour.b, HudInk.LineLow);

        // ---- A beast instead of a unit -----------------------------------------------------------------------------

        public void RenderBeast(Transform hostParent, BeastHud shown, HomeAircraftStatus home, UnitControlSettings settings)
        {
            CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
            if (PlayerSettings.cinematicMode || DynamicMap.mapMaximized || cam == null || cam.mainCamera == null)
            {
                Hide();
                return;
            }
            beast = shown;
            float now = Time.unscaledTime;
            Build(hostParent, now);
            host.SetVisible(true);
            host.Refresh(1f);
            AvBind.Active(transitGroup, false);
            AvBind.Active(weaponImage, false);
            AvBind.Active(mainGroup, true);
            float scale = host.ScaleFactor, w = Screen.width / scale, h = Screen.height / scale;
            HudTokens tokens = VanillaHudStyle.Tokens;
            Camera eye = cam.mainCamera;

            UnitHudSnapshot s = beastSnapshot;
            s.Kind = SurfaceUnitKind.GroundVehicle;
            s.SpeedMps = shown.SpeedMps;
            s.HeadingDeg = shown.HeadingDeg;
            s.Camera.CameraYawDeg = shown.CameraYawDeg;
            s.HullHealth01 = shown.Core01;
            s.ImpactRangeMeters = shown.AimRange;
            s.WeaponSlotCount = 1;   // it is armed: shows the range box and the ring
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
                board.Buffer.Clear();
                PaintSpeedBox(board.Buffer, w, h, s, false, in tokens);
                PaintRangeBox(board.Buffer, w, h, s, false, in tokens);
                PaintAttacks(board.Buffer, w, h, in tokens);
                PaintBeast(board.Buffer, w, h, s, in tokens);
                PaintHint(w, h, settings, now, in tokens);
                board.Commit();
            }

            AvQuadBuffer q = motion.Buffer;
            q.Clear();
            PaintTape(q, w, h, s, in tokens);
            PaintLock(q, w, h, scale, eye, s, in tokens);
            PaintReticle(q, w, h, scale, eye, s, false, in tokens);
            if (shown.Landing.HasValue && Project(eye, shown.Landing.Value, scale, out float x, out float y))
                AvStrokes.Bracket(q, x - 45f, y - 45f, 90f, 90f, 12f, HudStroke.Heavy, tokens.CautionRgba);
            float halfFov = Mathf.Atan(Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad) * eye.aspect) * Mathf.Rad2Deg;
            minimap.Render(null, shown.Position, shown.Side, s, halfFov, Units, now, in tokens);
            motion.Commit();
        }

        private void PaintAttacks(AvQuadBuffer q, float w, float h, in HudTokens t)
        {
            float right = w - HudZones.Margin - SectionWidth - SectionGap, left = right - SectionWidth;
            Shelf(q, left, right, h - ShelfY, in t);
            weaponTag.At(left, 19f, SectionWidth);
            Show(weaponTag, beast.HeatNote, beast.Molten ? t.Caution : beast.Cold ? t.Dim : t.Hi);
            for (int i = 0; i < beast.Attacks.Length; i++)
            {
                BeastHud.Attack a = beast.Attacks[i];
                float y = 43f + i * RowPitch;
                Color colour = a.Lost ? t.Warning : a.Active ? t.Hi : a.Wait > 0 ? Faint(t.Ink) : t.Ink;
                attackTags[i * 3].At(left, y, 50f);
                Show(attackTags[i * 3], a.Key, a.Active ? t.Hi : t.Dim);
                attackTags[i * 3 + 1].At(left + 50f, y, SectionWidth - 100f);
                Show(attackTags[i * 3 + 1], a.Name, colour);
                if (a.Active) AvStrokes.Fill(q, left + 50f, h - y - 10f, attackTags[i * 3 + 1].Width - 2f, 1.5f, t.HiRgba);
                Write(a.Lost ? "LOST" : string.Empty);
                if (!a.Lost && a.Wait > 0)
                {
                    Add(a.Wait);
                    Add(" S");
                }
                attackTags[i * 3 + 2].At(left, y, SectionWidth);
                Show(attackTags[i * 3 + 2], colour);
            }
        }

        private void PaintBeast(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, in HudTokens t)
        {
            float right = w - HudZones.Margin, left = right - SectionWidth;
            Shelf(q, left, right, h - ShelfY, in t);
            nameTag.At(left, 19f, SectionWidth);
            Show(nameTag, beast.Name, t.Hi);
            lampCount = 0;
            Lamp(q, left, h, beast.CoreOpen ? "CORE OPEN" : "CORE SHUT", false, beast.CoreOpen, in t);

            float y = 63f;
            if (s.HomeAircraft == HomeAircraftStatus.None) homeTag.Hide();
            else
            {
                homeTag.At(left, y, SectionWidth);
                Show(homeTag, UnitHudSnapshot.FormatHomeAircraftLabel(s.HomeAircraft), s.HomeAircraft == HomeAircraftStatus.Destroyed ? t.Warning : t.Dim);
                y += RowPitch;
            }
            for (int i = 0; i < beast.Plates.Length; i++)
            {
                if (!beast.Broken[i])
                {
                    plateTags[i].Hide();
                    continue;
                }
                plateTags[i].At(left, y, SectionWidth);
                Write(beast.Plates[i]);
                Add(" BROKEN");
                Show(plateTags[i], t.Warning);
                y += RowPitch;
            }
        }

        private void PaintVehicle(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, in HudTokens t)
        {
            float right = w - HudZones.Margin, left = right - SectionWidth;
            Shelf(q, left, right, h - ShelfY, in t);
            nameTag.At(left, 19f, SectionWidth);
            Show(nameTag, !string.IsNullOrEmpty(s.UnitTypeName) ? s.UnitTypeName : s.Callsign, t.Hi);

            lampCount = 0;
            if (s.HasOnboardRadar || s.HasLinkedRadar)
                Lamp(q, left, h, s.RadarJammed ? "JAMMED" : s.HasOnboardRadar ? "RDR" : "LINK", s.RadarActive, s.RadarJammed, in t);
            if (s.CanDeploy) Lamp(q, left, h, "DEPLOY", s.IsDeployed, s.IsDeployTransitioning, in t);
            if (s.CanDeployCargo || s.CargoDeploying) Lamp(q, left, h, "CARGO", s.CargoCount > 0, s.CargoDeploying, in t);
            if (s.WeaponSlotCount > 1)
                Lamp(q, left, h, s.UnselectedStance == TurretAiStance.Engage ? "TUR ENG" : s.UnselectedStance == TurretAiStance.Hold ? "TUR HOLD" : "TUR DEF",
                    s.UnselectedStance != TurretAiStance.Hold, false, in t);
            Lamp(q, left, h, "NVG", s.Camera.NightVisionActive, false, in t);
            for (int i = lampCount; i < lampTags.Length; i++) lampTags[i].Hide();

            if (s.HomeAircraft == HomeAircraftStatus.None)
            {
                homeTag.Hide();
                return;
            }
            homeTag.At(left, 84f, SectionWidth);
            Show(homeTag, s.HomeAircraftLabel, s.HomeAircraft == HomeAircraftStatus.Destroyed ? t.Warning : t.Dim);
        }

        private void Lamp(AvQuadBuffer q, float left, float h, string text, bool lit, bool caution, in HudTokens t)
        {
            if (lampCount >= lampTags.Length) return;
            float x = left + lampCount % LampColumns * (SectionWidth / LampColumns), y = 43f + lampCount / LampColumns * 20f;
            UnitHudTag tag = lampTags[lampCount++];
            tag.At(x, y, SectionWidth / LampColumns);
            Show(tag, text, caution ? t.Caution : lit ? t.Hi : t.Dim);
            if (lit || caution) AvStrokes.Fill(q, x, h - y - 10f, tag.Width - 2f, 1.5f, caution ? t.CautionRgba : t.HiRgba);
        }

        private void PaintNotice(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, UnitControlSettings settings, float now, in HudTokens t)
        {
            if (!string.IsNullOrEmpty(s.StatusBanner))
            {
                AvStrokes.Fill(q, HudZones.Margin + 2f, h - 420f, 2f, 18f, t.CautionRgba);
                noticeTag.At(HudZones.Margin + 12f, 411f, 560f);
                Show(noticeTag, s.StatusBanner, t.Caution);
            }
            else noticeTag.Hide();

            PaintHint(w, h, settings, now, in t);
        }

        private void PaintHint(float w, float h, UnitControlSettings settings, float now, in HudTokens t)
        {
            // The keys are said once a mission, not again on every hop to the next unit.
            if (hintUntil == 0f) hintUntil = now + HintSeconds;
            if (now < hintUntil && settings != null && settings.ShowControlHints.Value)
            {
                if (beast != null) Write(beast.Hint);
                else
                {
                    Write(settings.MenuKey.ToString());
                    Add("  MENU      ");
                    Add(settings.ReleaseControlKey.Value.ToString());
                    Add("  LEAVE");
                }
                hintTag.At(w * 0.5f - 450f, h - 24f, 900f);
                Show(hintTag, t.Dim);
            }
            else hintTag.Hide();
        }

        // ---- Moving parts ------------------------------------------------------------------------------------------

        private void PaintTape(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, in HudTokens t)
        {
            float cx = w * 0.5f, y = h - TapeY, yaw = s.Camera.CameraYawDeg, half = TapeSpanDeg * TapePxPerDeg;
            int used = 0;
            for (int d = Mathf.CeilToInt((yaw - TapeSpanDeg) / 5f) * 5; d <= yaw + TapeSpanDeg; d += 5)
            {
                float dx = (d - yaw) * TapePxPerDeg, fade = 1f - Mathf.Abs(dx) / half * 0.75f;
                bool major = d % 15 == 0;
                AvStrokes.Line(q, cx + dx, y, cx + dx, y - (major ? 10f : 6f), HudStroke.Standard, t.InkRgba.WithAlpha(fade * (major ? HudInk.LineFull : HudInk.LineMid)));
                if (!major || used >= tapeTags.Length) continue;

                int bearing = (d % 360 + 360) % 360;
                UnitHudTag tag = tapeTags[used++];
                tag.At(cx + dx - 30f, TapeY - 13f, 60f);
                Color colour = bearing % 90 == 0 ? t.Hi : t.Ink;
                colour.a *= fade;
                if (bearing % 90 == 0) Write(bearing == 0 ? "N" : bearing == 90 ? "E" : bearing == 180 ? "S" : "W");
                else { Write(string.Empty); Add(bearing); }
                Show(tag, colour);
            }
            for (int i = used; i < tapeTags.Length; i++) tapeTags[i].Hide();

            // Where the hull points and where the locked target lies, on the same scale.
            float hull = Scalar.Wrap180(s.HeadingDeg - yaw) * TapePxPerDeg, target = Scalar.Wrap180(s.LockedTargetBearingDeg - yaw) * TapePxPerDeg;
            if (s.Kind != SurfaceUnitKind.Emplacement && Mathf.Abs(hull) < half) AvStrokes.Fill(q, cx + hull - 8f, y - 1.5f, 16f, 3f, t.HiRgba);
            if (s.HasLockedTarget && Mathf.Abs(target) < half) HudKey.Diamond(q, cx + target, y, 5f, HudStroke.Standard, t.WarningRgba);

            q.Add(cx - 6f, y - 22f, cx, y - 13f, cx + 6f, y - 22f, cx, y - 22f, t.HiRgba, t.HiRgba, t.HiRgba, t.HiRgba);
            Write(string.Empty);
            Add(Mathf.Round(Scalar.Wrap360(yaw)) % 360f);
            Add("°");
            bearingTag.At(cx - 40f, TapeY + 36f, 80f);
            Show(bearingTag, t.Hi);
        }

        private void PaintReticle(AvQuadBuffer q, float w, float h, float scale, Camera eye, UnitHudSnapshot s, bool menuOpen, in HudTokens t)
        {
            float cx = w * 0.5f, cy = h * 0.5f;
            bool sight = s.Camera.Mode == SurfaceCameraMode.Optic || s.Camera.Mode == SurfaceCameraMode.Binoculars;
            if (menuOpen)
            {
                statusTag.Hide(); zoomTag.Hide();
                return;
            }

            string problem = Problem(s);
            float ringX = cx, ringY = cy;
            bool boreSeen = !s.HasBorePoint;
            if (s.HasBorePoint && Project(eye, new Vector3(s.BorePoint.X, s.BorePoint.Y, s.BorePoint.Z), scale, out float bx, out float by))
            {
                ringX = bx;
                ringY = by;
                boreSeen = true;
            }
            bool aligned = boreSeen && (ringX - cx) * (ringX - cx) + (ringY - cy) * (ringY - cy) < AlignedPx * AlignedPx;
            bool loaded = s.ReloadProgress01 > 0.99f;
            Rgba aim = problem != null ? t.CautionRgba : aligned && loaded ? t.HiRgba : t.InkRgba;

            if (sight) PaintSight(q, cx, cy, h, s, aim, in t);
            else
            {
                zoomTag.Hide();
                Cross(q, cx, cy, 8f, 18f, aim);
            }
            AvStrokes.Fill(q, cx - 1.5f, cy - 1.5f, 3f, 3f, aim);

            // The ring is the gun: where it points, and closed once it is loaded.
            if (boreSeen && s.WeaponSlotCount > 0)
            {
                AvStrokes.Ring(q, ringX, ringY, 12f, 32, HudStroke.Standard + HudPlate.KeyExtra, HudPlate.Key.WithAlpha(0.5f));
                if (loaded) AvStrokes.Ring(q, ringX, ringY, 12f, 32, HudStroke.Standard, aligned ? t.HiRgba : t.InkRgba.WithAlpha(HudInk.LineMid));
                else
                {
                    AvStrokes.Ring(q, ringX, ringY, 12f, 32, HudStroke.Hairline, t.InkRgba.WithAlpha(HudInk.LineLow));
                    AvStrokes.Arc(q, ringX, ringY, 12f, 90f - 360f * Mathf.Clamp01(s.ReloadProgress01), 90f, 32, HudStroke.Heavy, t.CautionRgba);
                }
            }

            if (s.HasLockedTarget && s.HasLeadPoint &&
                Project(eye, new Vector3(s.LeadPoint.X, s.LeadPoint.Y, s.LeadPoint.Z), scale, out float lx, out float ly))
                HudKey.Diamond(q, lx, ly, 6f, HudStroke.Standard, t.HiRgba);

            if (problem != null)
            {
                Write(problem);
                if (s.BallisticStatus == BallisticStatus.Blocked && s.BlockedDistanceMeters > 1f)
                {
                    Add(" ");
                    AddDistance(s.BlockedDistanceMeters);
                }
                statusTag.At(cx - 150f, h - cy + 44f, 300f);
                Show(statusTag, t.Caution);
            }
            else statusTag.Hide();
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

        private static void Cross(AvQuadBuffer q, float cx, float cy, float inner, float outer, Rgba colour)
        {
            HudKey.Line(q, cx - outer, cy, cx - inner, cy, HudStroke.Standard, colour);
            HudKey.Line(q, cx + inner, cy, cx + outer, cy, HudStroke.Standard, colour);
            HudKey.Line(q, cx, cy - outer, cx, cy - inner, HudStroke.Standard, colour);
            HudKey.Line(q, cx, cy + inner, cx, cy + outer, HudStroke.Standard, colour);
        }

        private void PaintSight(AvQuadBuffer q, float cx, float cy, float h, UnitHudSnapshot s, Rgba aim, in HudTokens t)
        {
            Cross(q, cx, cy, 16f, 96f, aim);
            Rgba mark = aim.WithAlpha(HudInk.LineMid);
            for (int i = 1; i <= 4; i++)
            {
                float at = 16f + i * 20f, arm = i % 2 == 0 ? 7f : 4f;
                AvStrokes.Line(q, cx - at, cy - arm, cx - at, cy + arm, HudStroke.Hairline, mark);
                AvStrokes.Line(q, cx + at, cy - arm, cx + at, cy + arm, HudStroke.Hairline, mark);
                AvStrokes.Line(q, cx - arm, cy - at, cx + arm, cy - at, HudStroke.Hairline, mark);
            }
            AvStrokes.Bracket(q, cx - SightWidth * 0.5f, cy - SightHeight * 0.5f, SightWidth, SightHeight, 22f, HudStroke.Standard, t.InkRgba.WithAlpha(HudInk.LineMid));
            float power = s.Camera.ZoomMagnification;
            Write(string.Empty);
            Add(power, Mathf.Abs(power - Mathf.Round(power)) < 0.05f ? 0 : 1);
            Add("X");
            zoomTag.At(cx + SightWidth * 0.5f - 88f, h - cy + SightHeight * 0.5f - 14f, 80f);
            Show(zoomTag, t.Ink);
        }

        /// <summary>The bracket on the locked target, or a chevron toward it at the edge; its name and range are in the RNG box.</summary>
        private void PaintLock(AvQuadBuffer q, float w, float h, float scale, Camera eye, UnitHudSnapshot s, in HudTokens t)
        {
            Unit target = null;
            if (s.HasLockedTarget) new PersistentID { Id = s.LockedTargetId }.TryGetUnit(out target);
            if (target == null || target.disabled) return;

            Vector3 at = target.transform.position;
            float cx = w * 0.5f, cy = h * 0.5f;
            bool ahead = Project(eye, at, scale, out float x, out float y);
            if (!ahead || x < 18f || x > w - 18f || y < 18f || y > h - 18f)
            {
                Vector3 local = eye.transform.InverseTransformPoint(at);
                float angle = Mathf.Atan2(local.y, local.x);
                HudKey.Chevron(q, cx + Mathf.Cos(angle) * Mathf.Min(w * 0.42f, 400f), cy + Mathf.Sin(angle) * Mathf.Min(h * 0.38f, 260f),
                    14f, angle * Mathf.Rad2Deg, HudStroke.Heavy, t.WarningRgba);
                return;
            }

            float distance = Mathf.Max(1f, Vector3.Distance(eye.transform.position, at));
            float size = Mathf.Clamp(target.maxRadius / (distance * Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad)) * cy, 14f, 160f);
            AvStrokes.Bracket(q, x - size, y - size, size * 2f, size * 2f, Mathf.Min(8f, size * 0.5f), HudStroke.Heavy + HudPlate.KeyExtra, HudPlate.Key.WithAlpha(0.5f));
            AvStrokes.Bracket(q, x - size, y - size, size * 2f, size * 2f, Mathf.Min(8f, size * 0.5f), HudStroke.Heavy, t.WarningRgba);
        }

        private void PaintThreats(AvQuadBuffer q, float w, float h, UnitHudSnapshot s, float now, in HudTokens t)
        {
            float cx = w * 0.5f, cy = h * 0.5f;
            if (s.HitDirectionTimer > 0.01f)
            {
                float from = 90f - Scalar.Wrap180(s.HitDirectionBearingDeg - s.Camera.CameraYawDeg);
                AvStrokes.Arc(q, cx, cy, 118f, from - 16f, from + 16f, 12, 4f, t.WarningRgba.WithAlpha(Mathf.Clamp01(s.HitDirectionTimer / 1.2f)));
            }

            bool missile = s.IncomingThreatCount > 0 && s.HasThreatBearing;
            if (missile && !missileShown) missileSince = now;
            missileShown = missile;
            if (!missile)
            {
                missileTag.Hide();
                return;
            }

            float bearing = 90f - Scalar.Wrap180(s.ClosestThreatBearingDeg - s.Camera.CameraYawDeg);
            AvStrokes.Arc(q, cx, cy, 156f, bearing - 12f, bearing + 12f, 12, 3f, t.WarningRgba);
            HudKey.Chevron(q, cx + Mathf.Cos(bearing * Mathf.Deg2Rad) * 170f, cy + Mathf.Sin(bearing * Mathf.Deg2Rad) * 170f, 12f, bearing, HudStroke.Heavy, t.WarningRgba);

            // shortcut: closing speed is taken as 700 m/s for the last-seconds flash; read the missile's speed if the timing matters.
            Rgba frame = t.WarningRgba.WithAlpha(HudFlash.FrameAlpha(now - missileSince, s.ClosestThreatRangeMeters / 700f));
            HudPlate.Frame(q, cx - 120f, h - 176f, cx + 120f, h - 144f, HudStroke.Standard, frame, PlateCut.BottomRight);
            Write(s.IncomingThreatCount > 1 ? "MISSILES  " : "MISSILE  ");
            AddDistance(s.ClosestThreatRangeMeters);
            missileTag.At(cx - 120f, 160f, 240f);
            Show(missileTag, t.Warning);
        }

        private static void PaintHitmarker(AvQuadBuffer q, float w, float h, float timer, bool kill, in HudTokens t)
        {
            if (timer <= 0.001f) return;
            float cx = w * 0.5f, cy = h * 0.5f, inner = 8f, outer = kill ? 20f : 15f;
            Rgba colour = (kill ? t.WarningRgba : t.HiRgba).WithAlpha(Mathf.Clamp01(timer / (kill ? 0.34f : 0.22f)));
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    HudKey.Line(q, cx + sx * inner, cy + sy * inner, cx + sx * outer, cy + sy * outer, HudStroke.Heavy, colour);
        }

        private void PaintTransit(float w, float h, UnitControlCameraState camera, in HudTokens t)
        {
            float cx = w * 0.5f, done = Mathf.Clamp01((camera.TransitionBeatIndex + 1f) / Math.Max(camera.TransitionTotalBeats, 1));
            transitNameTag.At(cx - 300f, 102f, 600f);
            transitDistanceTag.At(cx - 150f, 142f, 300f);
            if (camera.InWreck)
            {
                // The moment on a lost unit: what was lost, and the rule running out until the camera moves on.
                done = Mathf.Clamp01((Time.unscaledTime - camera.WreckSince) / UnitControlCameraState.WreckSeconds);
                SurfaceUnitKind kind = camera.ControlledKind;
                Show(transitNameTag, kind == SurfaceUnitKind.Ship ? "SHIP LOST" : kind == SurfaceUnitKind.Emplacement ? "POSITION LOST" : "VEHICLE LOST", t.Warning);
                Unit lost = camera.ControlledUnit;
                Show(transitDistanceTag, lost != null && !string.IsNullOrEmpty(lost.unitName) ? lost.unitName : string.Empty, t.Dim);
            }
            else
            {
                Show(transitNameTag, string.IsNullOrEmpty(camera.TransitCallsign) ? "UNIT" : camera.TransitCallsign, t.Hi);
                Write(string.Empty);
                AddDistance(camera.RemainingDistanceMeters);
                Show(transitDistanceTag, t.Ink);
            }

            AvQuadBuffer q = transit.Buffer;
            q.Clear();
            Shelf(q, cx - 150f, cx + 150f, h - 122f, in t);
            AvStrokes.Fill(q, cx - 150f, h - 123f, 285f * done, 2f, t.HiRgba);
            transit.Commit();
        }

        private static bool Project(Camera eye, Vector3 world, float scale, out float x, out float y)
        {
            Vector3 screen = eye.WorldToScreenPoint(world);
            x = screen.x / scale;
            y = screen.y / scale;
            return screen.z > 0.1f;
        }
    }
}
