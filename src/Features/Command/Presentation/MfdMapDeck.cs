using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Features.Command;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Draws the dark backdrop behind the whole map console and the tray under the map, and sets how opaque they and the stock
/// terrain picture are from the player's settings.
/// </summary>
internal static class MfdMapDeck
{
    private const string BackdropName = "NOAvionics.TacticalBackdrop";
    private const string TrayName = "NOAvionics.MapTray";
    private const float TrayBleed = 2f;

    private static CommandSettings settings;
    private static GameObject backdrop;
    private static GameObject tray;

    private static Image backdropBaseImage;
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

        float opacity = settings != null ? settings.Ui.DeckOpacity.Value : 0.95f;
        float mapTrayOpacity = settings != null ? settings.MapTrayOpacity.Value : 0.15f;

        if (backdropBaseImage != null)
        {
            backdropBaseImage.color = AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(opacity);
        }

        if (trayBaseImage != null)
        {
            float effectiveTrayOpacity = Mathf.Max(mapTrayOpacity, 0.72f);
            trayBaseImage.color = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground).WithAlpha(effectiveTrayOpacity);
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
                dynamicMap.mapBackground.color = Color.white.WithAlpha(0.92f);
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

        AvBind.Active(backdrop, true);
        AvBind.Active(tray, true);
        ConfigureBackdrop(backdropRect);
        ConfigureTray(trayRect, columns);
        ApplyAppearance();

        AvBind.SiblingFirst(trayRect);
    }

    public static void Restore(bool park = false)
    {
        MfdTerrainRelief.Restore(park: park);
        if (park)
        {
            AvBind.Active(backdrop, false);
            AvBind.Active(tray, false);
        }
        else
        {
            DestroyOwned(ref backdrop);
            DestroyOwned(ref tray);
            backdropBaseImage = null;
            trayBaseImage = null;
        }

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
        Restore(park: false);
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

        CopyScaler(source.GetComponent<CanvasScaler>(), backdrop.GetComponent<CanvasScaler>());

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

        if (!root.TryGetComponent<CanvasGroup>(out var group)) group = root.AddComponent<CanvasGroup>();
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
    }

    internal static void CopyScaler(CanvasScaler source, CanvasScaler destination)
    {
        if (destination == null) return;

        if (source == null)
        {
            destination.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            destination.referenceResolution = new Vector2(1920f, 1080f);
            destination.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            destination.matchWidthOrHeight = 0.5f;
            return;
        }

        destination.uiScaleMode = source.uiScaleMode;
        destination.scaleFactor = source.scaleFactor;
        destination.referenceResolution = source.referenceResolution;
        destination.screenMatchMode = source.screenMatchMode;
        destination.matchWidthOrHeight = source.matchWidthOrHeight;
        destination.referencePixelsPerUnit = source.referencePixelsPerUnit;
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
