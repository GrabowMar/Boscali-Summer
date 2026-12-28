using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain;
using BoscaliSummer.Features.Theater.Runtime;

namespace BoscaliSummer.Features.Theater.Presentation;

/// <summary>
/// Sleek Kit v2 Superevent alert banner: appears cleanly at top-center when a Super-tier
/// theater event triggers, showing poster art, title, modifier readout, live countdown bar,
/// and quick jump to FAC -> Politics. Zero bloated FX shaders.
/// </summary>
internal sealed class EventsAlertBanner : ITickRunner, ISceneService
{
    private const float Width = 500f;
    private const float Height = 82f;
    private const float TopOffset = 58f;
    private const float ThumbW = 92f;
    private const float ThumbH = 66f;
    private const int SortOrder = 26000;

    private EventsSettings settings;
    private GameObject canvasGo;
    private RectTransform root;
    private AvFrame frame;
    private Image thumbBack, progressTrack, progressFill;
    private RawImage thumb;
    private TMP_Text thumbGlyph, eyebrow, titleText, summaryText;
    private AvControl openBtn, closeBtn;

    private string lastAlertId = string.Empty;
    private int lastAlertStartedSec = int.MinValue;
    private float shownAt, duration = 20f;
    private bool showing;
    private AvState accent = AvState.Caution;
    private int lastStyleGen = -1;

    internal void Configure(EventsSettings eventsSettings) => settings = eventsSettings;

    public void ResetForScene()
    {
        Hide();
        lastAlertId = string.Empty;
        lastAlertStartedSec = int.MinValue;
        if (canvasGo != null) UnityEngine.Object.Destroy(canvasGo);
        canvasGo = null;
        root = null;
        frame = null;
    }

    public void Tick(float deltaTime)
    {
        if (Application.isBatchMode) return;
        if (settings != null && (!settings.Enabled.Value || !settings.AlertsEnabled.Value))
        {
            if (showing) Hide();
            return;
        }
        if (!MissionProfile.AllowsModule("events"))
        {
            if (showing) Hide();
            return;
        }

        CheckForNewSuperevent();

        if (!showing || root == null) return;
        if (AvStyleHost.FuiGeneration != lastStyleGen) Restyle();

        float elapsed = Time.unscaledTime - shownAt;
        if (elapsed >= duration)
        {
            Hide();
            return;
        }
        float left = Mathf.Clamp01(1f - elapsed / Mathf.Max(1f, duration));
        AvLay.Place(progressFill.rectTransform, 1f, Height - 3f, (Width - 2f) * left, 2f);
    }

    private void CheckForNewSuperevent()
    {
        if (!WarState.Available) return;
        WarWorldEventView ev = WarState.Snapshot.ActiveWorldEvent;
        if (!ev.Active || string.IsNullOrEmpty(ev.Id)) return;

        int startedSec = Mathf.RoundToInt(ev.StartedAt);
        if (startedSec == lastAlertStartedSec && string.Equals(ev.Id, lastAlertId, StringComparison.Ordinal)) return;

        lastAlertId = ev.Id;
        lastAlertStartedSec = startedSec;

        WarEventDef def = WarEventCatalog.Find(ev.Id);
        if (def == null || def.Tier != WarEventTier.Super)
            return;

        Show(ev, def);
    }

    private void Show(WarWorldEventView ev, WarEventDef def)
    {
        EnsureUi();
        if (root == null) return;

        bool pics = settings == null || settings.PicturesEnabled.Value;
        Sprite sprite = EventArt.Get(ev.PosterId, pics);
        bool hasArt = sprite != null && sprite.texture != null;
        thumb.texture = hasArt ? sprite.texture : null;
        thumb.enabled = hasArt;
        if (hasArt) thumb.uvRect = EventArt.CoverUv(sprite, ThumbW, ThumbH);
        AvBind.Active(thumbGlyph, !hasArt);
        if (!hasArt) AvIcons.Set(thumbGlyph, EventArt.IconFor(def.Category), 22f);

        WarSpineService spine = WarSpineService.Active;
        string target = spine != null ? spine.SideDisplayName(ev.TargetSide) : "All theater";
        AvText.Set(eyebrow, "THEATER SUPEREVENT · " + WarEventCatalog.CategoryLabel(def.Category) + " · " + target);
        AvText.Set(titleText, ev.Title.ToUpperInvariant());
        AvText.Set(summaryText, string.IsNullOrEmpty(ev.Summary) ? def.BuildSummary() : ev.Summary);

        accent = EventArt.AccentFor(def);
        duration = settings != null ? Mathf.Clamp(settings.AlertSeconds.Value, 8, 60) : 20f;
        shownAt = Time.unscaledTime;
        showing = true;
        canvasGo.SetActive(true);
        Restyle();
        AvUiSound.Play(AvUiCue.Caution);
    }

