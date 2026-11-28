using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Features.Command.Configuration;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MfdMapDeck
    {
        private const string BackdropName = "NOAvionics.TacticalBackdrop";
        private const string TrayName = "NOAvionics.MapTray";
        private const float TrayBleed = 10f;

        private static CommandSettings settings;
        private static GameObject backdrop;
        private static GameObject tray;

        private static Image backdropBaseImage;
        private static AvFrost backdropFrost;
        private static Image trayBaseImage;

        private static Image terrainImage;
        private static bool terrainWasEnabled;
        private static Color terrainColor;
        private static Image nativeBackground;
        private static Color nativeBackgroundColor;

        public static void Configure(CommandSettings config)
        {
            settings = config;
        }

        public static void ApplyAppearance(CommandSettings config = null)
        {
            if (config != null) settings = config;

            if (!DynamicMap.mapMaximized)
            {
                Restore();
                return;
            }

            if (backdrop == null) return;

            float opacity = settings != null ? settings.DeckOpacity.Value : 0.95f;
            float mapTrayOpacity = settings != null ? settings.MapTrayOpacity.Value : 0.15f;

            if (backdropBaseImage != null)
            {
                Color tint = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(opacity);
                if (backdropFrost != null)
                {
                    backdropFrost.SetBackdrop(backdropBaseImage, tint);
                    backdropFrost.Bleed = 1f - opacity;
                }
                else backdropBaseImage.color = tint;
            }

            if (trayBaseImage != null)
            {
                trayBaseImage.color = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(mapTrayOpacity);
            }

            var dynamicMap = SceneSingleton<DynamicMap>.i;
            if (dynamicMap != null)
            {
                if (dynamicMap.mapImage != null)
                {
                    Image terrainImg = MfdTerrainRelief.MapImageComponent(dynamicMap.mapImage);
                    if (terrainImg != null)
                    {
                        if (terrainImage != terrainImg)
                        {
                            terrainImage = terrainImg;
                            terrainWasEnabled = terrainImg.enabled;
                            terrainColor = terrainImg.color;
                        }
                        bool showTerrain = settings == null || settings.MapTerrainImage.Value;
                        float terrainAlpha = settings != null ? settings.MapTerrainOpacity.Value : 1f;
                        terrainImg.enabled = showTerrain;
                        Color tc = terrainImg.color;
                        tc.a = showTerrain ? terrainAlpha : 0f;
                        terrainImg.color = tc;
                    }
                }
                if (dynamicMap.mapBackground != null)
                {
                    if (nativeBackground != dynamicMap.mapBackground)
                    {
                        if (nativeBackground != null) nativeBackground.color = nativeBackgroundColor;
                        nativeBackground = dynamicMap.mapBackground;
                        nativeBackgroundColor = nativeBackground.color;
                    }
                    dynamicMap.mapBackground.color = Color.white.WithAlpha(0.68f);
                }
            }
        }

        public static void Ensure(Canvas canvas, MfdLayout.Columns columns)
        {
            if (canvas == null) return;

            Vector2 canvasSize = MfdLayout.CanvasSize(canvas);
            if (canvasSize.x <= 1f || canvasSize.y <= 1f) return;

            RectTransform backdropRect = EnsureBackdrop(canvas);
            RectTransform trayRect = EnsureCanvasRoot(ref tray, TrayName, canvas);
            if (backdropRect == null || trayRect == null) return;

            ConfigureBackdrop(backdropRect);
            ConfigureTray(trayRect, columns);
            ApplyAppearance();

            trayRect.SetAsFirstSibling();
        }

        public static void Restore()
        {
            MfdTerrainRelief.Restore();
            DestroyOwned(ref backdrop);
            DestroyOwned(ref tray);
            backdropBaseImage = null;
            backdropFrost = null;
            trayBaseImage = null;

            if (terrainImage != null)
            {
                terrainImage.enabled = terrainWasEnabled;
                terrainImage.color = terrainColor;
            }
            terrainImage = null;
            if (nativeBackground != null) nativeBackground.color = nativeBackgroundColor;
            nativeBackground = null;
        }

        public static void Reset()
        {
            Restore();
        }

        private static RectTransform EnsureBackdrop(Canvas source)
        {
            Transform desiredParent = source.transform.parent;
            if (backdrop != null && backdrop.transform.parent != desiredParent)
            {
                Object.Destroy(backdrop);
                backdrop = null;
            }

            if (backdrop == null)
            {
                Transform legacy = source.transform.Find(BackdropName);
                if (legacy != null) Object.Destroy(legacy.gameObject);

                backdrop = new GameObject(
                    BackdropName,
                    typeof(RectTransform),
                    typeof(Canvas),
                    typeof(CanvasScaler),
                    typeof(Image),
                    typeof(CanvasGroup));
                backdrop.transform.SetParent(desiredParent, worldPositionStays: false);
                backdrop.layer = source.gameObject.layer;
            }

            Canvas deckCanvas = backdrop.GetComponent<Canvas>();
            deckCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            deckCanvas.overrideSorting = true;
            deckCanvas.sortingLayerID = source.sortingLayerID;

            deckCanvas.sortingOrder = Mathf.Max(0, source.sortingOrder - 2);
            deckCanvas.overrideSorting = true;
            deckCanvas.targetDisplay = source.targetDisplay;

            MfdScreenFinish.CopyScaler(source.GetComponent<CanvasScaler>(), backdrop.GetComponent<CanvasScaler>());

            CanvasGroup group = backdrop.GetComponent<CanvasGroup>();
            group.alpha = 1f;
            group.interactable = false;
            group.blocksRaycasts = false;

            return backdrop.GetComponent<RectTransform>();
        }

        private static RectTransform EnsureCanvasRoot(ref GameObject root, string name, Canvas canvas)
        {
            if (root != null && root.transform.parent != canvas.transform)
            {
                Object.Destroy(root);
                root = null;
            }

            if (root == null)
            {
                Transform existing = canvas.transform.Find(name);
                root = existing != null ? existing.gameObject : null;
            }

            if (root == null)
            {
                root = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
                root.GetComponent<RectTransform>().SetParent(canvas.transform, worldPositionStays: false);
            }

            CanvasGroup group = root.GetComponent<CanvasGroup>();
            if (group == null) group = root.AddComponent<CanvasGroup>();
            group.alpha = 1f;
            group.interactable = false;
            group.blocksRaycasts = false;

            return root.GetComponent<RectTransform>();
        }

        private static void ConfigureBackdrop(RectTransform root)
        {
            AvLay.Fill(root);

            backdropBaseImage = root.GetComponent<Image>();
            if (backdropBaseImage == null) backdropBaseImage = root.gameObject.AddComponent<Image>();

            backdropBaseImage.sprite = null;
            backdropBaseImage.type = Image.Type.Simple;
            backdropBaseImage.raycastTarget = false;
            backdropBaseImage.enabled = true;

            AvSurfaceGradient.Apply(backdropBaseImage, Color.white, new Color(.78f, .83f, .88f, 1f));
            if (backdropFrost == null || backdropFrost.Rect.parent != root)
                backdropFrost = AvFrost.Add(root, "Frost", 0f);
        }

        private static void ConfigureTray(RectTransform root, MfdLayout.Columns columns)
        {
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0f, 1f);
            root.sizeDelta = new Vector2(
                columns.Map.width + TrayBleed * 2f,
                columns.Map.height + TrayBleed * 2f);
            root.anchoredPosition = MfdLayout.TopLeftOf(columns.Map) + new Vector2(-TrayBleed, TrayBleed);
            root.localScale = Vector3.one;

            trayBaseImage = root.GetComponent<Image>();
            if (trayBaseImage == null) trayBaseImage = root.gameObject.AddComponent<Image>();

            trayBaseImage.sprite = null;
            trayBaseImage.type = Image.Type.Simple;
            trayBaseImage.raycastTarget = false;
            trayBaseImage.enabled = true;
        }

        private static void DestroyOwned(ref GameObject root)
        {
            if (root != null)
            {
                root.SetActive(false);
                root.name += ".Retired";
                Object.Destroy(root);
            }
            root = null;
        }
    }
}
