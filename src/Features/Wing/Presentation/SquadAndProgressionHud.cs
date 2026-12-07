using System;
using System.Collections.Generic;
using System.IO;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Configuration;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

internal static class EmblemRenderer
{
    public const int CardSize = 128, PaintSize = 512;
    private const int MaximumCachedDesigns = 64, MaximumCachedFiles = 16;

    private static readonly Dictionary<EmblemDesign, Sprite> designs = new Dictionary<EmblemDesign, Sprite>();
    private static readonly Queue<EmblemDesign> designOrder = new Queue<EmblemDesign>(MaximumCachedDesigns);
    private static readonly Dictionary<string, Sprite> files = new Dictionary<string, Sprite>(StringComparer.Ordinal);
    private static readonly byte[] cardPixels = new byte[CardSize * CardSize * 4];

    public static string Directory
    {
        get
        {
            try { return Path.Combine(BepInEx.Paths.ConfigPath, "BoscaliSummer", "Emblems"); }
            catch (Exception e) { ModLog.WarnOnce("EmblemRenderer.Directory", e); return string.Empty; }
        }
    }

    public static string[] ScanFiles()
    {
        try
        {
            string dir = Directory;
            if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)) return Array.Empty<string>();
            string[] found = System.IO.Directory.GetFiles(dir, "*.png", SearchOption.TopDirectoryOnly);
            Array.Sort(found, StringComparer.OrdinalIgnoreCase);
            var result = new List<string>(Mathf.Min(found.Length, MaximumCachedFiles));
            for (int i = 0; i < found.Length && result.Count < MaximumCachedFiles; i++)
            {
                try { if (new FileInfo(found[i]).Length <= 1 << 20) result.Add(found[i]); }
                catch (Exception e) { ModLog.WarnOnce("EmblemRenderer.ScanFile", e); }
            }
            return result.ToArray();
        }
        catch (Exception e) { ModLog.WarnOnce("EmblemRenderer.ScanFiles", e); return Array.Empty<string>(); }
    }

    public static Sprite Procedural(EmblemDesign design)
    {
        if (designs.TryGetValue(design, out Sprite cached) && cached != null) return cached;
        if (designs.Count >= MaximumCachedDesigns && designOrder.Count > 0)
        {
            EmblemDesign oldest = designOrder.Dequeue();
            if (designs.TryGetValue(oldest, out Sprite evicted) && evicted != null)
            { UnityEngine.Object.Destroy(evicted.texture); UnityEngine.Object.Destroy(evicted); }
            designs.Remove(oldest);
        }
        Sprite sprite = Wrap(Card(design));
        if (!designs.ContainsKey(design)) designOrder.Enqueue(design);
        designs[design] = sprite;
        return sprite;
    }

    public static byte[] PaintPixels(EmblemDesign design, EmblemFinish finish)
    {
        var pixels = new byte[PaintSize * PaintSize * 4];
        EmblemRaster.Render(design, finish, PaintSize, false, pixels);
        return pixels;
    }

    public static Texture2D PaintTexture(byte[] pixels)
    {
        Texture2D texture = Blank(PaintSize, "BoscaliEmblemPaint");
        texture.SetPixelData(pixels, 0);
        texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return texture;
    }

    internal static Texture2D Card(EmblemDesign design, Texture2D reuse = null)
    {
        EmblemRaster.Render(design, EmblemFinish.Colour, CardSize, true, cardPixels);
        Texture2D texture = reuse != null ? reuse : Blank(CardSize, "BoscaliEmblem");
        texture.SetPixelData(cardPixels, 0);
        texture.Apply(updateMipmaps: true, makeNoLongerReadable: false);
        return texture;
    }

    internal static Sprite Wrap(Texture2D texture)
    {
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static Texture2D Blank(int size, string name) =>
        new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
        { name = name, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };

    public static Sprite File(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (files.TryGetValue(path, out Sprite cached) && cached != null) return cached;
        if (files.Count >= MaximumCachedFiles) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 1 << 20) return null;
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false)
            {
                name = "BoscaliEmblem_" + Path.GetFileNameWithoutExtension(path),
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            if (!ImageConversion.LoadImage(texture, System.IO.File.ReadAllBytes(path), false) ||
                texture.width < 8 || texture.height < 8 || texture.width > 512 || texture.height > 512)
            { UnityEngine.Object.Destroy(texture); return null; }
            return files[path] = Wrap(texture);
        }
        catch (Exception e) { ModLog.WarnOnce("EmblemRenderer.LoadFile", e); return null; }
    }

    internal static void Clear()
    {
        foreach (Sprite s in designs.Values)
            if (s != null) { UnityEngine.Object.Destroy(s.texture); UnityEngine.Object.Destroy(s); }
        designs.Clear();
        designOrder.Clear();
        foreach (Sprite s in files.Values)
            if (s != null) { UnityEngine.Object.Destroy(s.texture); UnityEngine.Object.Destroy(s); }
        files.Clear();
    }
}

internal sealed class EmblemCanvas
{
    private Texture2D texture;
    private Sprite sprite;
    private EmblemDesign drawn;

    public Sprite Draw(EmblemDesign design)
    {
        if (sprite != null && drawn == design) return sprite;
        texture = EmblemRenderer.Card(design, texture);
        if (sprite == null) sprite = EmblemRenderer.Wrap(texture);
        drawn = design;
        return sprite;
    }

    public void Clear()
    {
        if (sprite != null) { UnityEngine.Object.Destroy(sprite); sprite = null; }
        if (texture != null) { UnityEngine.Object.Destroy(texture); texture = null; }
    }
}

internal sealed class SquadronInsignia
{
    public static SquadronInsignia Instance { get; private set; }
    private readonly WingSettings settings;
    private readonly EmblemCanvas canvas = new EmblemCanvas();
    private string file, text;
    private Sprite fileSprite;
    private EmblemDesign design = EmblemDesign.Default;

    public SquadronInsignia(WingSettings settings) { this.settings = settings; Instance = this; }
    internal void Release() { canvas.Clear(); fileSprite = null; if (ReferenceEquals(Instance, this)) Instance = null; }

    public Sprite Current
    {
        get
        {
            if (settings == null) return null;
            string path = settings.EmblemFile.Value;
            if (!string.Equals(path, file)) { file = path; fileSprite = EmblemRenderer.File(path); }
            if (fileSprite != null) return fileSprite;
            string wanted = settings.Emblem.Value;
            if (!string.Equals(wanted, text)) { text = wanted; design = EmblemDesign.Parse(wanted, EmblemDesign.Default); }
            return canvas.Draw(design);
        }
    }
}

internal static class SkillBoardLayout
{
    public const float Gutter = 18f, Gap = 6f, NodeHeight = 52f, NodeGap = 8f, LegendHeight = 22f, LaneHeaderHeight = 44f;

    public static float CellWidth(float width, int lanes) =>
        lanes <= 0 ? 0f : Math.Max(0f, (width - Gutter - Gap * lanes) / lanes);

    public static float CellX(float x, float cellWidth, int lane) => x + Gutter + Gap + lane * (cellWidth + Gap);
    public static float HeaderTop => LegendHeight + Gap;
    public static float NodeTop(int tier) => HeaderTop + LaneHeaderHeight + Gap + tier * (NodeHeight + NodeGap);
    public static float ContentHeight(int grades) => grades <= 0 ? HeaderTop + LaneHeaderHeight : NodeTop(grades - 1) + NodeHeight;
}

internal sealed class PlaneNativeDamageView
{
    private readonly RectTransform parent;
    private readonly Rect area;
    private GameObject copy, source;
    private List<PartStatusDisplay> overlays;
    private Color[] originalInk;

    internal bool Available => copy != null && overlays != null;

    internal PlaneNativeDamageView(RectTransform parent, Rect area) { this.parent = parent; this.area = area; }

    internal void Refresh(Aircraft aircraft)
    {
        var parameters = aircraft != null ? aircraft.GetAircraftParameters() : null;
        GameObject prefab = parameters != null ? parameters.StatusDisplay : null;
        if (prefab != source) Build(prefab);
        if (copy == null || overlays == null) return;
        List<UnitPart> parts = aircraft.partLookup;
        for (int i = 0; i < overlays.Count; i++)
        {
            PartStatusDisplay overlay = overlays[i];
            if (overlay == null || overlay.partImage == null) continue;
            UnitPart match = null;
            if (parts != null)
                for (int j = 0, count = Mathf.Min(parts.Count, 128); j < count; j++)
                    if (parts[j] != null && parts[j].gameObject.name == overlay.partImage.gameObject.name) { match = parts[j]; break; }
            if (match == null) { AvBind.Color(overlay.partImage, Color.clear); continue; }
            if (match.IsDetached()) { AvBind.Color(overlay.partImage, new Color(.7f, 0f, .25f, 1f)); continue; }
            float denominator = Mathf.Max(1f, 100f - overlay.redStatusThreshold);
            float condition = Mathf.Max((match.hitPoints - overlay.redStatusThreshold) / denominator, 0f);
            if (float.IsNaN(condition) || float.IsInfinity(condition)) condition = 1f;
            Color ink = originalInk[i];
            ink.g = Mathf.Min(condition * 2f, 1f);
            ink.a = 1f - Mathf.Clamp01(condition);
            AvBind.Color(overlay.partImage, ink);
        }
    }

