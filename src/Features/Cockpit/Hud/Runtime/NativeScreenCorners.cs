using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Util;

namespace BoscaliSummer.Features.Hud.Runtime
{
    internal sealed class NativeScreenCorners
    {
        private static readonly AccessTools.FieldRef<MessageUI, GameObject> BackgroundRef = FieldRefs.OrNull<MessageUI, GameObject>("messageBackground");
        private static readonly AccessTools.FieldRef<MessageUI, TextMeshProUGUI> MessageTextRef = FieldRefs.OrNull<MessageUI, TextMeshProUGUI>("messageText"), KillTextRef = FieldRefs.OrNull<MessageUI, TextMeshProUGUI>("killFeedText");
        private static readonly AccessTools.FieldRef<MessageUI, ChatBox> ChatRef = FieldRefs.OrNull<MessageUI, ChatBox>("chat");

        private Image darkener, boxPlate;
        private RectTransform feedBox, mapPlate;
        private Transform mapImage;
        private CanvasGroup plate;
        private GameObject chat;
        private TMP_Text[] texts = new TMP_Text[0];
        private CanvasGroup[] textGroups = new CanvasGroup[0];
        private bool[] groupOwned = new bool[0];
        private float[] groupAlpha = new float[0];

        public bool Complete => feedBox != null && mapPlate != null;

        public bool HasFeed => feedBox != null && (plate != null || boxPlate != null);

        public bool FeedUp => HasFeed && darkener.gameObject.activeInHierarchy;

        public bool Typing => chat != null && chat.activeSelf;

        public bool FeedHasText
        {
            get
            {
                for (int i = 0; i < texts.Length; i++)
                    if (texts[i] != null && texts[i].textInfo != null && texts[i].textInfo.characterCount > 0) return true;
                return false;
            }
        }

        public bool MapUp => mapPlate != null && mapPlate.gameObject.activeInHierarchy;

        public RectTransform FeedBox => feedBox;

        public float FeedBottomPx()
        {
            if (!FeedUp) return 0f;
            Canvas canvas = feedBox.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
            feedBox.GetWorldCorners(worldCorners);
            float low = float.PositiveInfinity;
            for (int i = 0; i < 4; i++) low = Mathf.Min(low, RectTransformUtility.WorldToScreenPoint(cam, worldCorners[i]).y);
            return Mathf.Max(0f, Screen.height - low);
        }

        private readonly Vector3[] worldCorners = new Vector3[4];
        public RectTransform MapPlate => mapPlate;

        public float MapTurnDeg => mapImage != null ? mapImage.eulerAngles.z : float.NaN;

        public void Find()
        {
            MessageUI ui = SceneSingleton<MessageUI>.i;
            GameObject background = NativeRefs.Get(BackgroundRef, ui);
            Image dark = null;
            if (background != null)
                foreach (Image image in background.GetComponentsInChildren<Image>(true))
                    if (image.name == "Darkener") { dark = image; break; }
            if (dark == null && background != null) dark = background.GetComponent<Image>();
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            ChatBox input = NativeRefs.Get(ChatRef, ui);
            Adopt(dark, map != null && map.mapBackground != null ? map.mapBackground.rectTransform : null, map != null && map.mapImage != null ? map.mapImage.transform : null,
                new TMP_Text[] { NativeRefs.Get(MessageTextRef, ui), NativeRefs.Get(KillTextRef, ui) }, input != null ? input.gameObject : null);
        }

        public void Adopt(Image darkener, RectTransform mapPlate, Transform mapImage = null, TMP_Text[] feedTexts = null, GameObject chat = null)
        {
            if (!(darkener != null && darkener == this.darkener && (plate != null || boxPlate == darkener)))
            {
                Dispose();
                this.darkener = darkener;
                if (darkener != null && darkener.name != "Darkener")
                {
                    feedBox = darkener.rectTransform;
                    boxPlate = darkener;
                }
                else
                    feedBox = darkener != null ? darkener.rectTransform.parent as RectTransform : null;
                if (feedBox != null && boxPlate == null)
                {
                    plate = darkener.gameObject.AddComponent<CanvasGroup>();
                    if (plate == null) feedBox = null;
                    else
                    {
                        plate.alpha = 1f;
                        boxPlate = feedBox.GetComponent<Image>();
                    }
                }
            }
            this.mapPlate = mapPlate;
            this.mapImage = mapImage;
            this.chat = chat;
            if (feedBox != null && !SameTexts(feedTexts)) HoldTexts(feedTexts);
        }

