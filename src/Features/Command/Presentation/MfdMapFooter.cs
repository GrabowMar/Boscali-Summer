using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The bar below the big map: moves the game's flight instruments, airbase prompt, spectator panel and unit readout into
/// it, restyles them, and puts them back when the map closes.
/// </summary>
internal static class MfdMapFooter
{
    private const string FooterName = "NOAvionics.MapFooter";
    private const string ChromeName = "Chrome";
    private const string InstrumentsSlotName = "InstrumentsSlot";
    private const string ContextSlotName = "ContextSlot";
    private const float FooterInset = 8f;
    private const float RowGap = 4f;

    private sealed class RectSnapshot
    {
        public RectTransform Target;
        public Transform Parent;
        public int SiblingIndex;
        public Vector2 AnchorMin;
        public Vector2 AnchorMax;
        public Vector2 Pivot;
        public Vector2 SizeDelta;
        public Vector2 AnchoredPosition;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;
        public Vector3 LocalScale;

        private readonly List<ImageState> suppressedImages = new List<ImageState>();
        private CanvasGroup addedCanvasGroup;
        private CanvasGroup originalCanvasGroup;
        private float originalAlpha;
        private bool originalBlocksRaycasts;
        private bool imagesSuppressed;
        private List<TextState> texts;
        private float fittedWidth = -1f;

        private sealed class TextState
        {
            public TMP_Text Text;
            public TMP_FontAsset Font;
            public Material Material;
            public float Size, MaxSize, AnchoredX;
            public bool FitHorizontally;
            public Color NativeColor, AppliedColor;
        }

        public void StyleText(bool instrument = false)
        {
            if (Target == null) return;
            if (texts == null)
            {
                texts = new List<TextState>();
                TMP_FontAsset face = AvType.Face(instrument ? AvFace.Mono : AvFace.CondStrong);
                foreach (TMP_Text label in Target.GetComponentsInChildren<TMP_Text>(true))
                {
                    texts.Add(new TextState { Text = label, Font = label.font, Material = label.fontSharedMaterial,
                        Size = label.fontSize, MaxSize = label.fontSizeMax, NativeColor = label.color, AppliedColor = label.color,
                        FitHorizontally = instrument && label.rectTransform.parent == Target,
                        AnchoredX = label.rectTransform.anchoredPosition.x });
                    if (face != null) { label.font = face; label.fontSharedMaterial = face.material; }
                }
            }
            // The vanilla readouts ship at 22-26 px, twice the size of every other line on the console; cap them so the bar reads as a status strip.
            float cap = instrument ? 19f : 16f;
            bool fitReadouts = instrument && !Mathf.Approximately(fittedWidth, Target.rect.width);
            if (fitReadouts) fittedWidth = Target.rect.width;
            foreach (TextState entry in texts)
            {
                if (entry.Text == null) continue;
                if (fitReadouts && entry.FitHorizontally)
                {
                    // The native gauges sit at fixed horizontal offsets from the attitude indicator.
                    // Keep the text and its frame at native size when the status column takes half the footer.
                    RectTransform readout = entry.Text.rectTransform;
                    Vector2 offset = readout.anchoredPosition;
                    float anchor = readout.localPosition.x - offset.x;
                    Rect bounds = readout.rect;
                    float margin = Target.rect.width * .06f;
                    float x = Mathf.Clamp(anchor + entry.AnchoredX,
                        Target.rect.xMin + margin - bounds.xMin, Target.rect.xMax - margin - bounds.xMax);
                    if (Mathf.Abs(anchor + offset.x - x) > .01f)
                        readout.anchoredPosition = new Vector2(x - anchor, offset.y);
                }
                if (entry.Text.enableAutoSizing) { if (entry.Text.fontSizeMax > cap) entry.Text.fontSizeMax = cap; }
                else if (entry.Text.fontSize > cap) AvText.Size(entry.Text, cap);
                if (entry.Text.color != entry.AppliedColor) entry.NativeColor = entry.Text.color;
                Color native = entry.NativeColor;

                bool neutral = Mathf.Abs(native.r - native.g) < .04f && Mathf.Abs(native.g - native.b) < .04f;
                bool phosphor = native.g > .5f && native.g > native.r * 1.35f && native.g > native.b * 1.35f;
                entry.AppliedColor = neutral || phosphor ? (instrument ? AvInk.Select : AvInk.Ink).WithAlpha(native.a) : native;
                if (entry.Text.color != entry.AppliedColor) entry.Text.color = entry.AppliedColor;
            }
        }

