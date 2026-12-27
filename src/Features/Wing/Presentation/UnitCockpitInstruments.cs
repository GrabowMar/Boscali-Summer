using System.Collections.Generic;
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
    /// What an interior shows: its blank displays, lettered in the HUD's font and colours, and its wheel, sticks and lever,
    /// which move with what the player does. Any interior works: a display it lacks is not drawn, a control it lacks not moved.
    /// </summary>
    internal sealed class UnitCockpitInstruments
    {
        // Every display is this many units wide, however large it is; the lettering keeps its share of it.
        private const float Wide = 260f, StandOff = 0.0025f;
        private const float PaintSeconds = 0.1f, FontRetry = 1.5f, HandRate = 10f;
        private const float Small = 17f, Middle = 24f, Large = 58f;
        // The displays are as bright as the day needs and no brighter at night.
        private const float NightShine = 0.6f, DayShine = 1.8f;

        private sealed class Page
        {
            public UnitCockpitScreenUse Use;
            public float Height;
            public AvVector Lines;
            public readonly List<UnitHudTag> Tags = new List<UnitHudTag>(8);
            public int Used;
        }

        private readonly List<Page> pages = new List<Page>(4);
        private readonly char[] chars = new char[64];
        private int length;

        private UnitCockpit shown;
        private RectTransform[] canvases = System.Array.Empty<RectTransform>();
        private TMP_FontAsset font;
        private Material glass, letters;
        private float nextFontTry, nextPaint, shine;
        private float steer, throttle, gear, aimAhead, aimRight, lastYaw, lastPitch;

        /// <summary>One frame. A null interior, in every other view, only waits; the displays die with the interior they stand in.</summary>
        public void Render(UnitCockpit cockpit, UnitHudSnapshot s)
        {
            if (cockpit == null || cockpit.Root == null || s == null || !s.Active) return;
            float now = Time.unscaledTime, dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.1f);
            if (cockpit != shown)
            {
                lastYaw = s.Camera.CameraYawDeg;
                lastPitch = s.Camera.CameraPitchDeg;
            }
            Build(cockpit, now);
            MoveControls(cockpit, s, dt);
            if (now < nextPaint) return;
            nextPaint = now + PaintSeconds;
            Shine();
            HudTokens tokens = VanillaHudStyle.Tokens;
            foreach (Page page in pages) Paint(page, s, in tokens);
        }

        public void Dispose()
        {
            foreach (RectTransform canvas in canvases)
                if (canvas != null) Object.Destroy(canvas.gameObject);
            canvases = System.Array.Empty<RectTransform>();
            pages.Clear();
            if (glass != null) Object.Destroy(glass);
            if (letters != null) Object.Destroy(letters);
            glass = letters = null;
            font = null;
            shown = null;
            nextFontTry = nextPaint = 0f;
        }

        // ---- Displays ----------------------------------------------------------------------------------------------

        private void Build(UnitCockpit cockpit, float now)
        {
            TMP_FontAsset found = null;
            Material material = null;
            if (font == null && now >= nextFontTry)
            {
                nextFontTry = now + FontRetry;
                VanillaHudStyle.TryHudFont(out found, out material);
            }
            // As on the HUD: the game's font may only turn up later, until then a stand-in writes.
            if (cockpit == shown && found == null) return;
            if (found == null && font != null) VanillaHudStyle.TryHudFont(out found, out material);

            Dispose();
            shown = cockpit;
            nextFontTry = now + FontRetry;
            font = found;
            TMP_FontAsset face = found != null ? found : AvType.Face(AvFace.Mono);
            if (material == null && face != null) material = face.material;
            if (material != null) letters = new Material(material) { name = "BoscaliCockpitLetters" };
            glass = new Material(Graphic.defaultGraphicMaterial) { name = "BoscaliCockpitLines" };
            shine = 0f;

            canvases = new RectTransform[cockpit.Screens.Count];
            for (int i = 0; i < canvases.Length; i++) canvases[i] = AddPage(cockpit, cockpit.Screens[i], face);
        }

        private RectTransform AddPage(UnitCockpit cockpit, in UnitCockpitScreen screen, TMP_FontAsset face)
        {
            int layer = cockpit.Root.layer;
            float unit = screen.Right.magnitude * 2f / Wide;
            Vector3 into = Vector3.Cross(screen.Right, screen.Up).normalized;
            var go = new GameObject("Display" + screen.Use, typeof(RectTransform), typeof(Canvas)) { layer = layer };
            var rect = (RectTransform)go.transform;
            rect.SetParent(cockpit.Root.transform, false);
            rect.sizeDelta = new Vector2(Wide, screen.Up.magnitude * 2f / Mathf.Max(unit, 1e-5f));
            rect.localScale = Vector3.one * unit;
            rect.SetLocalPositionAndRotation(screen.Centre - into * StandOff, Quaternion.LookRotation(into, screen.Up));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.pixelPerfect = false;
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2;

            var page = new Page { Use = screen.Use, Height = rect.sizeDelta.y, Lines = AvVector.Create(rect, "Lines", 160) };
            page.Lines.material = glass;
            int tags = screen.Use == UnitCockpitScreenUse.Drive ? 7 : screen.Use == UnitCockpitScreenUse.Turret ? 1 : 6;
            for (int i = 0; i < tags; i++) page.Tags.Add(new UnitHudTag(rect, "Text" + i, face, letters, TextAlignmentOptions.Left, Small));
            foreach (Transform child in rect) child.gameObject.layer = layer;
            pages.Add(page);
            return rect;
        }

        private void Shine()
        {
            LevelInfo level = LevelInfo.i;
            float sun = level != null && level.sun != null ? -level.sun.transform.forward.y : 1f;
            float now = Mathf.Lerp(NightShine, DayShine, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.06f, 0.22f, sun)));
            if (Mathf.Abs(now - shine) < 0.01f) return;
            shine = now;
            float tint = Mathf.LinearToGammaSpace(now); // a material's tint is read as a screen colour
            if (glass != null) glass.color = new Color(tint, tint, tint, 1f);
            if (letters != null && letters.HasProperty(ShaderUtilities.ID_FaceColor))
                letters.SetColor(ShaderUtilities.ID_FaceColor, new Color(now, now, now, letters.GetColor(ShaderUtilities.ID_FaceColor).a));
        }

        private void Paint(Page page, UnitHudSnapshot s, in HudTokens t)
        {
            AvQuadBuffer q = page.Lines.Buffer;
            q.Clear();
            page.Used = 0;
            AvStrokes.Fill(q, 0f, 0f, Wide, page.Height, t.InkRgba.WithAlpha(0.05f)); // switched on, a display is never quite black
            switch (page.Use)
            {
                case UnitCockpitScreenUse.Drive: PaintDrive(page, q, s, in t); break;
                case UnitCockpitScreenUse.Weapon: PaintWeapon(page, q, s, in t); break;
                case UnitCockpitScreenUse.Status: PaintStatus(page, q, s, in t); break;
                default: PaintTurret(page, q, s, in t); break;
            }
            for (int i = page.Used; i < page.Tags.Count; i++) page.Tags[i].Hide();
            page.Lines.Commit();
        }

        private void PaintDrive(Page page, AvQuadBuffer q, UnitHudSnapshot s, in HudTokens t)
        {
            float h = page.Height;
            Write(string.Empty);
            Add(UnitControlHud.Speed(s));
            Text(page, 14f, h * 0.36f, 130f, Large, TextAlignmentOptions.Left, t.Hi);
            Label(page, UnitControlHud.SpeedUnit(s), 16f, h * 0.36f + 40f, 80f, Small, TextAlignmentOptions.Left, t.Dim);

            Write("HDG ");
            Add(Mathf.Round(Scalar.Wrap360(s.HeadingDeg)) % 360f);
            Text(page, 146f, 24f, 86f, Small, TextAlignmentOptions.Right, t.Ink);
            Label(page, Scalar.Point8(s.HeadingDeg), 146f, 46f, 86f, Small, TextAlignmentOptions.Right, t.Dim);
            string drive = UnitControlHud.DriveWord(s, out bool caution);
            Label(page, drive, 100f, h * 0.36f + 40f, 132f, Small, TextAlignmentOptions.Right, caution ? t.Caution : t.Ink);

            // Throttle at the right edge, ahead up and astern down; the wheel along the foot.
            float x = Wide - 14f, mid = h * 0.5f, reach = h * 0.5f - 20f, power = Mathf.Clamp(s.NormalizedThrottle, -1f, 1f);
            AvStrokes.Line(q, x, mid - reach, x, mid + reach, HudStroke.Standard, t.DimRgba.WithAlpha(HudInk.LineLow));
            AvStrokes.Line(q, x - 6f, mid, x + 6f, mid, HudStroke.Standard, t.InkRgba);
            AvStrokes.Fill(q, x - 3f, power < 0f ? mid + power * reach : mid, 6f, Mathf.Abs(power) * reach, power < 0f ? t.CautionRgba : t.InkRgba);
            float y = 16f, half = 84f, centre = 14f + half, at = centre + Mathf.Clamp(s.RudderNormalized, -1f, 1f) * half;
            AvStrokes.Line(q, centre - half, y, centre + half, y, HudStroke.Standard, t.DimRgba.WithAlpha(HudInk.LineLow));
            AvStrokes.Line(q, centre, y - 5f, centre, y + 5f, HudStroke.Standard, t.InkRgba);
            AvStrokes.Fill(q, at - 4f, y - 4f, 8f, 8f, t.HiRgba);
        }

        private void PaintWeapon(Page page, AvQuadBuffer q, UnitHudSnapshot s, in HudTokens t)
        {
            float h = page.Height;
            if (s.SelectedGroupIndex < 0 || s.SelectedGroupIndex >= s.WeaponSlotCount)
            {
                Label(page, "NO WEAPON", 14f, h * 0.5f, Wide - 28f, Middle, TextAlignmentOptions.Center, t.Dim);
                return;
            }

            ref WeaponGroupHudSlot slot = ref s.WeaponSlots[s.SelectedGroupIndex];
            bool energy = slot.Category == WeaponGroupCategory.Laser, dry = !energy && slot.Ammo <= 0;
            Label(page, string.IsNullOrEmpty(slot.Name) ? "WEAPON" : slot.Name, 14f, 22f, Wide - 28f, Small, TextAlignmentOptions.Left, t.Ink);
            AvStrokes.Line(q, 14f, h - 36f, Wide - 14f, h - 36f, HudStroke.Standard, t.DimRgba.WithAlpha(HudInk.LineLow));
            Write(string.Empty);
            Add(energy ? Mathf.Round(slot.Reload01 * 100f) : slot.Ammo);
            if (energy) Add("%");
            Text(page, 14f, h * 0.48f, 140f, Large * 0.86f, TextAlignmentOptions.Left, dry ? t.Warning : slot.Reloading ? t.Caution : t.Hi);

            float metres = s.HasLockedTarget ? s.LockedTargetRangeMeters : s.ImpactRangeMeters;
            Write(metres > 5f ? string.Empty : "--");
            if (metres > 5f) AddDistance(metres);
            Text(page, 130f, h * 0.40f, Wide - 144f, Middle, TextAlignmentOptions.Right, s.HasLockedTarget ? t.Warning : t.Ink);
            if (metres > 5f && s.FlightTimeSeconds > 0.15f)
            {
                Write(string.Empty);
                Add(s.FlightTimeSeconds, 1);
                Add(" S");
                Text(page, 130f, h * 0.40f + 24f, Wide - 144f, Small, TextAlignmentOptions.Right, t.Dim);
            }

            string problem = slot.RequiresRadar && !slot.RadarLinked ? "NO RADAR" : UnitControlHud.Problem(s);
            if (problem != null) Label(page, problem, 14f, h - 38f, Wide - 28f, Small, TextAlignmentOptions.Left, t.Caution);
            else if (s.HasLockedTarget)
                Label(page, string.IsNullOrEmpty(s.LockedTargetName) ? "TARGET" : s.LockedTargetName, 14f, h - 38f, Wide - 28f, Small, TextAlignmentOptions.Left, t.Warning);

            float width = Wide - 28f;
            AvStrokes.Fill(q, 14f, 14f, width, 5f, t.DimRgba.WithAlpha(0.15f));
            AvStrokes.Fill(q, 14f, 14f, width * Mathf.Clamp01(slot.Reload01), 5f, slot.Reloading ? t.CautionRgba : t.InkRgba);
        }

        private void PaintStatus(Page page, AvQuadBuffer q, UnitHudSnapshot s, in HudTokens t)
        {
            float h = page.Height, hull = Mathf.Clamp01(s.HullHealth01);
            bool bad = hull <= 0.28f, worn = hull <= 0.55f;
            Color health = bad ? t.Warning : worn ? t.Caution : t.Hi;
            Label(page, "HULL", 14f, 22f, 70f, Small, TextAlignmentOptions.Left, t.Dim);
            Write(string.Empty);
            Add(Mathf.Ceil(hull * 100f));
            Add("%");
            Text(page, 14f, 50f, 110f, Middle * 1.3f, TextAlignmentOptions.Left, health);
            AvStrokes.Fill(q, 14f, h - 78f, 104f, 5f, t.DimRgba.WithAlpha(0.15f));
            AvStrokes.Fill(q, 14f, h - 78f, 104f * hull, 5f, bad ? t.WarningRgba : worn ? t.CautionRgba : t.InkRgba);

            // What is on, a line each; the display has room for three of twelve letters before the ring.
            float y = 98f;
            if ((s.HasOnboardRadar || s.HasLinkedRadar) && y < h - 8f)
            {
                Label(page, s.RadarJammed ? "RADAR JAMMED" : s.RadarActive ? "RADAR ON" : "RADAR SILENT", 14f, y, 130f, Small, TextAlignmentOptions.Left,
                    s.RadarJammed ? t.Caution : s.RadarActive ? t.Ink : t.Dim);
                y += 23f;
            }
            if (s.CanDeploy && y < h - 8f)
            {
                Label(page, s.IsDeployTransitioning ? "MOVING" : s.IsDeployed ? "DEPLOYED" : "PACKED", 14f, y, 130f, Small, TextAlignmentOptions.Left,
                    s.IsDeployTransitioning ? t.Caution : s.IsDeployed ? t.Ink : t.Dim);
                y += 23f;
            }
            if (s.WeaponSlotCount > 1 && y < h - 8f)
                Label(page, s.UnselectedStance == TurretAiStance.Engage ? "TUR ENGAGE" : s.UnselectedStance == TurretAiStance.Hold ? "TUR HOLD" : "TUR DEFEND",
                    14f, y, 130f, Small, TextAlignmentOptions.Left, t.Dim);

            // The warning ring: ahead of the hull is up.
            bool threat = s.IncomingThreatCount > 0;
            float r = Mathf.Min(h * 0.5f - 26f, 44f), cx = Wide - 18f - r, cy = h * 0.5f + 8f;
            Ring(q, cx, cy, r, threat ? t.WarningRgba.WithAlpha(HudInk.LineMid) : t.DimRgba.WithAlpha(HudInk.LineLow));
            Hull(q, cx, cy, r * 0.42f, t.InkRgba.WithAlpha(HudInk.LineMid));
            if (threat && s.HasThreatBearing) Mark(q, cx, cy, r, s.ClosestThreatBearingDeg - s.HeadingDeg, t.WarningRgba);
            if (threat)
            {
                Write(string.Empty);
                AddDistance(s.ClosestThreatRangeMeters);
                Text(page, cx - 60f, h - 18f, 120f, Small, TextAlignmentOptions.Center, t.Warning);
            }
            else Label(page, "NO THREAT", cx - 60f, h - 18f, 120f, Small, TextAlignmentOptions.Center, t.Dim);
        }

        // The plan view: the hull with its nose up, the gun, the look as a cone, the target and a missile on the rim.
        private void PaintTurret(Page page, AvQuadBuffer q, UnitHudSnapshot s, in HudTokens t)
        {
            float cx = Wide * 0.5f, cy = page.Height * 0.5f, r = Mathf.Min(cx, cy) - 22f;
            Ring(q, cx, cy, r, t.DimRgba.WithAlpha(HudInk.LineLow));
            Hull(q, cx, cy, r * 0.46f, t.InkRgba.WithAlpha(HudInk.LineMid));
            float half = Mathf.Clamp(s.Camera.ZoomFovDeg * 0.5f, 2f, 60f), look = s.Camera.CameraYawDeg - s.HeadingDeg;
            Spoke(q, cx, cy, r * 0.2f, r, look - half, HudStroke.Standard, t.DimRgba.WithAlpha(HudInk.LineLow));
            Spoke(q, cx, cy, r * 0.2f, r, look + half, HudStroke.Standard, t.DimRgba.WithAlpha(HudInk.LineLow));
            if (s.HasTurret)
            {
                AvStrokes.Ring(q, cx, cy, r * 0.2f, 20, HudStroke.Heavy, t.HiRgba);
                Spoke(q, cx, cy, r * 0.2f, r * 0.78f, s.HullRelativeTurretAzimuthDeg, 5f, t.HiRgba);
            }
            if (s.HasLockedTarget)
            {
                Rim(cx, cy, r, s.LockedTargetBearingDeg - s.HeadingDeg, out float x, out float y);
                AvStrokes.Diamond(q, x, y, 10f, HudStroke.Heavy, t.WarningRgba);
            }
            if (s.IncomingThreatCount > 0 && s.HasThreatBearing) Mark(q, cx, cy, r, s.ClosestThreatBearingDeg - s.HeadingDeg, t.WarningRgba);
        }

        private static void Ring(AvQuadBuffer q, float cx, float cy, float r, Rgba colour)
        {
            AvStrokes.Ring(q, cx, cy, r, 36, HudStroke.Standard, colour);
            for (int i = 0; i < 12; i++) Spoke(q, cx, cy, r, r + (i % 3 == 0 ? 7f : 4f), i * 30f, HudStroke.Standard, colour);
        }

        private static void Hull(AvQuadBuffer q, float cx, float cy, float half, Rgba colour)
        {
            float w = half * 0.52f, nose = half * 0.72f;
            AvStrokes.Line(q, cx - w, cy - half, cx + w, cy - half, HudStroke.Standard, colour);
            AvStrokes.Line(q, cx - w, cy - half, cx - w, cy + nose, HudStroke.Standard, colour);
            AvStrokes.Line(q, cx + w, cy - half, cx + w, cy + nose, HudStroke.Standard, colour);
            AvStrokes.Line(q, cx - w, cy + nose, cx, cy + half, HudStroke.Standard, colour);
            AvStrokes.Line(q, cx + w, cy + nose, cx, cy + half, HudStroke.Standard, colour);
        }

        private static void Mark(AvQuadBuffer q, float cx, float cy, float r, float offBowDeg, Rgba colour)
        {
            Rim(cx, cy, r + 6f, offBowDeg, out float x, out float y);
            AvStrokes.Chevron(q, x, y, 11f, 90f - offBowDeg, 3f, colour);
        }

        private static void Spoke(AvQuadBuffer q, float cx, float cy, float from, float to, float offBowDeg, float width, Rgba colour)
        {
            Rim(cx, cy, from, offBowDeg, out float ax, out float ay);
            Rim(cx, cy, to, offBowDeg, out float bx, out float by);
            AvStrokes.Line(q, ax, ay, bx, by, width, colour);
        }

        // A point at a distance and a bearing, clockwise from the top of the display.
        private static void Rim(float cx, float cy, float r, float offBowDeg, out float x, out float y)
        {
            x = cx + Mathf.Sin(offBowDeg * Mathf.Deg2Rad) * r;
            y = cy + Mathf.Cos(offBowDeg * Mathf.Deg2Rad) * r;
        }

        private void Write(string text) => length = AvNumFormat.Append(chars, 0, text);
        private void Add(string text) => length = AvNumFormat.Append(chars, length, text);
        private void Add(double value, int decimals = 0) => length = AvNumFormat.Write(chars, length, value, decimals);
        private void AddDistance(float metres) => length = AvUnitTable.DistanceReading(chars, length, metres, UnitControlHud.Units);

        private void Text(Page page, float x, float yFromTop, float width, float size, TextAlignmentOptions align, Color colour)
        {
            UnitHudTag tag = Next(page, x, yFromTop, width, size, align);
            if (tag != null) tag.Set(chars, length, colour);
        }

        private static void Label(Page page, string text, float x, float yFromTop, float width, float size, TextAlignmentOptions align, Color colour)
        {
            UnitHudTag tag = Next(page, x, yFromTop, width, size, align);
            if (tag != null) tag.Set(text, colour);
        }

        private static UnitHudTag Next(Page page, float x, float yFromTop, float width, float size, TextAlignmentOptions align)
        {
            if (page.Used >= page.Tags.Count) return null;
            UnitHudTag tag = page.Tags[page.Used++];
            tag.Style(size, align);
            tag.At(x, yFromTop, width);
            return tag;
        }

        // ---- Controls ----------------------------------------------------------------------------------------------

        // The model's parts carry no turn of their own, so a turn from rest is the whole of their local rotation.
        private void MoveControls(UnitCockpit cockpit, UnitHudSnapshot s, float dt)
        {
            float follow = 1f - Mathf.Exp(-HandRate * dt), yaw = s.Camera.CameraYawDeg, pitch = s.Camera.CameraPitchDeg;
            steer = Mathf.Lerp(steer, Mathf.Clamp(s.RudderNormalized, -1f, 1f), follow);
            throttle = Mathf.Lerp(throttle, Mathf.Clamp(s.NormalizedThrottle, -1f, 1f), follow);
            gear = Mathf.Lerp(gear, UnitCockpitMath.GearLeverDeg(s.NormalizedThrottle), follow);
            UnitCockpitMath.AimStick(Scalar.Wrap180(yaw - lastYaw) / dt, (pitch - lastPitch) / dt, out float ahead, out float right);
            aimAhead = Mathf.Lerp(aimAhead, ahead, follow);
            aimRight = Mathf.Lerp(aimRight, right, follow);
            lastYaw = yaw;
            lastPitch = pitch;

            if (cockpit.Wheel != null) cockpit.Wheel.localRotation = Quaternion.AngleAxis(steer * cockpit.WheelTurnDeg, cockpit.WheelAxis);
            UnitCockpitMath.DriveStick(throttle, steer, out ahead, out right);
            Lean(cockpit.LeftStick, ahead, right);
            Lean(cockpit.RightStick, aimAhead, aimRight);
            Lean(cockpit.Lever, gear, 0f);
        }

        private static void Lean(Transform control, float aheadDeg, float rightDeg)
        {
            if (control != null) control.localRotation = Quaternion.Euler(aheadDeg, 0f, -rightDeg);
        }
    }
}