    internal void Clear()
    {
        if (copy != null) UnityEngine.Object.Destroy(copy);
        copy = source = null; overlays = null; originalInk = null;
    }

    private void Build(GameObject prefab)
    {
        Clear(); source = prefab;
        if (prefab == null) return;
        copy = UnityEngine.Object.Instantiate(prefab, parent, false);
        StatusDisplay status = copy.GetComponent<StatusDisplay>();
        RectTransform rect = copy.GetComponent<RectTransform>();
        if (status == null || rect == null) { Clear(); source = prefab; return; }
        status.enabled = false;
        foreach (Graphic graphic in copy.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        overlays = status.statusDisplays;
        if (overlays != null)
        {
            originalInk = new Color[overlays.Count];
            for (int i = 0; i < overlays.Count; i++)
                originalInk[i] = overlays[i] != null && overlays[i].partImage != null ? overlays[i].partImage.color : Color.white;
        }
        Image background = status.aircraftBackground;
        if (background != null) background.color = Color.white;
        if (status.failureIndicators != null)
            foreach (GameObject failure in status.failureIndicators) if (failure != null) failure.SetActive(false);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(.5f, .5f);
        Bounds art = RectTransformUtility.CalculateRelativeRectTransformBounds(rect, background != null ? background.rectTransform : rect);
        float width = art.size.x > 1f ? art.size.x : rect.rect.width, height = art.size.y > 1f ? art.size.y : rect.rect.height;
        if (width <= 1f || height <= 1f) { Clear(); source = prefab; return; }
        float scale = Mathf.Min(area.width / width, area.height / height);
        rect.localScale = Vector3.one * scale;
        rect.anchoredPosition = new Vector2(area.x + area.width * .5f - art.center.x * scale, area.y - area.height * .5f - art.center.y * scale);
        if (overlays == null) { Clear(); source = prefab; }
    }
}

internal sealed class AceHuntHud : MonoBehaviour, ISceneService
{
    private const float CardS = 7f, CloseM = 8000f, PortraitSize = 40f, PortraitGap = 8f;
    private const float IntroS = 4.6f, IntroOutS = 0.6f, StampS = 5.5f, BarH = 92f;
    private const float BannerY = 212f, TitleY = 152f, StampY = 150f, StrikeY = -46f;

    private enum Tone : byte { Ink, Bright, Caution, Warning }
    private struct Tinted { public Graphic Graphic; public Tone Tone; }
    private readonly List<Tinted> tinted = new List<Tinted>(16);

    private SquadManager squad;
    private RectTransform canvasRoot, root, card, marker, intro, barTop, barBottom, stamp;
    private CanvasGroup cardGroup, introGroup, stampGroup;
    private TMP_FontAsset font;
    private Material fontMaterial;
    private TMP_Text header, callsign, skillText, lineText, markerLabel, introBanner, introTitle, introLead, introTier, stampHead, stampWing, stampFate;
    private Image portrait;
    private AvVector cardLines, markerLines, introLines, stampLines;
    private AudioSource sfx;
    private float headerW, callsignW, skillW, lineW, introBannerHalf, stampHeadHalf, stampWingHalf, stickyContent, lastK, aceMetres, screenWidth, introducedAt, nextRefresh, introAt = -99f, stampAt = -99f;
    private bool aceHave, shown, inLayer, huntUp, stampCued;
    private int lineKey = int.MinValue, shownHuntId = -1, distanceKey = int.MinValue, markerKey = int.MinValue, introHunt = -1, introCues;
    private string portraitKey, flight = "", aceHandle, distance = "", huntWing, stampWingName, lastStampStatus;
    private Aircraft aceUnit;
    private Color markerBase = Color.white;
    private EnemyWingView shownWing;
    private readonly char[] scratch = new char[24];

    public void Configure(SquadManager view) => squad = view;
    private void OnEnable() => HudLayer.Paint += OnPaint;
    private void OnDisable() => HudLayer.Paint -= OnPaint;

    private void Update()
    {
        if (Application.isBatchMode) return;
        float now = Time.unscaledTime;
        if (now >= nextRefresh) { nextRefresh = now + 0.25f; Refresh(now); }
        if (root == null || !root.gameObject.activeSelf) return;
        float k = canvasRoot.rect.height / 1080f;
        if (!(k > 0.01f)) return;
        if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
        screenWidth = canvasRoot.rect.width / k;
        if (huntUp) { Track(); Animate(now); }
        AnimateIntro(now);
        AnimateStamp(now);
    }

    private void Refresh(float now)
    {
        DynamicMap dynamicMap = SceneSingleton<DynamicMap>.i;
        Canvas map = dynamicMap != null ? dynamicMap.maximizedMapCanvas : null;
        bool blocked = !MissionProfile.AllowsModule("squad") || ForeignMods.HudOverlaysYielded || squad == null ||
            (map != null && map.isActiveAndEnabled) ||
            !GameManager.GetLocalPlayer<Player>(out Player player) || player == null ||
            player.Aircraft == null || player.Aircraft.disabled || player.Aircraft.HasEjected() || !Ensure();
        huntUp = !blocked && squad.HuntActive && squad.ActiveEnemyWingIndex >= 0;
        if (!huntUp)
        {
            if (!blocked) WatchForKill(now);
            bool stampUp = !blocked && now - stampAt < StampS;
            AvBind.Active(root, stampUp); AvBind.Active(card, false); AvBind.Active(marker, false);
            shown = false;
            TopCentre.CardUp = false;
            return;
        }
        EnemyWingView wing = squad.GetEnemyWing(squad.ActiveEnemyWingIndex);
        huntWing = wing.WingName;
        if (shownHuntId != squad.ActiveHuntId)
        {
            shownHuntId = squad.ActiveHuntId;
            if (introHunt != shownHuntId) { introHunt = shownHuntId; StartIntro(wing, now); }
            introducedAt = Mathf.Max(now, introAt + IntroS);
            stickyContent = 0f;
        }
        AvBind.Active(root, true);
        Recolor();
        if (shown && SameWing(shownWing, wing)) return;
        shown = true; shownWing = wing;
        string ace = wing.AceName ?? "UNKNOWN";
        int separator = ace.IndexOf(" / ", StringComparison.Ordinal);
        string name = separator < 0 ? ace : ace.Substring(0, separator);
        string handle = separator < 0 ? "UNIDENTIFIED" : ace.Substring(separator + 3);
        AvBind.Text(callsign, handle.ToUpperInvariant());
        AvBind.Text(skillText, (wing.Skill ?? "").ToUpperInvariant());
        callsignW = callsign.GetPreferredValues(callsign.text).x;
        skillW = skillText.text.Length > 0 ? skillText.GetPreferredValues(skillText.text).x : 0f;
        flight = AceHuntHudCopy.Flight(wing.WingName, wing.MembersAlive, wing.MemberCount);
        lineKey = int.MinValue;
        int faction = PortraitFactions.OpposingLocal;
        string key = ace + "|" + faction;
        if (portraitKey != key)
        {
            portraitKey = key;
            portrait.sprite = WingSquad.PersonnelPortrait(name, separator < 0 ? "" : handle, PortraitRole.Pilot, faction);
            portrait.enabled = portrait.sprite != null;
        }
    }

    private static bool SameWing(EnemyWingView a, EnemyWingView b) =>
        a.Tier == b.Tier && a.MembersAlive == b.MembersAlive && a.MemberCount == b.MemberCount &&
        a.Returns == b.Returns && a.AbilityMask == b.AbilityMask && a.Symbol == b.Symbol &&
        a.WingName == b.WingName && a.AceName == b.AceName && a.Skill == b.Skill && a.Status == b.Status;

