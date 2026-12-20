using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain.UnitControl;

namespace BoscaliSummer.Features.Wing.Presentation.UnitControl
{
    /// <summary>
    /// Ultra-vanilla tactical HUD for possessed ground vehicles, naval ships, emplacements,
    /// and GTA VI-inspired aerial switch transit headers.
    /// Zero-alloc steady state, zero LayoutGroup/ContentSizeFitter, styled strictly via
    /// <see cref="VanillaHudStyle"/>, <see cref="UnitConverter"/>, and <see cref="AvHudHost"/>.
    /// </summary>
    internal sealed class UnitControlHud
    {
        private const int MaxVisibleWeaponSlots = 8;
        private const int MaxCompassLabels = 9;
        private const float ReadoutRefreshInterval = 0.08f;

        private static readonly Rgba PlateFill = new Rgba(0.020f, 0.042f, 0.036f, 0.52f);
        private static readonly Rgba PlateFillStrong = new Rgba(0.018f, 0.036f, 0.032f, 0.72f);
        private static readonly Rgba TransitPlateFill = new Rgba(0.016f, 0.032f, 0.028f, 0.64f);
        private static readonly Rgba HitWhite = new Rgba(0.96f, 0.99f, 0.97f, 0.95f);

        private sealed class WeaponRowUi
        {
            public TMP_Text IndexLabel;
            public TMP_Text NameLabel;
            public TMP_Text AmmoLabel;
            public TMP_Text BadgeLabel;
            public int LastAmmo = int.MinValue;
            public int LastMaxAmmo = int.MinValue;
        }

        private AvHudHost host;
        private CanvasGroup mainHudGroup;
        private CanvasGroup transitGroup;

        // Vector layers (AvVector uses bottom-left origin)
        private AvVector chromeVec;
        private AvVector motionVec;
        private AvVector transitVec;

        // Transit header labels
        private TMP_Text transitHeaderLabel;
        private TMP_Text transitDistLabel;
        private TMP_Text transitPhaseLabel;

        // Top strip labels
        private TMP_Text callsignLabel;
        private TMP_Text homeAircraftLabel;
        private TMP_Text headingLabel;
        private TMP_Text turretAzLabel;
        private TMP_Text stationLabel;
        private TMP_Text sensorBadgeLabel;
        private readonly TMP_Text[] compassTicks = new TMP_Text[MaxCompassLabels];

        // Bottom-left helm / mobility labels
        private TMP_Text speedLabel;
        private TMP_Text telegraphOrDriveLabel;
        private TMP_Text rotOrBrakeLabel;
        private TMP_Text helmBadgeLabel;

        // Center / world-projected tactical labels
        private TMP_Text opticRangeLabel;
        private TMP_Text ballisticTagLabel;
        private TMP_Text lockTargetLabel;
        private TMP_Text threatTagLabel;

        // Bottom-right weapon strip
        private TMP_Text weaponHeaderLabel;
        private TMP_Text cargoPromptLabel;
        private readonly WeaponRowUi[] weaponRows = new WeaponRowUi[MaxVisibleWeaponSlots];

        // Status banner & keybind footer
        private TMP_Text statusBannerLabel;
        private TMP_Text footerHintsLabel;

        // Cached font & formatting state
        private TMP_FontAsset appliedHudFont;
        private Material appliedHudMaterial;
        private float nextFontRetryTime;
        private float nextReadoutTime;
        private float lastCanvasW = -1f;
        private float lastCanvasH = -1f;
        private float lastTextScale = -1f;
        private int lastTransitDistBucket = int.MinValue;
        private int lastHeadingRounded = int.MinValue;
        private int lastTurretAzRounded = int.MinValue;
        private int lastTurretElRounded = int.MinValue;
        private int lastSpeedBucket = int.MinValue;
        private int lastRotDeci = int.MinValue;
        private int lastZoomDeci = int.MinValue;
        private int lastOpticRangeBucket = int.MinValue;
        private int lastLockRangeBucket = int.MinValue;
        private int lastLockClosureBucket = int.MinValue;
        private int lastThreatRangeBucket = int.MinValue;
        private int lastThreatCount = -1;
        private SurfaceUnitKind lastHintsKind = SurfaceUnitKind.None;
        private bool lastHintsCanDeploy;
        private bool lastHintsHasRadar;
        private bool lastHintsShowFull;
        private bool lastHintsFireControl;

        public void Render(
            Transform hostParent,
            UnitHudSnapshot snapshot,
            UnitControlSettings settings,
            UnitControlCameraState cameraState,
            float localHitmarkerTimer,
            bool localHitmarkerIsKill)
        {
            bool cinematic = PlayerSettings.cinematicMode;
            bool mapOpen = DynamicMap.mapMaximized;

            float transitAlpha = cameraState != null ? cameraState.TransitOverlayAlpha : 0f;
            float revealAlpha = cameraState != null ? cameraState.HudRevealAlpha : 1f;
            bool showTransit = !cinematic && transitAlpha > 0.01f;
            bool showUnitHud = !cinematic && !mapOpen && snapshot != null && snapshot.Active && revealAlpha > 0.01f;

            if (!showTransit && !showUnitHud)
            {
                if (host != null) host.SetVisible(false);
                return;
            }

            EnsureBuilt(hostParent);
            if (host == null) return;

            host.SetVisible(true);
            bool resized = host.Refresh(1f);
            float scale = host.ScaleFactor > 0.01f ? host.ScaleFactor : 1f;
            float canvasW = Screen.width / scale;
            float canvasH = Screen.height / scale;

            TryApplyVanillaHudFont();

            float textScale = VanillaHudStyle.TextScale;
            if (resized || !Mathf.Approximately(canvasW, lastCanvasW) || !Mathf.Approximately(canvasH, lastCanvasH) || !Mathf.Approximately(textScale, lastTextScale))
            {
                lastCanvasW = canvasW;
                lastCanvasH = canvasH;
                lastTextScale = textScale;
                LayoutStaticElements(canvasW, canvasH, textScale);
            }

            HudTokens tokens = VanillaHudStyle.Tokens;

            // 1. GTA VI Transit Header
            AvBind.Active(transitGroup, showTransit);
            if (showTransit)
            {
                AvBind.Alpha(transitGroup, transitAlpha);
                RenderTransitHeader(canvasW, canvasH, cameraState, in tokens);
            }
            else if (transitVec != null && transitVec.Buffer.Count > 0)
            {
                transitVec.Buffer.Clear();
                transitVec.Commit();
            }

            // 2. Main Surface / Naval Tactical HUD
            AvBind.Active(mainHudGroup, showUnitHud);
            if (!showUnitHud)
            {
                if (chromeVec != null && chromeVec.Buffer.Count > 0) { chromeVec.Buffer.Clear(); chromeVec.Commit(); }
                if (motionVec != null && motionVec.Buffer.Count > 0) { motionVec.Buffer.Clear(); motionVec.Commit(); }
                return;
            }

            AvBind.Alpha(mainHudGroup, revealAlpha);

            float now = Time.unscaledTime;
            bool refreshText = now >= nextReadoutTime;
            if (refreshText) nextReadoutTime = now + ReadoutRefreshInterval;

            RenderChromeAndReadouts(canvasW, canvasH, snapshot, settings, cameraState, in tokens, refreshText);
            RenderMotionAndReticle(canvasW, canvasH, scale, snapshot, cameraState, in tokens, localHitmarkerTimer, localHitmarkerIsKill);
        }

        public void Hide()
        {
            if (host != null) host.SetVisible(false);
        }

        public void Dispose()
        {
            if (host != null)
            {
                host.Destroy();
                host = null;
            }

            mainHudGroup = null;
            transitGroup = null;
            chromeVec = null;
            motionVec = null;
            transitVec = null;
            appliedHudFont = null;
            appliedHudMaterial = null;
            lastCanvasW = -1f;
            lastCanvasH = -1f;
            lastTextScale = -1f;
            ResetCaches();
        }

        private void ResetCaches()
        {
            lastTransitDistBucket = int.MinValue;
            lastHeadingRounded = int.MinValue;
            lastTurretAzRounded = int.MinValue;
            lastTurretElRounded = int.MinValue;
            lastSpeedBucket = int.MinValue;
            lastRotDeci = int.MinValue;
            lastZoomDeci = int.MinValue;
            lastOpticRangeBucket = int.MinValue;
            lastLockRangeBucket = int.MinValue;
            lastLockClosureBucket = int.MinValue;
            lastThreatRangeBucket = int.MinValue;
            lastThreatCount = -1;
            lastHintsKind = SurfaceUnitKind.None;
            for (int i = 0; i < weaponRows.Length; i++)
            {
                if (weaponRows[i] != null)
                {
                    weaponRows[i].LastAmmo = int.MinValue;
                    weaponRows[i].LastMaxAmmo = int.MinValue;
                }
            }
        }