    private void Hide()
    {
        showing = false;
        if (canvasGo != null) canvasGo.SetActive(false);
    }

    private void OpenPolitics()
    {
        Hide();
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map != null && !DynamicMap.mapMaximized) map.Maximize();
        AvConsole.Open("FAC", MfdStrings.Chrome.FacTabPolitics);
    }

    private void EnsureUi()
    {
        if (canvasGo != null) return;

        canvasGo = new GameObject("BoscaliEventsAlert", typeof(RectTransform));
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortOrder;
        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGo.AddComponent<GraphicRaycaster>();

        root = AvLay.Child((RectTransform)canvasGo.transform, "Banner");
        root.anchorMin = root.anchorMax = new Vector2(0.5f, 1f);
        root.pivot = new Vector2(0.5f, 1f);
        root.anchoredPosition = new Vector2(0f, -TopOffset);
        root.sizeDelta = new Vector2(Width, Height);

        frame = AvFrame.Add(root, "Frame", AvChamfer.Diagonal(4f));
        frame.Stroke = 1f;
        frame.Bracket = 4f;
        AvLay.Fill(frame.rectTransform);

        thumbBack = AvLay.Solid(root, "ThumbBack", AvTheme.SurfaceSunken);
        AvLay.Place(thumbBack.rectTransform, 8f, 8f, ThumbW, ThumbH);
        var thumbGo = new GameObject("Thumb", typeof(RectTransform), typeof(CanvasRenderer));
        thumbGo.transform.SetParent(root, false);
        thumb = thumbGo.AddComponent<RawImage>();
        thumb.raycastTarget = false;
        AvLay.Place(thumb.rectTransform, 8f, 8f, ThumbW, ThumbH);
        thumbGlyph = AvIcons.Make(root, AvIcon.AlertTriangle, 22f, Color.white);
        AvLay.Place(thumbGlyph.rectTransform, 8f + (ThumbW - 22f) * 0.5f, 8f + (ThumbH - 22f) * 0.5f, 22f, 22f);

        float tx = 8f + ThumbW + 10f;
        float tw = Width - tx - 82f;
        eyebrow = AvText.Make(root, "Eyebrow", AvTextRole.Micro, string.Empty, TextAlignmentOptions.MidlineLeft, false);
        titleText = AvText.Make(root, "Title", AvTextRole.Title, string.Empty, TextAlignmentOptions.MidlineLeft, false);
        summaryText = AvText.Make(root, "Summary", AvTextRole.ProseSmall, string.Empty, TextAlignmentOptions.MidlineLeft, false);
        eyebrow.overflowMode = titleText.overflowMode = summaryText.overflowMode = TextOverflowModes.Ellipsis;
        AvLay.Place(eyebrow.rectTransform, tx, 8f, tw, 16f);
        AvLay.Place(titleText.rectTransform, tx, 24f, tw, 24f);
        AvLay.Place(summaryText.rectTransform, tx, 49f, tw, 20f);

        openBtn = AvControl.Make(root, new AvControl.Spec("FAC", OpenPolitics, AvButtonStyle.Quiet, AvIcon.Broadcast));
        openBtn.SingleLine();
        AvLay.Place(openBtn.Rect, Width - 74f, 44f, 66f, 24f);

        closeBtn = AvControl.Make(root, new AvControl.Spec("", Hide, AvButtonStyle.Quiet, AvIcon.X));
        AvLay.Place(closeBtn.Rect, Width - 34f, 8f, 26f, 24f);

        progressTrack = AvLay.Solid(root, "ProgTrack", AvTheme.Hairline);
        progressFill = AvLay.Solid(root, "ProgFill", Color.clear);
        AvLay.Place(progressTrack.rectTransform, 1f, Height - 3f, Width - 2f, 2f);
        AvLay.Place(progressFill.rectTransform, 1f, Height - 3f, Width - 2f, 2f);

        canvasGo.SetActive(false);
    }

    private void Restyle()
    {
        if (frame == null) return;
        lastStyleGen = AvStyleHost.FuiGeneration;
        Color acc = AvInk.State(accent);
        frame.Paint(AvInk.Ground.WithAlpha(0.95f), acc.WithAlpha(0.70f));
        frame.BracketColor = acc;
        frame.SetLeftBar(3f, acc);
        thumbBack.color = AvInk.Inert;
        thumbGlyph.color = acc;
        eyebrow.color = acc;
        titleText.color = AvInk.Ink;
        summaryText.color = AvInk.Dim;
        progressTrack.color = AvInk.Hairline.WithAlpha(0.45f);
        progressFill.color = acc;
        openBtn.Restyle();
        closeBtn.Restyle();
    }
}