    private bool Ensure()
    {
        bool layer = HudLayer.Enabled && HudLayer.Ensure();
        if (root != null) { if (layer == inLayer) return true; ResetForScene(); }
        inLayer = layer;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        Canvas canvas = hud != null && hud.iconLayer != null && hud.iconLayer.gameObject.activeInHierarchy ? hud.iconLayer.GetComponentInParent<Canvas>() : null;
        if (canvas == null) return false;
        canvasRoot = (RectTransform)canvas.transform;
        VanillaHudStyle.TryHudFont(out font, out fontMaterial);
        tinted.Clear();
        root = Holder(layer ? HudLayer.Motion : canvasRoot, "Boscali Ace Hunt", 0f, 0f, 0f, 0f);
        lastK = 0f; shown = false; portraitKey = null; distanceKey = markerKey = lineKey = int.MinValue;

        card = Holder(root, "Ace Card", 0f, 0f, TopCentre.Width, TopCentre.CardHeight);
        cardGroup = card.gameObject.AddComponent<CanvasGroup>(); cardGroup.blocksRaycasts = false;
        cardLines = AvVector.Create(Holder(card, "Lines", 0f, 0f, 0f, 0f), "Lines", 16, HudGlow.Stroke, HudGlow.Alpha);
        portrait = ImageBox(card, 0f, 0f, PortraitSize);
        header = Label(card, "ENEMY ACE", TopCentre.LabelPt, HudStep.Label, Tone.Caution, false, true);
        headerW = header.GetPreferredValues(header.text).x;
        callsign = Label(card, "", TopCentre.NamePt, HudStep.Emphasis, Tone.Bright, false);
        skillText = Label(card, "", TopCentre.LabelPt, HudStep.Label, Tone.Ink, true, true);
        lineText = Label(card, "", TopCentre.DetailPt, HudStep.Body, Tone.Ink, false);
        lineText.overflowMode = TextOverflowModes.Ellipsis;

        marker = Holder(root, "Ace Marker", 0f, 0f, 0f, 0f);
        markerLines = AvVector.Create(marker, "Lines", 24, HudGlow.Stroke, HudGlow.Alpha);
        markerLabel = MarkerLabel(marker);
        marker.gameObject.SetActive(false);

        intro = Holder(root, "Ace Intro", 0f, 0f, 0f, 0f);
        introGroup = intro.gameObject.AddComponent<CanvasGroup>(); introGroup.blocksRaycasts = false;
        barTop = Bar(intro); barBottom = Bar(intro);
        introLines = AvVector.Create(Holder(intro, "Lines", 0f, 0f, 0f, 0f), "Lines", 64, HudGlow.Stroke, HudGlow.Alpha);
        introBanner = Centred(intro, HudType.Emphasis, HudStep.Emphasis, Tone.Warning, BannerY);
        introTitle = Centred(intro, HudType.Hero, HudStep.Hero, Tone.Bright, TitleY);
        introLead = Centred(intro, HudType.Value, HudStep.Value, Tone.Bright, 106f);
        introTier = Centred(intro, HudType.Label, HudStep.Label, Tone.Caution, 78f);
        intro.gameObject.SetActive(false);

        stamp = Holder(root, "Ace Down", 0f, StampY, 0f, 0f);
        stampGroup = stamp.gameObject.AddComponent<CanvasGroup>(); stampGroup.blocksRaycasts = false;
        stampLines = AvVector.Create(Holder(stamp, "Lines", 0f, 0f, 0f, 0f), "Lines", 16, HudGlow.Stroke, HudGlow.Alpha);
        stampHead = Centred(stamp, HudType.Hero, HudStep.Hero, Tone.Warning, 0f);
        AvBind.Text(stampHead, "ACE DOWN");
        stampHeadHalf = stampHead.GetPreferredValues(stampHead.text).x * 0.5f + 24f;
        stampWing = Centred(stamp, HudType.Emphasis, HudStep.Emphasis, Tone.Ink, StrikeY);
        stampFate = Centred(stamp, HudType.Label, HudStep.Label, Tone.Caution, -78f);
        stamp.gameObject.SetActive(false);
        Recolor();
        return true;
    }

    private void StartIntro(EnemyWingView wing, float now)
    {
        introAt = now; introCues = 0;
        string ace = wing.AceName ?? "";
        int separator = ace.IndexOf(" / ", StringComparison.Ordinal);
        string name = separator < 0 ? ace : ace.Substring(0, separator);
        string handle = separator < 0 ? "" : ace.Substring(separator + 3);
        AvBind.Text(introBanner, AceHuntHudCopy.Banner(wing.Returns));
        introBannerHalf = introBanner.GetPreferredValues(introBanner.text).x * 0.5f + 18f;
        AvBind.Text(introTitle, AceHuntHudCopy.Title(wing.Symbol, wing.WingName));
        AvBind.Text(introLead, AceHuntHudCopy.Lead(name, handle));
        AvBind.Text(introTier, AceHuntHudCopy.Tier(wing.Tier, wing.Skill, wing.MemberCount, wing.Returns));
    }