        private void EnsureBuilt(Transform hostParent)
        {
            if (host != null && host.Root != null) return;

            host = AvHudHost.Create("BoscaliUnitControlHud", hostParent, sortingOrder: 12);
            host.Refresh(1f);

            // Main surface HUD canvas group under Data/Motion
            RectTransform mainRoot = AvLay.Child(host.Data, "SurfaceHudRoot");
            AvLay.Fill(mainRoot);
            mainHudGroup = mainRoot.gameObject.AddComponent<CanvasGroup>();
            mainHudGroup.blocksRaycasts = false;
            mainHudGroup.interactable = false;

            chromeVec = AvVector.CreateHud(mainRoot, "ChromeVector", 512);
            motionVec = AvVector.CreateHud(host.Motion, "MotionVector", 512);

            // Transit header group on Alerts layer so it stays visible while main HUD fades out
            RectTransform transitRoot = AvLay.Child(host.Alerts, "TransitHeaderRoot");
            AvLay.Fill(transitRoot);
            transitGroup = transitRoot.gameObject.AddComponent<CanvasGroup>();
            transitGroup.blocksRaycasts = false;
            transitGroup.interactable = false;
            transitVec = AvVector.CreateHud(transitRoot, "TransitVector", 128);

            transitHeaderLabel = MakeHudText(transitRoot, "TransitCallsign", AvTextRole.Title, TextAlignmentOptions.Center);
            transitDistLabel = MakeHudText(transitRoot, "TransitDistance", AvTextRole.DataStrong, TextAlignmentOptions.Center);
            transitPhaseLabel = MakeHudText(transitRoot, "TransitPhase", AvTextRole.Micro, TextAlignmentOptions.Center);

            // Top strip labels
            callsignLabel = MakeHudText(mainRoot, "UnitCallsign", AvTextRole.Title, TextAlignmentOptions.MidlineLeft);
            homeAircraftLabel = MakeHudText(mainRoot, "HomeAircraft", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
            headingLabel = MakeHudText(mainRoot, "HeadingValue", AvTextRole.DataStrong, TextAlignmentOptions.Center);
            turretAzLabel = MakeHudText(mainRoot, "TurretAzValue", AvTextRole.DataSmall, TextAlignmentOptions.Center);
            stationLabel = MakeHudText(mainRoot, "CameraStation", AvTextRole.Label, TextAlignmentOptions.MidlineRight);
            sensorBadgeLabel = MakeHudText(mainRoot, "SensorBadge", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);

            for (int i = 0; i < MaxCompassLabels; i++)
                compassTicks[i] = MakeHudText(mainRoot, "CompassTick" + i, AvTextRole.Micro, TextAlignmentOptions.Center);

            // Bottom-left mobility / helm cluster
            speedLabel = MakeHudText(mainRoot, "SpeedValue", AvTextRole.Display, TextAlignmentOptions.MidlineLeft);
            telegraphOrDriveLabel = MakeHudText(mainRoot, "TelegraphValue", AvTextRole.Head, TextAlignmentOptions.MidlineLeft);
            rotOrBrakeLabel = MakeHudText(mainRoot, "RotValue", AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft);
            helmBadgeLabel = MakeHudText(mainRoot, "HelmBadges", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);

            // Center / world-projected labels on Motion layer
            opticRangeLabel = MakeHudText(host.Motion, "OpticRange", AvTextRole.DataSmall, TextAlignmentOptions.Center);
            ballisticTagLabel = MakeHudText(host.Motion, "BallisticTag", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
            lockTargetLabel = MakeHudText(host.Motion, "LockedTargetTag", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
            threatTagLabel = MakeHudText(host.Motion, "ThreatTag", AvTextRole.Micro, TextAlignmentOptions.Center);

            // Bottom-right weapon station strip
            weaponHeaderLabel = MakeHudText(mainRoot, "WeaponHeader", AvTextRole.Micro, TextAlignmentOptions.MidlineRight);
            cargoPromptLabel = MakeHudText(mainRoot, "CargoPrompt", AvTextRole.Label, TextAlignmentOptions.MidlineRight);

            for (int i = 0; i < MaxVisibleWeaponSlots; i++)
            {
                weaponRows[i] = new WeaponRowUi
                {
                    IndexLabel = MakeHudText(mainRoot, "WpnIdx" + i, AvTextRole.DataSmall, TextAlignmentOptions.Center),
                    NameLabel = MakeHudText(mainRoot, "WpnName" + i, AvTextRole.Label, TextAlignmentOptions.MidlineLeft),
                    AmmoLabel = MakeHudText(mainRoot, "WpnAmmo" + i, AvTextRole.DataStrong, TextAlignmentOptions.MidlineRight),
                    BadgeLabel = MakeHudText(mainRoot, "WpnBadge" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineRight),
                };
            }

            // Status banner & footer hints
            statusBannerLabel = MakeHudText(mainRoot, "StatusBanner", AvTextRole.Head, TextAlignmentOptions.Center);
            footerHintsLabel = MakeHudText(mainRoot, "FooterHints", AvTextRole.Micro, TextAlignmentOptions.Center);

            appliedHudFont = null;
            appliedHudMaterial = null;
            nextFontRetryTime = 0f;
            ResetCaches();
        }

        private static TMP_Text MakeHudText(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align)
        {
            TextMeshProUGUI t = AvText.Make(parent, name, role, string.Empty, align, wrap: false);
            t.raycastTarget = false;
            return t;
        }

        private void TryApplyVanillaHudFont()
        {
            if (appliedHudFont != null) return;
            float now = Time.unscaledTime;
            if (now < nextFontRetryTime) return;
            nextFontRetryTime = now + 1.5f;

            if (!VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material mat) || font == null) return;
            appliedHudFont = font;
            appliedHudMaterial = mat;

            ApplyFont(transitHeaderLabel);
            ApplyFont(transitDistLabel);
            ApplyFont(transitPhaseLabel);
            ApplyFont(callsignLabel);
            ApplyFont(homeAircraftLabel);
            ApplyFont(headingLabel);
            ApplyFont(turretAzLabel);
            ApplyFont(stationLabel);
            ApplyFont(sensorBadgeLabel);
            for (int i = 0; i < MaxCompassLabels; i++) ApplyFont(compassTicks[i]);
            ApplyFont(speedLabel);
            ApplyFont(telegraphOrDriveLabel);
            ApplyFont(rotOrBrakeLabel);
            ApplyFont(helmBadgeLabel);
            ApplyFont(opticRangeLabel);
            ApplyFont(ballisticTagLabel);
            ApplyFont(lockTargetLabel);
            ApplyFont(threatTagLabel);
            ApplyFont(weaponHeaderLabel);
            ApplyFont(cargoPromptLabel);
            for (int i = 0; i < MaxVisibleWeaponSlots; i++)
            {
                ApplyFont(weaponRows[i].IndexLabel);
                ApplyFont(weaponRows[i].NameLabel);
                ApplyFont(weaponRows[i].AmmoLabel);
                ApplyFont(weaponRows[i].BadgeLabel);
            }
            ApplyFont(statusBannerLabel);
            ApplyFont(footerHintsLabel);
        }

        private void ApplyFont(TMP_Text t)
        {
            if (t == null || appliedHudFont == null) return;
            t.font = appliedHudFont;
            if (appliedHudMaterial != null) t.fontSharedMaterial = appliedHudMaterial;
        }

        private void LayoutStaticElements(float w, float h, float textScale)
        {
            float s = Mathf.Clamp(textScale, 0.8f, 1.35f);
            float cx = w * 0.5f;

            // Transit Header (top center)
            AvLay.Place(transitPhaseLabel, cx - 180f, 36f, 360f, 18f);
            AvLay.Place(transitHeaderLabel, cx - 230f, 54f, 460f, 26f);
            AvLay.Place(transitDistLabel, cx - 180f, 80f, 360f, 22f);
            AvText.Size(transitPhaseLabel, 11f * s);
            AvText.Size(transitHeaderLabel, 17f * s);
            AvText.Size(transitDistLabel, 14f * s);

            // Top Strip (center compass + right station); unit callsign & hull sit bottom-left above speed so they never
            // collide with the vanilla top-left kill feed / chat box.
            float blTop = h - 148f;
            AvLay.Place(callsignLabel, 36f, blTop - 76f, 320f, 24f);
            AvLay.Place(homeAircraftLabel, 36f, blTop - 38f, 300f, 18f);
            AvLay.Place(headingLabel, cx - 42f, 54f, 84f, 22f);
            AvLay.Place(turretAzLabel, cx - 110f, 78f, 220f, 18f);
            AvLay.Place(stationLabel, w - 356f, 26f, 320f, 24f);
            AvLay.Place(sensorBadgeLabel, w - 356f, 52f, 320f, 20f);

            AvText.Size(callsignLabel, 17f * s);
            AvText.Size(homeAircraftLabel, 11.5f * s);
            AvText.Size(headingLabel, 14f * s);
            AvText.Size(turretAzLabel, 11.5f * s);
            AvText.Size(stationLabel, 14f * s);
            AvText.Size(sensorBadgeLabel, 11.5f * s);
            for (int i = 0; i < MaxCompassLabels; i++)
                AvText.Size(compassTicks[i], 11f * s);

            // Bottom-left helm / speed cluster
            AvLay.Place(speedLabel, 36f, blTop, 260f, 30f);
            AvLay.Place(telegraphOrDriveLabel, 36f, blTop + 32f, 260f, 22f);
            AvLay.Place(rotOrBrakeLabel, 36f, blTop + 76f, 260f, 20f);
            AvLay.Place(helmBadgeLabel, 36f, blTop + 98f, 320f, 18f);

            AvText.Size(speedLabel, 22f * s);
            AvText.Size(telegraphOrDriveLabel, 15f * s);
            AvText.Size(rotOrBrakeLabel, 12.5f * s);
            AvText.Size(helmBadgeLabel, 11.5f * s);

            // Bottom-right weapon cluster
            float brX = w - 336f;
            float brBottom = h - 54f;
            float rowH = 30f;
            float rowGap = 4f;
            for (int i = 0; i < MaxVisibleWeaponSlots; i++)
            {
                float rowY = brBottom - (MaxVisibleWeaponSlots - i) * (rowH + rowGap);
                WeaponRowUi row = weaponRows[i];
                AvLay.Place(row.IndexLabel, brX + 4f, rowY + 4f, 22f, 20f);
                AvLay.Place(row.NameLabel, brX + 28f, rowY + 2f, 166f, 20f);
                AvLay.Place(row.AmmoLabel, brX + 196f, rowY + 2f, 64f, 20f);
                AvLay.Place(row.BadgeLabel, brX + 260f, rowY + 4f, 40f, 18f);

                AvText.Size(row.IndexLabel, 12f * s);
                AvText.Size(row.NameLabel, 13f * s);
                AvText.Size(row.AmmoLabel, 13f * s);
                AvText.Size(row.BadgeLabel, 10.5f * s);
            }

            float headerTop = brBottom - MaxVisibleWeaponSlots * (rowH + rowGap) - 24f;
            AvLay.Place(weaponHeaderLabel, brX - 20f, headerTop, 320f, 20f);
            AvLay.Place(cargoPromptLabel, brX - 20f, headerTop - 22f, 320f, 20f);
            AvText.Size(weaponHeaderLabel, 11.5f * s);
            AvText.Size(cargoPromptLabel, 12.5f * s);

            // Center / status / footer
            AvLay.Place(opticRangeLabel, cx - 120f, h * 0.5f + 56f, 240f, 20f);
            AvLay.Place(statusBannerLabel, cx - 260f, h - 86f, 520f, 24f);
            AvLay.Place(footerHintsLabel, cx - 440f, h - 30f, 880f, 20f);

            AvText.Size(opticRangeLabel, 12f * s);
            AvText.Size(ballisticTagLabel, 11.5f * s);
            AvText.Size(lockTargetLabel, 11.5f * s);
            AvText.Size(threatTagLabel, 11.5f * s);
            AvText.Size(statusBannerLabel, 14.5f * s);
            AvText.Size(footerHintsLabel, 11f * s);
        }

        private void RenderTransitHeader(float w, float h, UnitControlCameraState camState, in HudTokens tokens)
        {
            AvQuadBuffer b = transitVec.Buffer;
            b.Clear();

            float cx = w * 0.5f;
            float boxW = 360f;
            float boxH = 74f;
            float bx = cx - boxW * 0.5f;
            float by = TopToVecY(h, 32f + boxH);

            AvStrokes.Fill(b, bx, by, boxW, boxH, TransitPlateFill);
            AvStrokes.Bracket(b, bx, by, boxW, boxH, 12f, 1.5f, tokens.InkRgba.WithAlpha(0.85f));

            // Stepped beat pip bar along bottom edge of transit header
            int totalBeats = Math.Max(camState.TransitionTotalBeats, 1);
            float pipSpan = 120f;
            float pipW = (pipSpan - (totalBeats - 1) * 4f) / totalBeats;
            float pipStartX = cx - pipSpan * 0.5f;
            float pipY = by + 5f;
            for (int i = 0; i < totalBeats && i < 8; i++)
            {
                bool lit = i <= camState.TransitionBeatIndex;
                Rgba pipCol = lit ? tokens.HiRgba.WithAlpha(0.95f) : tokens.DimRgba.WithAlpha(0.32f);
                AvStrokes.Fill(b, pipStartX + i * (pipW + 4f), pipY, pipW, 2.5f, pipCol);
            }

            transitVec.Commit();

            string phaseText = camState.TransitionPhase switch
            {
                SwitchTransitionPhase.Ascent => "DATALINK // UPLINK",
                SwitchTransitionPhase.Glide => "DATALINK // TRANSIT",
                SwitchTransitionPhase.Descent => "DATALINK // ACQUIRING",
                _ => "DATALINK // LOCKED",
            };
            AvBind.Text(transitPhaseLabel, phaseText);
            AvBind.Color(transitPhaseLabel, tokens.Dim);

            string rolePrefix = FormatKindPrefix(camState.TransitTargetKind);
            string name = string.IsNullOrEmpty(camState.TransitCallsign) ? "UNIT" : camState.TransitCallsign.ToUpperInvariant();
            AvBind.Text(transitHeaderLabel, rolePrefix + " // " + name);
            AvBind.Color(transitHeaderLabel, tokens.Hi);

            int distBucket = Mathf.RoundToInt(camState.RemainingDistanceMeters * 0.1f);
            if (distBucket != lastTransitDistBucket)
            {
                lastTransitDistBucket = distBucket;
                AvBind.Text(transitDistLabel, UnitConverter.DistanceReading(camState.RemainingDistanceMeters));
            }
            AvBind.Color(transitDistLabel, tokens.Ink);
        }

        private void RenderChromeAndReadouts(
            float w,
            float h,
            UnitHudSnapshot snap,
            UnitControlSettings settings,
            UnitControlCameraState camState,
            in HudTokens tokens,
            bool refreshText)
        {
            AvQuadBuffer b = chromeVec.Buffer;
            b.Clear();

            float cx = w * 0.5f;

            // ---- 1. Bottom-Left Unit Callsign + Hull Integrity Bar + Home Aircraft Badge (clear of top-left kill feed) ----
            float blTop = h - 148f;
            float hullBarX = 36f;
            float hullBarTop = blTop - 48f;
            float hullBarW = 190f;
            float hullBarH = 5f;
            float hullBarY = TopToVecY(h, hullBarTop + hullBarH);
            float hull01 = Mathf.Clamp01(snap.HullHealth01);
            Rgba hullCol = hull01 > 0.55f ? tokens.InkRgba : hull01 > 0.28f ? tokens.CautionRgba : tokens.WarningRgba;
            AvStrokes.Fill(b, hullBarX, hullBarY, hullBarW, hullBarH, PlateFillStrong);
            if (hull01 > 0.005f)
                AvStrokes.Fill(b, hullBarX, hullBarY, hullBarW * hull01, hullBarH, hullCol);
            AvStrokes.Line(b, hullBarX, hullBarY - 1f, hullBarX + hullBarW, hullBarY - 1f, 1f, tokens.DimRgba.WithAlpha(0.45f));

            // ---- 2. Top-Center Compass Tape & Hull-Relative Turret Azimuth Arc ----
            float tapeW = 420f;
            float tapeHalf = tapeW * 0.5f;
            float tapeBaseY = TopToVecY(h, 48f);
            float pxPerDeg = 4.2f;
            float centerHdg = snap.Camera.CameraYawDeg;

            // Baseline rule & center lubber chevron
            AvStrokes.Line(b, cx - tapeHalf, tapeBaseY, cx + tapeHalf, tapeBaseY, 1.2f, tokens.DimRgba.WithAlpha(0.55f));
            AvStrokes.Chevron(b, cx, tapeBaseY - 6f, 8f, 90f, 1.5f, tokens.HiRgba);

            // Hull heading tick on compass tape (shows ship/tank bow vs camera look)
            float hullRel = Scalar.Wrap180(snap.HeadingDeg - centerHdg);
            if (Mathf.Abs(hullRel) * pxPerDeg <= tapeHalf - 4f)
            {
                float hx = cx + hullRel * pxPerDeg;
                AvStrokes.Line(b, hx, tapeBaseY, hx, tapeBaseY + 11f, 2f, tokens.CautionRgba);
            }

            // Scrolling 5° / 15° ticks & cardinal labels
            int startDeg = Mathf.FloorToInt((centerHdg - 50f) / 5f) * 5;
            int labelUsed = 0;
            for (int d = startDeg; d <= startDeg + 105; d += 5)
            {
                float diff = Scalar.Wrap180(d - centerHdg);
                float dx = diff * pxPerDeg;
                if (Mathf.Abs(dx) > tapeHalf) continue;

                float tx = cx + dx;
                bool major = ((d % 15) + 15) % 15 == 0;
                float tickH = major ? 9f : 5f;
                AvStrokes.Line(b, tx, tapeBaseY, tx, tapeBaseY + tickH, major ? 1.4f : 1.0f,
                    major ? tokens.InkRgba.WithAlpha(0.85f) : tokens.DimRgba.WithAlpha(0.55f));

                if (major && labelUsed < MaxCompassLabels)
                {
                    int norm = ((d % 360) + 360) % 360;
                    TMP_Text lbl = compassTicks[labelUsed++];
                    AvBind.Active(lbl, true);
                    AvBind.Place(lbl.rectTransform, tx - 18f, 22f, 36f, 16f);
                    AvBind.Text(lbl, FormatCompassCardinal(norm));
                    AvBind.Color(lbl, (norm % 90 == 0) ? tokens.Hi : tokens.Dim);
                }
            }
            for (int i = labelUsed; i < MaxCompassLabels; i++)
                AvBind.Active(compassTicks[i], false);

            // Hull-relative turret azimuth mini-arc right beside heading box (KAR's signature gem)
            if (snap.HasTurret)
            {
                float arcCx = cx + 76f;
                float arcCy = TopToVecY(h, 66f);
                float arcR = 14f;
                AvStrokes.Ring(b, arcCx, arcCy, arcR, 24, 1.1f, tokens.DimRgba.WithAlpha(0.45f));
                // Hull bow hairline pointing UP (90°)
                AvStrokes.Line(b, arcCx, arcCy - 6f, arcCx, arcCy + 9f, 1.4f, tokens.DimRgba.WithAlpha(0.75f));
                AvStrokes.Line(b, arcCx - 4f, arcCy + 4f, arcCx + 4f, arcCy + 4f, 1.1f, tokens.DimRgba.WithAlpha(0.60f));
                // Turret bore needle (0° = bow/up, +right = clockwise)
                float azRad = (90f - snap.HullRelativeTurretAzimuthDeg) * Mathf.Deg2Rad;
                float tipX = arcCx + Mathf.Cos(azRad) * (arcR + 2f);
                float tipY = arcCy + Mathf.Sin(azRad) * (arcR + 2f);
                AvStrokes.Line(b, arcCx, arcCy, tipX, tipY, 2.0f, tokens.HiRgba);
            }

            // ---- 3. Bottom-Left Helm / Rudder & Throttle Bars ----
            float blX = 36f;
            if (snap.Kind == SurfaceUnitKind.Ship)
            {
                // Crisp nautical rudder bar (-1 port .. +1 starboard) + carrier AllowedSteerRate brackets
                float rudW = 196f;
                float rudH = 7f;
                float rudY = TopToVecY(h, blTop + 60f + rudH);
                float rudMidX = blX + rudW * 0.5f;

                AvStrokes.Fill(b, blX, rudY, rudW, rudH, PlateFillStrong);
                AvStrokes.Line(b, rudMidX, rudY - 2f, rudMidX, rudY + rudH + 2f, 1.2f, tokens.DimRgba);

                float rud = Mathf.Clamp(snap.RudderNormalized, -1f, 1f);
                if (Mathf.Abs(rud) > 0.01f)
                {
                    float fillW = Mathf.Abs(rud) * (rudW * 0.5f);
                    float fx = rud >= 0f ? rudMidX : rudMidX - fillW;
                    Rgba rudCol = snap.HeadingHoldActive ? tokens.DimRgba : tokens.HiRgba;
                    AvStrokes.Fill(b, fx, rudY + 1f, fillW, rudH - 2f, rudCol);
                }

                // Carrier flight-ops steer limit brackets when AllowedSteerRate < 0.5
                float limit = Mathf.Clamp01(snap.AllowedSteerRate);
                if (limit < 0.95f)
                {
                    float lx = limit * (rudW * 0.5f);
                    Rgba limCol = limit < 0.5f ? tokens.CautionRgba : tokens.DimRgba;
                    AvStrokes.Line(b, rudMidX - lx, rudY - 3f, rudMidX - lx, rudY + rudH + 3f, 1.5f, limCol);
                    AvStrokes.Line(b, rudMidX + lx, rudY - 3f, rudMidX + lx, rudY + rudH + 3f, 1.5f, limCol);
                }
            }
            else if (snap.Kind == SurfaceUnitKind.GroundVehicle)
            {
                // Compact ground throttle / brake bar
                float barW = 176f;
                float barH = 6f;
                float barY = TopToVecY(h, blTop + 60f + barH);
                float barMid = blX + barW * 0.5f;
                AvStrokes.Fill(b, blX, barY, barW, barH, PlateFillStrong);
                AvStrokes.Line(b, barMid, barY - 2f, barMid, barY + barH + 2f, 1.1f, tokens.DimRgba);

                float thr = Mathf.Clamp(snap.NormalizedThrottle, -1f, 1f);
                if (Mathf.Abs(thr) > 0.01f)
                {
                    float fw = Mathf.Abs(thr) * (barW * 0.5f);
                    float fx = thr >= 0f ? barMid : barMid - fw;
                    Rgba col = snap.BrakeActive ? tokens.WarningRgba : (thr < 0f ? tokens.CautionRgba : tokens.InkRgba);
                    AvStrokes.Fill(b, fx, barY + 1f, fw, barH - 2f, col);
                }
            }

            // ---- 4. Bottom-Right Weapon Station Bars ----
            int visibleSlots = Mathf.Min(snap.WeaponSlotCount, MaxVisibleWeaponSlots);
            float brX = w - 336f;
            float brW = 302f;
            float brBottom = h - 54f;
            float rowH = visibleSlots > 6 ? 25f : 30f;
            float rowGap = visibleSlots > 6 ? 3f : 4f;

            for (int i = 0; i < MaxVisibleWeaponSlots; i++)
            {
                WeaponRowUi row = weaponRows[i];
                bool showRow = i < visibleSlots;
                AvBind.Active(row.IndexLabel, showRow);
                AvBind.Active(row.NameLabel, showRow);
                AvBind.Active(row.AmmoLabel, showRow);
                AvBind.Active(row.BadgeLabel, showRow);

                if (!showRow) continue;

                WeaponGroupHudSlot slot = snap.WeaponSlots[i];
                float rowTop = brBottom - (visibleSlots - i) * (rowH + rowGap);
                float rowVecY = TopToVecY(h, rowTop + rowH);

                // Reposition tightly anchored to bottom-right so 1..6 slots stack neatly from bottom up
                AvBind.Place(row.IndexLabel.rectTransform, brX + 4f, rowTop + 4f, 22f, 20f);
                AvBind.Place(row.NameLabel.rectTransform, brX + 28f, rowTop + 2f, 166f, 20f);
                AvBind.Place(row.AmmoLabel.rectTransform, brX + 196f, rowTop + 2f, 64f, 20f);
                AvBind.Place(row.BadgeLabel.rectTransform, brX + 260f, rowTop + 4f, 40f, 18f);

                bool selected = slot.IsSelected;
                AvStrokes.Fill(b, brX, rowVecY, brW, rowH, selected ? PlateFillStrong : PlateFill);

                // Left accent rail
                Rgba railCol = selected
                    ? tokens.HiRgba
                    : (slot.IsAutonomousPd ? tokens.InkRgba.WithAlpha(0.55f) : tokens.DimRgba.WithAlpha(0.32f));
                AvStrokes.Fill(b, brX, rowVecY, selected ? 3.5f : 2f, rowH, railCol);

                if (selected)
                    AvStrokes.Line(b, brX, rowVecY, brX + brW, rowVecY, 1f, tokens.InkRgba.WithAlpha(0.55f));

                // Thin reload bar along bottom of each weapon row
                float reload01 = Mathf.Clamp01(slot.Reload01);
                Rgba reloadCol = slot.Reloading
                    ? tokens.CautionRgba.WithAlpha(0.85f)
                    : (slot.Ammo <= 0 && slot.MaxAmmo > 0 ? tokens.WarningRgba.WithAlpha(0.75f) : tokens.InkRgba.WithAlpha(0.55f));
                if (reload01 > 0.01f)
                    AvStrokes.Fill(b, brX + 4f, rowVecY + 1.5f, (brW - 8f) * reload01, 2.2f, reloadCol);

                if (refreshText)
                {
                    AvBind.Text(row.IndexLabel, SlotIndexString(i));
                    AvBind.Color(row.IndexLabel, selected ? tokens.Hi : tokens.Dim);

                    string wpnName = string.IsNullOrEmpty(slot.Name) ? "WEAPON" : slot.Name.ToUpperInvariant();
                    AvBind.Text(row.NameLabel, AvTheme.Truncate(wpnName, 20));
                    AvBind.Color(row.NameLabel, selected ? tokens.Hi : tokens.Ink);

                    bool isEnergySlot = slot.Category == WeaponGroupCategory.Laser ||
                        (slot.Category == WeaponGroupCategory.PointDefense && slot.MaxAmmo <= 1 &&
                         wpnName.IndexOf("LASER", StringComparison.Ordinal) >= 0);
                    int cacheAmmo = isEnergySlot ? (slot.Reloading ? -2 : -1) : slot.Ammo;
                    int cacheMax = isEnergySlot ? -1 : slot.MaxAmmo;
                    if (cacheAmmo != row.LastAmmo || cacheMax != row.LastMaxAmmo)
                    {
                        row.LastAmmo = cacheAmmo;
                        row.LastMaxAmmo = cacheMax;
                        string ammoStr = isEnergySlot
                            ? (slot.Reloading ? "CHG" : "PWR")
                            : (slot.MaxAmmo > 0
                                ? slot.Ammo.ToString(CultureInfo.InvariantCulture) + "/" + slot.MaxAmmo.ToString(CultureInfo.InvariantCulture)
                                : slot.Ammo.ToString(CultureInfo.InvariantCulture));
                        AvBind.Text(row.AmmoLabel, ammoStr);
                    }
                    bool empty = slot.MaxAmmo > 0 && slot.Ammo <= 0;
                    AvBind.Color(row.AmmoLabel, empty ? tokens.Warning : (slot.Reloading ? tokens.Caution : (selected ? tokens.Hi : tokens.Ink)));

                    string badge = string.Empty;
                    Color badgeCol = tokens.Dim;
                    if (slot.RequiresRadar && !slot.RadarLinked)
                    {
                        badge = "NO RDR";
                        badgeCol = tokens.Warning;
                    }
                    else if (slot.IsAutonomousPd)
                    {
                        badge = "PD";
                        badgeCol = tokens.Ink;
                    }
                    else if (slot.Reloading)
                    {
                        badge = "RLD";
                        badgeCol = tokens.Caution;
                    }
                    AvBind.Text(row.BadgeLabel, badge);
                    AvBind.Color(row.BadgeLabel, badgeCol);
                }
            }

            // Position weapon header neatly above actual slot count
            float dynamicHeaderTop = brBottom - Math.Max(visibleSlots, 1) * (rowH + rowGap) - 22f;
            AvBind.Place(weaponHeaderLabel.rectTransform, brX - 20f, dynamicHeaderTop, 320f, 18f);
            AvBind.Place(cargoPromptLabel.rectTransform, brX - 20f, dynamicHeaderTop - 22f, 320f, 20f);

            chromeVec.Commit();

            if (!refreshText) return;

            // ---- Throttled Text Readout Updates (Zero-Alloc when unchanged) ----
            string unitTitle = !string.IsNullOrEmpty(snap.Callsign)
                ? snap.Callsign.ToUpperInvariant()
                : (!string.IsNullOrEmpty(snap.UnitTypeName) ? snap.UnitTypeName.ToUpperInvariant() : "UNIT");
            AvBind.Text(callsignLabel, unitTitle);
            AvBind.Color(callsignLabel, snap.IsDisabled ? tokens.Warning : tokens.Hi);

            string homeText = !string.IsNullOrEmpty(snap.HomeAircraftLabel)
                ? snap.HomeAircraftLabel
                : (snap.HomeAircraft != HomeAircraftStatus.None ? UnitHudSnapshot.FormatHomeAircraftLabel(snap.HomeAircraft) : string.Empty);
            AvBind.Active(homeAircraftLabel, !string.IsNullOrEmpty(homeText));
            if (!string.IsNullOrEmpty(homeText))
            {
                AvBind.Text(homeAircraftLabel, homeText);
                AvBind.Color(homeAircraftLabel, snap.HomeAircraft == HomeAircraftStatus.Destroyed ? tokens.Warning : tokens.Dim);
            }

            int hdgInt = Mathf.RoundToInt(Scalar.Wrap360(snap.HeadingDeg)) % 360;
            if (hdgInt != lastHeadingRounded)
            {
                lastHeadingRounded = hdgInt;
                AvBind.Text(headingLabel, hdgInt.ToString("000", CultureInfo.InvariantCulture) + "°");
            }
            AvBind.Color(headingLabel, tokens.Hi);

            AvBind.Active(turretAzLabel, snap.HasTurret);
            if (snap.HasTurret)
            {
                int azInt = Mathf.RoundToInt(snap.HullRelativeTurretAzimuthDeg);
                int elInt = Mathf.RoundToInt(snap.TurretElevationDeg);
                if (azInt != lastTurretAzRounded || elInt != lastTurretElRounded)
                {
                    lastTurretAzRounded = azInt;
                    lastTurretElRounded = elInt;
                    string azSign = azInt >= 0 ? "+" : "";
                    string elSign = elInt >= 0 ? "+" : "";
                    AvBind.Text(turretAzLabel,
                        "TUR " + azSign + azInt.ToString(CultureInfo.InvariantCulture) + "°  EL " +
                        elSign + elInt.ToString(CultureInfo.InvariantCulture) + "°");
                }
                AvBind.Color(turretAzLabel, tokens.Dim);
            }

            // Right camera station & zoom magnification
            int zoomDeci = Mathf.RoundToInt(snap.Camera.ZoomMagnification * 10f);
            string camStation = !string.IsNullOrEmpty(snap.Camera.StationLabel)
                ? snap.Camera.StationLabel
                : UnitHudSnapshot.FormatCameraStationLabel(snap.Camera.Mode, camState != null && camState.IsCarrierFlightDeck);
            if (zoomDeci != lastZoomDeci || !(stationLabel.text ?? string.Empty).StartsWith(camStation, StringComparison.Ordinal))
            {
                lastZoomDeci = zoomDeci;
                string zoomTxt = snap.Camera.ZoomMagnification >= 1.25f
                    ? camStation + "  " + (zoomDeci * 0.1f).ToString("0.0", CultureInfo.InvariantCulture) + "X"
                    : camStation;
                AvBind.Text(stationLabel, zoomTxt);
            }
            AvBind.Color(stationLabel, tokens.Ink);

            // Sensor / EMCON badge
            string sensorText = FormatSensorBadge(snap, out Color sensorCol, in tokens);
            AvBind.Active(sensorBadgeLabel, !string.IsNullOrEmpty(sensorText));
            if (!string.IsNullOrEmpty(sensorText))
            {
                AvBind.Text(sensorBadgeLabel, sensorText);
                AvBind.Color(sensorBadgeLabel, sensorCol);
            }

            // Bottom-left mobility telemetry
            int speedBucket = Mathf.RoundToInt(snap.SpeedMps * 2f);
            if (speedBucket != lastSpeedBucket)
            {
                lastSpeedBucket = speedBucket;
                string spd = snap.Kind == SurfaceUnitKind.Ship
                    ? UnitConverter.SpeedReading(Mathf.Abs(snap.SpeedMps))
                    : UnitConverter.SpeedReadingGround(Mathf.Abs(snap.SpeedMps));
                AvBind.Text(speedLabel, spd);
            }
            AvBind.Color(speedLabel, tokens.Hi);

            if (snap.Kind == SurfaceUnitKind.Ship)
            {
                AvBind.Text(telegraphOrDriveLabel, ShipHelmMath.TelegraphLabel(snap.Telegraph));
                AvBind.Color(telegraphOrDriveLabel,
                    snap.Telegraph == TelegraphOrder.AllStop ? tokens.Dim
                    : (snap.Telegraph == TelegraphOrder.Flank ? tokens.Hi
                    : (snap.Telegraph == TelegraphOrder.FullAstern || snap.Telegraph == TelegraphOrder.HalfAstern ? tokens.Caution : tokens.Ink)));

                int rotDeci = Mathf.RoundToInt(snap.RateOfTurnDegPerSec * 10f);
                if (rotDeci != lastRotDeci)
                {
                    lastRotDeci = rotDeci;
                    string sign = rotDeci > 0 ? "+" : "";
                    AvBind.Text(rotOrBrakeLabel, "ROT " + sign + (rotDeci * 0.1f).ToString("0.0", CultureInfo.InvariantCulture) + "°/S");
                }
                AvBind.Color(rotOrBrakeLabel, tokens.Dim);

                string helmBadges = BuildShipHelmBadges(snap);
                AvBind.Active(helmBadgeLabel, !string.IsNullOrEmpty(helmBadges));
                if (!string.IsNullOrEmpty(helmBadges))
                {
                    AvBind.Text(helmBadgeLabel, helmBadges);
                    AvBind.Color(helmBadgeLabel, snap.AllowedSteerRate < 0.5f ? tokens.Caution : tokens.Ink);
                }
            }
            else if (snap.Kind == SurfaceUnitKind.GroundVehicle)
            {
                string driveMode = snap.BrakeActive ? "BRAKE"
                    : snap.CruiseControlActive ? "CRUISE"
                    : snap.NormalizedThrottle < -0.05f ? "REVERSE"
                    : snap.NormalizedThrottle > 0.05f ? "DRIVE"
                    : "IDLE";
                AvBind.Text(telegraphOrDriveLabel, driveMode);
                AvBind.Color(telegraphOrDriveLabel, snap.BrakeActive ? tokens.Warning : (snap.CruiseControlActive ? tokens.Hi : tokens.Ink));

                string deployTxt = snap.CanDeploy
                    ? (snap.IsDeployTransitioning ? "DEPLOYING..." : (snap.IsDeployed ? "DEPLOYED" : "STOWED"))
                    : string.Empty;
                AvBind.Active(rotOrBrakeLabel, !string.IsNullOrEmpty(deployTxt));
                if (!string.IsNullOrEmpty(deployTxt))
                {
                    AvBind.Text(rotOrBrakeLabel, deployTxt);
                    AvBind.Color(rotOrBrakeLabel, snap.IsDeployed ? tokens.Hi : tokens.Caution);
                }
                AvBind.Active(helmBadgeLabel, false);
            }
            else
            {
                AvBind.Text(telegraphOrDriveLabel, "STATIC BATTERY");
                AvBind.Color(telegraphOrDriveLabel, tokens.Dim);
                AvBind.Active(rotOrBrakeLabel, false);
                AvBind.Active(helmBadgeLabel, false);
            }

            // Weapon header: unselected turret stance + autonomous PD indicator (hidden on unarmed units like command posts)
            bool hasWeapons = snap.WeaponSlotCount > 0;
            AvBind.Active(weaponHeaderLabel, hasWeapons);
            if (hasWeapons)
            {
                string stanceTxt = snap.UnselectedStance switch
                {
                    TurretAiStance.Engage => "ENG",
                    TurretAiStance.Hold => "HLD",
                    _ => "DEF",
                };
                string wpnHeader = snap.AutonomousPdEnabled
                    ? "TURRETS: " + stanceTxt + "  |  PD: AUTO"
                    : "TURRETS: " + stanceTxt;
                AvBind.Text(weaponHeaderLabel, wpnHeader);
                AvBind.Color(weaponHeaderLabel, tokens.Dim);
            }

            // Assault carrier cargo deploy prompt
            bool showCargo = snap.CanDeployCargo && (snap.CargoCount > 0 || snap.CargoDeploying);
            AvBind.Active(cargoPromptLabel, showCargo);
            if (showCargo)
            {
                string keyStr = settings != null ? FormatKey(settings.ToggleDeployKey.Value) : "K";
                string cargoStr = snap.CargoDeploying
                    ? "DEPLOYING CARGO..."
                    : "[" + keyStr + "] DEPLOY CARGO (x" + snap.CargoCount.ToString(CultureInfo.InvariantCulture) + ")";
                AvBind.Text(cargoPromptLabel, cargoStr);
                AvBind.Color(cargoPromptLabel, snap.CargoDeploying ? tokens.Caution : tokens.Hi);
            }

            // Status banner
            bool hasBanner = !string.IsNullOrEmpty(snap.StatusBanner);
            AvBind.Active(statusBannerLabel, hasBanner);
            if (hasBanner)
            {
                AvBind.Text(statusBannerLabel, snap.StatusBanner.ToUpperInvariant());
                AvBind.Color(statusBannerLabel, tokens.Caution);
            }

            // Compact bottom keybind footer
            bool showFullHints = settings == null || settings.ShowControlHints.Value;
            bool hasRadar = snap.HasOnboardRadar || snap.HasLinkedRadar;
            bool fcSupported = snap.FireControlMap.Supported;
            if (lastHintsKind != snap.Kind ||
                lastHintsCanDeploy != snap.CanDeploy ||
                lastHintsHasRadar != hasRadar ||
                lastHintsShowFull != showFullHints ||
                lastHintsFireControl != fcSupported)
            {
                lastHintsKind = snap.Kind;
                lastHintsCanDeploy = snap.CanDeploy;
                lastHintsHasRadar = hasRadar;
                lastHintsShowFull = showFullHints;
                lastHintsFireControl = fcSupported;
                AvBind.Text(footerHintsLabel, BuildFooterHints(settings, snap.Kind, snap.CanDeploy, hasRadar, fcSupported, showFullHints));
            }
            AvBind.Color(footerHintsLabel, tokens.Dim);
        }

        private void RenderMotionAndReticle(
            float w,
            float h,
            float scale,
            UnitHudSnapshot snap,
            UnitControlCameraState camState,
            in HudTokens tokens,
            float localHitmarkerTimer,
            bool localHitmarkerIsKill)
        {
            AvQuadBuffer b = motionVec.Buffer;
            b.Clear();

            float cx = w * 0.5f;
            float cy = h * 0.5f;
            CameraStateManager camMgr = SceneSingleton<CameraStateManager>.i;
            Camera mainCam = camMgr != null ? camMgr.mainCamera : null;

            bool isOptic = snap.Camera.Mode == SurfaceCameraMode.Optic || snap.Camera.Mode == SurfaceCameraMode.Binoculars;

            // ---- 1. Main Center Tactical Reticle ----
            Rgba retCol = snap.BallisticStatus == BallisticStatus.Blocked ||
                          snap.BallisticStatus == BallisticStatus.NoAmmo ||
                          snap.BallisticStatus == BallisticStatus.Stowed
                ? tokens.CautionRgba
                : tokens.InkRgba;

            if (isOptic)
            {
                // Clean military optic stadia reticle with mil ticks & corner aperture brackets
                float gap = 10f;
                float arm = 92f;
                AvStrokes.Line(b, cx - arm, cy, cx - gap, cy, 1.3f, retCol.WithAlpha(0.85f));
                AvStrokes.Line(b, cx + gap, cy, cx + arm, cy, 1.3f, retCol.WithAlpha(0.85f));
                AvStrokes.Line(b, cx, cy - arm * 0.78f, cx, cy - gap, 1.3f, retCol.WithAlpha(0.85f));
                AvStrokes.Line(b, cx, cy + gap, cx, cy + arm * 0.55f, 1.3f, retCol.WithAlpha(0.85f));
                AvStrokes.Cross(b, cx, cy, 2.2f, 1.5f, tokens.HiRgba);

                // Horizontal & drop stadia ticks
                for (int t = 1; t <= 3; t++)
                {
                    float ox = gap + t * 24f;
                    float tick = t == 2 ? 7f : 4.5f;
                    AvStrokes.Line(b, cx - ox, cy - tick, cx - ox, cy + tick, 1.1f, retCol.WithAlpha(0.65f));
                    AvStrokes.Line(b, cx + ox, cy - tick, cx + ox, cy + tick, 1.1f, retCol.WithAlpha(0.65f));
                    float oy = gap + t * 18f;
                    AvStrokes.Line(b, cx - tick, cy - oy, cx + tick, cy - oy, 1.1f, retCol.WithAlpha(0.65f));
                }

                // Subtle wide aperture corner brackets
                AvStrokes.Bracket(b, cx - 260f, cy - 175f, 520f, 350f, 22f, 1.4f, tokens.DimRgba.WithAlpha(0.55f));
            }
            else
            {
                // Crisp lightweight vanilla external crosshair
                float gap = 8f;
                float arm = 18f;
                AvStrokes.Line(b, cx - arm, cy, cx - gap, cy, 1.5f, retCol.WithAlpha(0.88f));
                AvStrokes.Line(b, cx + gap, cy, cx + arm, cy, 1.5f, retCol.WithAlpha(0.88f));
                AvStrokes.Line(b, cx, cy - arm, cx, cy - gap, 1.5f, retCol.WithAlpha(0.88f));
                AvStrokes.Line(b, cx, cy + gap, cx, cy + arm, 1.5f, retCol.WithAlpha(0.88f));
                AvStrokes.Cross(b, cx, cy, 1.8f, 1.6f, tokens.HiRgba);
            }

            // Reload progress arc around center reticle when reloading
            if (snap.ReloadProgress01 > 0.01f && snap.ReloadProgress01 < 0.99f)
            {
                float sweep = snap.ReloadProgress01 * 360f;
                AvStrokes.Arc(b, cx, cy, 24f, 90f, 90f - sweep, 28, 1.8f, tokens.CautionRgba.WithAlpha(0.85f));
            }

            // Optic rangefinder label right below center crosshair
            bool showOpticRange = isOptic && snap.ImpactRangeMeters > 5f;
            AvBind.Active(opticRangeLabel, showOpticRange);
            if (showOpticRange)
            {
                int rngBucket = Mathf.RoundToInt(snap.ImpactRangeMeters * 0.1f);
                if (rngBucket != lastOpticRangeBucket)
                {
                    lastOpticRangeBucket = rngBucket;
                    string txt = UnitConverter.DistanceReading(snap.ImpactRangeMeters);
                    if (snap.FlightTimeSeconds > 0.15f)
                        txt += "  " + snap.FlightTimeSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "S";
                    AvBind.Text(opticRangeLabel, txt);
                }
                AvBind.Color(opticRangeLabel, tokens.Ink);
            }

            // ---- 2. Secondary Live Turret Actual-Bore Indicator (Traverse Lag Visualization) ----
            if (mainCam != null && snap.HasTurret && snap.HasBorePoint)
            {
                Vector3 boreWorld = new Vector3(snap.BorePoint.X, snap.BorePoint.Y, snap.BorePoint.Z);
                if (TryProjectWorld(mainCam, boreWorld, scale, w, h, out float bx, out float by, out bool boreOnScreen) && boreOnScreen)
                {
                    float dx = bx - cx;
                    float dy = by - cy;
                    float sep = Mathf.Sqrt(dx * dx + dy * dy);
                    Rgba boreCol = sep < 10f ? tokens.HiRgba.WithAlpha(0.82f) : tokens.DimRgba.WithAlpha(0.72f);
                    AvStrokes.DashedRing(b, bx, by, 10f, 8, 0.55f, 1.4f, boreCol);
                    if (sep > 20f && sep < 420f)
                        AvStrokes.DashedLine(b, cx, cy, bx, by, 6f, 6f, 1.0f, tokens.DimRgba.WithAlpha(0.35f));
                }
            }

            // ---- 3. World-to-Screen Ballistic Impact / Lead Pip & Status Tag ----
            bool showBallisticTag = false;
            float tagX = cx + 26f;
            float tagTopY = h * 0.5f - 10f;
            string ballisticTag = FormatBallisticStatusTag(snap, out Rgba pipCol, out Color tagCol, in tokens);

            if (mainCam != null && (snap.HasLeadPoint || snap.HasAimPoint))
            {
                Vec3 pt = snap.HasLeadPoint ? snap.LeadPoint : snap.AimPoint;
                Vector3 worldPt = new Vector3(pt.X, pt.Y, pt.Z);
                if (TryProjectWorld(mainCam, worldPt, scale, w, h, out float px, out float py, out bool pipOnScreen) && pipOnScreen)
                {
                    if (snap.HasLeadPoint || snap.BallisticStatus == BallisticStatus.LeadSolution)
                    {
                        AvStrokes.Ring(b, px, py, 9.5f, 20, 1.6f, pipCol);
                        AvStrokes.Cross(b, px, py, 2.5f, 1.4f, pipCol);
                        // Thin lead tether from center reticle if distinct
                        float sepSq = (px - cx) * (px - cx) + (py - cy) * (py - cy);
                        if (sepSq > 256f && sepSq < 180000f)
                            AvStrokes.Line(b, cx, cy, px, py, 1.0f, pipCol.WithAlpha(0.35f));
                    }
                    else if (snap.BallisticStatus != BallisticStatus.None && snap.BallisticStatus != BallisticStatus.Ready)
                    {
                        AvStrokes.Diamond(b, px, py, 7f, 1.4f, pipCol);
                    }

                    tagX = Mathf.Clamp(px + 15f, 24f, w - 210f);
                    tagTopY = Mathf.Clamp(h - py - 10f, 80f, h - 90f);
                }
            }

            if (!string.IsNullOrEmpty(ballisticTag))
            {
                showBallisticTag = true;
                AvBind.Active(ballisticTagLabel, true);
                AvBind.Place(ballisticTagLabel.rectTransform, tagX, tagTopY, 200f, 18f);
                AvBind.Text(ballisticTagLabel, ballisticTag);
                AvBind.Color(ballisticTagLabel, tagCol);
            }
            if (!showBallisticTag)
                AvBind.Active(ballisticTagLabel, false);

            // ---- 4. World-to-Screen Locked Target Diamond (or Off-Screen Edge Chevron) ----
            bool showLockLabel = false;
            if (mainCam != null && snap.HasLockedTarget)
            {
                bool hasWorld = TryResolveLockedTargetWorld(snap, camState, out Vector3 lockWorld);
                if (hasWorld && TryProjectWorld(mainCam, lockWorld, scale, w, h, out float lx, out float ly, out bool onScreen))
                {
                    Rgba lockCol = snap.LockedTargetRadarTracked ? tokens.WarningRgba : tokens.HostileRgba;
                    if (onScreen)
                    {
                        AvStrokes.Diamond(b, lx, ly, 14f, 1.8f, lockCol);
                        if (snap.LockedTargetRadarTracked)
                            AvStrokes.Bracket(b, lx - 18f, ly - 18f, 36f, 36f, 7f, 1.2f, lockCol.WithAlpha(0.85f));

                        showLockLabel = true;
                        float tx = Mathf.Clamp(lx + 20f, 24f, w - 230f);
                        float ty = Mathf.Clamp(h - ly - 18f, 76f, h - 90f);
                        AvBind.Place(lockTargetLabel.rectTransform, tx, ty, 220f, 34f);
                        UpdateLockedTargetLabel(snap, snap.LockedTargetRadarTracked ? tokens.Warning : tokens.Hostile);
                    }
                    else
                    {
                        // Clamp directional chevron to elliptical safe ring around screen center
                        float dirX = lx - cx;
                        float dirY = ly - cy;
                        float mag = Mathf.Sqrt(dirX * dirX + dirY * dirY);
                        if (mag > 0.001f)
                        {
                            dirX /= mag;
                            dirY /= mag;
                            float ex = cx + dirX * Mathf.Min(w * 0.42f, 340f);
                            float ey = cy + dirY * Mathf.Min(h * 0.38f, 240f);
                            float ang = Mathf.Atan2(dirY, dirX) * Mathf.Rad2Deg;
                            AvStrokes.Chevron(b, ex, ey, 14f, ang, 1.8f, lockCol);
                        }
                    }
                }
            }
            AvBind.Active(lockTargetLabel, showLockLabel);

            // ---- 5. Hitmarker X Flash ----
            float hmTimer = Mathf.Max(localHitmarkerTimer, snap.HitmarkerTimer);
            bool hmKill = (localHitmarkerTimer > 0f && localHitmarkerIsKill) || (snap.HitmarkerTimer > 0f && snap.HitmarkerIsKill);
            if (hmTimer > 0.001f)
            {
                float alpha = Mathf.Clamp01(hmTimer / (hmKill ? 0.34f : 0.22f));
                Rgba hmCol = hmKill ? tokens.WarningRgba.WithAlpha(alpha) : HitWhite.WithAlpha(alpha);
                float rIn = hmKill ? 6f : 7f;
                float rOut = hmKill ? 18f : 14f;
                float stroke = hmKill ? 2.4f : 1.8f;

                AvStrokes.Line(b, cx - rOut, cy - rOut, cx - rIn, cy - rIn, stroke, hmCol);
                AvStrokes.Line(b, cx + rIn, cy - rIn, cx + rOut, cy - rOut, stroke, hmCol);
                AvStrokes.Line(b, cx - rOut, cy + rOut, cx - rIn, cy + rIn, stroke, hmCol);
                AvStrokes.Line(b, cx + rIn, cy + rIn, cx + rOut, cy + rOut, stroke, hmCol);
                if (hmKill)
                    AvStrokes.Diamond(b, cx, cy, 11f, 1.4f, tokens.CautionRgba.WithAlpha(alpha * 0.85f));
            }

            // ---- 6. Incoming Hit Direction Indicator ----
            if (snap.HitDirectionTimer > 0.01f)
            {
                float alpha = Mathf.Clamp01(snap.HitDirectionTimer / 1.2f);
                float relDeg = Scalar.Wrap180(snap.HitDirectionBearingDeg - snap.Camera.CameraYawDeg);
                float screenAngle = 90f - relDeg;
                AvStrokes.Arc(b, cx, cy, 118f, screenAngle - 16f, screenAngle + 16f, 12, 3.0f, tokens.WarningRgba.WithAlpha(alpha * 0.9f));
            }

            // ---- 7. Subtle Incoming Missile RWR Threat Arc ----
            bool showThreat = snap.IncomingThreatCount > 0 && snap.HasThreatBearing;
            AvBind.Active(threatTagLabel, showThreat);
            if (showThreat)
            {
                float pulse = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * 11f);
                float relDeg = Scalar.Wrap180(snap.ClosestThreatBearingDeg - snap.Camera.CameraYawDeg);
                float screenAngle = 90f - relDeg;
                Rgba rwrCol = tokens.WarningRgba.WithAlpha(0.85f * pulse);
                AvStrokes.Arc(b, cx, cy, 156f, screenAngle - 20f, screenAngle + 20f, 16, 2.2f, rwrCol);

                float rad = screenAngle * Mathf.Deg2Rad;
                float tx = cx + Mathf.Cos(rad) * 168f;
                float ty = cy + Mathf.Sin(rad) * 168f;
                AvStrokes.Chevron(b, tx, ty, 10f, screenAngle, 1.8f, rwrCol);

                float labelX = Mathf.Clamp(cx + Mathf.Cos(rad) * 194f - 65f, 36f, w - 166f);
                float labelTopY = Mathf.Clamp(h - (cy + Mathf.Sin(rad) * 194f) - 10f, 84f, h - 100f);
                AvBind.Place(threatTagLabel.rectTransform, labelX, labelTopY, 130f, 20f);

                int threatDistBucket = Mathf.RoundToInt(snap.ClosestThreatRangeMeters * 0.05f);
                if (threatDistBucket != lastThreatRangeBucket || snap.IncomingThreatCount != lastThreatCount)
                {
                    lastThreatRangeBucket = threatDistBucket;
                    lastThreatCount = snap.IncomingThreatCount;
                    AvBind.Text(threatTagLabel,
                        "MSL x" + snap.IncomingThreatCount.ToString(CultureInfo.InvariantCulture) + " " +
                        UnitConverter.DistanceReading(snap.ClosestThreatRangeMeters));
                }
                AvBind.Color(threatTagLabel, tokens.Warning);
            }

            motionVec.Commit();
        }

        private void UpdateLockedTargetLabel(UnitHudSnapshot snap, Color color)
        {
            int rngBucket = Mathf.RoundToInt(snap.LockedTargetRangeMeters * 0.05f);
            int clsBucket = Mathf.RoundToInt(snap.LockedTargetClosureMps * 0.5f);
            if (rngBucket != lastLockRangeBucket || clsBucket != lastLockClosureBucket || string.IsNullOrEmpty(lockTargetLabel.text))
            {
                lastLockRangeBucket = rngBucket;
                lastLockClosureBucket = clsBucket;
                string name = string.IsNullOrEmpty(snap.LockedTargetName) ? "TARGET" : AvTheme.Truncate(snap.LockedTargetName.ToUpperInvariant(), 18);
                string rdr = snap.LockedTargetRadarTracked ? " [RDR]" : "";
                string dist = UnitConverter.DistanceReading(snap.LockedTargetRangeMeters);
                string clsSign = snap.LockedTargetClosureMps >= 0f ? "+" : "";
                string cls = clsSign + Mathf.RoundToInt(snap.LockedTargetClosureMps).ToString(CultureInfo.InvariantCulture) + " M/S";
                AvBind.Text(lockTargetLabel, name + rdr + "\n" + dist + "  " + cls);
            }
            AvBind.Color(lockTargetLabel, color);
        }

        private static bool TryResolveLockedTargetWorld(UnitHudSnapshot snap, UnitControlCameraState camState, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (snap.LockedTargetId != 0u &&
                new PersistentID { Id = snap.LockedTargetId }.TryGetUnit(out Unit unit) &&
                unit != null && !unit.disabled)
            {
                worldPos = unit.transform.position;
                return true;
            }

            if (camState != null && camState.ControlledUnit != null && snap.LockedTargetRangeMeters > 1f)
            {
                float rad = snap.LockedTargetBearingDeg * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
                worldPos = camState.ControlledUnit.transform.position + dir * snap.LockedTargetRangeMeters;
                return true;
            }

            return false;
        }

        private static bool TryProjectWorld(
            Camera cam,
            Vector3 worldPos,
            float scale,
            float canvasW,
            float canvasH,
            out float vx,
            out float vy,
            out bool onScreen)
        {
            vx = 0f;
            vy = 0f;
            onScreen = false;
            if (cam == null) return false;

            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            bool inFront = sp.z > 0.1f;
            if (!inFront)
            {
                // Mirror behind-camera coordinates so edge chevron points cleanly toward behind-camera threats/targets
                vx = (Screen.width - sp.x) / scale;
                vy = (Screen.height - sp.y) / scale;
                return true;
            }

            vx = sp.x / scale;
            vy = sp.y / scale;
            onScreen = vx >= 18f && vx <= canvasW - 18f && vy >= 18f && vy <= canvasH - 18f;
            return true;
        }

        private static string FormatBallisticStatusTag(
            UnitHudSnapshot snap,
            out Rgba pipRgba,
            out Color tagColor,
            in HudTokens tokens)
        {
            switch (snap.BallisticStatus)
            {
                case BallisticStatus.LeadSolution:
                    pipRgba = tokens.HiRgba;
                    tagColor = tokens.Hi;
                    return snap.FlightTimeSeconds > 0.1f
                        ? "LEAD  " + snap.FlightTimeSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "S"
                        : "LEAD";

                case BallisticStatus.Blocked:
                    pipRgba = tokens.CautionRgba;
                    tagColor = tokens.Caution;
                    return snap.BlockedDistanceMeters > 1f
                        ? "BLOCKED " + UnitConverter.DistanceReading(snap.BlockedDistanceMeters)
                        : "BLOCKED";

                case BallisticStatus.OutOfRange:
                    pipRgba = tokens.CautionRgba;
                    tagColor = tokens.Caution;
                    return "OUT OF RANGE";

                case BallisticStatus.ElevationLimit:
                    pipRgba = tokens.CautionRgba;
                    tagColor = tokens.Caution;
                    return "ELEV LIMIT";

                case BallisticStatus.Stowed:
                    pipRgba = tokens.CautionRgba;
                    tagColor = tokens.Caution;
                    return "STOWED";

                case BallisticStatus.NoAmmo:
                    pipRgba = tokens.WarningRgba;
                    tagColor = tokens.Warning;
                    return "NO AMMO";

                case BallisticStatus.Reloading:
                    pipRgba = tokens.CautionRgba;
                    tagColor = tokens.Caution;
                    return "RELOADING";

                default:
                    pipRgba = tokens.InkRgba;
                    tagColor = tokens.Ink;
                    return string.Empty;
            }
        }

        private static string FormatSensorBadge(UnitHudSnapshot snap, out Color col, in HudTokens tokens)
        {
            if (snap.RadarJammed)
            {
                col = tokens.Warning;
                return "RDR JAMMED";
            }

            if (snap.HasOnboardRadar)
            {
                if (!snap.RadarActive)
                {
                    col = tokens.Dim;
                    return "RDR STBY (EMCON)";
                }
                col = snap.RadarGuidingCount > 0 ? tokens.Hi : tokens.Ink;
                return snap.RadarGuidingCount > 0
                    ? "RDR ON  GUIDING " + snap.RadarGuidingCount.ToString(CultureInfo.InvariantCulture)
                    : "RDR ON";
            }

            if (snap.HasLinkedRadar)
            {
                col = snap.RadarActive ? tokens.Ink : tokens.Caution;
                return snap.RadarActive ? "LINKED RDR ACTIVE" : "LINKED RDR STBY";
            }

            col = tokens.Dim;
            return string.Empty;
        }

        private static string BuildShipHelmBadges(UnitHudSnapshot snap)
        {
            string result = string.Empty;
            if (snap.AutoStopActive)
                result = "EMERGENCY STOP";
            else if (snap.HeadingHoldActive)
                result = "HDG HOLD " + (Mathf.RoundToInt(Scalar.Wrap360(snap.HeadingHoldTargetDeg)) % 360).ToString("000", CultureInfo.InvariantCulture) + "°";

            if (snap.AllowedSteerRate < 0.5f)
            {
                string ops = "FLIGHT OPS RUDDER LIMIT";
                result = string.IsNullOrEmpty(result) ? ops : result + "  |  " + ops;
            }
            return result;
        }

        private static string BuildFooterHints(
            UnitControlSettings settings,
            SurfaceUnitKind kind,
            bool canDeploy,
            bool hasRadar,
            bool fireControlSupported,
            bool showFull)
        {
            string relKey = settings != null ? FormatKey(settings.ReleaseControlKey.Value) : "BACKSPACE";
            if (!showFull)
                return "[" + relKey + "] RELEASE";

            string viewKey = settings != null ? FormatKey(settings.CycleViewKey.Value) : "H";
            string binoKey = settings != null ? FormatKey(settings.BinocularsKey.Value) : "Z";
            string fcKey = settings != null ? FormatKey(settings.ToggleFireControlMapKey.Value) : "B";
            string rdrKey = settings != null ? FormatKey(settings.ToggleRadarKey.Value) : "J";
            string depKey = settings != null ? FormatKey(settings.ToggleDeployKey.Value) : "K";

            string move = kind == SurfaceUnitKind.Ship ? "[W/S] TELEGRAPH  [A/D] RUDDER"
                : kind == SurfaceUnitKind.GroundVehicle ? "[W/S/A/D] DRIVE"
                : "[LMB] FIRE";

            string line = move + "  [" + viewKey + "/C] VIEW  [" + binoKey + "] BINO  [1-8] WPNS";
            if (fireControlSupported) line += "  [" + fcKey + "] FC MAP";
            if (hasRadar) line += "  [" + rdrKey + "] RDR";
            if (canDeploy) line += "  [" + depKey + "] DEPLOY";
            line += "  [" + relKey + "] RELEASE";
            return line;
        }

        private static string FormatCompassCardinal(int deg) => deg switch
        {
            0 => "N",
            90 => "E",
            180 => "S",
            270 => "W",
            _ => deg.ToString("000", CultureInfo.InvariantCulture),
        };

        private static string FormatKindPrefix(SurfaceUnitKind kind) => kind switch
        {
            SurfaceUnitKind.Ship => "NAVAL",
            SurfaceUnitKind.GroundVehicle => "SURFACE",
            SurfaceUnitKind.Emplacement => "BATTERY",
            SurfaceUnitKind.Aircraft => "AIRCRAFT",
            _ => "UNIT",
        };

        private static string SlotIndexString(int i) => i switch
        {
            0 => "1",
            1 => "2",
            2 => "3",
            3 => "4",
            4 => "5",
            5 => "6",
            6 => "7",
            _ => "8",
        };

        private static string FormatKey(KeyCode key) => key switch
        {
            KeyCode.Backspace => "BKSP",
            KeyCode.Escape => "ESC",
            KeyCode.Return => "ENTER",
            KeyCode.Space => "SPACE",
            KeyCode.LeftShift => "LSHIFT",
            KeyCode.RightShift => "RSHIFT",
            KeyCode.LeftControl => "LCTRL",
            KeyCode.LeftAlt => "LALT",
            _ => key.ToString().ToUpperInvariant(),
        };

        private static float TopToVecY(float canvasH, float topY) => canvasH - topY;
    }
}
