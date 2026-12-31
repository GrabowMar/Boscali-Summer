using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// Draws the scrolling THEATER WIRE news line above the big map, with a red pulse for urgent news and a pause under the
/// mouse; the headlines themselves are written elsewhere.
/// </summary>
internal static class MfdNewsTicker
{
    private const string RootName = "NOAvionics.NewsTicker";
    private const string ChromeName = "Chrome";
    private const string ViewportName = "Viewport";
    private const float MinimumBadgeWidth = 124f;
    private const float LoopGap = 64f;
    private const float DefaultSpeed = 45f;
    private const float UrgentFlashSeconds = 8f;
    private const float HeadlineHoldSeconds = 1.5f;
    private const float PageSeconds = 6f;

    private static CommandSettings settings;
    private static RectTransform root;
    private static RectTransform chrome;
    private static AvFrame backing;
    private static Image badgeDivider;
    private static RectTransform viewport;
    private static AvEdgeFade leftFade, rightFade;
    private static RectTransform contentA;
    private static RectTransform contentB;
    private static TMP_Text labelA;
    private static TMP_Text labelB;
    private static ulong labelAHash;
    private static ulong labelBHash;
    private static Material labelAMat;
    private static Material labelBMat;
    private static TMP_Text badgeLabel;
    private static TMP_Text badgeIcon;
    private static Image alertRail;
    private static Vector2 builtSize;
    private static int lastStyleGen = -1;
    private static bool lastEnabled = true;

    private static CommandSettings cachedPrefSource;
    private static bool cachedTickerEnabled = true;
    private static float cachedTickerSpeed = DefaultSpeed;
    private static float nextPrefPoll;

    private static void PollPrefs()
    {
        CommandSettings cur = settings ?? CommandSettings.Current;
        float now = Time.unscaledTime;
        if (ReferenceEquals(cur, cachedPrefSource) && now < nextPrefPoll) return;
        cachedPrefSource = cur;
        nextPrefPoll = now + 0.5f;
        cachedTickerEnabled = cur == null || cur.NewsTickerEnabled == null || cur.NewsTickerEnabled.Value;
        float speed = cur != null && cur.NewsTickerSpeed != null ? cur.NewsTickerSpeed.Value : DefaultSpeed;
        cachedTickerSpeed = speed > 0f ? speed : DefaultSpeed;
    }

    internal static bool IsEnabled
    {
        get
        {
            PollPrefs();
            return cachedTickerEnabled;
        }
    }

    private static readonly MfdNewsFeed feed = new MfdNewsFeed();
    private static readonly TacticalTheaterState theaterState = new TacticalTheaterState();
    private static float xOffset;
    private static float lastWrittenX = float.NaN;
    private static float lastWrittenCycle = float.NaN;
    private static float textWidth;
    private static float totalCycleDistance;
    private static string currentMarqueeString = "";
    private static bool subscribedToLog;
    private static float lastSeenUrgentTime = -1f;
    private static float alertUntil;
    private static float holdUntil;
    private static float pageClock;
    private static bool alertVisualsClear;
    // Built once: the alert pulse sets it every frame.
    private static readonly string AlertWire = MfdStrings.Map.TheaterWireFormat(AvStates.Glyph(AvState.Danger));
    private static string lastFiled;
    private static float nextTheaterRead;

    public static void Ensure(Canvas canvas, MfdLayout.Columns columns, CommandSettings config = null)
    {
        if (canvas == null) return;
        if (config != null) settings = config;
        bool enabled = IsEnabled;
        lastEnabled = enabled;
        if (!enabled)
        {
            Restore();
            return;
        }

        if (!subscribedToLog)
        {
            TacticalLog.GameLine += OnLogLineAdded;
            subscribedToLog = true;
        }

        Rect area = ResolveArea(columns);
        if (area.width <= 1f || area.height <= 1f)
        {
            AvBind.Active(root, false);
            return;
        }

        EnsureRoot(canvas);
        if (root == null) return;

        PlaceRoot(area);

        if (!MfdLayout.Near(builtSize, area.size) || labelA == null)
        {
            Rebuild(area.size, MinimumBadgeWidth);
        }
        else if (lastStyleGen != AvStyleHost.FuiGeneration)
        {
            Restyle();
        }

        AvBind.Active(root, true);
        AvBind.SiblingLast(root);
    }