    private void AnimateIntro(float now)
    {
        float t = now - introAt;
        bool up = t >= 0f && t < IntroS && huntUp;
        AvBind.Active(intro, up);
        if (!up) return;
        bool calm = AvFxDriver.ReducedMotion;
        if (introCues == 0) { introCues = 1; Cue("master-caution", 0.9f); }
        if (introCues == 1 && t >= 0.9f) { introCues = 2; Cue("emp-cockpit-static", 0.55f); }
        float inK = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.35f));
        float outK = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - (IntroS - IntroOutS)) / IntroOutS));
        float bars = inK * (1f - outK), text = 1f - outK;
        introGroup.alpha = 1f;
        barTop.sizeDelta = barBottom.sizeDelta = new Vector2(screenWidth + 40f, BarH);
        barTop.anchoredPosition = new Vector2(0f, 540f + BarH * 0.5f - BarH * bars);
        barBottom.anchoredPosition = new Vector2(0f, -540f - BarH * 0.5f + BarH * bars);
        introBanner.alpha = text * (calm || t > 1.4f || TopCentre.Lit(t, TopCentre.UrgentHz * 1.5f) ? 1f : 0.1f);
        float punch = Mathf.Clamp01((t - 0.45f) / 0.25f);
        introTitle.alpha = text * punch;
        float scale = calm ? 1f : Mathf.Lerp(1.45f, 1f, Mathf.SmoothStep(0f, 1f, punch));
        introTitle.rectTransform.localScale = new Vector3(scale, scale, 1f);
        introLead.alpha = text;
        introLead.maxVisibleCharacters = calm ? 999 : Mathf.Clamp((int)((t - 1.0f) / TopCentre.TypeS), 0, 999);
        introTier.alpha = text * Mathf.Clamp01((t - 1.7f) / 0.3f);
        AvQuadBuffer b = introLines.Buffer;
        b.Clear();
        Rgba alert = VanillaHudStyle.Colours.Alert.ToRgba().WithAlpha(text);
        Rgba faint = alert.WithAlpha(text * HudInk.LineMid);
        float reach = Mathf.Max(0f, screenWidth * 0.5f - introBannerHalf - 40f) * (calm ? 1f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.6f)));
        for (int side = -1; side <= 1; side += 2)
        {
            float x0 = side * introBannerHalf, left = side < 0 ? x0 - reach : x0;
            AvStrokes.Fill(b, left, BannerY + 5f, reach, 2f, alert);
            AvStrokes.Fill(b, left, BannerY - 7f, reach, 1f, faint);
            for (float c = 16f; c < reach && c < 400f; c += 26f) AvStrokes.Chevron(b, x0 + side * c, BannerY - 1f, 5f, side < 0 ? 180f : 0f, 1.5f, faint);
        }
        if (!calm && t > 0.45f && t < 1.25f)
        {
            float sweep = (t - 0.45f) / 0.8f, half = 360f;
            AvStrokes.Fill(b, -half + 2f * half * sweep, TitleY - 30f, 3f, 60f, VanillaHudStyle.InkHi.ToRgba().WithAlpha(0.8f * (1f - sweep)));
        }
        introLines.Commit();
    }

    private void WatchForKill(float now)
    {
        if (huntWing == null && stampWingName == null) return;
        string watch = huntWing ?? stampWingName, status = null;
        for (int i = 0; i < squad.EnemyWingCount; i++)
        {
            EnemyWingView w = squad.GetEnemyWing(i);
            if (w.WingName == watch) { status = w.Status; break; }
        }
        bool down = status != null && status.StartsWith("ACE ", StringComparison.Ordinal);
        if (huntWing != null)
        {
            huntWing = null;
            if (!down) return;
            stampWingName = watch; stampAt = now; stampCued = false; lastStampStatus = null;
            AvBind.Text(stampWing, (watch ?? "").ToUpperInvariant());
            stampWingHalf = stampWing.GetPreferredValues(stampWing.text).x * 0.5f + 6f;
        }
        if (down && !string.Equals(lastStampStatus, status, StringComparison.Ordinal))
        {
            lastStampStatus = status;
            AvBind.Text(stampFate, AceHuntHudCopy.Fate(status));
        }
        if (now - stampAt >= StampS) stampWingName = null;
    }

    private void AnimateStamp(float now)
    {
        float t = now - stampAt;
        bool up = t >= 0f && t < StampS && !huntUp;
        AvBind.Active(stamp, up);
        if (!up) return;
        bool calm = AvFxDriver.ReducedMotion;
        if (!stampCued) { stampCued = true; Cue("hull-thud", 1f); }
        float slam = Mathf.Clamp01(t / 0.16f);
        float scale = calm ? 1f : Mathf.Lerp(2.4f, 1f, slam * slam);
        stampHead.rectTransform.localScale = new Vector3(scale, scale, 1f);
        float shake = calm || t < 0.16f ? 0f : 9f * Mathf.Clamp01(1f - (t - 0.16f) / 0.45f);
        stamp.anchoredPosition = new Vector2(Mathf.Sin(t * 91f) * shake, StampY + Mathf.Cos(t * 77f) * shake * 0.6f);
        stampGroup.alpha = Mathf.Clamp01(t / 0.08f) * Mathf.Clamp01((StampS - t) / 0.8f);
        float rest = Mathf.Clamp01((t - 0.35f) / 0.25f);
        stampWing.alpha = stampFate.alpha = rest;
        AvQuadBuffer b = stampLines.Buffer;
        b.Clear();
        Rgba alert = VanillaHudStyle.Colours.Alert.ToRgba();
        AvStrokes.Bracket(b, -stampHeadHalf, -30f, stampHeadHalf * 2f, 60f, 14f, 2f, alert.WithAlpha(rest));
        float strike = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.6f) / 0.3f));
        AvStrokes.Fill(b, -stampWingHalf, StrikeY - 1f, stampWingHalf * 2f * strike, 3f, alert);
        stampLines.Commit();
    }

    private void Cue(string name, float volume)
    {
        AudioClip clip = SfxClips.Get(name);
        if (clip == null) return;
        if (sfx == null) { sfx = gameObject.AddComponent<AudioSource>(); sfx.playOnAwake = false; sfx.spatialBlend = 0f; }
        if (sfx.outputAudioMixerGroup == null)
        {
            AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.InterfaceMixer : null;
            if (group == null) return;
            sfx.outputAudioMixerGroup = group;
        }
        sfx.PlayOneShot(clip, volume);
    }

    private static RectTransform Bar(RectTransform parent)
    {
        var go = new GameObject("Letterbox", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<Image>();
        image.color = AvStyleHost.FuiFill("ace-backdrop", Color.black * .82f);
        image.raycastTarget = false;
        RectTransform rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        return rect;
    }

    private TMP_Text Centred(RectTransform parent, float size, HudStep step, Tone tone, float y)
    {
        TextMeshProUGUI label = HudText.Make(parent, "Label", font, fontMaterial, TextAlignmentOptions.Center, size, TextOverflowModes.Overflow);
        RectTransform rect = label.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, y);
        rect.sizeDelta = new Vector2(1400f, size * 1.6f);
        label.richText = false;
        label.characterSpacing = HudType.Tracking(step) + (step == HudStep.Emphasis ? 6f : 0f);
        if (HudType.Bold(step, tone == Tone.Warning)) label.fontStyle |= FontStyles.Bold;
        Tint(label, tone);
        return label;
    }

    private void Animate(float now)
    {
        if (TopCentre.LineUp && now - introducedAt < CardS) introducedAt += Time.unscaledDeltaTime;
        float t = now - introducedAt;
        float enter = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / TopCentre.EnterS));
        float exit = Mathf.Clamp01((t - CardS) / TopCentre.ExitS);
        bool cardUp = t >= 0f && exit < 1f && !TopCentre.LineUp;
        AvBind.Active(card, cardUp);
        TopCentre.CardUp = cardUp;
        if (!cardUp) return;
        cardGroup.alpha = enter * (1f - exit);
        bool calm = AvFxDriver.ReducedMotion;
        header.alpha = calm || TopCentre.Lit(t, TopCentre.UrgentHz) || t >= TopCentre.OnsetS ? 1f : 0.15f;
        callsign.maxVisibleCharacters = calm ? 999 : Mathf.Clamp((int)(t / TopCentre.TypeS), 0, 999);
        float portraitW = portrait.enabled ? PortraitSize + PortraitGap : 0f;
        float row1 = headerW + TopCentre.WordGap + callsignW + (skillW > 0f ? TopCentre.CallGap + skillW : 0f);
        float content = portraitW + Mathf.Max(row1, lineW);
        if (content > stickyContent) stickyContent = content;
        float w = TopCentre.BoxWidth(stickyContent), h = TopCentre.CardHeight;
        float x = HudBus.TryGetScreenBox(out float l, out float tp, out float r, out float b)
            ? TopCentre.LaneShift(Screen.width, Screen.height, w, TopCentre.LineTop - TopCentre.Lift, h, l, tp, r, b) : 0f;
        card.anchoredPosition = new Vector2(x, 540f - TopCentre.LineTop - h * 0.5f + TopCentre.Lift);
        card.sizeDelta = new Vector2(w, h);
        float left = -w * 0.5f + TopCentre.Pad, textLeft = left + portraitW, right = w * 0.5f - TopCentre.Pad;
        float row1Y = h * 0.5f - TopCentre.RowTop - TopCentre.RowHeight * 0.5f, row2Y = row1Y - TopCentre.RowHeight * 0.5f - 2f - HudType.BodyRow * 0.5f;
        if (portrait.enabled) portrait.rectTransform.anchoredPosition = new Vector2(left + PortraitSize * 0.5f, 0f);
        Place(header.rectTransform, textLeft, row1Y, headerW + 8f, TopCentre.LabelPt * 1.5f);
        Place(callsign.rectTransform, textLeft + headerW + TopCentre.WordGap, row1Y, callsignW + 8f, TopCentre.NamePt * 1.5f);
        Place(skillText.rectTransform, right, row1Y, skillW + 8f, TopCentre.LabelPt * 1.5f);
        Place(lineText.rectTransform, textLeft, row2Y, right - textLeft, TopCentre.DetailPt * 1.5f);

        AvQuadBuffer lines = cardLines.Buffer;
        lines.Clear();
        Rgba ink = VanillaHudStyle.Colours.Warning.ToRgba();
        const float flank = 40f, gap = 6f;
        float ruleY = row1Y, leftEdge = -w * 0.5f, rightEdge = w * 0.5f;
        AvStrokes.Fill(lines, leftEdge - flank, ruleY - 0.5f, flank + TopCentre.Pad - gap, 1f, ink.WithAlpha(HudInk.LineMid));
        AvStrokes.Fill(lines, rightEdge - TopCentre.Pad + gap, ruleY - 0.5f, flank + TopCentre.Pad - gap, 1f, ink.WithAlpha(HudInk.LineMid));
        cardLines.Commit();
    }

    private static void Place(RectTransform rect, float x, float y, float w, float h)
    {
        var p = new Vector2(x, y); if (rect.anchoredPosition != p) rect.anchoredPosition = p;
        var s = new Vector2(w, h); if (rect.sizeDelta != s) rect.sizeDelta = s;
    }

    private void Track()
    {
        CameraStateManager state = SceneSingleton<CameraStateManager>.i;
        Camera cam = state != null ? state.mainCamera : null;
        Aircraft ace = null, me = null; string handle = null;
        bool have = cam != null && squad != null && squad.TryAce(out ace, out handle) && GameManager.GetLocalAircraft(out me) && me != null;
        aceHave = have;
        if (!have) { AvBind.Active(marker, false); WriteLine(false); return; }
        float metres = Vector3.Distance(ace.transform.position, me.transform.position);
        AvUnits units = PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric ? AvUnits.Metric : AvUnits.Imperial;
        int key = (int)(metres / 100f) * 2 + (units == AvUnits.Imperial ? 1 : 0);
        if (key != distanceKey)
        {
            distanceKey = key;
            distance = new string(scratch, 0, AvUnitTable.DistanceReading(scratch, 0, metres, units)).ToUpperInvariant();
        }
        WriteLine(true);
        aceUnit = ace; aceHandle = handle; aceMetres = metres;
        if (!inLayer || !HudLayer.Enabled) Paint(cam, default, false);
    }

    private void OnPaint(HudView view)
    {
        if (!inLayer || !HudLayer.Enabled || !aceHave || !view.Valid || aceUnit == null || root == null || !root.gameObject.activeSelf || !(lastK > 0.01f)) return;
        Paint(view.Cam, view, true);
    }

    private void WriteLine(bool known)
    {
        int key = known ? distanceKey : -1;
        if (key == lineKey) return;
        lineKey = key;
        string text = AceHuntHudCopy.Line(flight, known ? distance : null);
        AvBind.Text(lineText, text);
        lineW = text.Length > 0 ? lineText.GetPreferredValues(text).x : 0f;
    }

    private void Paint(Camera cam, HudView view, bool layer)
    {
        if (aceUnit == null) return;
        Vector3 world = aceUnit.transform.position;
        string handle = aceHandle;
        bool close = aceMetres <= CloseM;
        float hw = screenWidth * 0.5f, hh = 540f, margin = 60f, x, y;
        bool front;
        if (layer) { front = view.Project(world, out Vector2 c); x = c.x / lastK; y = c.y / lastK; }
        else
        {
            float k = 1080f / Mathf.Max(1f, Screen.height);
            Vector3 s = cam.WorldToScreenPoint(world);
            front = cam.transform.InverseTransformPoint(world).z > 0f;
            x = (s.x - Screen.width * 0.5f) * k; y = (s.y - Screen.height * 0.5f) * k;
        }
        bool onScreen = front && Mathf.Abs(x) < hw - margin && Mathf.Abs(y) < hh - margin;
        AvBind.Active(marker, onScreen);
        if (!onScreen) return;
        var white = new Rgba(1f, 1f, 1f, 1f);
        Rgba ranged = HudInk.Range(markerBase.ToRgba(), aceMetres);
        Color ink = AvTheme.Unity(ranged);
        AvBind.Color(markerLines, ink);
        AvBind.Color(markerLabel, ink);
        AvQuadBuffer b = markerLines.Buffer;
        b.Clear();
        float r = AvFxDriver.ReducedMotion ? 16f : 16f * (1f + 0.1f * Mathf.Sin(Time.unscaledTime * 2f * Mathf.PI));
        AvStrokes.Diamond(b, x, y, r, TopCentre.Stroke, white);
        AvStrokes.Diamond(b, x, y, r + 6f, TopCentre.Stroke, white.WithAlpha(close ? HudInk.LineMid : HudInk.LineLow));
        RectTransform label = markerLabel.rectTransform;
        label.pivot = new Vector2(0f, 0.5f);
        label.anchoredPosition = new Vector2(x + r + 14f, y);
        Words(handle);
        markerLines.Commit();
    }

    private void Words(string handle)
    {
        int key = distanceKey + shownHuntId * 7919;
        if (key == markerKey) return;
        markerKey = key;
        AvBind.Text(markerLabel, "ACE  " + (handle ?? "").ToUpperInvariant() + "  " + distance);
    }

    private static RectTransform Holder(RectTransform parent, string name, float x, float y, float w, float h)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y); rect.sizeDelta = new Vector2(w, h);
        return rect;
    }

    private TMP_Text Label(RectTransform parent, string text, float size, HudStep step, Tone tone, bool rightAligned, bool bold = false)
    {
        TextMeshProUGUI label = HudText.Make(parent, "Label", font, fontMaterial, rightAligned ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft, size, TextOverflowModes.Ellipsis);
        RectTransform rect = label.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(rightAligned ? 1f : 0f, 0.5f);
        rect.sizeDelta = new Vector2(size * 12f, size * 1.5f);
        label.text = text; label.richText = false; label.characterSpacing = HudType.Tracking(step);
        if (HudType.Bold(step, bold)) label.fontStyle |= FontStyles.Bold;
        Tint(label, tone);
        return label;
    }

    private TMP_Text MarkerLabel(RectTransform parent)
    {
        TextMeshProUGUI label = HudText.Make(parent, "Label", font, fontMaterial, TextAlignmentOptions.MidlineLeft, TopCentre.LabelPt, TextOverflowModes.Ellipsis);
        RectTransform rect = label.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero; rect.sizeDelta = new Vector2(320f, TopCentre.LabelPt * 1.5f);
        label.richText = false; label.characterSpacing = HudType.Tracking(HudStep.Label);
        label.fontStyle |= FontStyles.Bold;
        return label;
    }

    private static Image ImageBox(RectTransform parent, float x, float y, float size)
    {
        var go = new GameObject("Image", typeof(RectTransform), typeof(CanvasRenderer));
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<Image>();
        image.preserveAspect = true; image.raycastTarget = false;
        RectTransform rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y); rect.sizeDelta = new Vector2(size, size);
        return image;
    }

    private void Tint(Graphic graphic, Tone tone) => tinted.Add(new Tinted { Graphic = graphic, Tone = tone });

    private void Recolor()
    {
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;
        if (markerLabel != null)
        {
            markerBase = palette.Warning;
            Material markerGlow = VanillaHudStyle.Glow(fontMaterial, markerBase);
            if (markerGlow != null && markerLabel.fontSharedMaterial != markerGlow) markerLabel.fontSharedMaterial = markerGlow;
        }
        for (int i = 0; i < tinted.Count; i++)
        {
            Tinted t = tinted[i];
            if (t.Graphic == null) continue;
            Color c = t.Tone == Tone.Warning ? palette.Alert : t.Tone == Tone.Caution ? palette.Warning : t.Tone == Tone.Bright ? VanillaHudStyle.InkHi : palette.AllClear;
            if (t.Graphic.color == c) continue;
            t.Graphic.color = c;
            if (t.Graphic is TMP_Text text)
            {
                Material glow = VanillaHudStyle.Glow(fontMaterial, c);
                if (glow != null && text.fontSharedMaterial != glow) text.fontSharedMaterial = glow;
            }
        }
    }

    public void ResetForScene()
    {
        if (root != null) Destroy(root.gameObject);
        root = card = marker = intro = barTop = barBottom = stamp = null;
        huntUp = false; huntWing = stampWingName = lastStampStatus = null; stampAt = introAt = -99f;
        introBannerHalf = stampHeadHalf = stampWingHalf = 0f;
        canvasRoot = null; tinted.Clear(); portraitKey = null; shownHuntId = -1;
        distanceKey = markerKey = lineKey = int.MinValue;
        TopCentre.CardUp = false; aceHave = false; aceUnit = null; shown = false;
        introducedAt = 0f; nextRefresh = 0f; stickyContent = 0f;
    }

    private void OnDestroy() => ResetForScene();
}

