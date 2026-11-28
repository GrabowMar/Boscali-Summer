using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static BoscaliSummer.Core.Contracts.Scope.ScopeTone;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed partial class StatusPanel
    {
        private const int CornerQuads = 120;

        private readonly NativeScreenCorners screenCorners = new NativeScreenCorners();
        private RectTransform cornerShade, cornerFurniture, cornerSurface;
        private Image leftShadow, mapShadow;

        private BoardRect mapBox;
        private bool mapBoxed;
        private AvVector cornerVector;
        private ScopeText cornerText;
        private ScopeCanvas cornerCanvas;

        private CornerFurniture mapFurniture;

        private bool feedLive;
        private bool seenFeedUp, seenMapUp;

        private CornerLayout.MapNorth mapNorth;
        private Vector2 seenFeedSize, seenMapSize;
        private Vector3 seenFeedAt, seenMapAt;

        private bool cornersSuppressed;

        private int findTries = int.MaxValue;
        private float findAt;

        private void FindCorners()
        {
            findTries = 0;
            screenCorners.Find();
        }

        private void CornersFrame(bool alive, bool tick)
        {
            if (!(alive && Options.Corners && !cornersSuppressed && canvasRect != null)) { StandDownCorners(); return; }
            if (!screenCorners.Complete && findTries < 6 && Time.unscaledTime >= findAt)
            {
                findAt = Time.unscaledTime + 2f;
                findTries++;
                screenCorners.Find();
            }
            bool feedUp = screenCorners.FeedUp, mapUp = screenCorners.MapUp && !BoscaliSummer.Core.Ui.MapTool.QuickMapActive;
            Vector2 feedSize = feedUp ? screenCorners.FeedBox.rect.size : default, mapSize = mapUp ? screenCorners.MapPlate.rect.size : default;
            Vector3 feedAt = feedUp ? screenCorners.FeedBox.position : default, mapAt = mapUp ? screenCorners.MapPlate.position : default;

            bool charge = LogInCharge(feedUp);
            int signature = charge ? eventLog.Signature(LogClock(), Options.Declutter) : 0;
            bool moved = feedUp != seenFeedUp || mapUp != seenMapUp || feedSize != seenFeedSize || mapSize != seenMapSize || feedAt != seenFeedAt || mapAt != seenMapAt || charge != logCharge || signature != logSig;
            if (tick || moved)
            {
                seenFeedUp = feedUp; seenMapUp = mapUp; seenFeedSize = feedSize; seenMapSize = mapSize; seenFeedAt = feedAt; seenMapAt = mapAt;
                logCharge = charge; logSig = signature;

                try { PaintCorners(feedUp, mapUp); }
                catch (System.Exception e) { StandDownCorners(); BoscaliSummer.Core.Diagnostics.PatchGuard.Report("Hud.Corners", e); }
            }
            CueFrame(tick);
            PaintLeftShadow();
            PaintMapBackdrop(mapUp);

            bool hide = feedLive && logRoot != null && logRoot.gameObject.activeInHierarchy;
            screenCorners.HidePlate(hide);
            screenCorners.HideText(hide);
            LeftHudStack.NativeFeedBottomPx = hide ? 0f : screenCorners.FeedBottomPx();
        }

        private void StandDownCorners()
        {
            screenCorners.HidePlate(false);
            screenCorners.HideText(false);
            screenCorners.HideMapPlate(false);
            LeftHudStack.NativeFeedBottomPx = screenCorners.FeedBottomPx();
            if (cornerShade != null) Show(cornerShade, false);
            if (cornerFurniture != null) Show(cornerFurniture, false);
            StandDownLog();
            StandDownCues();
            StandDownRoute();
            feedLive = seenFeedUp = seenMapUp = false;
        }

        private bool EnsureCornerTree()
        {
            if (cornerFurniture != null) return true;
            if (canvasRect == null) return false;
            if (cornerShade != null) UnityEngine.Object.Destroy(cornerShade.gameObject);
            cornerShade = CornerRoot("BoscaliCornerShade", canvasRect);
            cornerShade.gameObject.AddComponent<VisorGlitchExempt>();
            cornerShade.SetAsFirstSibling();
            leftShadow = ShadeChild<Image>(cornerShade, "LeftStackShadow");
            HudSprites.Slice(leftShadow, HudSprites.Feather);
            mapShadow = ShadeChild<Image>(cornerShade, "MapBackdrop");
            HudSprites.Slice(mapShadow, HudSprites.Feather);
            cornerFurniture = CornerRoot("BoscaliCornerFurniture");
            cornerGroup = cornerFurniture.gameObject.AddComponent<CanvasGroup>();
            cornerGroup.ignoreParentGroups = true;
            cornerGroup.interactable = cornerGroup.blocksRaycasts = false;
            cornerSurface = Pinned(cornerFurniture, "Corners", false);
            cornerVector = AvVector.Create(cornerSurface, "Strokes", CornerQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            cornerText = new ScopeText(Holder(cornerSurface, "Words"), font, fontMaterial);
            cornerCanvas = new ScopeCanvas(cornerVector.Buffer, cornerText, "scope.corners");
            PlaceCornerRoots();
            return true;
        }

        private RectTransform CornerRoot(string name, RectTransform parent = null)
        {
            if (parent == null) parent = BoscaliSummer.Core.Ui.HudLayer.Ensure() ? BoscaliSummer.Core.Ui.HudLayer.Data : canvasRect;
            var go = new GameObject(name, typeof(RectTransform));
            go.SetActive(false);
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0f, 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        private void PlaceCornerRoots()
        {
            if (logRoot != null) logRoot.offsetMin = logRoot.offsetMax = swayShift;
            if (cueRoot != null) cueRoot.offsetMin = cueRoot.offsetMax = swayShift;
            if (routeRoot != null) routeRoot.offsetMin = routeRoot.offsetMax = swayShift;
            if (cornerFurniture == null) return;
            cornerShade.offsetMin = cornerShade.offsetMax = swayShift;
            cornerFurniture.offsetMin = cornerFurniture.offsetMax = swayShift;
        }

        private bool CanvasBox(RectTransform native, out float l, out float t, out float r, out float b)
        {
            native.GetWorldCorners(corners);
            Vector3 bottomLeft = canvasRect.InverseTransformPoint(corners[0]), topRight = canvasRect.InverseTransformPoint(corners[2]);
            Rect c = canvasRect.rect;
            l = bottomLeft.x - c.xMin;
            r = topRight.x - c.xMin;
            t = c.yMax - topRight.y;
            b = c.yMax - bottomLeft.y;
            return r - l > 4f && b - t > 4f;
        }

        private void PaintCorners(bool feedUp, bool mapUp)
        {
            if (!(feedUp || mapUp))
            {
                feedLive = false;
                BoscaliSummer.Core.Ui.LeftHudStack.LogBottom = 0f;
                if (cornerShade != null) { Show(cornerShade, false); Show(cornerFurniture, false); }
                if (logRoot != null) Show(logRoot, false);
                return;
            }
            if (!EnsureCornerTree()) return;
            float k = 1f / baseUnit, canvasW = canvasRect.rect.width, canvasH = canvasRect.rect.height, l = 0f, t = 0f, r = 0f, b = 0f, ml = 0f, mt = 0f, mr = 0f, mb = 0f;
            bool feed = feedUp && CanvasBox(screenCorners.FeedBox, out l, out t, out r, out b);
            bool map = mapUp && CanvasBox(screenCorners.MapPlate, out ml, out mt, out mr, out mb);
            mapBoxed = map;
            mapBox = map ? new BoardRect(ml * k, mt * k, (mr - ml) * k, (mb - mt) * k) : default;
            mapFurniture = map ? CornerLayout.Map(ml, mt, mr, mb, canvasH, k) : default;
            mapNorth = map ? CornerLayout.North(mapFurniture, screenCorners.MapTurnDeg) : default;

            feedLive = feed && LogInCharge(true) && PaintEventLog(l * k, t * k);
            if (!feedLive) BoscaliSummer.Core.Ui.LeftHudStack.LogBottom = 0f;
            if (!feedLive && logRoot != null) Show(logRoot, false);

            Show(cornerFurniture, map);
            PlaceOnGrid(cornerSurface, 0f, 0f, Whole(canvasW), Whole(canvasH));
            ScopeCanvas g = cornerCanvas;
            g.Begin(Palette(), baseUnit, Whole(canvasH), pixel);
            if (map && allow.Furniture) DrawMapFurniture(g, mapFurniture, mapNorth);
            g.End();
            cornerVector.Commit();
        }

        private void PaintLeftShadow()
        {
            float top = float.PositiveInfinity, bottom = 0f, lit = 0f;
            if (feedLive && logPlan.Present)
            {
                top = logPlan.Top; bottom = logPlan.Top + logPlan.Height; lit = logLit;
            }
            if (LeftHudStack.CommsBottom > 0f)
            {
                top = Mathf.Min(top, LeftHudStack.CommsTop);
                bottom = Mathf.Max(bottom, LeftHudStack.CommsBottom); lit = 1f;
            }
            if (cueCount > 0 && cueLit > 0f)
            {
                top = Mathf.Min(top, LeftHudStack.CueTop);
                bottom = Mathf.Max(bottom, cueBottom); lit = Mathf.Max(lit, cueLit);
            }
            float alpha = HudSprites.Backdrop * lit;
            if (bottom <= 0f || alpha <= 0.001f)
            {
                if (leftShadow != null) Show(leftShadow, false);
                return;
            }
            if (!EnsureCornerTree()) return;
            const float feather = 12f;
            PlaceBoxAt(leftShadow.rectTransform, new BoardRect(LeftHudStack.Left - feather, top - feather,
                HudZones.ColumnWidth(canvasRect.rect.width / baseUnit) + feather * 2f, bottom - top + feather * 2f), baseUnit);
            leftShadow.color = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, alpha);
            Show(leftShadow, true);
            Show(cornerShade, true);
        }

        private void PaintMapBackdrop(bool mapUp)
        {
            bool on = mapUp && mapBoxed;
            screenCorners.HideMapPlate(on);
            if (!on || HudSprites.Backdrop <= 0.001f || !EnsureCornerTree())
            {
                if (mapShadow != null) Show(mapShadow, false);
                return;
            }
            const float feather = 24f;
            PlaceBoxAt(mapShadow.rectTransform, new BoardRect(mapBox.X - feather, mapBox.Y - feather, mapBox.W + feather * 2f, mapBox.H + feather * 2f), baseUnit);
            if (mapShadow.color != HudSprites.BackdropColor) mapShadow.color = HudSprites.BackdropColor;
            Show(mapShadow, true);
            Show(cornerShade, true);
        }

        private static void DrawMapFurniture(ScopeCanvas g, in CornerFurniture f, in CornerLayout.MapNorth north)
        {
            g.CaptionShelf(f.ShelfX, f.ShelfY, f.ShelfW, "TAC MAP");
            if (!north.Present) return;
            g.Line(north.X, north.Y, north.InX, north.InY, Dim);
            g.Text("N", north.LabelX, north.LabelY, Dim, 12f, ScopeAlign.Center, true);
        }

        private void DestroyCorners()
        {
            DestroyLog();
            DestroyCues();
            DestroyRoute();
            screenCorners.Dispose();
            LeftHudStack.NativeFeedBottomPx = 0f;
            if (cornerShade != null) UnityEngine.Object.Destroy(cornerShade.gameObject);
            if (cornerFurniture != null) UnityEngine.Object.Destroy(cornerFurniture.gameObject);
            cornerShade = cornerFurniture = cornerSurface = null;
            leftShadow = mapShadow = null;
            cornerGroup = null;
            cornerVector = null;
            cornerText = null;
            cornerCanvas = null;
            feedLive = seenFeedUp = seenMapUp = mapBoxed = false;
            mapBox = default;
            mapFurniture = default;
            mapNorth = default;
        }
    }
}
