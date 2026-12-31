using System;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Full-screen overlay of a scripted scenario: title cards, typed-out radio dialogue with callsign, hints, countdown clock,
/// two-way reply choice, videos and the fade.
/// </summary>
internal sealed class ScenarioStageView : MonoBehaviour
{
    private const int SortingOrder = 30004;
    private const float TypeCharsPerSecond = 60f, PlateWidth = 1040f, PlatePad = 24f, HintWidth = 780f;
    private const float ReplyWidth = 1040f, ReplyPad = 24f;
    private static readonly Color PeacemakerTone = new Color(0.36f, 0.64f, 1f, 1f);

    private Canvas canvas;
    private RectTransform root;
    private Image fade, band, plate, plateAccent, hintPlate, hintAccent;
    private TextMeshProUGUI cardTitle, cardText, callsign, role, line, hint;
    private RectTransform dialogue, hintBox;

    private float flash = -100f;
    private float cardFrom, cardUntil = -1f, lineFrom, lineUntil = -1f, hintFrom, hintUntil = -1f;

    private VideoPlayer video;
    private RenderTexture videoTexture;
    private RawImage videoImage;
    private Image videoBack;
    private TextMeshProUGUI videoSkip;

    private RectTransform clockBox;
    private Image clockPlate;
    private TextMeshProUGUI clockLabel, clockDigits;
    private float clockEnds = -1f;
    private int lastClockTenths = -1;
    private ulong clockHash;

    private RectTransform replyBox;
    private Image replyPlate, replyPeacemakerBar, replyProfiteerBar, replyTimer;
    private TextMeshProUGUI replyPrompt, replyPeacemaker, replyProfiteer;
    private float replyFrom, replyUntil = -1f;

    internal bool VideoPlaying { get; private set; }
    private bool CombatShown => clockEnds >= 0f;
    private bool ReplyShown => replyUntil >= 0f;

    internal static ScenarioStageView Create(Transform owner)
    {
        var go = new GameObject("BoscaliSummer.ScenarioStage", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(owner, false);
        var view = go.AddComponent<ScenarioStageView>();
        view.Build();
        return view;
    }

    private void Build()
    {
        canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = SortingOrder;
        var scaler = GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        root = (RectTransform)transform;

        band = AvLay.Solid(root, "CardBand", Color.clear);
        Anchor(band.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(0f, 250f));
        cardTitle = Text(root, "CardTitle", AvTextRole.Headline, 76f, TextAlignmentOptions.Center, false);
        cardTitle.characterSpacing = 14f;
        Anchor(cardTitle.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 34f), new Vector2(-240f, 100f));
        cardText = Text(root, "CardText", AvTextRole.Prose, 28f, TextAlignmentOptions.Center, true);
        Anchor(cardText.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -52f), new Vector2(-420f, 80f));