internal static class AceHuntHudCopy
{
    public static string Banner(int returns) =>
        returns > 0 ? "WARNING  ·  KNOWN ACE RETURNING" : "WARNING  ·  ENEMY ACE SQUADRON INBOUND";

    public static string Title(string symbol, string wing) => ((symbol ?? "") + "  " + (wing ?? "")).Trim().ToUpperInvariant();

    public static string Lead(string name, string handle)
    {
        string lead = "LEAD  " + (name ?? "").ToUpperInvariant();
        return string.IsNullOrEmpty(handle) ? lead : lead + "  \"" + handle.ToUpperInvariant() + "\"";
    }

    public static string Tier(int tier, string skill, int members, int returns)
    {
        string line = "TIER " + tier + (string.IsNullOrEmpty(skill) ? "" : "  ·  " + skill.ToUpperInvariant()) +
            (members > 0 ? "  ·  " + members + " AIRCRAFT" : "");
        return returns > 0 ? line + "  ·  ENCOUNTER " + (returns + 1) + ". THEY REMEMBER YOU." : line;
    }

    public static string Fate(string status) =>
        status != null && status.IndexOf("MIA", StringComparison.Ordinal) >= 0 ? "PILOT EJECTED  ·  MAY RETURN" : "KILL CONFIRMED";

    public static string Flight(string wingName, int alive, int members)
    {
        string wing = string.IsNullOrEmpty(wingName) ? "" : wingName.ToUpperInvariant();
        string up = members > 0 ? alive + "/" + members : "";
        return wing.Length > 0 && up.Length > 0 ? wing + " · " + up : wing + up;
    }

    public static string Line(string flight, string range)
    {
        string line = flight ?? "";
        if (!string.IsNullOrEmpty(range)) line += (line.Length > 0 ? " · " : "") + range;
        return line;
    }
}

internal sealed class PlaneDossier
{
    private readonly ProgressionManager progression;
    public PlaneDossier(ProgressionManager manager) { progression = manager; }

    public void Build(int page, AvFlow flow)
    {
        ResetPlanePage();
        planeSection = flow.Section(AvIcon.Plane, "MY AIRCRAFT", PlaneNoAircraft);
        BuildPlanePage(flow);
        flow.Ticker.Add(page, AvTickRate.Fast, RefreshPlanePage);
    }

