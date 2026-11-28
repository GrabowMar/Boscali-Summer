using System;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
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
        private const int ShellQuads = 1800, PageQuads = 6000, OverlayQuads = 1200, FrameQuads = 300, StoresQuads = 3200;

        private static readonly FieldInfo TopRightPanelField = AccessTools.Field(typeof(CombatHUD), "topRightPanel");
        internal static readonly FieldInfo WeaponStatusField = AccessTools.Field(typeof(CombatHUD), "weaponStatus");
        internal static readonly FieldInfo NameTextField = AccessTools.Field(typeof(WeaponStatus), "nameText");
        private static readonly FieldInfo SafetyField = AccessTools.Field(typeof(WeaponStatus), "safetyImage");

        private RectTransform dock;
        private Canvas rootCanvas;
        private RectTransform canvasRect;
        private RectTransform root;

        internal Transform Root => root;
        internal RectTransform PageRect => pageRect;
        private CanvasGroup rootGroup;
        private RectTransform scopeRect, pageRect, overlayRect, frameRect, storesRect, statusRect, airframeRect, airframeArtRect;
        private AvVector shellVector, pageVector, overlayVector, frameVector, storesVector, statusVector, airframeVector;
        private ScopeText shellText, pageText, overlayText, storesText, statusText, airframeText;
        private ScopeCanvas shellCanvas, pageCanvas, overlayCanvas, frameCanvas, storesCanvas, statusCanvas, airframeCanvas;
        private NativeStatusDisplay nativeStatus;
        private DamageState airframeDamage;
        private bool airframeDamaged;
        private sealed class PageSurface
        {
            public RectTransform Scope, Body, Overlay, Frame;
            public CanvasGroup Group;
            public AvVector BodyVector, OverlayVector, FrameVector;
            public ScopeCanvas BodyCanvas, OverlayCanvas, FrameCanvas;
        }
        private readonly PageSurface[] pageSurfaces = new PageSurface[ScopeLayout.MaxSlots];
        private TMP_FontAsset font;
        private Material fontMaterial;
        private NativeCorner corner;

        private float unit = 1f, baseUnit = 1f;

        private float screenRight, screenTop, screenW, screenH;

        private float cornerX, cornerY;

        private bool underNative;

        private readonly Vector3[] corners = new Vector3[4];

        public Action<string, HudTone, string, string> Notice;

        public BoardOptions Options = BoardOptions.Default;

        public bool Ensure()
        {
            if (root != null && dock != null) return true;
            root = null;
            dock = null;

            if (!NativeRefs.HudCanvas(out CombatHUD hud, out Canvas hudCanvas)) return false;

            GameObject panelObject = TopRightPanelField?.GetValue(hud) as GameObject;
            RectTransform panelRect = panelObject != null ? panelObject.transform as RectTransform : null;
            if (panelRect == null || panelRect.GetComponentInParent<Canvas>() != hudCanvas) return false;

            Build(hud, panelRect);
            return root != null;
        }

        private void Build(CombatHUD hud, RectTransform panelRect)
        {
            WeaponStatus weaponStatus = WeaponStatusField?.GetValue(hud) as WeaponStatus;
            Build(panelRect,
                weaponStatus != null ? NameTextField?.GetValue(weaponStatus) as TextMeshProUGUI : null,
                weaponStatus != null ? SafetyField?.GetValue(weaponStatus) as Image : null);
            TakeArtMaterial(weaponStatus);

            corner?.Dispose();
            corner = new NativeCorner();
            corner.Find(hud, panelRect, root);
            FindCorners();
        }

        private void Build(RectTransform panelRect, TextMeshProUGUI nameLabel, Image safety)
        {
            dock = panelRect;
            Canvas canvas = dock.GetComponentInParent<Canvas>();
            rootCanvas = canvas != null ? canvas.rootCanvas : null;
            canvasRect = rootCanvas != null ? rootCanvas.transform as RectTransform : null;

            font = nameLabel != null ? nameLabel.font : null;
            if (font == null) font = AvType.Face(AvFace.Mono);
            fontMaterial = BoscaliSummer.Core.Game.VanillaHudStyle.Glow(nameLabel != null ? nameLabel.fontSharedMaterial : null);
            BoscaliSummer.Core.Ui.LeftHudStack.Font = font;
            BoscaliSummer.Core.Ui.LeftHudStack.FontMaterial = fontMaterial;

            var rootObject = new GameObject("BoscaliStatusPanel", typeof(RectTransform), typeof(Canvas));
            root = (RectTransform)rootObject.transform;
            root.SetParent(dock, false);

            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = new Vector2(1f, 1f);

            rootGroup = rootObject.AddComponent<CanvasGroup>();
            rootGroup.ignoreParentGroups = true;

            BuildShade();
            shellVector = AvVector.Create(root, "Shell", ShellQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            RectTransform shellWords = Holder(root, "ShellWords");
            shellText = new ScopeText(shellWords, font, fontMaterial);
            shellCanvas = new ScopeCanvas(shellVector.Buffer, shellText, "scope.shell");
            shellGroup = Quiet(shellWords.gameObject);

            storesRect = Pinned(root, "Stores", false);
            storesGroup = Quiet(storesRect.gameObject);
            storesVector = AvVector.Create(storesRect, "Strokes", StoresQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            storesText = new ScopeText(Holder(storesRect, "Words"), font, fontMaterial);
            storesCanvas = new ScopeCanvas(storesVector.Buffer, storesText, "scope.stores");

            scopeRect = Pinned(root, "Scope", true);
            scopeGroup = Quiet(scopeRect.gameObject);
            pageRect = Pinned(scopeRect, "Page", true);
            pageVector = AvVector.Create(pageRect, "Strokes", PageQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            pageText = new ScopeText(Holder(pageRect, "Words"), font, fontMaterial);
            pageCanvas = new ScopeCanvas(pageVector.Buffer, pageText, "scope.page");
            overlayRect = Pinned(scopeRect, "Overlay", false);
            overlayVector = AvVector.Create(overlayRect, "Strokes", OverlayQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            overlayText = new ScopeText(Holder(overlayRect, "Words"), font, fontMaterial);
            overlayCanvas = new ScopeCanvas(overlayVector.Buffer, overlayText, "scope.overlay");
            frameRect = Pinned(scopeRect, "Frame", false);
            frameVector = AvVector.Create(frameRect, "Strokes", FrameQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            frameCanvas = new ScopeCanvas(frameVector.Buffer, null, "scope.frame");
            pageSurfaces[0] = new PageSurface
            {
                Scope = scopeRect, Body = pageRect, Overlay = overlayRect, Frame = frameRect,
                BodyVector = pageVector, OverlayVector = overlayVector, FrameVector = frameVector,
                BodyCanvas = pageCanvas, OverlayCanvas = overlayCanvas, FrameCanvas = frameCanvas,
            };
            for (int i = 1; i < pageSurfaces.Length; i++) pageSurfaces[i] = BuildPageSurface(i);

            statusRect = Pinned(root, "Status", true);
            statusGroup = Quiet(statusRect.gameObject);
            statusVector = AvVector.Create(statusRect, "Strokes", PageQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            statusText = new ScopeText(Holder(statusRect, "Words"), font, fontMaterial);
            statusCanvas = new ScopeCanvas(statusVector.Buffer, statusText, "scope.status");

            airframeRect = Pinned(root, "Airframe", true);
            airframeGroup = Quiet(airframeRect.gameObject);
            airframeVector = AvVector.Create(airframeRect, "Strokes", FrameQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            airframeText = new ScopeText(Holder(airframeRect, "Words"), font, fontMaterial);
            airframeCanvas = new ScopeCanvas(airframeVector.Buffer, airframeText, "scope.airframe");
            airframeArtRect = Pinned(airframeRect, "Art", true);
            nativeStatus = new NativeStatusDisplay();

            BuildBoard();
        }

        private PageSurface BuildPageSurface(int slot)
        {
            var s = new PageSurface();
            s.Scope = Pinned(root, "Scope" + (slot + 1), true);
            s.Group = Quiet(s.Scope.gameObject);
            s.Body = Pinned(s.Scope, "Page", true);
            s.BodyVector = AvVector.Create(s.Body, "Strokes", PageQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            s.BodyCanvas = new ScopeCanvas(s.BodyVector.Buffer, new ScopeText(Holder(s.Body, "Words"), font, fontMaterial), "scope.page" + slot);
            s.Overlay = Pinned(s.Scope, "Overlay", false);
            s.OverlayVector = AvVector.Create(s.Overlay, "Strokes", OverlayQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            s.OverlayCanvas = new ScopeCanvas(s.OverlayVector.Buffer, new ScopeText(Holder(s.Overlay, "Words"), font, fontMaterial), "scope.overlay" + slot);
            s.Frame = Pinned(s.Scope, "Frame", false);
            s.FrameVector = AvVector.Create(s.Frame, "Strokes", FrameQuads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            s.FrameCanvas = new ScopeCanvas(s.FrameVector.Buffer, null, "scope.frame" + slot);
            Show(s.Scope, false);
            return s;
        }

        private static RectTransform Holder(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        private static RectTransform Pinned(RectTransform parent, string name, bool mask)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            if (mask) go.AddComponent<RectMask2D>();
            return rect;
        }

        private void PlaceOnGrid(RectTransform rect, float x, float y, float w, float h)
        {
            Vector2 position = new Vector2(Mathf.Round(x / pixel) * pixel, -Mathf.Round(y / pixel) * pixel), size = new Vector2(w, h);
            if (rect.anchoredPosition != position) rect.anchoredPosition = position;
            if (rect.sizeDelta != size) rect.sizeDelta = size;
        }

        private static void Show(Component c, bool on)
        {
            GameObject target = c != null ? c.gameObject : null;
            if (target != null && target.activeSelf != on) target.SetActive(on);
        }

        private void MeasureScreen()
        {
            float scale = 1f;
            screenRight = dock.rect.xMax;
            screenTop = dock.rect.yMax;
            screenW = dock.rect.width;
            screenH = dock.rect.height;
            if (canvasRect != null)
            {
                canvasRect.GetWorldCorners(corners);
                Vector3 bottomLeft = dock.InverseTransformPoint(corners[0]), topRight = dock.InverseTransformPoint(corners[2]), bottomRight = dock.InverseTransformPoint(corners[3]);
                screenRight = topRight.x;
                screenTop = topRight.y;
                screenW = Mathf.Abs(topRight.x - bottomLeft.x);
                screenH = Mathf.Abs(topRight.y - bottomRight.y);
                scale = screenH / pixel / 1080f;
            }
            baseUnit = Mathf.Max(scale, ScopeLayout.MinScale) * pixel;
            unit = baseUnit * Mathf.Clamp(Options.Scale, BoardOptions.ScaleMin, BoardOptions.ScaleMax);

            underNative = !allow.ShowStores || headerFault || (corner != null && corner.Uncovered(header.HasWeapon, header.HasCap));
        }

        private void PlaceBoard(in BoardGeometry geo, float holdHeight, out float fromTop)
        {
            ScopeLayout.Anchor(screenW, screenH, baseUnit, unit, 0f, 0f, geo.Width, holdHeight, out float fromRight, out fromTop);
            boxFromRight = fromRight;
            cornerX = screenRight - fromRight;
            cornerY = screenTop - fromTop;
            if (underNative)
            {
                cornerY = Mathf.Min(cornerY, dock.rect.yMin);
                fromTop = screenTop - cornerY;
            }
        }

        public void Hide()
        {
            HideBoard();
            StandDownCorners();
        }

        private void HideBoard()
        {
            corner?.Release();
            nativeStatus?.Release();
            Show(airframeRect, false);
            BoardBox = default;
            rwrOpen = false;
            wingPainted = false;
            paintedValid = false;
            ClearHeader();
            if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
        }

        public void Destroy()
        {
            corner?.Dispose();
            corner = null;
            nativeStatus?.Dispose();
            nativeStatus = null;
            DestroyCorners();
            BoardBox = default;
            airframeDamage = default;
            airframeDamaged = false;
            swayShift = rootBase = boardShift = boardTearShift = default;
            header.Clear();
            if (root != null) UnityEngine.Object.Destroy(root.gameObject);
            root = null;
            rootGroup = storesGroup = shellGroup = scopeGroup = statusGroup = airframeGroup = null;
            dock = null;
            rootCanvas = null;
            canvasRect = null;
            scopeRect = pageRect = overlayRect = frameRect = storesRect = statusRect = airframeRect = airframeArtRect = null;
            shellVector = pageVector = overlayVector = frameVector = storesVector = statusVector = airframeVector = null;
            shellText = pageText = overlayText = storesText = statusText = airframeText = null;
            shellCanvas = pageCanvas = overlayCanvas = frameCanvas = storesCanvas = statusCanvas = airframeCanvas = null;
            Array.Clear(pageSurfaces, 0, pageSurfaces.Length);
            StoreIcons.Clear();
            DestroyShade();
            DestroyBoard();
        }
    }
}