        private struct ImageState
        {
            public Image Image;
            public bool WasEnabled;
        }

        public static RectSnapshot Capture(RectTransform target)
        {
            if (target == null) return null;
            return new RectSnapshot
            {
                Target = target,
                Parent = target.parent,
                SiblingIndex = target.GetSiblingIndex(),
                AnchorMin = target.anchorMin,
                AnchorMax = target.anchorMax,
                Pivot = target.pivot,
                SizeDelta = target.sizeDelta,
                AnchoredPosition = target.anchoredPosition,
                LocalPosition = target.localPosition,
                LocalRotation = target.localRotation,
                LocalScale = target.localScale,
            };
        }

        public CanvasGroup EnsureCanvasGroup()
        {
            if (Target == null) return null;
            if (addedCanvasGroup != null) return addedCanvasGroup;
            if (originalCanvasGroup != null) return originalCanvasGroup;
            if (!Target.TryGetComponent<CanvasGroup>(out var cg))
            {
                cg = Target.gameObject.AddComponent<CanvasGroup>();
                addedCanvasGroup = cg;
            }
            else
            {
                originalCanvasGroup = cg;
                originalAlpha = cg.alpha;
                originalBlocksRaycasts = cg.blocksRaycasts;
            }
            return cg;
        }

        public void SuppressBackgroundImages()
        {
            if (Target == null || imagesSuppressed) return;
            imagesSuppressed = true;
            Image[] images = Target.GetComponentsInChildren<Image>(includeInactive: true);
            for (int i = 0; i < images.Length; i++)
            {
                Image img = images[i];
                if (img == null || !img.enabled) continue;

                if (img.GetComponent<Button>() != null || img.GetComponentInParent<Button>() != null)
                    continue;

                bool alreadyTracked = false;
                for (int j = 0; j < suppressedImages.Count; j++)
                {
                    if (suppressedImages[j].Image == img)
                    {
                        alreadyTracked = true;
                        break;
                    }
                }

                if (!alreadyTracked)
                {
                    suppressedImages.Add(new ImageState { Image = img, WasEnabled = img.enabled });
                }
                img.enabled = false;
            }
        }

        public void Restore()
        {
            if (texts != null)
            {
                foreach (TextState entry in texts)
                {
                    if (entry.Text == null) continue;
                    if (entry.FitHorizontally)
                    {
                        RectTransform readout = entry.Text.rectTransform;
                        readout.anchoredPosition = new Vector2(entry.AnchoredX, readout.anchoredPosition.y);
                    }
                    Color native = entry.Text.color != entry.AppliedColor ? entry.Text.color : entry.NativeColor;
                    entry.Text.font = entry.Font;
                    entry.Text.fontSharedMaterial = entry.Material;
                    AvText.RestoreNativeSize(entry.Text, entry.Size, entry.MaxSize);
                    entry.Text.color = native;
                }
                texts = null;
            }
            if (originalCanvasGroup != null)
            {
                originalCanvasGroup.alpha = originalAlpha;
                originalCanvasGroup.blocksRaycasts = originalBlocksRaycasts;
                originalCanvasGroup = null;
            }
            if (addedCanvasGroup != null)
            {
                addedCanvasGroup.alpha = 1f;
                addedCanvasGroup.blocksRaycasts = true;
                Object.Destroy(addedCanvasGroup);
                addedCanvasGroup = null;
            }

            for (int i = 0; i < suppressedImages.Count; i++)
            {
                if (suppressedImages[i].Image != null)
                    suppressedImages[i].Image.enabled = suppressedImages[i].WasEnabled;
            }
            suppressedImages.Clear();

            if (Target == null || Parent == null) return;

            Target.SetParent(Parent, worldPositionStays: false);
            Target.SetSiblingIndex(Mathf.Clamp(SiblingIndex, 0, Parent.childCount - 1));
            Target.anchorMin = AnchorMin;
            Target.anchorMax = AnchorMax;
            Target.pivot = Pivot;
            Target.sizeDelta = SizeDelta;
            Target.anchoredPosition = AnchoredPosition;
            Target.localPosition = LocalPosition;
            Target.localRotation = LocalRotation;
            Target.localScale = LocalScale;
        }
    }