    private AvSection planeSection, planeStoresSection, planeFaultSection;
    private const int PlaneFaultRows = 4, PlaneStoreRows = 4;
    private const int SystemGear = 0, SystemAssist = 1, SystemCountermeasure = 2, SystemWarning = 3;
    private AvStatRow planeFlightTop, planeFlightBottom, planeSystems;
    private readonly AvRow[] planeStores = new AvRow[PlaneStoreRows];
    private readonly AvKeyValueRow[] planeFaults = new AvKeyValueRow[PlaneFaultRows];
    private readonly UnitPart[] planeWorstParts = new UnitPart[PlaneFaultRows], cachedFaultParts = new UnitPart[PlaneFaultRows];
    private readonly int[] cachedFaultPct = new int[PlaneFaultRows];
    private readonly List<AvPart> planeLiveParts = new List<AvPart>(32);
    private PlaneHero planeIdentity;
    private AvRow planeEmpty, planeSelected;
    private AvButtons planeStorePager;
    private AvControl planePreviousStores, planeNextStores, planeApplyTune;
    private int planeStorePage, planeTuneMode = -1, lastPlaneHeading = -1, lastPlaneG = int.MinValue;
    private string planeHeadingText, planeGText;
    private PlaneDamagePart planeDamage;
    private AvNote planeTuneName, planeTuneState;
    private AvSegmented planeTuneSegmented;
    private Aircraft planeTuneAircraft;
    private bool planeLive;
    private const string PlaneNoAircraft = "CREW CHIEF · NO AIRCRAFT ON THE LINE";

    private void ResetPlanePage()
    {
        planeIdentity = null; planeSelected = null; planeEmpty = null;
        planeFlightTop = planeFlightBottom = planeSystems = null;
        planeStoresSection = planeFaultSection = null; planeStorePager = null; planeDamage = null;
        planeTuneName = null; planeTuneSegmented = null; planeTuneState = null; planeApplyTune = null;
        planeTuneAircraft = null; planeTuneMode = -1; planeLive = false;
        lastPlaneHeading = -1; lastPlaneG = int.MinValue; planeHeadingText = planeGText = null;
        planePreviousStores = planeNextStores = null; planeStorePage = 0; planeLiveParts.Clear();
        Array.Clear(planeStores, 0, planeStores.Length);
        Array.Clear(planeFaults, 0, planeFaults.Length); Array.Clear(planeWorstParts, 0, planeWorstParts.Length);
        Array.Clear(cachedFaultParts, 0, cachedFaultParts.Length);
        for (int i = 0; i < cachedFaultPct.Length; i++) cachedFaultPct[i] = int.MinValue;
    }

    private T Live<T>(T part) where T : AvPart { planeLiveParts.Add(part); return part; }

    private void SetPlaneLive(bool live)
    {
        if (planeEmpty == null || (live == planeLive && planeEmpty.Shown == !live)) return;
        planeLive = live;
        planeEmpty.SetShown(!live);
        for (int i = 0; i < planeLiveParts.Count; i++) planeLiveParts[i].SetShown(live);
    }

    private void BuildPlanePage(AvFlow p)
    {
        planeEmpty = p.Add(new AvRow(p.Content));
        planeEmpty.Set("NO AIRCRAFT ASSIGNED", "Take an aircraft and this card opens its status: damage, engine map, flight data and stores.", "", AvState.Inert);
        planeIdentity = p.Add(Live(new PlaneHero(p.Content)));
        planeDamage = Live(new PlaneDamagePart(p.Content));
        float half = AvFlowMath.ColumnWidth(p.Inner, 2, AvGridTokens.Gap);
        AvCard engineCard = Live(new AvCard(p.Content, p.Ticker, half, "ENGINE MAP"));
        planeTuneName = engineCard.Flow.Add(new AvNote(engineCard.Flow.Content, AvTextRole.DataStrong) { MinHeight = 14f, StretchText = true });
        planeTuneName.Set("STOCK");
        planeTuneSegmented = engineCard.Flow.Add(new AvSegmented(engineCard.Flow.Content, "MAP", new[] { "STOCK", "RANGE" },
            () => planeTuneMode == PlaneEngineMap.Range ? 1 : 0, i => SelectPlaneTune(i == 1 ? PlaneEngineMap.Range : PlaneEngineMap.Stock)));
        planeTuneSegmented.Options[0].Help = "STOCK: full throttle and normal fuel draw.";
        planeTuneSegmented.Options[1].Help = "RANGE: 10% less fuel draw, throttle capped at 85%. Choose it, then land to apply it.";
        AvButtons applyRow = engineCard.Flow.Buttons(new AvControl.Spec("APPLY MAP", ApplyPlaneTune, AvButtonStyle.Primary, AvIcon.CircleCheck));
        planeApplyTune = applyRow.Controls[0];
        planeApplyTune.Help = "Send the selected engine map to the host. It can only be applied while landed.";
        planeTuneState = engineCard.Flow.Add(new AvNote(engineCard.Flow.Content, AvTextRole.ProseSmall) { MinHeight = 14f, StretchText = true });
        planeTuneState.Set("Enter an aircraft to select an engine map.");
        p.Row(planeDamage, engineCard);

        planeFlightTop = Live(AvStatRow.AddTo(p, "TRUE AIRSPEED", "GROUND SPEED", "ALTITUDE MSL"));
        planeFlightBottom = Live(AvStatRow.AddTo(p, "VERTICAL SPEED", "HEADING", "G LOAD"));

        planeSystems = p.Add(Live(new AvStatRow(p.Content, "GEAR", "ASSIST", "CMS", "WARNING")));
        planeSystems.SetHelp(0, "SYSTEMS: GEAR is the landing gear, ASSIST the flight-assist mode, CMS the active countermeasure and its stock, WARNING the missiles the warning receiver is tracking.");

        planeStoresSection = Live(p.Section(AvIcon.Stack2, "STORES LIST", null));
        planeSelected = p.Add(Live(new AvRow(p.Content)));
        planeSelected.Set("NO STATION SELECTED", "", "", AvState.Inert);
        planeSelected.Help = "The weapon station your trigger is armed on, with its ammunition.";
        for (int i = 0; i < PlaneStoreRows; i++) planeStores[i] = Live(new AvRow(p.Content));
        p.Row(planeStores[0], planeStores[1]);
        p.Row(planeStores[2], planeStores[3]);
        planeStorePager = p.Add(Live(new AvButtons(p.Content, new[]
        {
            new AvControl.Spec("PREVIOUS", () => planeStorePage = Math.Max(0, planeStorePage - 1), AvButtonStyle.Quiet, AvIcon.ChevronLeft),
            new AvControl.Spec("NEXT", () => { int count = CurrentPlaneStoreCount(); if ((planeStorePage + 1) * PlaneStoreRows < count) planeStorePage++; }, AvButtonStyle.Quiet, AvIcon.ChevronRight, true),
        })));
        planePreviousStores = planeStorePager.Controls[0]; planeNextStores = planeStorePager.Controls[1];
        planePreviousStores.Help = "Show earlier weapon stations."; planeNextStores.Help = "Show later weapon stations.";

        planeFaultSection = Live(p.Section(AvIcon.AlertTriangle, "DISCREPANCIES", null));
        for (int i = 0; i < PlaneFaultRows; i++) planeFaults[i] = Live(new AvKeyValueRow(p.Content, "", withMeter: true, height: 28f));
        p.Row(planeFaults[0], planeFaults[1]); p.Row(planeFaults[2], planeFaults[3]);
        planeLive = true; SetPlaneLive(false);
    }

