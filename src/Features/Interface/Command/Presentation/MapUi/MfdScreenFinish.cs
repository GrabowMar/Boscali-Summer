using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class MfdScreenFinish
    {
        private const string RootName = "NOAvionics.ScreenFinish";

        private const int DisplayOrder = 30002;
        private static RectTransform root;

        public static void Ensure(Canvas source)
        {
            if (source == null) return;
            Vector2 size = MfdLayout.CanvasSize(source);
            if (size.x <= 1f || size.y <= 1f) return;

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

        public static void Restore()
        {
            if (root != null)
            {
                root.gameObject.SetActive(false);
                Object.Destroy(root.gameObject);
            }
            root = null;
        }
    }
}
