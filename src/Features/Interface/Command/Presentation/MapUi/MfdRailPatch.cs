using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    [HarmonyPatch]
    internal static class MfdRailPatch
    {
        private const float BackgroundBleed = 20f;

        private sealed class MapSnapshot
        {
            public RectTransform Root;
            public Vector2 RootSize;
            public Vector2 RootAnchoredPosition;
            public Vector2 RootAnchorMin;
            public Vector2 RootAnchorMax;
            public Vector2 RootPivot;

            public RectTransform Background;
            public Vector2 BackgroundSize;
            public Image BackgroundImage;
            public Sprite BackgroundSprite;
            public Image.Type BackgroundType;
            public Color BackgroundColor;

            public void Restore()
            {
                if (Root != null)
                {
                    Root.anchorMin = RootAnchorMin;
                    Root.anchorMax = RootAnchorMax;
                    Root.pivot = RootPivot;
                    Root.sizeDelta = RootSize;
                    Root.anchoredPosition = RootAnchoredPosition;
                }

                if (Background != null) Background.sizeDelta = BackgroundSize;

                if (BackgroundImage != null)
                {
                    BackgroundImage.sprite = BackgroundSprite;
                    BackgroundImage.type = BackgroundType;
                    BackgroundImage.color = BackgroundColor;
                }
            }

            public void RestoreFraming(DynamicMap dynamicMap)
            {
                if (Root != null)
                {
                    Root.anchorMin = new Vector2(0.5f, 0.5f);
                    Root.anchorMax = new Vector2(0.5f, 0.5f);
                    Root.pivot = new Vector2(0.5f, 0.5f);
                    Root.localPosition = Vector3.zero;
                    Root.localRotation = Quaternion.identity;
                    Root.localScale = Vector3.one;
                    if (dynamicMap != null) Root.sizeDelta = Vector2.one * dynamicMap.mapScaleMinimized;
                }

                if (Background != null && dynamicMap != null)
                {
                    Background.sizeDelta = Vector2.one * dynamicMap.mapScaleMinimized + new Vector2(20f, 20f);
                    Background.localPosition = Vector3.zero;
                    Background.localScale = Vector3.one;
                }

                if (BackgroundImage != null)
                {
                    BackgroundImage.sprite = BackgroundSprite;
                    BackgroundImage.type = BackgroundType;
                    BackgroundImage.color = BackgroundColor;
                }

                if (dynamicMap != null)
                {
                    dynamicMap.mapScaleCurrent = dynamicMap.mapScaleMinimized;
                    dynamicMap.mapDisplayFactor = dynamicMap.mapScaleMaximized / dynamicMap.mapDimension;
                    var centerMethod = AccessTools.Method(typeof(DynamicMap), "CenterMinimizedMap");
                    centerMethod?.Invoke(dynamicMap, null);
                }
            }
        }

        private sealed class ButtonSnapshot
        {
            public Button Button;
            public Transform Parent;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public Vector3 LocalScale;

            public void Restore()
            {
                if (Button == null || Parent == null) return;

                Transform t = Button.transform;
                t.SetParent(Parent, worldPositionStays: false);
                t.localPosition = LocalPosition;
                t.localRotation = LocalRotation;
                t.localScale = LocalScale;
            }
        }

        private sealed class ContainerSkin
        {
            public Image Backdrop;
            public bool WasEnabled;

            public void Restore()
            {
                if (Backdrop != null) Backdrop.enabled = WasEnabled;
            }
        }

        private static readonly List<ButtonSnapshot> buttons = new List<ButtonSnapshot>();
        private static readonly List<ContainerSkin> containers = new List<ContainerSkin>();

        private static GameObject mapFrame;
        private const string MapFrameName = "NOAvionics.MapFrame";

        private static MapSnapshot map;
        private static bool applied;
        private static Vector2 appliedCanvasSize;
        private static float currentPanelWidth = AvTokens.PanelWidth;
        internal static bool IsApplied => applied;

        public static void Reconcile()
        {
            if (!DynamicMap.mapMaximized)
            {
                MfdScreenFinish.Restore();
                return;
            }
            if (DynamicMap.mapMaximized && applied != MfdPresentation.Expanded)
                MaximizePostfix(SceneSingleton<DynamicMap>.i);
            else if (DynamicMap.mapMaximized && applied)
            {
                var map = SceneSingleton<DynamicMap>.i;
                VirtualMFD mfd = MapMfdLookup.Resolve(map == null ? null : map.maximizedMapCanvas);
                MfdPanelDock.DockModScreens(mfd);
                ReLayoutForActiveScreen(MfdSinglePanelPatch.ActiveScreen);
            }
            DynamicMap display = SceneSingleton<DynamicMap>.i;
            MfdScreenFinish.Ensure(display == null ? null : display.maximizedMapCanvas);
        }

        public static void OnStructureChanged(DynamicMap dynamicMap)
        {
            if (dynamicMap == null) return;
            if (!applied)
            {
                MaximizePostfix(dynamicMap);
                return;
            }

            Canvas canvas = dynamicMap.maximizedMapCanvas;
            VirtualMFD mfd = MapMfdLookup.Resolve(canvas);
            if (mfd != null && MfdLayout.TryResolve(canvas, out MfdLayout.Columns columns, currentPanelWidth))
            {
                int activeButtons = MfdRail.Count(MapUiAccess.GetLeftButtons(mfd), MapUiAccess.GetLeftScreens(mfd)) +
                                    MfdRail.Count(MapUiAccess.GetRightButtons(mfd), MapUiAccess.GetRightScreens(mfd));
                if (MfdRail.Fits(columns.Rail.height, activeButtons))
                    BuildRail(canvas, columns);
            }

            MfdPanelDock.DockModScreens(mfd);
            ReLayout(currentPanelWidth);
        }

        public static event System.Action OnMaximized, OnMinimized;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.Maximize))]
        private static void MaximizeHook(DynamicMap __instance)
        {
            MaximizePostfix(__instance);
            if (DynamicMap.mapMaximized) OnMaximized?.Invoke();
        }

        public static void MaximizePostfix(DynamicMap __instance)
        {
            if (__instance == null || !DynamicMap.mapMaximized) return;

            if (!MfdPresentation.Expanded)
            {
                Restore(onMinimize: false);

                VanillaMfdRebuild.TryApply(FactionMfdMergePatch.Screen);
                MfdScreenFinish.Ensure(__instance.maximizedMapCanvas);
                return;
            }

            Canvas canvas = __instance.maximizedMapCanvas;
            MfdScreenFinish.Ensure(canvas);
            float initialWidth = MfdSinglePanelPatch.ActiveScreen != null && MfdSinglePanelPatch.ActiveScreen.isActive
                ? MfdPanelDock.VisibleWidth(MfdSinglePanelPatch.ActiveScreen)
                : AvTokens.PanelWidth;
            currentPanelWidth = initialWidth;
            if (!MfdLayout.TryResolve(canvas, out MfdLayout.Columns columns, initialWidth)) return;

            VirtualMFD mfd = MapMfdLookup.Resolve(canvas);
            if (mfd == null) return;
            List<Button> leftButtons = MapUiAccess.GetLeftButtons(mfd);
            List<Button> rightButtons = MapUiAccess.GetRightButtons(mfd);
            int activeButtons = MfdRail.Count(leftButtons, MapUiAccess.GetLeftScreens(mfd)) +
                                MfdRail.Count(rightButtons, MapUiAccess.GetRightScreens(mfd));
            if (!MfdRail.Fits(columns.Rail.height, activeButtons))
            {
                Plugin.Logger.LogWarning(
                    "Expanded map kept the stock bezel: " + activeButtons +
                    " active MFD buttons do not fit the rail at this canvas height.");
                return;
            }

            MfdPresentation.Capture(mfd);

            ResizeMap(__instance, columns);
            BuildRail(canvas, columns);
            DockPanels(canvas, columns);
            MfdMapDeck.Ensure(canvas, columns);
            MfdMapControls.Ensure(canvas, columns);
            EnsureFooter(canvas, columns);
            EnsureNewsTicker(canvas, columns);
            MfdScreenFinish.Ensure(canvas);

            applied = true;
            appliedCanvasSize = columns.Canvas;
            Plugin.Logger.LogDebug("Boscali tactical map layout installed.");
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.Minimize))]
        public static void MinimizePostfix(DynamicMap __instance)
        {
            MfdPanelDock.SyncSurfaceVisibility(__instance == null
                ? null
                : MapMfdLookup.Resolve(__instance.maximizedMapCanvas));
            Restore(onMinimize: true, dynamicMap: __instance);
            OnMinimized?.Invoke();
        }

        private static void ResizeMap(DynamicMap dynamicMap, MfdLayout.Columns columns)
        {
            var root = dynamicMap.GetComponent<RectTransform>();
            RectTransform background = dynamicMap.mapBackground != null
                ? dynamicMap.mapBackground.rectTransform
                : null;
            if (root == null) return;

            if (map == null)
            {
                map = new MapSnapshot
                {
                    Root = root,
                    RootSize = root.sizeDelta,
                    RootAnchoredPosition = root.anchoredPosition,
                    RootAnchorMin = root.anchorMin,
                    RootAnchorMax = root.anchorMax,
                    RootPivot = root.pivot,
                    Background = background,
                    BackgroundSize = background != null ? background.sizeDelta : Vector2.zero,
                    BackgroundImage = dynamicMap.mapBackground,
                    BackgroundSprite = dynamicMap.mapBackground != null ? dynamicMap.mapBackground.sprite : null,
                    BackgroundType = dynamicMap.mapBackground != null ? dynamicMap.mapBackground.type : Image.Type.Simple,
                    BackgroundColor = dynamicMap.mapBackground != null ? dynamicMap.mapBackground.color : Color.white,
                };
            }

            var size = new Vector2(columns.Map.width, columns.Map.height);

            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = size;
            root.anchoredPosition = MfdLayout.CentreOf(columns.Map);

            if (background != null)
            {
                background.sizeDelta = size + new Vector2(BackgroundBleed, BackgroundBleed);

                Image ground = dynamicMap.mapBackground;
                ground.sprite = AvSprites.GroundGradient;
                ground.type = Image.Type.Simple;
                ground.color = new Color(1f, 1f, 1f, 0.68f);
            }

            dynamicMap.mapScaleCurrent = Mathf.Min(size.x, size.y);

            EnsureMapFrame(dynamicMap.maximizedMapCanvas, columns);
            MfdColumnFold.Ensure(dynamicMap.maximizedMapCanvas, columns);
            Patches.GridLabelsPatch.RepositionCornerReadouts(dynamicMap.gridLabels);
        }

        private static void EnsureMapFrame(Canvas canvas, MfdLayout.Columns columns)
        {
            if (canvas == null) return;

            if (mapFrame == null)
            {
                Transform existing = canvas.transform.Find(MapFrameName);
                mapFrame = existing != null ? existing.gameObject : null;
            }

            if (mapFrame == null)
            {
                mapFrame = new GameObject(MapFrameName, typeof(RectTransform));
                mapFrame.GetComponent<RectTransform>().SetParent(canvas.transform, worldPositionStays: false);
            }
            else
            {
                for (int i = mapFrame.transform.childCount - 1; i >= 0; i--)
                    Object.Destroy(mapFrame.transform.GetChild(i).gameObject);
            }

            var rt = mapFrame.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(columns.Map.width, columns.Map.height);
            rt.anchoredPosition = MfdLayout.TopLeftOf(columns.Map);
            rt.localScale = Vector3.one;

            var area = new Rect(0f, 0f, columns.Map.width, columns.Map.height);
            Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
            AvFrame viewportFrame = MfdChromeLay.Outline(rt, "ViewportFrame", area, hairline, AvChamfer.All(0f));
            viewportFrame.Bracket = 12f;
            viewportFrame.BracketColor = AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.85f);

            rt.SetAsLastSibling();
        }

        private static void BuildRail(Canvas canvas, MfdLayout.Columns columns)
        {
            VirtualMFD mfd = MapMfdLookup.Resolve(canvas);
            if (mfd == null) return;

            MfdRail.Ensure(canvas, columns);

            List<Button> left = MapUiAccess.GetLeftButtons(mfd);
            List<Button> right = MapUiAccess.GetRightButtons(mfd);

            Stow(left);
            Stow(right);
            MfdRail.Build(left, MapUiAccess.GetLeftScreens(mfd),
                          right, MapUiAccess.GetRightScreens(mfd));
            HideEmptiedContainers();
        }

        private static void Stow(List<Button> source)
        {
            RectTransform stowage = MfdRail.Stowage;
            if (source == null || stowage == null) return;

            Transform column = null;
            for (int i = 0; i < source.Count && column == null; i++)
            {
                if (source[i] == null) continue;
                ButtonSnapshot known = SnapshotOf(source[i]);
                if (known != null) column = known.Parent;
                else if (source[i].transform.parent != stowage) column = source[i].transform.parent;
            }

            for (int i = 0; i < source.Count; i++)
            {
                Button button = source[i];
                if (button == null || SnapshotOf(button) != null) continue;

                Transform t = button.transform;
                bool bornStowed = t.parent == stowage;
                buttons.Add(new ButtonSnapshot
                {
                    Button = button,
                    Parent = bornStowed ? column : t.parent,
                    LocalPosition = t.localPosition,
                    LocalRotation = t.localRotation,
                    LocalScale = t.localScale,
                });
                if (!bornStowed) t.SetParent(stowage, worldPositionStays: false);
            }
        }

        private static ButtonSnapshot SnapshotOf(Button button)
        {
            for (int i = 0; i < buttons.Count; i++)
                if (buttons[i].Button == button) return buttons[i];
            return null;
        }

        private static void HideEmptiedContainers()
        {
            if (containers.Count > 0) return;

            for (int i = 0; i < buttons.Count; i++)
            {
                Transform parent = buttons[i].Parent;
                if (parent == null) continue;
                if (StillHoldsAButton(parent)) continue;

                Image backdrop = parent.GetComponent<Image>();
                if (backdrop == null || !backdrop.enabled) continue;
                if (AlreadyTracked(backdrop)) continue;

                containers.Add(new ContainerSkin { Backdrop = backdrop, WasEnabled = true });
                backdrop.enabled = false;
            }
        }

        private static bool StillHoldsAButton(Transform container)
        {
            for (int i = 0; i < container.childCount; i++)
            {
                Transform child = container.GetChild(i);

                if (!child.gameObject.activeSelf) continue;
                if (child.GetComponent<Button>() != null) return true;
            }
            return false;
        }

        private static bool AlreadyTracked(Image backdrop)
        {
            for (int i = 0; i < containers.Count; i++)
                if (containers[i].Backdrop == backdrop) return true;
            return false;
        }

        private static void DockPanels(Canvas canvas, MfdLayout.Columns columns)
        {
            VirtualMFD mfd = MapMfdLookup.Resolve(canvas);
            if (mfd == null) return;

            MfdPanelDock.Ensure(canvas, columns);
            MfdPanelDock.DockModScreens(mfd);
            MfdSinglePanelPatch.Reconcile(mfd);
        }

        public static void ReLayoutForActiveScreen(MFDScreen screen)
        {
            float targetWidth = screen != null && screen.isActive
                ? MfdPanelDock.VisibleWidth(screen)
                : AvTokens.PanelWidth;
            ReLayoutIfNeeded(targetWidth);
        }

        public static void ReLayoutIfNeeded(float panelWidth)
        {
            if (!applied || map == null || map.Root == null) return;
            if (Mathf.Abs(currentPanelWidth - panelWidth) < 1f) return;
            currentPanelWidth = panelWidth;
            ReLayout(panelWidth);
        }

        public static void ReLayoutNow()
        {
            MFDScreen screen = MfdSinglePanelPatch.ActiveScreen;
            currentPanelWidth = screen != null && screen.isActive ? MfdPanelDock.VisibleWidth(screen) : AvTokens.PanelWidth;
            ReLayout(currentPanelWidth);
        }

        public static void ReLayout(float panelWidth)
        {
            if (!applied || map == null || map.Root == null) return;

            var dynamicMap = map.Root.GetComponent<DynamicMap>();
            Canvas canvas = dynamicMap != null ? dynamicMap.maximizedMapCanvas : null;
            if (canvas == null) canvas = map.Root.GetComponentInParent<Canvas>();
            if (canvas == null) return;
            if (!MfdLayout.TryResolve(canvas, out MfdLayout.Columns columns, panelWidth)) return;

            if (dynamicMap != null) ResizeMap(dynamicMap, columns);

            MfdRail.Ensure(canvas, columns);
            MfdPanelDock.Ensure(canvas, columns);
            MfdMapDeck.Ensure(canvas, columns);
            MfdMapControls.Ensure(canvas, columns);
            EnsureFooter(canvas, columns);
            EnsureNewsTicker(canvas, columns);
            MfdScreenFinish.Ensure(canvas);

            appliedCanvasSize = columns.Canvas;
        }

        private static void EnsureFooter(Canvas canvas, MfdLayout.Columns columns)
        {
            VirtualMFD mfd = MapMfdLookup.Resolve(canvas);
            if (mfd != null) MfdMapFooter.Ensure(canvas, columns, mfd);
        }

        private static void EnsureNewsTicker(Canvas canvas, MfdLayout.Columns columns)
        {
            MfdNewsTicker.Ensure(canvas, columns, CommandSettingsScope.Current);
        }

        private static void Restore(bool onMinimize = false, DynamicMap dynamicMap = null)
        {
            for (int i = 0; i < containers.Count; i++) containers[i].Restore();
            containers.Clear();
            for (int i = 0; i < buttons.Count; i++) buttons[i].Restore();
            buttons.Clear();
            MfdRail.Park();
            MfdMapControls.Hide();

            if (!applied)
            {
                MfdMapDeck.Restore();
                MfdScreenFinish.Restore();
                return;
            }

            if (mapFrame != null)
            {
                mapFrame.SetActive(false);
                mapFrame.name = MapFrameName + ".Retired";
                Object.Destroy(mapFrame);
                mapFrame = null;
            }
            MfdColumnFold.Hide();
            MfdNewsTicker.Restore();
            MfdMapFooter.Restore();
            MfdMapDeck.Restore();
            MfdScreenFinish.Restore();

            MfdPanelDock.Restore();

            if (onMinimize)
            {
                map?.RestoreFraming(dynamicMap);
            }
            else
            {
                map?.Restore();
            }
            map = null;

            applied = false;
            appliedCanvasSize = Vector2.zero;
        }

        public static void Reset()
        {
            Restore();
            currentPanelWidth = AvTokens.PanelWidth;
            buttons.Clear();
            containers.Clear();
            if (mapFrame != null)
            {
                mapFrame.SetActive(false);
                mapFrame.name = MapFrameName + ".Retired";
                Object.Destroy(mapFrame);
                mapFrame = null;
            }
            MfdColumnFold.Reset();
            MfdMapControls.Reset();
            MfdNewsTicker.Reset();
            TacticalLog.Reset();
            MfdMapFooter.Reset();
            MfdMapDeck.Reset();
            map = null;
            applied = false;
            appliedCanvasSize = Vector2.zero;
            MfdRail.Reset();
            MfdPanelDock.Reset();
            MfdSinglePanelPatch.Reset();
            FactionMfdMergePatch.Reset();
        }
    }
}