    private void RefreshPlanePage()
    {
        if (planeIdentity == null) return;
        bool progOn = MissionProfile.AllowsModule("progression") &&
            (WingSettings.Instance == null || WingSettings.Instance.ProgressionEnabled.Value);
        planeSection.SetShown(progOn);
        if (!progOn)
        {
            planeDamage.Clear();
            planeTuneAircraft = null;
            planeTuneMode = -1;
            SetPlaneLive(false);
            planeEmpty.SetShown(false);
            return;
        }
        Aircraft aircraft = GameManager.GetLocalPlayer<Player>(out Player local) && local != null ? local.Aircraft : null;
        if (aircraft == null)
        {
            planeSection.SetCaption(PlaneNoAircraft); planeStorePage = 0;
            planePreviousStores.Interactable = planeNextStores.Interactable = false;
            planeDamage.Clear(); planeTuneAircraft = null; planeTuneMode = -1;
            planeTuneName.Set("NO AIRCRAFT"); planeTuneState.Set("Enter an aircraft to select an engine map.");
            planeApplyTune.Interactable = false; SetPlaneLive(false); planeEmpty.SetShown(true);
            return;
        }
        SetPlaneLive(true);
        string model = aircraft.definition != null ? aircraft.definition.unitName : aircraft.unitName;
        bool disabled = aircraft.disabled;
        float fuel = AircraftReadout.Fuel(aircraft);
        ControlInputs inputs = aircraft.GetInputs();
        planeIdentity.Set(string.IsNullOrEmpty(model) ? "AIRCRAFT" : model.ToUpperInvariant(),
            disabled ? "DISABLED" : aircraft.HasEjected() ? "PILOT EJECTED" : aircraft.IsLanded() ? "ON GROUND" : "AIRBORNE",
            disabled ? AvState.Danger : aircraft.IsLanded() ? AvState.Info : AvState.Ready,
            fuel, inputs != null ? Mathf.Clamp01(inputs.throttle) : (float?)null);
        planeDamage.Refresh(aircraft);
        RefreshPlaneTune(aircraft);

        Vector3 velocity = aircraft.rb != null ? aircraft.rb.velocity : Vector3.zero, airVelocity = velocity - aircraft.GetWindVelocity();
        planeFlightTop.Set(0, aircraft.rb != null ? UnitConverter.SpeedReading(airVelocity.magnitude) : "—", state: AvState.Inert);
        planeFlightTop.Set(1, aircraft.rb != null ? UnitConverter.SpeedReading(new Vector2(velocity.x, velocity.z).magnitude) : "—", state: AvState.Inert);
        planeFlightTop.Set(2, UnitConverter.AltitudeReading((float)aircraft.transform.GlobalPosition().y), state: AvState.Inert);
        planeFlightBottom.Set(0, aircraft.rb != null ? UnitConverter.ClimbRateReading(velocity.y) : "—", state: AvState.Inert);
        int heading = Mathf.RoundToInt(Mathf.Repeat(aircraft.transform.eulerAngles.y, 360f));
        if (heading != lastPlaneHeading || planeHeadingText == null) { lastPlaneHeading = heading; planeHeadingText = AvNum.Thousands(heading) + "°"; }
        planeFlightBottom.Set(1, planeHeadingText, state: AvState.Inert);
        float load = AircraftReadout.LoadFactor(aircraft);
        int loadTenths = Mathf.RoundToInt(load * 10f);
        if (loadTenths != lastPlaneG || planeGText == null) { lastPlaneG = loadTenths; planeGText = AvNum.Fixed(load, 1) + " G"; }
        planeFlightBottom.Set(2, planeGText, state: AvState.Inert);

        planeSystems.Set(SystemGear, aircraft.gearDeployed ? "DOWN" : "UP", state: AvState.Inert);
        planeSystems.Set(SystemAssist, aircraft.flightAssist ? "ON" : "OFF", state: AvState.Inert);
        Countermeasure countermeasure = AircraftReadout.ActiveCountermeasure(aircraft);
        planeSystems.Set(SystemCountermeasure, countermeasure != null ? AvNum.Thousands(countermeasure.ammo) + " READY" : "NONE", state: AvState.Inert);
        MissileWarning warning = aircraft.GetMissileWarningSystem();
        int inbound = warning != null && warning.knownMissiles != null ? warning.knownMissiles.Count : 0;
        planeSystems.Set(SystemWarning, inbound > 0 ? AvNum.Thousands(inbound) + " TRACKED" : "CLEAR", state: inbound > 0 ? AvState.Danger : AvState.Ready);

        WeaponManager manager = aircraft.weaponManager;
        WeaponStation selected = manager != null ? manager.currentWeaponStation : null;
        WeaponInfo selectedInfo = selected != null ? selected.WeaponInfo : null;
        planeSelected.Set(selectedInfo != null ? "SELECTED · " + (string.IsNullOrEmpty(selectedInfo.shortName) ? selectedInfo.weaponName : selectedInfo.shortName) : "NO STATION SELECTED",
            "", selectedInfo != null ? selected.GetAmmoReadout() : "", selectedInfo != null ? AvState.Info : AvState.Inert);
        List<WeaponStation> stations = aircraft.weaponStations;
        int count = stations != null ? stations.Count : 0;
        planeStorePage = Mathf.Clamp(planeStorePage, 0, count == 0 ? 0 : (count - 1) / PlaneStoreRows);
        int first = planeStorePage * PlaneStoreRows;
        for (int i = 0; i < PlaneStoreRows; i++)
        {
            int index = first + i;
            WeaponStation station = index < count ? stations[index] : null;
            WeaponInfo info = station != null ? station.WeaponInfo : null;
            string name = info != null ? (string.IsNullOrEmpty(info.shortName) ? info.weaponName : info.shortName) : "EMPTY";
            planeStores[i].SetShown(index < count);
            if (index < count)
                planeStores[i].Set(AvNum.Thousands(index + 1) + "  " + name, station == selected ? "SELECTED" : "", station.GetAmmoReadout(),
                    station == selected ? AvState.Info : AvState.Inert);
        }
        planeStoresSection.SetCaption(count == 0 ? "NO STATIONS" : AvNum.Thousands(first + 1) + "–" + AvNum.Thousands(Mathf.Min(first + PlaneStoreRows, count)) + " OF " + AvNum.Thousands(count));
        planeStorePager.SetShown(count > PlaneStoreRows);
        planePreviousStores.Interactable = planeStorePage > 0;
        planeNextStores.Interactable = first + PlaneStoreRows < count;

        Array.Clear(planeWorstParts, 0, planeWorstParts.Length);
        List<UnitPart> parts = aircraft.partLookup;
        if (parts != null)
            for (int i = 0, limit = Mathf.Min(parts.Count, 128); i < limit; i++)
            {
                UnitPart part = parts[i];
                if (part == null || part.gameObject == null) continue;
                float condition = PartCondition(part);
                if (float.IsNaN(condition)) continue;
                for (int slot = 0; slot < PlaneFaultRows; slot++)
                {
                    UnitPart prior = planeWorstParts[slot];
                    if (prior != null && PartCondition(prior) <= condition) continue;
                    for (int shift = PlaneFaultRows - 1; shift > slot; shift--) planeWorstParts[shift] = planeWorstParts[shift - 1];
                    planeWorstParts[slot] = part;
                    break;
                }
            }
        bool damaged = false;
        for (int i = 0; i < PlaneFaultRows; i++)
        {
            PaintPlanePart(i, planeWorstParts[i]);
            damaged |= planeWorstParts[i] != null && PartCondition(planeWorstParts[i]) < .995f;
        }
        planeFaultSection.SetCaption(damaged ? "FOUR LOWEST PARTS" : "NONE FOUND");
        planeSection.SetCaption(inbound > 0 ? "CREW CHIEF · MISSILE WARNING, CHECK DEFENSIVE SYSTEMS"
            : fuel <= .15f ? "CREW CHIEF · LOW FUEL, CHECK DIVERT OPTIONS"
            : damaged ? "CREW CHIEF · AIRFRAME DAMAGE, INSPECT BEFORE NEXT SORTIE" : "CREW CHIEF · AIRCRAFT SERVICEABLE");
    }

    private void PaintPlanePart(int row, UnitPart part)
    {
        planeFaults[row].SetShown(part != null);
        if (part == null) { cachedFaultParts[row] = null; cachedFaultPct[row] = int.MinValue; return; }
        float condition = PartCondition(part);
        bool detached = part.IsDetached();
        int pctKey = detached ? -1 : Mathf.RoundToInt(condition * 100f);
        if (cachedFaultParts[row] == part && cachedFaultPct[row] == pctKey) return;
        cachedFaultParts[row] = part; cachedFaultPct[row] = pctKey;
        string name = part.gameObject.name.Replace('_', ' ').Replace('-', ' ').ToUpperInvariant();
        if (name.Length > 18) name = name.Substring(0, 18);
        AvState state = detached || condition < .25f ? AvState.Danger : condition < .995f ? AvState.Caution : AvState.Ready;
        string pct = detached ? "LOST" : AvNum.Percent(condition);
        planeFaults[row].Set(name, pct, state, condition);
        planeFaults[row].Help = part.gameObject.name.Replace('_', ' ').Replace('-', ' ') + ": " +
            (detached ? "torn off the airframe." : pct + " condition. The four lowest parts are listed; the damage art above shows where.");
    }

    internal static float PartCondition(UnitPart part)
    {
        if (part == null) return float.NaN;
        if (part.IsDetached()) return 0f;
        float value = part.hitPoints / 100f;
        return float.IsNaN(value) || float.IsInfinity(value) ? float.NaN : Mathf.Clamp01(value);
    }

    private int CurrentPlaneStoreCount() =>
        GameManager.GetLocalPlayer<Player>(out Player local) && local != null && local.Aircraft != null ? local.Aircraft.weaponStations?.Count ?? 0 : 0;