        private bool SameTexts(TMP_Text[] list)
        {
            int n = 0;
            if (list != null) foreach (TMP_Text t in list) if (t != null) n++;
            if (n != texts.Length) return false;
            int at = 0;
            if (list != null)
                foreach (TMP_Text t in list)
                    if (t != null && texts[at++] != t) return false;
            return true;
        }

        private void HoldTexts(TMP_Text[] list)
        {
            ReleaseTexts();
            if (list == null) return;
            int n = 0;
            foreach (TMP_Text t in list) if (t != null) n++;
            texts = new TMP_Text[n];
            textGroups = new CanvasGroup[n];
            groupOwned = new bool[n];
            groupAlpha = new float[n];
            int at = 0;
            foreach (TMP_Text t in list)
            {
                if (t == null) continue;
                CanvasGroup group = t.GetComponent<CanvasGroup>();
                bool owned = group == null;
                if (owned) group = t.gameObject.AddComponent<CanvasGroup>();
                texts[at] = t;
                textGroups[at] = group;
                groupOwned[at] = owned;
                groupAlpha[at] = owned || group == null ? 1f : group.alpha;
                at++;
            }
        }

        private void ReleaseTexts()
        {
            for (int i = 0; i < textGroups.Length; i++)
            {
                if (textGroups[i] == null) continue;
                textGroups[i].alpha = groupAlpha[i];
                if (groupOwned[i]) Object.Destroy(textGroups[i]);
            }
            texts = new TMP_Text[0];
            textGroups = new CanvasGroup[0];
            groupOwned = new bool[0];
            groupAlpha = new float[0];
        }

        public void HidePlate(bool hide)
        {
            if (plate == null && boxPlate == null) return;
            float alpha = hide ? 0f : 1f;
            if (plate != null && plate.alpha != alpha) plate.alpha = alpha;
            if (boxPlate != null && boxPlate.canvasRenderer.GetAlpha() != alpha) boxPlate.canvasRenderer.SetAlpha(alpha);
        }

        public void HideText(bool hide)
        {
            for (int i = 0; i < textGroups.Length; i++)
            {
                CanvasGroup group = textGroups[i];
                if (group == null) continue;
                float alpha = hide ? 0f : groupAlpha[i];
                if (group.alpha != alpha) group.alpha = alpha;
            }
        }

        private Image mapPanel;
        private float mapPanelAlpha = 1f;
        private bool mapHidden;

        public void HideMapPlate(bool hide)
        {
            if (!hide)
            {
                if (!mapHidden || mapPanel == null) return;
                mapHidden = false;
                mapPanel.canvasRenderer.SetAlpha(mapPanelAlpha);
                return;
            }
            if (mapPanel == null)
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                Transform panel = map != null && map.hudMapAnchor != null ? map.hudMapAnchor.parent : null;
                mapPanel = panel != null ? panel.GetComponent<Image>() : null;
                if (mapPanel == null) return;
                float found = mapPanel.canvasRenderer.GetAlpha();
                mapPanelAlpha = found > 0.01f ? found : 1f;
            }
            if (mapPanel.canvasRenderer.GetAlpha() != 0f) mapPanel.canvasRenderer.SetAlpha(0f);
            mapHidden = true;
        }

        public void Dispose()
        {
            ReleaseTexts();
            HideMapPlate(false);
            mapPanel = null;
            if (plate != null) { plate.alpha = 1f; Object.Destroy(plate); }
            if (boxPlate != null) boxPlate.canvasRenderer.SetAlpha(1f);
            plate = null;
            darkener = boxPlate = null;
            feedBox = mapPlate = null;
            mapImage = null;
            chat = null;
        }
    }
}