    private static RectTransform footer;
    private static RectTransform chrome;
    private static RectTransform instrumentsSlot;
    private static RectTransform contextSlot;
    private static AvFrame background;
    private static Image divider;
    private static Vector2 chromeSize;

    private static RectSnapshot instruments;
    private static RectSnapshot airbase;
    private static RectSnapshot spectator;
    private static RectSnapshot unitDebug;
    private static float nextUnitProbe;
    private static float nextSync = -1f;
    private static int lastStyleGen = -1;
    private static int lastFxGen = -1;

    private const float UnitProbeInitialSeconds = 1f;
    private const float UnitProbeMaxSeconds = 30f;
    private static float unitProbeInterval = UnitProbeInitialSeconds;

    public static void Ensure(Canvas canvas, MfdLayout.Columns columns, VirtualMFD mfd)
    {
        if (canvas == null || mfd == null) return;

        EnsureRoot(canvas);
        if (footer == null) return;

        Rect footerArea = ResolveArea(columns);
        if (footerArea.width <= 1f || footerArea.height <= 1f) return;

        PlaceFooter(footerArea);
        BuildChrome(footerArea.size);
        PlaceSlots(footerArea.size);
        AdoptNativeSurfaces(mfd);

        AvBind.SiblingLast(footer);
    }

    // The game shows its spawn prompt on every map open, even in flight, still saying "Select Home Airbase...".
    // Hidden whenever there is no spawn field to pick; picking one brings the panel back.
    private static void HidePromptInFlight()
    {
        GameObject prompt = MapUiAccess.GetSelectAirbasePanel(gameplayUi);
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (prompt != null && prompt.activeSelf && map != null && !AirfieldState.Picking(map)) prompt.SetActive(false);
    }

    public static void Tick()
    {
        if (footer == null) return;
        HidePromptInFlight();
        int gen = AvStyleHost.FuiGeneration;
        int fxGen = AvMotion.Revision;
        bool restyle = gen != lastStyleGen;
        bool fxRestyle = fxGen != lastFxGen;
        if (restyle || fxRestyle)
        {
            lastStyleGen = gen;
            lastFxGen = fxGen;
            if (background != null)
            {
                MfdChromeLay.PaintSurface(background);
                background.SetBracket(6f, AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.42f));
                background.SetTopSpecular(AvStyleHost.FuiColor("ink", AvTheme.TextPrimary).WithAlpha(0.07f));
            }
            if (restyle && chrome != null && chromeSize.x > 0f && chromeSize.y > 0f)
            {
                Vector2 size = chromeSize;
                chromeSize = Vector2.zero;
                BuildChrome(size);
            }
        }

        if (restyle || Time.unscaledTime >= nextSync)
        {
            nextSync = Time.unscaledTime + 0.1f;
            if (instruments != null) instruments.StyleText(true);
            if (airbase != null) airbase.StyleText();
            if (spectator != null) spectator.StyleText();
            if (unitDebug != null) unitDebug.StyleText();
        }