    private void RefreshPlaneTune(Aircraft aircraft)
    {
        if (aircraft != planeTuneAircraft) { planeTuneAircraft = aircraft; planeTuneMode = progression.TuneFor(aircraft); }
        planeTuneName.Set(planeTuneMode == PlaneEngineMap.Range ? "RANGE" : "STOCK");
        planeTuneSegmented.Refresh();
        bool landed = aircraft.IsLanded() && !aircraft.disabled, applied = progression.TuneFor(aircraft) == planeTuneMode;
        string effect = planeTuneMode == PlaneEngineMap.Range ? "10% less fuel; 85% throttle ceiling." : "Full throttle; normal fuel draw.";
        string state = (applied ? "ACTIVE · " : landed ? "SELECTED · " : "LAND TO APPLY · ") + effect;
        if (aircraft.persistentID.Id == progression.TuneFeedbackAircraft && Time.unscaledTime < progression.TuneFeedbackUntil)
            state = progression.TuneFeedback;
        planeTuneState.Set(state);
        planeApplyTune.Interactable = landed && !applied;
    }

    private void SelectPlaneTune(byte mode)
    {
        if (planeTuneAircraft == null || !PlaneEngineMap.IsDefined(mode)) return;
        planeTuneMode = mode; RefreshPlaneTune(planeTuneAircraft);
    }

    private void ApplyPlaneTune()
    {
        Aircraft aircraft = planeTuneAircraft;
        if (aircraft == null || !aircraft.IsLanded() || !PlaneEngineMap.IsDefined((byte)planeTuneMode)) return;
        planeTuneState.Set("ENGINE MAP REQUEST SENT TO HOST");
        progression.RequestTune(aircraft, planeTuneMode);
    }

    private sealed class PlaneHero : AvPart
    {
        private const float CardH = 100f, Pad = 12f;
        private readonly AvFrame frame;
        private readonly TMP_Text tag, name, fuelKey, fuelValue, throttleKey, throttleValue;
        private readonly AvGaugeGraphic fuelBar, throttleBar;
        private readonly AvChip stateChip;
        private float fuel, throttle;
        private int lastFuelPct = int.MinValue, lastThrottlePct = int.MinValue;
        private bool lastFuelLow;

        public PlaneHero(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "PlaneHero");
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f)); AvLay.Fill(frame.rectTransform);
            frame.Bracket = 6f;
            tag = AvText.Make(Rect, "Tag", AvTextRole.Micro, "AIRCRAFT STATUS CARD · FORM 781-A"); AvText.Fit(tag, false);
            name = AvText.Make(Rect, "Name", AvTextRole.Title); AvText.Fit(name, false);
            stateChip = new AvChip(Rect);
            fuelKey = AvText.Make(Rect, "FuelKey", AvTextRole.Micro, "FUEL STATE");
            fuelValue = AvText.Make(Rect, "FuelValue", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight); AvText.Fit(fuelValue, false);
            throttleKey = AvText.Make(Rect, "ThrottleKey", AvTextRole.Micro, "THROTTLE");
            throttleValue = AvText.Make(Rect, "ThrottleValue", AvTextRole.DataStrong, "", TextAlignmentOptions.MidlineRight); AvText.Fit(throttleValue, false);
            fuelBar = SqdTone.MakeBar(Rect, "Fuel"); throttleBar = SqdTone.MakeBar(Rect, "Throttle");
            Restyle();
        }

        public void Set(string airframe, string stateWord, AvState st, float fuelFraction, float? throttleFraction)
        {
            AvBind.Text(name, airframe);
            stateChip.Set(stateWord, st);
            fuel = fuelFraction; throttle = throttleFraction ?? 0f;
            int fuelPct = Mathf.RoundToInt(Mathf.Clamp01(fuelFraction) * 100f);
            if (fuelPct != lastFuelPct) { lastFuelPct = fuelPct; AvBind.Text(fuelValue, AvNum.Percent(fuelFraction)); }
            int throttlePct = throttleFraction.HasValue ? Mathf.RoundToInt(Mathf.Clamp01(throttleFraction.Value) * 100f) : -1;
            if (throttlePct != lastThrottlePct) { lastThrottlePct = throttlePct; AvBind.Text(throttleValue, throttleFraction.HasValue ? AvNum.Percent(throttleFraction.Value) : "—"); }
            bool fuelLow = fuel <= .15f;
            if (fuelLow != lastFuelLow) { lastFuelLow = fuelLow; SqdTone.SetBar(fuelBar, fuel, SqdTone.Rail(fuelLow ? AvState.Caution : AvState.Info)); }
            else fuelBar.Value = fuel;
            throttleBar.Value = throttle;
        }

        public override float Measure(float width) => CardH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            AvBind.Place(tag.rectTransform, Pad, 6f, s.W - 2f * Pad, 14f);
            AvBind.Place(name.rectTransform, Pad, 20f, s.W - 2f * Pad - 118f, 26f);
            stateChip.Place(new AvSlot(s.W - Pad - 108f, 24f, 108f, AvGridTokens.ChipStrip));
            const float keyW = 88f, valueW = 56f;
            float barX = Pad + keyW, barW = s.W - 2f * Pad - keyW - valueW - 8f;
            AvBind.Place(fuelKey.rectTransform, Pad, 52f, keyW, 16f); AvBind.Place(fuelBar.rectTransform, barX, 58f, barW, 5f); AvBind.Place(fuelValue.rectTransform, s.W - Pad - valueW, 50f, valueW, 20f);
            AvBind.Place(throttleKey.rectTransform, Pad, 74f, keyW, 16f); AvBind.Place(throttleBar.rectTransform, barX, 80f, barW, 5f); AvBind.Place(throttleValue.rectTransform, s.W - Pad - valueW, 72f, valueW, 20f);
        }

        public override void Restyle()
        {
            frame.PaintCard("card raised", AvTheme.SurfaceRaised, AvTheme.Frame);
            frame.BracketColor = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
            AvBind.Color(name, AvStyleHost.FuiInk("title", AvTheme.TextPrimary));
            Color muted = AvInk.Muted;
            AvBind.Color(tag, muted); AvBind.Color(fuelKey, muted); AvBind.Color(throttleKey, muted);
            Color ink = AvInk.Ink;
            AvBind.Color(fuelValue, ink); AvBind.Color(throttleValue, ink);
            stateChip.Restyle();
            lastFuelLow = fuel <= .15f;
            SqdTone.SetBar(fuelBar, fuel, SqdTone.Rail(lastFuelLow ? AvState.Caution : AvState.Info));
            SqdTone.SetBar(throttleBar, throttle, SqdTone.Rail(AvState.Info));
        }
    }

    private sealed class PlaneDamagePart : AvPart
    {
        private readonly AvFrame frame;
        private readonly RectTransform host;
        private readonly TMP_Text state;
        private PlaneNativeDamageView view;
        private bool lastAvailable;

        public PlaneDamagePart(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "Damage");
            frame = AvFrame.Add(Rect, "Frame", AvChamfer.Diagonal(6f)); AvLay.Fill(frame.rectTransform);
            host = AvLay.Child(Rect, "Host");
            state = AvText.Make(Rect, "State", AvTextRole.Micro, "NO AIRCRAFT", TextAlignmentOptions.Center);
            Restyle();
        }

        public void Refresh(Aircraft aircraft)
        {
            if (view == null) return;
            view.Refresh(aircraft);
            AvBind.Text(state, view.Available ? "DAMAGE DIAGRAM · LIVE" : "DIAGRAM UNAVAILABLE");
            if (view.Available != lastAvailable) { lastAvailable = view.Available; PlaceState(); }
        }

        public void Clear() { view?.Clear(); AvBind.Text(state, "NO AIRCRAFT"); if (lastAvailable) { lastAvailable = false; PlaceState(); } }
        public override float Measure(float width) => 170f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            float hostH = s.H - 24f;
            AvLay.Place(host, 4f, 4f, s.W - 8f, hostH);
            PlaceState();
            if (view == null) view = new PlaneNativeDamageView(host, new Rect(0f, 0f, s.W - 8f, hostH));
        }

        private void PlaceState()
        {
            var r = Rect.rect;
            AvLay.Place(state.rectTransform, 4f, lastAvailable ? r.height - 18f : (r.height - 16f) * 0.5f, r.width - 8f, 16f);
        }

        public override void Restyle()
        {
            frame.PaintCard("card inert", AvTheme.SurfaceInert, AvTheme.Hairline);
            state.color = AvStyleHost.FuiInk("section-caption", AvTheme.Dim);
        }
    }
}
