using System;
using System.Globalization;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Features.Wing.Presentation
{
    /// <summary>
    /// Tactical map companion overlay on <see cref="DynamicMap.maximizedMapCanvas"/>:
    /// 1) Fire Control Computer range rings (min deadzone + max envelope), aim line, and live cursor ballistic card;
    /// 2) Fallback <c>TAKE CONTROL</c> / <c>RELEASE CONTROL</c> map button shown ONLY when Command/AVIONICS
    ///    map controls (<c>NOAvionics.MapControls</c>) are not active, registered cleanly in <see cref="MapControlRects"/>.
    /// Zero cross-feature references, zero LayoutGroup/ContentSizeFitter, zero Find* calls.
    /// </summary>
    internal sealed class UnitControlMapOverlay
    {
        private const string AvionicsMapControlsName = "NOAvionics.MapControls";
        private const int RingSegments = 72;

        private static readonly Rgba CardFill = new Rgba(0.018f, 0.036f, 0.032f, 0.84f);

        private MapOverlayHost fcHost;
        private MapOverlayHost fallbackHost;
        private RectTransform mountedCanvasRt;

        // Fire Control ballistic readout card elements (anchored manually, zero LayoutGroup)
        private TMP_Text fcHeaderLabel;
        private TMP_Text fcMetricsLabel;
        private TMP_Text fcStatusLabel;
        private TMP_Text fcHintLabel;

        // Fallback TAKE CONTROL button
        private AvControl fallbackButton;
        private bool fallbackRegistered;
        private Unit fallbackUnit;
        private bool fallbackIsRelease;

        // Cached text buckets to avoid per-frame string churn
        private int lastRangeBucket = int.MinValue;
        private int lastTofDeci = int.MinValue;
        private int lastElevDeci = int.MinValue;
        private bool lastHighArc;
        private bool lastHasAimPoint;
        private BallisticStatus lastStatus = BallisticStatus.None;
        private string lastTargetLabel = string.Empty;

        // Vanilla-map Fire Control LMB click tracking (used ONLY when NOAvionics.MapControls is absent)
        private bool fcPointerDown;
        private Vector2 fcPointerDownPos;

        // Dirty-check state for Fire Control vector mesh & fallback button label
        private bool fcVectorValid;
        private bool lastFcHasUnit, lastFcHasAim, lastFcInEnvelope;
        private Vector2 lastFcUnitPt, lastFcAimPt, lastFcRootSize;
        private float lastFcMaxR, lastFcMinR, lastFcCardLeft, lastFcCardTop;
        private BallisticStatus lastFcAimStatus = BallisticStatus.None;
        private bool lastFallbackValid, lastFallbackIsRelease, lastFallbackHasSettings;
        private KeyCode lastFallbackKey;
        private string lastFallbackRawLabel;

        public void UpdateOverlay(UnitHudSnapshot snapshot, Unit controlledUnit, UnitControlSettings settings)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            bool maximized = map != null && DynamicMap.mapMaximized && map.maximizedMapCanvas != null && map.mapImage != null;

            if (!maximized)
            {
                HideAll();
                return;
            }

            RectTransform canvasRt = map.maximizedMapCanvas.transform as RectTransform;
            if (canvasRt == null)
            {
                HideAll();
                return;
            }

            EnsureMounted(canvasRt);

            UpdateFireControlLayer(map, canvasRt, snapshot, controlledUnit);
            UpdateFallbackButton(map, canvasRt, settings);
        }

        public void HideAll()
        {
            if (fcHost != null)
            {
                if (fcHost.Vector != null && fcHost.Vector.Buffer.Count > 0)
                {
                    fcHost.Vector.Buffer.Clear();
                    fcHost.Vector.Commit();
                }
                fcHost.SetVisible(false);
            }

            fcPointerDown = false;
            HideFallbackButton();
        }

        public void Dispose()
        {
            HideFallbackButton();

            if (fcHost != null)
            {
                fcHost.Destroy();
                fcHost = null;
            }

            if (fallbackHost != null)
            {
                fallbackHost.Destroy();
                fallbackHost = null;
            }

            mountedCanvasRt = null;
            fcHeaderLabel = null;
            fcMetricsLabel = null;
            fcStatusLabel = null;
            fcHintLabel = null;
            fallbackButton = null;
            fallbackUnit = null;
            fallbackIsRelease = false;
            ResetCaches();
        }

        private void ResetCaches()
        {
            lastRangeBucket = int.MinValue;
            lastTofDeci = int.MinValue;
            lastElevDeci = int.MinValue;
            lastHighArc = false;
            lastHasAimPoint = false;
            lastStatus = BallisticStatus.None;
            lastTargetLabel = string.Empty;
            fcPointerDown = false;
            fcVectorValid = false;
            lastFallbackValid = false;
            lastFallbackRawLabel = null;
        }

        private void EnsureMounted(RectTransform canvasRt)
        {
            if (mountedCanvasRt == canvasRt && fcHost != null && fcHost.Root != null &&
                fallbackHost != null && fallbackHost.Root != null)
            {
                return;
            }

            Dispose();
            mountedCanvasRt = canvasRt;

            // Non-interactive Fire Control vector + card layer
            fcHost = MapOverlayHost.Create(
                canvasRt,
                "BoscaliUnitFireControlOverlay",
                interactive: false,
                vectorCapacity: 384,
                glow: HudGlow.Stroke,
                glowAlpha: HudGlow.Alpha);

            if (fcHost != null && fcHost.Root != null)
            {
                fcHeaderLabel = MakeLabel(fcHost.Root, "FcHeader", AvTextRole.Label, TextAlignmentOptions.MidlineLeft);
                fcMetricsLabel = MakeLabel(fcHost.Root, "FcMetrics", AvTextRole.DataStrong, TextAlignmentOptions.MidlineLeft);
                fcStatusLabel = MakeLabel(fcHost.Root, "FcStatus", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
                fcHintLabel = MakeLabel(fcHost.Root, "FcHint", AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
            }

            // Interactive fallback button host (last sibling, visible ONLY when AVIONICS MapControls is absent)
            fallbackHost = MapOverlayHost.Create(
                canvasRt,
                "BoscaliUnitControlFallbackBtn",
                interactive: true,
                vectorCapacity: 0,
                lastSibling: true);

            if (fallbackHost != null && fallbackHost.Root != null)
            {
                fallbackButton = AvControl.Make(
                    fallbackHost.Root,
                    new AvControl.Spec(MfdStrings.Overlays.TakeControl, OnFallbackButtonClicked, AvButtonStyle.Primary));
                fallbackButton.SingleLine();
            }

            HideAll();
        }

        private void UpdateFireControlLayer(DynamicMap map, RectTransform canvasRt, UnitHudSnapshot snapshot, Unit controlledUnit)
        {
            if (fcHost == null || fcHost.Root == null || fcHost.Vector == null) return;

            bool active = snapshot != null && snapshot.Active && snapshot.FireControlMap.Active && controlledUnit != null && !controlledUnit.disabled;
            if (!active)
            {
                if (fcHost.Vector.Buffer.Count > 0)
                {
                    fcHost.Vector.Buffer.Clear();
                    fcHost.Vector.Commit();
                }
                fcHost.SetVisible(false);
                fcPointerDown = false;
                fcVectorValid = false;
                return;
            }

            fcHost.SetVisible(true);

            FireControlMapSnapshot fc = snapshot.FireControlMap;
            HudTokens tokens = VanillaHudStyle.Tokens;

            Rect rootRect = fcHost.Root.rect;
            Vector2 rootSize = rootRect.size;
            Matrix4x4 toSurface = fcHost.Root.worldToLocalMatrix * map.mapImage.transform.localToWorldMatrix;
            float factor = map.mapDisplayFactor;
            bool projected = CommandOverlayState.MapProjection.IsActive;

            // Vanilla-map Fire Control click fallback when Command/AVIONICS map controls are absent
            if (!IsAvionicsMapControlsActive(canvasRt))
                HandleVanillaFireControlClick(map, controlledUnit, factor, projected, in toSurface, rootRect);
            else
                fcPointerDown = false;

            GlobalPosition unitGlobal = controlledUnit.GlobalPosition();
            bool hasUnitPt = TryProjectMapPoint(unitGlobal.x, unitGlobal.z, factor, projected, in toSurface, rootRect, out Vector2 unitPt);

            // Compute accurate local pixels-per-meter at unit position (works in both flat and relief projection)
            float pxPerMeter = 0f;
            if (hasUnitPt &&
                TryProjectMapPoint(unitGlobal.x + 1000f, unitGlobal.z, factor, projected, in toSurface, rootRect, out Vector2 refPt))
            {
                pxPerMeter = (refPt - unitPt).magnitude * 0.001f;
            }

            float maxR = hasUnitPt && pxPerMeter > 1e-4f && fc.MaxRangeMeters > 10f ? fc.MaxRangeMeters * pxPerMeter : 0f;
            float minR = hasUnitPt && pxPerMeter > 1e-4f && fc.MinRangeMeters > 10f ? fc.MinRangeMeters * pxPerMeter : 0f;

            // Aim point crosshair & trajectory line (locked Fire Mission OR live cursor preview)
            bool hasAimPt = false;
            Vector2 aimPt = Vector2.zero;
            float displayRangeMeters = fc.RangeMeters;
            BallisticStatus displayStatus = fc.Status;

            if (fc.HasAimPoint)
            {
                Vector3 aimLocal = new Vector3(fc.AimPoint.X, fc.AimPoint.Y, fc.AimPoint.Z);
                GlobalPosition aimGlobal = aimLocal.ToGlobalPosition();
                hasAimPt = TryProjectMapPoint(aimGlobal.x, aimGlobal.z, factor, projected, in toSurface, rootRect, out aimPt);
            }
            else if (map.IsCursorInMapRectangle())
            {
                GlobalPosition cursorGlobal = map.GetCursorCoordinates();
                hasAimPt = TryProjectMapPoint(cursorGlobal.x, cursorGlobal.z, factor, projected, in toSurface, rootRect, out aimPt);
                float dx = cursorGlobal.x - unitGlobal.x;
                float dz = cursorGlobal.z - unitGlobal.z;
                displayRangeMeters = Mathf.Sqrt(dx * dx + dz * dz);
                if (fc.MaxRangeMeters > 10f && (displayRangeMeters > fc.MaxRangeMeters || displayRangeMeters < fc.MinRangeMeters))
                    displayStatus = BallisticStatus.OutOfRange;
                else
                    displayStatus = BallisticStatus.Ready;
            }

            bool inEnvelope = displayStatus == BallisticStatus.Ready || displayStatus == BallisticStatus.LeadSolution;
            Rgba aimCol = inEnvelope ? tokens.HiRgba : (displayStatus == BallisticStatus.OutOfRange || displayStatus == BallisticStatus.ElevationLimit ? tokens.CautionRgba : tokens.WarningRgba);

            // Compact Fire Control ballistic readout card anchored top-right safe area of the map
            float cardW = 292f;
            float cardH = 98f;
            float cardLeft = Mathf.Max(20f, rootSize.x - cardW - 24f);
            float cardTop = CommandOverlayState.IsCommanderActive ? 116f : 94f;
            float cardVecY = rootSize.y - cardTop - cardH;

            bool drawUnit = hasUnitPt && pxPerMeter > 1e-4f;
            if (!fcVectorValid || lastFcHasUnit != drawUnit || lastFcHasAim != hasAimPt ||
                lastFcInEnvelope != inEnvelope || lastFcAimStatus != displayStatus ||
                lastFcUnitPt != unitPt || lastFcAimPt != aimPt || lastFcRootSize != rootSize ||
                lastFcMaxR != maxR || lastFcMinR != minR || lastFcCardLeft != cardLeft || lastFcCardTop != cardTop)
            {
                fcVectorValid = true;
                lastFcHasUnit = drawUnit;
                lastFcHasAim = hasAimPt;
                lastFcInEnvelope = inEnvelope;
                lastFcAimStatus = displayStatus;
                lastFcUnitPt = unitPt;
                lastFcAimPt = aimPt;
                lastFcRootSize = rootSize;
                lastFcMaxR = maxR;
                lastFcMinR = minR;
                lastFcCardLeft = cardLeft;
                lastFcCardTop = cardTop;

                AvQuadBuffer b = fcHost.Vector.Buffer;
                b.Clear();

                if (drawUnit)
                {
                    if (maxR >= 4f && maxR <= 6000f)
                        AvStrokes.Ring(b, unitPt.x, unitPt.y, maxR, RingSegments, 1.8f, tokens.InkRgba.WithAlpha(0.75f));

                    if (minR >= 3f && minR <= 4000f)
                        AvStrokes.DashedRing(b, unitPt.x, unitPt.y, minR, 36, 0.55f, 1.4f, tokens.CautionRgba.WithAlpha(0.72f));

                    AvStrokes.Diamond(b, unitPt.x, unitPt.y, 7f, 1.6f, tokens.HiRgba);
                }

                if (hasAimPt)
                {
                    if (hasUnitPt)
                        AvStrokes.DashedLine(b, unitPt.x, unitPt.y, aimPt.x, aimPt.y, 8f, 6f, 1.3f, aimCol.WithAlpha(0.68f));

                    AvStrokes.Ring(b, aimPt.x, aimPt.y, 12f, 24, 1.6f, aimCol);
                    AvStrokes.Cross(b, aimPt.x, aimPt.y, 6f, 1.4f, aimCol);
                }

                AvStrokes.Fill(b, cardLeft, cardVecY, cardW, cardH, CardFill);
                AvStrokes.Bracket(b, cardLeft, cardVecY, cardW, cardH, 10f, 1.4f, aimCol.WithAlpha(0.85f));
                AvStrokes.Fill(b, cardLeft, cardVecY, 3f, cardH, aimCol);

                fcHost.Vector.Commit();

                // Place card labels manually (zero LayoutGroup!)
                AvBind.Place(fcHeaderLabel.rectTransform, cardLeft + 12f, cardTop + 8f, cardW - 22f, 20f);
                AvBind.Place(fcMetricsLabel.rectTransform, cardLeft + 12f, cardTop + 30f, cardW - 22f, 22f);
                AvBind.Place(fcStatusLabel.rectTransform, cardLeft + 12f, cardTop + 54f, cardW - 22f, 18f);
                AvBind.Place(fcHintLabel.rectTransform, cardLeft + 12f, cardTop + 74f, cardW - 22f, 18f);
            }

            int rngBucket = Mathf.RoundToInt(displayRangeMeters * 0.1f);
            int tofDeci = Mathf.RoundToInt(fc.FlightTimeSeconds * 10f);
            int elevDeci = Mathf.RoundToInt(fc.ElevationDeg * 10f);
            string tgtLbl = fc.TargetLabel ?? string.Empty;

            if (rngBucket != lastRangeBucket || tofDeci != lastTofDeci || elevDeci != lastElevDeci ||
                fc.HighArcSelected != lastHighArc || fc.HasAimPoint != lastHasAimPoint ||
                displayStatus != lastStatus || !string.Equals(tgtLbl, lastTargetLabel, StringComparison.Ordinal))
            {
                lastRangeBucket = rngBucket;
                lastTofDeci = tofDeci;
                lastElevDeci = elevDeci;
                lastHighArc = fc.HighArcSelected;
                lastHasAimPoint = fc.HasAimPoint;
                lastStatus = displayStatus;
                lastTargetLabel = tgtLbl;

                string arcTxt = fc.HighArcSelected ? "HIGH ARC" : "LOW ARC";
                string hdr = string.IsNullOrEmpty(tgtLbl)
                    ? "FIRE CONTROL // " + arcTxt
                    : "FC // " + BoscaliSummer.Core.Util.TextClean.Clip(tgtLbl.ToUpperInvariant(), 16) + " (" + arcTxt + ")";
                AvBind.Text(fcHeaderLabel, hdr);

                string metrics;
                if (displayRangeMeters > 1f && fc.HasAimPoint)
                {
                    metrics = "RNG " + UnitConverter.DistanceReading(displayRangeMeters) +
                              "   TOF " + (tofDeci * 0.1f).ToString("0.0", CultureInfo.InvariantCulture) + "S" +
                              "   EL " + (elevDeci * 0.1f).ToString("0.0", CultureInfo.InvariantCulture) + "°";
                }
                else if (displayRangeMeters > 1f)
                {
                    metrics = "CURSOR RNG " + UnitConverter.DistanceReading(displayRangeMeters);
                }
                else
                {
                    metrics = "MOVE CURSOR OVER TARGET ZONE";
                }
                AvBind.Text(fcMetricsLabel, metrics);

                string statusStr = displayStatus switch
                {
                    BallisticStatus.Ready or BallisticStatus.LeadSolution =>
                        fc.HasAimPoint
                            ? "TARGET LOCKED — PRESS [B] TO CLOSE & FIRE"
                            : "SOLUTION VALID — CLICK MAP TO SET TARGET",
                    BallisticStatus.OutOfRange => "OUT OF RANGE (" + UnitConverter.DistanceReading(fc.MinRangeMeters) + " - " + UnitConverter.DistanceReading(fc.MaxRangeMeters) + ")",
                    BallisticStatus.ElevationLimit => "ELEVATION LIMIT EXCEEDED",
                    BallisticStatus.Stowed => "LAUNCHER STOWED — DEPLOY FIRST",
                    BallisticStatus.Reloading => "RELOADING...",
                    BallisticStatus.NoAmmo => "NO AMMUNITION",
                    BallisticStatus.Blocked => "LINE OF FIRE OBSTRUCTED",
                    _ => "SELECT TARGET COORDINATES",
                };
                AvBind.Text(fcStatusLabel, statusStr);
                AvBind.Text(fcHintLabel, "[LMB] SET TARGET   [TAB] TOGGLE ARC   [B] CLOSE & FIRE");
            }

            AvBind.Color(fcHeaderLabel, tokens.Hi);
            AvBind.Color(fcMetricsLabel, tokens.Ink);
            AvBind.Color(fcStatusLabel, inEnvelope ? tokens.Hi : (displayStatus == BallisticStatus.NoAmmo ? tokens.Warning : tokens.Caution));
            AvBind.Color(fcHintLabel, tokens.Dim);
        }

        private void UpdateFallbackButton(DynamicMap map, RectTransform canvasRt, UnitControlSettings settings)
        {
            if (fallbackHost == null || fallbackHost.Root == null || fallbackButton == null) return;

            // Show ONLY when Command/AVIONICS TAKE CONTROL button is NOT visible (in 3D Relief AVIONICS hides selectRoot)
            if (CommandOverlayState.AvionicsTakeControlVisible ||
                (!CommandOverlayState.MapProjection.IsActive && IsAvionicsMapControlsActive(canvasRt)))
            {
                HideFallbackButton();
                return;
            }

            Unit selectedUnit = TryGetSingleSelectedMapUnit(map);
            if (selectedUnit == null || !UnitControlState.TryGetMapAction(selectedUnit, out UnitControlAction action) || !action.Available)
            {
                HideFallbackButton();
                return;
            }

            fallbackUnit = selectedUnit;
            fallbackIsRelease = action.IsRelease;
            fallbackHost.SetVisible(true);

            float btnW = 196f;
            float btnH = 34f;
            float canvasH = canvasRt.rect.height;
            float yTop = Mathf.Max(20f, canvasH - btnH - 28f);
            AvBind.Place(fallbackButton.Rect, 24f, yTop, btnW, btnH);

            bool hasSettings = settings != null;
            KeyCode keyCode = hasSettings ? settings.PossessSelectedKey.Value : KeyCode.None;
            string rawLabel = action.Label ?? string.Empty;
            if (!lastFallbackValid || lastFallbackIsRelease != action.IsRelease ||
                lastFallbackHasSettings != hasSettings || lastFallbackKey != keyCode ||
                !string.Equals(lastFallbackRawLabel, rawLabel, StringComparison.Ordinal))
            {
                lastFallbackValid = true;
                lastFallbackIsRelease = action.IsRelease;
                lastFallbackHasSettings = hasSettings;
                lastFallbackKey = keyCode;
                lastFallbackRawLabel = rawLabel;

                using (var sb = ZString.CreateStringBuilder())
                {
                    if (rawLabel.Length > 0) sb.Append(rawLabel.ToUpperInvariant());
                    else sb.Append(action.IsRelease ? "RELEASE CONTROL" : "TAKE CONTROL");
                    if (hasSettings)
                    {
                        sb.Append(" [");
                        sb.Append(keyCode.ToString().ToUpperInvariant());
                        sb.Append(']');
                    }
                    fallbackButton.Label = sb.ToString();
                }
                fallbackButton.SetStyle(action.IsRelease ? AvButtonStyle.Danger : AvButtonStyle.Primary);
            }

            if (!fallbackRegistered)
            {
                MapControlRects.Register(fallbackButton.Rect);
                fallbackRegistered = true;
            }
        }

        private void HideFallbackButton()
        {
            if (fallbackRegistered && fallbackButton != null)
            {
                MapControlRects.Unregister(fallbackButton.Rect);
                fallbackRegistered = false;
            }
            if (fallbackHost != null) fallbackHost.SetVisible(false);
            fallbackUnit = null;
            fallbackIsRelease = false;
            lastFallbackValid = false;
        }

        private void HandleVanillaFireControlClick(
            DynamicMap map,
            Unit controlledUnit,
            float factor,
            bool projected,
            in Matrix4x4 toSurface,
            Rect rootRect)
        {
            if (GameplayUI.GameIsPaused || Time.timeScale <= 0f || MapTool.Typing())
            {
                fcPointerDown = false;
                return;
            }

            Vector2 mousePos = Input.mousePosition;
            if (Input.GetMouseButtonDown(0))
            {
                fcPointerDown = map.IsCursorInMapRectangle() && !MapControlRects.OverRects(mousePos);
                fcPointerDownPos = mousePos;
                return;
            }

            if (fcPointerDown && Input.GetMouseButtonUp(0))
            {
                fcPointerDown = false;
                if (!MapTool.IsClick(fcPointerDownPos, mousePos)) return;
                if (!map.IsCursorInMapRectangle() || MapControlRects.OverRects(mousePos)) return;

                GlobalPosition clickGlobal = map.GetCursorCoordinates();
                Unit clickedUnit = TryFindClickedMapUnit(map, controlledUnit, clickGlobal, factor, projected, in toSurface, rootRect);
                UnitControlState.TryConsumeFireControlMapClick(clickGlobal, clickedUnit);
            }
            else if (!Input.GetMouseButton(0))
            {
                fcPointerDown = false;
            }
        }

        private static Unit TryFindClickedMapUnit(
            DynamicMap map,
            Unit ignoreUnit,
            GlobalPosition clickGlobal,
            float factor,
            bool projected,
            in Matrix4x4 toSurface,
            Rect rootRect)
        {
            if (map == null || map.mapIcons == null) return null;
            if (!TryProjectMapPoint(clickGlobal.x, clickGlobal.z, factor, projected, in toSurface, rootRect, out Vector2 clickPt))
                return null;

            const float maxPickDistSq = 20f * 20f;
            float bestDistSq = maxPickDistSq;
            Unit bestUnit = null;

            int count = map.mapIcons.Count;
            for (int i = 0; i < count; i++)
            {
                MapIcon icon = map.mapIcons[i];
                if (!(icon is UnitMapIcon unitIcon) || unitIcon == null) continue;
                Unit u = unitIcon.unit;
                if (u == null || u == ignoreUnit || u.disabled) continue;

                Vector3 gp = unitIcon.globalPosition;
                if (!TryProjectMapPoint(gp.x, gp.z, factor, projected, in toSurface, rootRect, out Vector2 iconPt))
                    continue;

                float dx = iconPt.x - clickPt.x;
                float dy = iconPt.y - clickPt.y;
                float dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestUnit = u;
                }
            }

            return bestUnit;
        }

        private void OnFallbackButtonClicked()
        {
            AvInput.Deselect();
            if (fallbackIsRelease)
            {
                UnitControlState.ReleaseControl("fallback_map_button");
            }
            else if (fallbackUnit != null && !fallbackUnit.disabled)
            {
                UnitControlState.RequestPossess(fallbackUnit);
            }
        }

        private static bool IsAvionicsMapControlsActive(Transform canvasTransform)
        {
            if (canvasTransform == null) return false;
            int childCount = canvasTransform.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Transform child = canvasTransform.GetChild(i);
                if (child == null) continue;
                if (string.Equals(child.name, AvionicsMapControlsName, StringComparison.Ordinal))
                    return child.gameObject.activeInHierarchy;
            }
            return false;
        }

        private static Unit TryGetSingleSelectedMapUnit(DynamicMap map)
        {
            if (map == null || map.selectedIcons == null || map.selectedIcons.Count != 1) return null;
            MapIcon icon = map.selectedIcons[0];
            if (icon is UnitMapIcon unitIcon && unitIcon.unit != null && !unitIcon.unit.disabled)
                return unitIcon.unit;
            return null;
        }

        private static bool TryProjectMapPoint(
            float worldX,
            float worldZ,
            float factor,
            bool projected,
            in Matrix4x4 toSurface,
            Rect rootRect,
            out Vector2 point)
        {
            point = Vector2.zero;
            float u = worldX * factor;
            float v = worldZ * factor;
            if (projected && !CommandOverlayState.MapProjection.TryProject(worldX, worldZ, out u, out v))
                return false;

            point = (Vector2)toSurface.MultiplyPoint3x4(new Vector3(u, v, 0f)) - rootRect.min;
            return !float.IsNaN(point.x) && !float.IsNaN(point.y);
        }

        private static TMP_Text MakeLabel(RectTransform parent, string name, AvTextRole role, TextAlignmentOptions align)
        {
            TextMeshProUGUI t = AvText.Make(parent, name, role, string.Empty, align, wrap: false);
            t.raycastTarget = false;
            if (VanillaHudStyle.TryHudFont(out TMP_FontAsset font, out Material mat) && font != null)
            {
                t.font = font;
                if (mat != null) t.fontSharedMaterial = mat;
            }
            return t;
        }
    }
}