        dialogue = AvLay.Child(root, "Transmission");
        Anchor(dialogue, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(PlateWidth, 120f));
        plate = AvLay.Solid(dialogue, "Plate", Color.clear);
        AvLay.Fill(plate.rectTransform);
        plateAccent = AvLay.Solid(dialogue, "Accent", Color.clear);
        Anchor(plateAccent.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(5f, 0f));
        callsign = Text(dialogue, "Callsign", AvTextRole.Head, 22f, TextAlignmentOptions.TopLeft, false);
        Anchor(callsign.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(PlatePad, -12f), new Vector2(-2f * PlatePad, 28f));
        role = Text(dialogue, "Role", AvTextRole.Label, 15f, TextAlignmentOptions.TopRight, false);
        Anchor(role.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-PlatePad, -16f), new Vector2(-2f * PlatePad, 22f));
        line = Text(dialogue, "Line", AvTextRole.Prose, 25f, TextAlignmentOptions.TopLeft, true);
        Anchor(line.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(PlatePad, -46f), new Vector2(-2f * PlatePad, -62f));

        hintBox = AvLay.Child(root, "Hint");
        Anchor(hintBox, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -176f), new Vector2(HintWidth, 44f));
        hintPlate = AvLay.Solid(hintBox, "Plate", Color.clear);
        AvLay.Fill(hintPlate.rectTransform);
        hintAccent = AvLay.Solid(hintBox, "Accent", Color.clear);
        Anchor(hintAccent.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(4f, 0f));
        hint = Text(hintBox, "Text", AvTextRole.Prose, 20f, TextAlignmentOptions.TopLeft, true);
        Anchor(hint.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(18f, -10f), new Vector2(-36f, -20f));

        fade = AvLay.Solid(root, "Fade", Color.clear);
        AvLay.Fill(fade.rectTransform);
        Paint();
    }

    private static TextMeshProUGUI Text(RectTransform parent, string name, AvTextRole textRole, float size, TextAlignmentOptions align, bool wrap)
    {
        TextMeshProUGUI text = AvText.Make(parent, name, textRole, "", align, wrap);
        AvText.Size(text, size);
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private static void Anchor(RectTransform rect, Vector2 min, Vector2 max, Vector2 pivot, Vector2 position, Vector2 size)
    {
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    internal void Say(string who, string whoRole, Color tint, string words, float seconds)
    {
        AvBind.Text(callsign, who ?? "");
        AvBind.Color(callsign, tint);
        AvBind.Text(role, whoRole ?? "");
        AvBind.Text(line, words ?? "");
        line.maxVisibleCharacters = 0;
        AvBind.Color(plateAccent, tint);
        float height = 46f + Mathf.Ceil(line.GetPreferredValues(line.text, PlateWidth - 2f * PlatePad, 0f).y) + 18f;
        dialogue.sizeDelta = new Vector2(PlateWidth, Mathf.Max(96f, height));
        lineFrom = Time.time;
        lineUntil = lineFrom + seconds;
    }

    internal void HideDialogue()
    {
        lineUntil = -1f;
        Paint();
    }

    internal void Card(string title, string words, float seconds)
    {
        AvBind.Text(cardTitle, title ?? "");
        AvBind.Text(cardText, words ?? "");

        cardText.rectTransform.anchoredPosition = new Vector2(0f, string.IsNullOrEmpty(title) ? 0f : -52f);
        cardFrom = Time.time;
        cardUntil = cardFrom + seconds;
    }

    internal void Hint(string words, float seconds)
    {
        AvBind.Text(hint, words ?? "");
        float height = Mathf.Ceil(hint.GetPreferredValues(hint.text, HintWidth - 36f, 0f).y) + 20f;
        hintBox.sizeDelta = new Vector2(HintWidth, Mathf.Max(44f, height));
        hintFrom = Time.time;
        hintUntil = hintFrom + seconds;
    }

    internal void Countdown(string label, float endsAt)
    {
        if (label == null) { clockEnds = -1f; lastClockTenths = -1; clockHash = 0UL; return; }
        BuildCombat();
        AvBind.Text(clockLabel, label.ToUpperInvariant());
        lastClockTenths = -1;
        clockHash = 0UL;
        clockEnds = endsAt;
    }

    internal void Reply(string prompt, string peacemaker, string profiteer, float from, float until)
    {
        if (peacemaker == null) { replyUntil = -1f; Paint(); return; }
        BuildReply();
        AvBind.Text(replyPrompt, prompt ?? "");
        replyPeacemaker.text = "[Y]  PEACEMAKER   " + peacemaker;
        replyProfiteer.text = "[N]  PROFITEER   " + profiteer;
        float width = ReplyWidth - 2f * ReplyPad;
        float promptHeight = string.IsNullOrEmpty(prompt) ? 0f : Mathf.Ceil(replyPrompt.GetPreferredValues(prompt, width, 0f).y) + 10f;
        float peacemakerHeight = Mathf.Ceil(replyPeacemaker.GetPreferredValues(replyPeacemaker.text, width - 12f, 0f).y) + 14f;
        float profiteerHeight = Mathf.Ceil(replyProfiteer.GetPreferredValues(replyProfiteer.text, width - 12f, 0f).y) + 14f;
        replyBox.sizeDelta = new Vector2(ReplyWidth, 20f + promptHeight + peacemakerHeight + profiteerHeight + 14f);
        Anchor(replyPrompt.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad, -12f), new Vector2(-2f * ReplyPad, promptHeight));
        Anchor(replyPeacemaker.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad + 12f, -12f - promptHeight), new Vector2(-2f * ReplyPad - 12f, peacemakerHeight));
        Anchor(replyPeacemakerBar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad, -12f - promptHeight), new Vector2(4f, peacemakerHeight));
        Anchor(replyProfiteer.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad + 12f, -12f - promptHeight - peacemakerHeight), new Vector2(-2f * ReplyPad - 12f, profiteerHeight));
        Anchor(replyProfiteerBar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(ReplyPad, -12f - promptHeight - peacemakerHeight), new Vector2(4f, profiteerHeight));
        replyFrom = from;
        replyUntil = until;
        Paint();
    }

    internal void PlayVideo(string path, Action<string> failed)
    {
        if (video == null)
        {
            videoBack = AvLay.Solid(root, "VideoBack", Color.black);
            AvLay.Fill(videoBack.rectTransform);
            videoTexture = new RenderTexture(1920, 1080, 0) { name = "ScenarioVideo" };
            var holder = new GameObject("Video", typeof(RectTransform), typeof(CanvasRenderer));
            holder.transform.SetParent(root, false);
            videoImage = holder.AddComponent<RawImage>();
            videoImage.raycastTarget = false;
            videoImage.texture = videoTexture;
            AvLay.Fill(videoImage.rectTransform);
            AspectRatioFitter fitter = holder.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 16f / 9f;
            videoSkip = AvText.Make(root, "VideoSkip", AvTextRole.Label, MfdStrings.Overlays.VideoSkip, TextAlignmentOptions.Right, false);
            AvText.Size(videoSkip, 14f);
            videoSkip.raycastTarget = false;
            videoSkip.color = Color.white.WithAlpha(0.45f);
            RectTransform skip = videoSkip.rectTransform;
            skip.anchorMin = skip.anchorMax = skip.pivot = new Vector2(1f, 0f);
            skip.anchoredPosition = new Vector2(-40f, 14f);
            skip.sizeDelta = new Vector2(320f, 24f);
            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.source = VideoSource.Url;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.targetTexture = videoTexture;
            video.audioOutputMode = VideoAudioOutputMode.Direct;
            video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            video.skipOnDrop = true;
            video.loopPointReached += _ => StopVideo();
            video.errorReceived += (_, why) => { failed?.Invoke(why); StopVideo(); };
        }
        if (videoTexture == null)
        {
            videoTexture = new RenderTexture(1920, 1080, 0) { name = "ScenarioVideo" };
            videoImage.texture = videoTexture;
            video.targetTexture = videoTexture;
        }
        RenderTexture was = RenderTexture.active;
        try
        {
            RenderTexture.active = videoTexture;
            GL.Clear(false, true, Color.black);
        }
        finally
        {
            RenderTexture.active = was;
        }
        VideoPlaying = true;
        fade.transform.SetAsLastSibling();
        video.url = path;
        video.Play();
        Paint();
    }

    internal void StopVideo()
    {
        if (!VideoPlaying) return;
        VideoPlaying = false;
        if (video != null) video.Stop();
        ReleaseVideoTexture();
        Dip();
    }

    private void ReleaseVideoTexture()
    {
        if (video != null) video.targetTexture = null;
        if (videoImage != null) videoImage.texture = null;
        if (videoTexture == null) return;
        videoTexture.Release();
        Destroy(videoTexture);
        videoTexture = null;
    }

    internal void Dip() => flash = Time.unscaledTime;

    private void Update() => Paint();

    private void Paint()
    {
        float real = Time.unscaledTime, game = Time.time;
        if (!VideoPlaying && !CombatShown && !ReplyShown && cardUntil < 0f && lineUntil < 0f && hintUntil < 0f &&
            real - flash > 0.9f && !canvas.enabled)
            return;
        float dip = 1f - Mathf.Clamp01((real - flash) / 0.9f);
        float cardAlpha = Window(game, cardFrom, cardUntil, 0.5f);
        float lineAlpha = Window(game, lineFrom, lineUntil, 0.25f);
        float hintAlpha = Window(game, hintFrom, hintUntil, 0.4f);

        if (videoBack != null && videoBack.enabled != VideoPlaying) videoBack.enabled = videoImage.enabled = videoSkip.enabled = VideoPlaying;
        bool any = VideoPlaying || dip > 0.001f || cardAlpha > 0.001f || lineAlpha > 0.001f || hintAlpha > 0.001f || CombatShown || ReplyShown;
        if (canvas.enabled != any) canvas.enabled = any;
        if (!any) return;

        AvBind.Color(fade, new Color(0f, 0f, 0f, dip));

        AvBind.Color(band, Color.black.WithAlpha(0.62f * cardAlpha));
        AvBind.Color(cardTitle, Color.white.WithAlpha(cardAlpha));
        AvBind.Color(cardText, AvTheme.TextPrimary.WithAlpha(cardAlpha));

        AvBind.Color(plate, AvTheme.Ground.WithAlpha(0.86f * lineAlpha));
        AvBind.Alpha(plateAccent, lineAlpha);
        AvBind.Alpha(callsign, lineAlpha);
        AvBind.Color(role, AvTheme.Dim.WithAlpha(lineAlpha));
        AvBind.Color(line, AvTheme.TextPrimary.WithAlpha(lineAlpha));
        if (lineAlpha > 0f)
        {
            int visible = (int)((game - lineFrom) * TypeCharsPerSecond);
            if (line.maxVisibleCharacters != visible) line.maxVisibleCharacters = visible;
        }

        AvBind.Color(hintPlate, AvTheme.Ground.WithAlpha(0.8f * hintAlpha));
        AvBind.Color(hintAccent, AvTheme.Warning.WithAlpha(hintAlpha));
        AvBind.Color(hint, AvTheme.TextPrimary.WithAlpha(hintAlpha));
        PaintCombat(game, real);
        PaintReply(game);
    }

    private void BuildCombat()
    {
        if (clockBox != null) return;
        clockBox = AvLay.Child(root, "Countdown");
        Anchor(clockBox, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(300f, 82f));
        clockPlate = AvLay.Solid(clockBox, "Plate", Color.clear);
        AvLay.Fill(clockPlate.rectTransform);
        clockLabel = Text(clockBox, "Label", AvTextRole.Label, 15f, TextAlignmentOptions.Top, false);
        clockLabel.characterSpacing = 6f;
        Anchor(clockLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(0f, 20f));
        clockDigits = Text(clockBox, "Digits", AvTextRole.DataStrong, 44f, TextAlignmentOptions.Bottom, false);
        Anchor(clockDigits.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(0f, 52f));
        lastClockTenths = -1;
        clockHash = 0UL;
    }

    private void PaintCombat(float game, float real)
    {
        if (clockBox == null) return;
        float clockAlpha = clockEnds >= 0f ? 1f : 0f;
        float left = Mathf.Max(0f, clockEnds - game);
        Color tone = left < 30f ? AvTheme.Hostile : AvTheme.Warning;

        float blink = left < 10f && Mathf.Repeat(real * 2f, 1f) > 0.6f ? 0.35f : 1f;
        AvBind.Color(clockPlate, AvTheme.Ground.WithAlpha(0.72f * clockAlpha));
        AvBind.Color(clockLabel, AvTheme.Dim.WithAlpha(clockAlpha));
        AvBind.Color(clockDigits, tone.WithAlpha(clockAlpha * blink));
        if (clockAlpha > 0f)
        {
            int tenths = Mathf.Max(0, AvBindMath.QuantizeTenths(left));
            if (tenths != lastClockTenths)
            {
                lastClockTenths = tenths;
                int mins = tenths / 600;
                int secs = (tenths / 10) % 60;
                int rem = tenths % 10;
                using (var sb = ZString.CreateStringBuilder())
                {
                    sb.Append(mins, "00");
                    sb.Append(':');
                    sb.Append(secs, "00");
                    sb.Append('.');
                    sb.Append(rem);
                    AvZString.Set(clockDigits, sb.AsArraySegment(), ref clockHash);
                }
            }
        }
        else
        {
            lastClockTenths = -1;
            clockHash = 0UL;
        }
    }

    private void BuildReply()
    {
        if (replyBox != null) return;
        replyBox = AvLay.Child(root, "Reply");
        Anchor(replyBox, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(ReplyWidth, 160f));
        replyPlate = AvLay.Solid(replyBox, "Plate", Color.clear);
        AvLay.Fill(replyPlate.rectTransform);
        replyPrompt = Text(replyBox, "Prompt", AvTextRole.Label, 18f, TextAlignmentOptions.TopLeft, true);
        replyPeacemakerBar = AvLay.Solid(replyBox, "PeacemakerBar", Color.clear);
        replyPeacemaker = Text(replyBox, "Peacemaker", AvTextRole.Prose, 24f, TextAlignmentOptions.TopLeft, true);
        replyProfiteerBar = AvLay.Solid(replyBox, "ProfiteerBar", Color.clear);
        replyProfiteer = Text(replyBox, "Profiteer", AvTextRole.Prose, 24f, TextAlignmentOptions.TopLeft, true);
        replyTimer = AvLay.Solid(replyBox, "Timer", Color.clear);
        Anchor(replyTimer.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(ReplyPad, 8f), new Vector2(ReplyWidth - 2f * ReplyPad, 3f));
    }

    private void PaintReply(float game)
    {
        if (replyBox == null) return;
        float alpha = ReplyShown ? 1f : 0f;
        AvBind.Color(replyPlate, AvTheme.Ground.WithAlpha(0.88f * alpha));
        AvBind.Color(replyPrompt, AvTheme.Dim.WithAlpha(alpha));
        AvBind.Color(replyPeacemaker, PeacemakerTone.WithAlpha(alpha));
        AvBind.Color(replyPeacemakerBar, PeacemakerTone.WithAlpha(alpha));
        AvBind.Color(replyProfiteer, AvTheme.Hostile.WithAlpha(alpha));
        AvBind.Color(replyProfiteerBar, AvTheme.Hostile.WithAlpha(alpha));
        AvBind.Color(replyTimer, AvTheme.Dim.WithAlpha(0.5f * alpha));
        if (!ReplyShown) return;
        float share = Mathf.Clamp01((replyUntil - game) / Mathf.Max(0.01f, replyUntil - replyFrom));
        Vector2 size = new Vector2((ReplyWidth - 2f * ReplyPad) * share, 3f);
        if (replyTimer.rectTransform.sizeDelta != size) replyTimer.rectTransform.sizeDelta = size;
    }

    private void OnDestroy() => ReleaseVideoTexture();

    private static float Window(float now, float from, float until, float edge)
    {
        if (now < from || now > until) return 0f;
        return Mathf.Clamp01(Mathf.Min((now - from) / edge, (until - now) / edge));
    }
}