    public static void Tick()
    {
        if (!DynamicMap.mapMaximized)
        {
            AvBind.Active(root, false);
            return;
        }

        bool enabled = IsEnabled;
        if (enabled != lastEnabled)
        {
            lastEnabled = enabled;
            if (!enabled) Restore();
            MfdRailPatch.ReLayoutNow();
            if (!enabled) return;
        }
        else if (!enabled)
        {
            Restore();
            return;
        }

        float now = Time.unscaledTime;
        if (now >= nextTheaterRead)
        {
            nextTheaterRead = now + 1f;
            PollTheaterState();
        }
        HandleFreshUrgent(now);

        if (root == null) return;
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
        AvBind.Active(root, true);

        UpdateAlertVisuals(now);

        float dt = Time.unscaledDeltaTime;
        // The pointer holds the wire so a line can be read (2026-12-07); reduced motion turns it a page at a time instead.
        bool held = now < holdUntil || MapUiPointer.Contains(root, Input.mousePosition);
        if (!AvMotion.ReducedMotion)
        {
            if (!held)
            {
                PollPrefs();
                xOffset -= cachedTickerSpeed * dt;
            }
        }
        else if (held || viewport == null) pageClock = 0f;
        else if ((pageClock += dt) >= PageSeconds)
        {
            pageClock = 0f;
            xOffset -= Mathf.Max(LoopGap, viewport.rect.width - LoopGap);
        }

        if (totalCycleDistance > 0f && xOffset <= -totalCycleDistance)
        {
            xOffset = AvMotion.ReducedMotion ? 0f : xOffset + totalCycleDistance;
            feed.OnMarqueeCycleComplete();
            RefreshMarqueeText();
            holdUntil = now + HeadlineHoldSeconds;
        }

        if (float.IsNaN(lastWrittenX) || Mathf.Abs(xOffset - lastWrittenX) > 0.01f || Mathf.Abs(totalCycleDistance - lastWrittenCycle) > 0.01f)
        {
            lastWrittenX = xOffset;
            lastWrittenCycle = totalCycleDistance;
            if (contentA != null) contentA.anchoredPosition = new Vector2(xOffset, 0f);
            if (contentB != null) contentB.anchoredPosition = new Vector2(xOffset + totalCycleDistance, 0f);
        }
    }

    public static void Park() => Restore(park: true);

    public static void Restore(bool park = false)
    {
        // Parked (map closed) keeps the subscription, so headlines from flight are on the wire when the map reopens.
        if (park)
        {
            AvBind.Active(root, false);
            return;
        }

        if (subscribedToLog)
        {
            TacticalLog.GameLine -= OnLogLineAdded;
            subscribedToLog = false;
        }

        DestroyOwnedMaterials();
        if (root != null)
        {
            MapUiPointer.Unregister(root);
            root.gameObject.SetActive(false);
            root.name = RootName + ".Retired";
            UnityEngine.Object.Destroy(root.gameObject);
        }
        root = null;
        chrome = null;
        backing = null;
        badgeDivider = null;
        viewport = null;
        leftFade = rightFade = null;
        contentA = null;
        contentB = null;
        labelA = null;
        labelB = null;
        labelAHash = 0UL;
        labelBHash = 0UL;
        badgeLabel = null;
        badgeIcon = null;
        alertRail = null;
        builtSize = Vector2.zero;
        lastStyleGen = -1;
        xOffset = 0f;
        lastWrittenX = float.NaN;
        lastWrittenCycle = float.NaN;
        textWidth = 0f;
        totalCycleDistance = 0f;
        currentMarqueeString = "";
        alertVisualsClear = false;
        holdUntil = 0f;
        pageClock = 0f;
    }

    public static void Reset()
    {
        Restore();
        feed.Clear();
        lastFiled = null;
        nextTheaterRead = 0f;
        cachedPrefSource = null;
        nextPrefPoll = 0f;
    }

    private static Rect ResolveArea(MfdLayout.Columns columns) => columns.Status;

    private static void EnsureRoot(Canvas canvas)
    {
        if (root != null && root.parent != canvas.transform)
        {
            Restore();
        }

        if (root == null)
        {
            Transform existing = canvas.transform.Find(RootName);
            root = existing as RectTransform;
        }

        if (root == null)
        {
            var go = new GameObject(RootName, typeof(RectTransform));
            root = go.GetComponent<RectTransform>();
            root.SetParent(canvas.transform, worldPositionStays: false);
        }

        AvLay.Nest(root, false);
        MapUiPointer.Register(root);
    }