        if ((unitDebug == null || unitDebug.Target == null) && Time.unscaledTime >= nextUnitProbe)
        {
            nextUnitProbe = Time.unscaledTime + unitProbeInterval;
            unitProbeInterval = Mathf.Min(unitProbeInterval * 2f, UnitProbeMaxSeconds);
            UnitDebug ud = FindUnitDebug(MfdPanelInstaller.ResolveMfd(), gameplayUi != null ? gameplayUi : SceneSingleton<GameplayUI>.i);
            if (ud != null && ud.transform is RectTransform rt && contextSlot != null)
            {
                unitDebugUi = ud;
                Adopt(ref unitDebug, rt, contextSlot,
                    new Vector2(contextSlot.rect.width, Mathf.Min(48f, contextSlot.rect.height)));
                if (unitDebug != null) unitDebug.SuppressBackgroundImages();
            }
        }

        bool airbaseActive = airbase != null && airbase.Target != null && airbase.Target.gameObject.activeInHierarchy;
        bool spectatorActive = spectator != null && spectator.Target != null && spectator.Target.gameObject.activeInHierarchy;

        if (unitDebug != null && unitDebug.Target != null)
        {
            CanvasGroup cg = unitDebug.EnsureCanvasGroup();
            if (cg != null)
            {
                bool shouldShow = !airbaseActive && !spectatorActive;
                float targetAlpha = shouldShow ? 1f : 0f;
                if (!Mathf.Approximately(cg.alpha, targetAlpha))
                {
                    cg.alpha = targetAlpha;
                    cg.blocksRaycasts = shouldShow;
                }
            }

            unitDebug.SuppressBackgroundImages();
        }

        if (airbaseActive)
        {
            airbase.SuppressBackgroundImages();
        }

