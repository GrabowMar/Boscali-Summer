using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MfdScreenFinish
{
    private const string RootName = "NOAvionics.ScreenFinish";
    private const string BackdropName = "NOAvionics.CanvasBackdrop";

    private const int DisplayOrder = 30002;
    private static RectTransform root;
    private static RectTransform backdrop;
    private static Image backdropImage;
    private static int lastBackdropGen = -1;

    public static void Ensure(Canvas source)
    {
        if (source == null) return;
        Vector2 size = MfdLayout.CanvasSize(source);
        if (size.x <= 1f || size.y <= 1f) return;

        EnsureBackdrop(source);

        Transform host = source.transform.parent;
        if (root != null && root.parent != host) Restore();
        bool created = false;
        if (root == null)
        {
            var go = new GameObject(RootName, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(CanvasGroup));
            root = (RectTransform)go.transform;
            root.SetParent(host, false);
            go.layer = source.gameObject.layer;
            AvDisplayGlass.AttachFullDisplay(root);
            CanvasGroup group = go.GetComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;
            created = true;
        }

        Canvas canvas = root.GetComponent<Canvas>();
        if (canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        if (!canvas.overrideSorting) canvas.overrideSorting = true;
        if (canvas.sortingLayerID != source.sortingLayerID) canvas.sortingLayerID = source.sortingLayerID;
        int order = Mathf.Max(DisplayOrder, source.sortingOrder + 1);
        if (canvas.sortingOrder != order) canvas.sortingOrder = order;
        if (canvas.targetDisplay != source.targetDisplay) canvas.targetDisplay = source.targetDisplay;
        if (created)
        {
            CopyScaler(source.GetComponent<CanvasScaler>(), root.GetComponent<CanvasScaler>());
            AvLay.Fill(root);
        }
        AvBind.Active(root, true);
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

    public static void EnsureBackdrop(Canvas source)
    {
        if (source == null || !DynamicMap.mapMaximized || !MfdPresentation.Expanded)
        {
            AvBind.Active(backdrop, false);
            return;
        }

        if (backdrop != null && backdrop.parent != source.transform)
        {
            DestroyBackdrop();
        }

        if (backdrop == null)
        {
            Transform existing = source.transform.Find(BackdropName);
            if (existing != null)
            {
                backdrop = existing as RectTransform;
                backdropImage = existing.GetComponent<Image>();
            }
        }

        if (backdrop == null)
        {
            var go = new GameObject(BackdropName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            backdrop = (RectTransform)go.transform;
            backdrop.SetParent(source.transform, worldPositionStays: false);
            go.layer = source.gameObject.layer;
            backdropImage = go.GetComponent<Image>();
            lastBackdropGen = -1;
        }
        else if (backdropImage == null)
        {
            backdropImage = backdrop.gameObject.GetComponent<Image>();
            if (backdropImage == null) backdropImage = backdrop.gameObject.AddComponent<Image>();
            lastBackdropGen = -1;
        }

        AvLay.Fill(backdrop);
        backdropImage.sprite = null;
        backdropImage.type = Image.Type.Simple;
        backdropImage.raycastTarget = false;
        backdropImage.enabled = true;
        AvBind.Active(backdrop, true);
        RefreshBackdrop();
        AvBind.SiblingFirst(backdrop);
    }

    public static void RefreshBackdrop()
    {
        if (backdropImage == null || backdrop == null || !backdrop.gameObject.activeSelf) return;
        int gen = AvStyleHost.FuiGeneration;
        if (lastBackdropGen == gen) return;
        lastBackdropGen = gen;
        AvBind.Color(backdropImage, AvStyleHost.FuiColor("bg", AvTheme.Bg).WithAlpha(1f));
    }

    public static void Park()
    {
        AvBind.Active(root, false);
        AvBind.Active(backdrop, false);
    }

    public static void Restore()
    {
        DestroyBackdrop();
        if (root != null)
        {
            root.gameObject.SetActive(false);
            Object.Destroy(root.gameObject);
        }
        root = null;
    }

    private static void DestroyBackdrop()
    {
        if (backdrop != null)
        {
            backdrop.gameObject.SetActive(false);
            Object.Destroy(backdrop.gameObject);
        }
        backdrop = null;
        backdropImage = null;
        lastBackdropGen = -1;
    }
}