    private static void PlaceRoot(Rect area)
    {
        var center = new Vector2(0.5f, 0.5f);
        var topLeft = new Vector2(0f, 1f);
        if (root.anchorMin != center) root.anchorMin = center;
        if (root.anchorMax != center) root.anchorMax = center;
        if (root.pivot != topLeft) root.pivot = topLeft;
        if (Mathf.Abs(root.sizeDelta.x - area.size.x) > 0.01f || Mathf.Abs(root.sizeDelta.y - area.size.y) > 0.01f)
            root.sizeDelta = area.size;
        if (Mathf.Abs(root.anchoredPosition.x - area.position.x) > 0.01f || Mathf.Abs(root.anchoredPosition.y - area.position.y) > 0.01f)
            root.anchoredPosition = area.position;
        if (root.localScale != Vector3.one) root.localScale = Vector3.one;
    }

    private static void Rebuild(Vector2 size, float badgeWidth)
    {
        builtSize = size;

        DestroyOwnedMaterials();
        for (int i = root.childCount - 1; i >= 0; i--)
            UnityEngine.Object.Destroy(root.GetChild(i).gameObject);

        var chromeGo = new GameObject(ChromeName, typeof(RectTransform));
        chrome = chromeGo.GetComponent<RectTransform>();
        chrome.SetParent(root, worldPositionStays: false);
        AvLay.Fill(chrome, 0f);

        backing = AvFrame.Add(chrome, "Backing", default);
        backing.Radius = 0f;
        backing.Stroke = 1f;
        backing.Bracket = 0f;
        backing.Shade = 0.04f;
        backing.Shadow = 0f;
        backing.raycastTarget = true;
        AvLay.Fill(backing.rectTransform);
        alertRail = MfdChromeLay.Rule(chrome, "AlertRail",
            new Rect(badgeWidth + 8f, -(size.y - 2f), Mathf.Max(0f, size.x - badgeWidth - 12f), 2f),
            AvStyleHost.FuiColor("select", AvTheme.Accent).WithAlpha(0.30f));

        badgeDivider = MfdChromeLay.Rule(chrome, "BadgeDivider",
            new Rect(badgeWidth, -6f, 1f, Mathf.Max(0f, size.y - 12f)),
            AvStyleHost.FuiColor("hairline", AvTheme.Hairline));

        var badgeGo = new GameObject("Badge", typeof(RectTransform));
        var badgeRt = badgeGo.GetComponent<RectTransform>();
        badgeRt.SetParent(root, worldPositionStays: false);
        MfdChromeLay.Place(badgeRt, new Rect(10f, 0f, badgeWidth - 14f, size.y));

        badgeIcon = AvIcons.Make(badgeRt, AvIcon.Antenna, 14f, AvStyleHost.FuiColor("select", AvTheme.Accent));
        badgeIcon.raycastTarget = false;
        MfdChromeLay.Place(badgeIcon.rectTransform, new Rect(0f, -(size.y - 14f) * 0.5f, 14f, 14f));

        badgeLabel = AvText.Make(badgeRt, "Badge", AvTextRole.Label, MfdStrings.Map.TheaterWire, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(badgeLabel, false);
        badgeLabel.overflowMode = TextOverflowModes.Ellipsis;
        badgeLabel.raycastTarget = false;

        // Measure both idle and alert captions so badge width handles localization and alert flashes without clipping.
        float maxTextW = AvText.Width(badgeLabel);
        AvText.Set(badgeLabel, AlertWire);
        maxTextW = Mathf.Max(maxTextW, AvText.Width(badgeLabel));
        AvText.Set(badgeLabel, MfdStrings.Map.TheaterWire);
        float maxBadge = Mathf.Min(196f, Mathf.Max(MinimumBadgeWidth, size.x * 0.40f));
        badgeWidth = Mathf.Clamp(Mathf.Ceil(maxTextW) + 38f, Mathf.Min(MinimumBadgeWidth, maxBadge), maxBadge);
        MfdChromeLay.Place(badgeRt, new Rect(10f, 0f, Mathf.Max(20f, badgeWidth - 14f), size.y));
        MfdChromeLay.Place(badgeLabel.rectTransform, new Rect(20f, 0f, Mathf.Max(10f, badgeWidth - 34f), size.y));
        MfdChromeLay.Place(badgeDivider.rectTransform, new Rect(badgeWidth, -6f, 1f, Mathf.Max(0f, size.y - 12f)));
        MfdChromeLay.Place(alertRail.rectTransform, new Rect(badgeWidth + 8f, -(size.y - 2f), Mathf.Max(0f, size.x - badgeWidth - 12f), 2f));

        float viewportX = badgeWidth + 10f;
        float viewportWidth = Mathf.Max(0f, size.x - viewportX - 14f);

        var viewportGo = new GameObject(ViewportName, typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        viewport = viewportGo.GetComponent<RectTransform>();
        viewport.SetParent(root, worldPositionStays: false);
        MfdChromeLay.Place(viewport, new Rect(viewportX, 0f, viewportWidth, size.y));
        // Isolate 60-144 Hz scrolling text onto its own sub-canvas so marquee motion never dirties static MFD siblings.
        AvLay.Nest(viewport, false);

        Image viewImg = viewportGo.GetComponent<Image>();
        viewImg.color = Color.clear;
        viewImg.raycastTarget = false;

        var goA = new GameObject("MarqueeTextA", typeof(RectTransform));
        contentA = goA.GetComponent<RectTransform>();
        contentA.SetParent(viewport, worldPositionStays: false);
        contentA.anchorMin = contentA.anchorMax = contentA.pivot = new Vector2(0f, 0.5f);
        contentA.sizeDelta = new Vector2(4000f, size.y);
        contentA.anchoredPosition = Vector2.zero;

        labelA = AvText.Make(contentA, "MarqueeTextA", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
        labelA.enableAutoSizing = false;
        labelA.raycastTarget = false;
        MfdChromeLay.Place(labelA.rectTransform, new Rect(0f, 0f, 4000f, size.y));
        labelA.textWrappingMode = TextWrappingModes.NoWrap;
        labelA.overflowMode = TextOverflowModes.Overflow;
        FadeAtClip(labelA, ref labelAMat);

        var goB = new GameObject("MarqueeTextB", typeof(RectTransform));
        contentB = goB.GetComponent<RectTransform>();
        contentB.SetParent(viewport, worldPositionStays: false);
        contentB.anchorMin = contentB.anchorMax = contentB.pivot = new Vector2(0f, 0.5f);
        contentB.sizeDelta = new Vector2(4000f, size.y);
        contentB.anchoredPosition = Vector2.zero;

        labelB = AvText.Make(contentB, "MarqueeTextB", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
        labelB.enableAutoSizing = false;
        labelB.raycastTarget = false;
        MfdChromeLay.Place(labelB.rectTransform, new Rect(0f, 0f, 4000f, size.y));
        labelB.textWrappingMode = TextWrappingModes.NoWrap;
        labelB.overflowMode = TextOverflowModes.Overflow;
        FadeAtClip(labelB, ref labelBMat);

        leftFade = AvEdgeFade.Add(viewport, "FadeLeft", AvFadeEdge.Left);
        MfdChromeLay.Place(leftFade.rectTransform, new Rect(0f, 0f, 26f, size.y));
        rightFade = AvEdgeFade.Add(viewport, "FadeRight", AvFadeEdge.Right);
        MfdChromeLay.Place(rightFade.rectTransform, new Rect(Mathf.Max(0f, viewportWidth - 26f), 0f, 26f, size.y));

        Restyle();
        xOffset = 0f;
        lastWrittenX = float.NaN;
        lastWrittenCycle = float.NaN;
        labelAHash = 0UL;
        labelBHash = 0UL;
        textWidth = 0f;
        RefreshMarqueeText();
    }

    private static void Restyle()
    {
        lastStyleGen = AvStyleHost.FuiGeneration;
        if (backing != null)
        {
            MfdChromeLay.PaintTacticalBar(backing, accentTop: false);
        }
        Color sunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color ground = AvStyleHost.FuiColor("ground", AvTheme.Ground);
        Color fadeBg = Color.Lerp(sunken, ground, 0.35f).WithAlpha(0.94f);
        if (leftFade != null) leftFade.Paint(fadeBg);
        if (rightFade != null) rightFade.Paint(fadeBg);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color hairline = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        if (badgeDivider != null) badgeDivider.color = hairline;
        if (badgeLabel != null) badgeLabel.color = ink;
        if (labelA != null) labelA.color = ink;
        if (labelB != null) labelB.color = ink;
        alertVisualsClear = false;
        if (badgeIcon != null) badgeIcon.color = select;
        if (alertRail != null) alertRail.color = select.WithAlpha(0.30f);
    }

    // TMP fades glyphs at the viewport's clip rect itself; RectMask2D.softness never reaches the game's TMP shader.
    private static void FadeAtClip(TMP_Text label, ref Material owned)
    {
        if (owned != null) UnityEngine.Object.Destroy(owned);
        owned = label.fontMaterial;
        owned.SetFloat(ShaderUtilities.ID_MaskSoftnessX, 28f);
    }

    private static void DestroyOwnedMaterials()
    {
        if (labelAMat != null) { UnityEngine.Object.Destroy(labelAMat); labelAMat = null; }
        if (labelBMat != null) { UnityEngine.Object.Destroy(labelBMat); labelBMat = null; }
    }

    private static void RefreshMarqueeText()
    {
        if (labelA == null || labelB == null) return;

        currentMarqueeString = feed.BuildMarqueeText(6);
        bool changedA;
        bool changedB;
        var sb = ZString.CreateStringBuilder();
        try
        {
            sb.Append(currentMarqueeString);
            changedA = AvZString.Set(labelA, ref sb, ref labelAHash);
            changedB = AvZString.Set(labelB, ref sb, ref labelBHash);
        }
        finally
        {
            sb.Dispose();
        }
        if (!changedA && !changedB && textWidth > 0f) return;

        labelA.ForceMeshUpdate();
        textWidth = labelA.preferredWidth;
        totalCycleDistance = textWidth + LoopGap;

        float span = Mathf.Max(textWidth + 20f, 1f);
        if (contentA != null) contentA.sizeDelta = new Vector2(span, builtSize.y);
        if (contentB != null) contentB.sizeDelta = new Vector2(span, builtSize.y);
        if (labelA != null) labelA.rectTransform.sizeDelta = new Vector2(span, builtSize.y);
        if (labelB != null) labelB.rectTransform.sizeDelta = new Vector2(span, builtSize.y);
    }

    private static void OnLogLineAdded(string line)
    {
        float now = Time.unscaledTime;
        if (!feed.IngestGameEvent(line, now) || !DynamicMap.mapMaximized) return;
        HandleFreshUrgent(now);
    }

    private static void HandleFreshUrgent(float now)
    {
        if (feed.LastUrgentTime <= lastSeenUrgentTime) return;
        lastSeenUrgentTime = feed.LastUrgentTime;
        alertUntil = now + UrgentFlashSeconds;
        holdUntil = now + HeadlineHoldSeconds;
        xOffset = 0f;
        RefreshMarqueeText();
    }

    private static void UpdateAlertVisuals(float now)
    {
        bool alert = now < alertUntil;
        if (!alert)
        {
            if (alertVisualsClear) return;
            alertVisualsClear = true;
            Color readyIdle = AvStyleHost.FuiColor("select", AvTheme.Accent);
            if (badgeIcon != null) AvBind.Color(badgeIcon, readyIdle);
            if (alertRail != null) AvBind.Color(alertRail, readyIdle.WithAlpha(0.30f));
            AvBind.Text(badgeLabel, MfdStrings.Map.TheaterWire);
            return;
        }

        alertVisualsClear = false;
        Color ready = AvStyleHost.FuiColor("select", AvTheme.Accent);
        float pulse = AvMotion.ReducedMotion ? 1f : 0.5f + 0.5f * Mathf.Sin(now * 7f);
        Color danger = AvStyleHost.FuiColor("danger", AvTheme.Alert);
        if (badgeIcon != null)
        {
            badgeIcon.color = Color.Lerp(ready, danger, 0.35f + 0.65f * pulse);
        }
        if (alertRail != null)
        {
            alertRail.color = Color.Lerp(AvStyleHost.FuiColor("frame", AvTheme.Frame), danger, 0.45f + 0.55f * pulse)
                .WithAlpha(0.55f + 0.45f * pulse);
        }

        AvBind.Text(badgeLabel, AlertWire);
    }

    private static void PollTheaterState()
    {
        if (!TheaterState.TryGetLatestCensus(out TheaterCensus census, out _)) return;
        CensusBag.Apply(theaterState, census);

        TacticalTheaterState state = theaterState;
        MfdNewsFeed.HeadlineItem breaking = feed.UpdateTheaterStatus(
            Time.unscaledTime,
            state.DefconLevel,
            state.TerritoryControlRatio,
            state.AirSuperiorityRatio,
            state.ActiveClashesCount,
            state.ContestedAirbaseCount);

        if (breaking == null || breaking.Text == lastFiled) return;
        lastFiled = breaking.Text;
        TacticalLog.Add(TacticalLogEntry.News, breaking.Text);
    }
}