        if (spectatorActive)
        {
            spectator.SuppressBackgroundImages();
        }
    }

    public static void Restore(bool park = false)
    {
        if (unitDebug != null) unitDebug.Restore();
        if (spectator != null) spectator.Restore();
        if (airbase != null) airbase.Restore();
        if (instruments != null) instruments.Restore();

        unitDebug = null;
        spectator = null;
        airbase = null;
        instruments = null;

        if (park)
        {
            AvBind.Active(footer, false);
        }
        else
        {
            if (footer != null)
            {
                MapUiPointer.Unregister(footer);
                footer.gameObject.SetActive(false);
                footer.name = FooterName + ".Retired";
                Object.Destroy(footer.gameObject);
            }
            footer = null;
            chrome = null;
            divider = null;
            instrumentsSlot = null;
            contextSlot = null;
            chromeSize = Vector2.zero;
        }
        nextUnitProbe = 0f;
        unitProbeInterval = UnitProbeInitialSeconds;
        nextSync = -1f;
        lastStyleGen = -1;
        lastFxGen = -1;
        background = null;
    }

    public static void Reset()
    {
        Restore(park: false);
        gameplayUi = null;
        unitDebugUi = null;
    }

    private static UnitDebug FindUnitDebug(VirtualMFD mfd, GameplayUI gameplay)
    {
        if (unitDebugUi != null) return unitDebugUi;
        UnitDebug found = gameplay != null && gameplay.gameplayCanvas != null
            ? gameplay.gameplayCanvas.GetComponentInChildren<UnitDebug>(true) : null;
        if (found == null && gameplay != null && gameplay.menuCanvas != null)
            found = gameplay.menuCanvas.GetComponentInChildren<UnitDebug>(true);
        if (found == null && mfd != null)
            found = mfd.transform.root.GetComponentInChildren<UnitDebug>(true);
        if (found == null)
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map != null) found = map.transform.root.GetComponentInChildren<UnitDebug>(true);
        }
        return found;
    }

    private static void EnsureRoot(Canvas canvas)
    {
        if (footer != null && footer.parent != canvas.transform)
        {
            Restore();
        }

        if (footer == null)
        {
            Transform existing = canvas.transform.Find(FooterName);
            footer = existing as RectTransform;
        }

        if (footer == null)
        {
            var go = new GameObject(FooterName, typeof(RectTransform));
            footer = go.GetComponent<RectTransform>();
            footer.SetParent(canvas.transform, worldPositionStays: false);
            AvLay.Nest(footer, true);
        }
        AvBind.Active(footer, true);

        if (footer.TryGetComponent<Image>(out var legacy)) Object.DestroyImmediate(legacy);
        if (!footer.TryGetComponent<AvFrame>(out background))
        {
            if (footer.GetComponent<CanvasRenderer>() == null) footer.gameObject.AddComponent<CanvasRenderer>();
            background = footer.gameObject.AddComponent<AvFrame>();
        }
        background.Fill = true;
        background.Radius = MfdLayout.CardRadius;
        background.Stroke = 1f;
        background.Shade = 0.04f;
        background.Shadow = 0f;
        background.raycastTarget = false;
        MfdChromeLay.PaintSurface(background);
        background.SetBracket(6f, AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.42f));
        background.SetTopSpecular(AvStyleHost.FuiColor("ink", AvTheme.TextPrimary).WithAlpha(0.07f));
        MapUiPointer.Register(footer);

        chrome = FindOrCreateLayer(footer, ChromeName);
        instrumentsSlot = FindOrCreateLayer(footer, InstrumentsSlotName);
        contextSlot = FindOrCreateLayer(footer, ContextSlotName);
    }

    private static Rect ResolveArea(MfdLayout.Columns columns)
    {
        return columns.Footer;
    }

    private static void PlaceFooter(Rect area)
    {
        footer.anchorMin = footer.anchorMax = new Vector2(0.5f, 0.5f);
        footer.pivot = new Vector2(0f, 1f);
        footer.sizeDelta = area.size;
        footer.anchoredPosition = area.position;
        footer.localScale = Vector3.one;
    }

    private static void BuildChrome(Vector2 size)
    {
        if (divider != null && MfdLayout.Same(chromeSize, size)) return;
        chromeSize = size;
        if (divider == null)
        {
            divider = AvLay.Solid(chrome, "Divider", Color.clear);
            divider.raycastTarget = false;
        }
        AvBind.Color(divider, AvStyleHost.FuiColor("hairline", AvTheme.Hairline));
        Rect line;
        if (size.y < 90f)
        {
            float x = 36f + Mathf.Max(1f, size.x - 72f) * .48f;
            line = new Rect(x, -FooterInset, 1f, Mathf.Max(0f, size.y - FooterInset * 2f));
        }
        else
        {
            float innerHeight = Mathf.Max(0f, size.y - FooterInset * 2f);
            float contextHeight = Mathf.Min(48f, innerHeight * .52f);
            float y = FooterInset + innerHeight - contextHeight - RowGap * .5f;
            line = new Rect(FooterInset, -y, Mathf.Max(0f, size.x - FooterInset * 2f), 1f);
        }
        MfdChromeLay.Place(divider.rectTransform, line);
    }

    private static void PlaceSlots(Vector2 size)
    {
        float innerWidth = Mathf.Max(0f, size.x - FooterInset * 2f);
        float innerHeight = Mathf.Max(0f, size.y - FooterInset * 2f);
        if (size.y < 90f)
        {
            float instX = 20f;
            float remaining = Mathf.Max(1f, size.x - instX - 20f - 32f);
            float instrumentsWidth = remaining * 0.48f;
            float contextX = instX + instrumentsWidth + 32f;
            float contextWidth = Mathf.Max(1f, size.x - 20f - contextX);
            MfdChromeLay.Place(instrumentsSlot,
                new Rect(instX, -FooterInset, instrumentsWidth, innerHeight));
            MfdChromeLay.Place(contextSlot,
                new Rect(contextX, -FooterInset, contextWidth, innerHeight));
        }
        else
        {
            float contextHeight = Mathf.Min(48f, innerHeight * 0.52f);
            float instrumentsHeight = Mathf.Max(0f, innerHeight - contextHeight - RowGap);
            MfdChromeLay.Place(instrumentsSlot,
                new Rect(FooterInset, -FooterInset, innerWidth, instrumentsHeight));
            MfdChromeLay.Place(contextSlot,
                new Rect(FooterInset, -(FooterInset + instrumentsHeight + RowGap), innerWidth, contextHeight));
        }

        EnsureMask(instrumentsSlot);
        EnsureMask(contextSlot);
    }

    private static void EnsureMask(RectTransform slot)
    {
        if (slot == null) return;
        if (slot.GetComponent<RectMask2D>() == null)
            slot.gameObject.AddComponent<RectMask2D>();
    }

    private static GameplayUI gameplayUi;
    private static UnitDebug unitDebugUi;

    private static void AdoptNativeSurfaces(VirtualMFD mfd)
    {
        RectTransform top = MapUiAccess.GetMfdTopInstruments(mfd);

        if (gameplayUi == null) gameplayUi = SceneSingleton<GameplayUI>.i;
        GameplayUI gameplay = gameplayUi;
        if (unitDebugUi == null) unitDebugUi = FindUnitDebug(mfd, gameplay);
        GameObject airbaseObject = MapUiAccess.GetSelectAirbasePanel(gameplay);
        GameObject spectatorObject = MapUiAccess.GetSpectatorPanel(gameplay);
        RectTransform airbasePanel = airbaseObject != null ? airbaseObject.transform as RectTransform : null;
        RectTransform spectatorPanel = spectatorObject != null ? spectatorObject.transform as RectTransform : null;
        UnitDebug unitDebugComponent = unitDebugUi;
        RectTransform unitDebugPanel = unitDebugComponent != null ? unitDebugComponent.transform as RectTransform : null;

        Adopt(ref instruments, top, instrumentsSlot,
            new Vector2(1000f, Mathf.Min(60f, instrumentsSlot.rect.height)));
        Adopt(ref airbase, airbasePanel, contextSlot, null);
        Adopt(ref spectator, spectatorPanel, contextSlot, null);
        Adopt(ref unitDebug, unitDebugPanel, contextSlot, new Vector2(contextSlot != null ? contextSlot.rect.width : 900f,
            contextSlot != null ? Mathf.Min(48f, contextSlot.rect.height) : 48f));

        if (airbase != null) airbase.SuppressBackgroundImages();
        if (spectator != null) spectator.SuppressBackgroundImages();
        if (unitDebug != null) unitDebug.SuppressBackgroundImages();
    }

    private static void Adopt(
        ref RectSnapshot snapshot,
        RectTransform target,
        RectTransform slot,
        Vector2? hostedSize)
    {
        if (target == null || slot == null) return;

        if (snapshot == null || snapshot.Target != target)
            snapshot = RectSnapshot.Capture(target);

        if (target.parent != slot) target.SetParent(slot, worldPositionStays: false);
        target.anchorMin = target.anchorMax = target.pivot = new Vector2(0.5f, 0.5f);
        target.anchoredPosition = Vector2.zero;
        target.localRotation = Quaternion.identity;
        target.localScale = Vector3.one;

        float maxWidth = Mathf.Max(0f, slot.rect.width);
        if (hostedSize.HasValue)
        {
            Vector2 requested = hostedSize.Value;
            target.sizeDelta = new Vector2(
                Mathf.Min(requested.x, maxWidth),
                requested.y);
        }
        else
        {
            target.sizeDelta = new Vector2(
                Mathf.Min(target.sizeDelta.x, maxWidth),
                target.sizeDelta.y);
        }
        snapshot.StyleText(slot == instrumentsSlot);
    }

    private static RectTransform FindOrCreateLayer(RectTransform parent, string name)
    {
        RectTransform layer = parent.Find(name) as RectTransform;
        if (layer == null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            layer = go.GetComponent<RectTransform>();
            layer.SetParent(parent, worldPositionStays: false);
        }

        AvLay.Fill(layer);
        return layer;
    }
}
