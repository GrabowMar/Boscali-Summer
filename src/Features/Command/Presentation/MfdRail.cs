using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation;

// Left vertical navigation rail: grouped page buttons, active badges, clock/net/fold footer.
internal static class MfdRail
{
    public const string RailName = "NOAvionics.Rail";
    private const float PadX = 7f;
    private const float KeyGap = 2f;
    private const float KeyHeight = 44f;
    private const float HeaderHeight = 32f;
    private const float FooterHeight = 92f;
    private const float CompactFooterHeight = 42f;
    private const int MaxHeaders = 5;

    private static RectTransform rail;
    private static RectTransform stowage;
    private static RectTransform footerRoot;
    private static AvFrame plate, footerWell;
    private static RectTransform pages;
    private static AvScrollView navigation;
    private static Image footerRule, statusLed;
    private static TMP_Text clockText, localText, netHostText;
    private static AvControl foldBtn;
    private static AvTicker ticker;
    private static AvFocusScope focusScope;

    private static readonly TMP_Text[] headers = new TMP_Text[MaxHeaders];
    private static readonly Image[] foldedDividers = new Image[MaxHeaders];
    private static readonly List<MfdRailKey> keys = new List<MfdRailKey>();
    private static readonly List<Slot> slots = new List<Slot>(16);

    private static Vector2 laidSize = new Vector2(-1f, -1f);
    private static bool laidCompact, laidNamesOnly, laidFolded;
    private static int lastStyleGen = -1;
    private static int lastMotionGen = -1;
    private static int lastLogRevision = -1;
    private static int unreadComms;
    private static int lastOpsBadgeRev = int.MinValue;
    private static int lastActiveOps = -1;
    private static int lastBadgeUnread = -1;
    private static byte lastBadgeSide;
    private static bool hadTimedOps;
    private static bool badgesDirty = true;
    private static bool motionActive;
    private static bool focusTicked;
    private static string lastClockRaw, lastLocalRaw, lastNetLabel, lastFactionTag;
    private static bool lastServer;

    public static IReadOnlyList<MfdRailKey> Keys => keys;

    public static RectTransform Stowage => stowage;

    public static bool TryGetRail(out RectTransform rect)
    {
        rect = rail;
        return rail != null && rail.gameObject.activeInHierarchy;
    }

    public static bool Open(string code)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Entry.Code != code) continue;
            return keys[i].Open();
        }
        return false;
    }

    public static bool StepScreen(int delta)
    {
        if (keys.Count == 0 || delta == 0) return false;
        int cur = -1;
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Latched) { cur = i; break; }
        int dir = delta > 0 ? 1 : -1;
        int start = cur < 0 ? 0 : cur;
        for (int step = 1; step <= keys.Count; step++)
        {
            int next = (start + dir * step + keys.Count * 4) % keys.Count;
            if (keys[next].Open()) return true;
        }
        return false;
    }

    public static bool OpenFirst()
    {
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Open()) return true;
        return false;
    }

    internal static bool Open(MFDScreen page)
    {
        if (page == null) return false;
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Screen == page) return keys[i].Open();
        return false;
    }

    // Left vertical rail always fits when given >= 48px width.
    public static bool Fits(float width, int barKeys) => width >= 48f && barKeys >= 0;

    public static int Count(List<Button> buttons, List<MFDScreen> screens)
    {
        if (buttons == null || screens == null) return 0;
        int count = 0;
        int length = Mathf.Min(buttons.Count, screens.Count);
        for (int i = 0; i < length; i++)
        {
            if (buttons[i] == null || screens[i] == null) continue;
            count++;
        }
        return count;
    }

    public static RectTransform Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null) return null;

        if (rail == null)
        {
            Transform stale = canvas.transform.Find(RailName);
            if (stale != null) Kill(stale.gameObject);

            var go = new GameObject(RailName, typeof(RectTransform));
            rail = go.GetComponent<RectTransform>();
            rail.SetParent(canvas.transform, worldPositionStays: false);
            AvLay.Nest(rail, true);

            plate = AvFrame.Add(rail, "Plate", default);
            plate.Radius = 0f;
            plate.Stroke = 0f;
            plate.Shade = 0f;
            plate.Bracket = 0f;
            plate.Shadow = 0f;
            plate.raycastTarget = true;
            AvLay.Fill(plate.rectTransform);

            pages = AvLay.Child(rail, "Pages");
            navigation = new AvScrollView(pages, true);

            for (int i = 0; i < MaxHeaders; i++)
            {
                TMP_Text h = AvText.Make(navigation.Content, "Group " + i, AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
                h.characterSpacing = 2.5f;
                AvText.Fit(h, false);
                h.raycastTarget = false;
                h.gameObject.SetActive(false);
                headers[i] = h;

                Image div = AvLay.Solid(navigation.Content, "GroupDivider " + i, Color.clear);
                div.raycastTarget = false;
                div.gameObject.SetActive(false);
                foldedDividers[i] = div;
            }

            BuildFooter();
            focusScope = new AvFocusScope
            {
                Root = rail,
                Context = "mfd",
                OnPrevPage = () => MfdPanelDock.ActiveConsole()?.StepPage(-1),
                OnNextPage = () => MfdPanelDock.ActiveConsole()?.StepPage(1),
                OnPrevSubTab = () => StepScreen(-1),
                OnNextSubTab = () => StepScreen(1),
                OnPrimaryAction = MfdColumnFold.Toggle,
                OnCancel = () =>
                {
                    if (MapPicker.IsBusy) { MapPicker.DisarmAll(); return; }
                    if (!MfdColumnFold.Folded) MfdColumnFold.Fold();
                },
            };

            stowage = AvLay.Child(rail, "Stowed bezel");
            stowage.gameObject.SetActive(false);

            ticker = go.AddComponent<AvTicker>();
            ticker.Add(-1, AvTickRate.Fast, Refresh);
            ticker.Add(-1, AvTickRate.Slow, RefreshFooterAndBadges);
            ticker.Frame += StepKeyMotion;
            MapUiPointer.Register(rail);
            lastStyleGen = -1;
            lastMotionGen = -1;
        }

        if (!rail.gameObject.activeSelf) rail.gameObject.SetActive(true);
        AvConsoleLook.SetDockedInRail(true);
        var center = new Vector2(0.5f, 0.5f);
        var topLeft = new Vector2(0f, 1f);
        if (rail.anchorMin != center) rail.anchorMin = center;
        if (rail.anchorMax != center) rail.anchorMax = center;
        if (rail.pivot != topLeft) rail.pivot = topLeft;
        Vector2 nextPos = MfdLayout.TopLeftOf(columns.Rail);
        if (Mathf.Abs(rail.anchoredPosition.x - nextPos.x) > 0.01f || Mathf.Abs(rail.anchoredPosition.y - nextPos.y) > 0.01f)
            rail.anchoredPosition = nextPos;
        float scale = Mathf.Max(1f, columns.RailScale);
        Vector2 nextSize = columns.Rail.size / scale;
        if (Mathf.Abs(rail.sizeDelta.x - nextSize.x) > 0.01f || Mathf.Abs(rail.sizeDelta.y - nextSize.y) > 0.01f)
            rail.sizeDelta = nextSize;
        var nextScale = new Vector3(scale, scale, 1f);
        if (rail.localScale != nextScale) rail.localScale = nextScale;
        AvBind.SiblingLast(rail);

        bool folded = MfdColumnFold.Folded;
        if (!MfdLayout.Near(laidSize, rail.sizeDelta) || laidFolded != folded ||
            laidCompact != columns.RailCodesOnly || laidNamesOnly != columns.RailNamesOnly)
        {
            laidSize = rail.sizeDelta;
            laidFolded = folded;
            laidCompact = columns.RailCodesOnly;
            laidNamesOnly = columns.RailNamesOnly;
            Lay();
        }
        if (lastStyleGen != AvStyleHost.FuiGeneration || lastMotionGen != AvMotion.Revision)
        {
            Restyle();
        }
        return rail;
    }

    private static void BuildFooter()
    {
        footerRoot = AvLay.Child(rail, "Footer");
        footerRule = AvLay.Solid(footerRoot, "Rule", Color.clear);
        footerRule.raycastTarget = false;

        footerWell = AvFrame.Add(footerRoot, "Well", default);
        footerWell.Radius = 0f;
        footerWell.Stroke = 1f;
        footerWell.Recessed = true;
        footerWell.Shade = 0f;
        footerWell.raycastTarget = false;

        statusLed = AvLay.Solid(footerWell.rectTransform, "Led", Color.clear);
        statusLed.raycastTarget = false;

        clockText = AvText.Make(footerRoot, "Clock", AvTextRole.DataStrong, MfdStrings.Rail.T000, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(clockText, false);
        clockText.raycastTarget = false;

        localText = AvText.Make(footerRoot, "Local", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(localText, false);
        localText.raycastTarget = false;

        netHostText = AvText.Make(footerRoot, "Host", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(netHostText, false);
        netHostText.raycastTarget = false;

        foldBtn = AvControl.Make(footerRoot, new AvControl.Spec(MfdStrings.Rail.FoldConsole, MfdColumnFold.Toggle, AvButtonStyle.Default, AvIcon.ChevronLeft));
        foldBtn.Rect.name = "FoldButton";
        foldBtn.Bracket = 0f;
        foldBtn.SingleLine();
        foldBtn.SetLabelRole(AvTextRole.Prose);
    }

    public static int Build(
        List<Button> left, List<MFDScreen> leftScreens,
        List<Button> right, List<MFDScreen> rightScreens)
    {
        if (rail == null) return 0;

        slots.Clear();
        Collect(slots, left, leftScreens);
        Collect(slots, right, rightScreens);

        for (int i = 1; i < slots.Count; i++)
        {
            Slot slot = slots[i];
            int j = i - 1;
            while (j >= 0 && slots[j].Entry.Rank > slot.Entry.Rank)
            {
                slots[j + 1] = slots[j];
                j--;
            }
            slots[j + 1] = slot;
        }

        bool same = slots.Count == keys.Count;
        for (int i = 0; same && i < slots.Count; i++)
            same = keys[i].Source == slots[i].Button && keys[i].Screen == slots[i].Screen && keys[i].Entry.Code == slots[i].Entry.Code;
        if (same)
        {
            Refresh();
            RefreshFooterAndBadges();
            return keys.Count;
        }

        for (int i = 0; i < keys.Count; i++) Kill(keys[i].Rect.gameObject);
        keys.Clear();
        for (int i = 0; i < slots.Count; i++)
            keys.Add(new MfdRailKey(navigation.Content, slots[i].Entry, slots[i].Button, slots[i].Screen));
        badgesDirty = true;

        Lay();
        Refresh();
        RefreshFooterAndBadges();
        return keys.Count;
    }

    private struct Slot
    {
        public Button Button;
        public MFDScreen Screen;
        public MfdRailEntry Entry;
    }

    private static void Collect(List<Slot> into, List<Button> buttons, List<MFDScreen> screens)
    {
        if (buttons == null || screens == null) return;

        for (int i = 0; i < buttons.Count && i < screens.Count; i++)
        {
            if (buttons[i] == null || screens[i] == null) continue;
            MfdRailEntry entry = MfdRailCatalog.For(CodeOf(buttons[i], screens[i]));
            into.Add(new Slot { Button = buttons[i], Screen = screens[i], Entry = entry });
        }
    }

    private static string CodeOf(Button button, MFDScreen screen)
    {
        if (screen == FactionMfdMergePatch.Screen) return "FAC";
        if (!string.IsNullOrEmpty(screen.shortName)) return screen.shortName;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        return label == null ? null : label.text;
    }

    public static void Refresh()
    {
        if (rail == null) return;
        if (lastStyleGen != AvStyleHost.FuiGeneration || lastMotionGen != AvMotion.Revision) Restyle();

        bool commsActive = false;
        for (int i = 0; i < keys.Count; i++)
        {
            keys[i].RefreshAvailability();
            bool active = keys[i].Screen != null && keys[i].Screen.isActive;
            keys[i].SetLatched(!MfdColumnFold.Folded && active);
            if (active && keys[i].Entry.Code == "COM") commsActive = true;
        }
        if (commsActive && unreadComms != 0)
        {
            unreadComms = 0;
            ApplyBadgeCounts();
        }
    }

    private static void RefreshFooterAndBadges()
    {
        if (rail == null) return;

        // Track unread radio traffic when COM is not currently open.
        int logRev = TacticalLog.Revision;
        if (logRev != lastLogRevision)
        {
            bool commsOpen = false;
            for (int i = 0; i < keys.Count; i++)
            {
                if (keys[i].Entry.Code == "COM" && keys[i].Screen != null && keys[i].Screen.isActive) { commsOpen = true; break; }
            }
            if (lastLogRevision >= 0 && !commsOpen)
            {
                var entries = TacticalLog.Entries;
                if (entries.Count > 0 && entries[0].Category == TacticalLogEntry.RadioTraffic)
                    unreadComms = Mathf.Min(99, unreadComms + 1);
            }
            if (commsOpen) unreadComms = 0;
            lastLogRevision = logRev;
        }

        ApplyBadgeCounts();

        if (!laidCompact)
        {
            string clock = AvAmbient.Line(0);
            if (string.IsNullOrEmpty(clock)) clock = MfdStrings.Rail.T000;
            if (clock != lastClockRaw)
            {
                lastClockRaw = clock;
                AvText.Set(clockText, clock);
            }

            string local = AvAmbient.Line(1);
            if (local != lastLocalRaw)
            {
                lastLocalRaw = local;
                AvText.Set(localText, local);
            }

            RefreshFactionRole();
        }
    }

    private static void ApplyBadgeCounts()
    {
        bool warUp = WarState.Available;
        byte localSide = warUp ? WarState.LocalSide : (byte)0;
        int opsRev = warUp ? WarState.OpsRevision : -1;
        bool needOps = badgesDirty || opsRev != lastOpsBadgeRev || localSide != lastBadgeSide || hadTimedOps;
        int activeOps = needOps ? CountActiveOps(warUp, localSide, out hadTimedOps) : lastActiveOps;
        lastOpsBadgeRev = opsRev;
        lastBadgeSide = localSide;
        if (!badgesDirty && activeOps == lastActiveOps && unreadComms == lastBadgeUnread) return;
        badgesDirty = false;
        lastActiveOps = activeOps;
        lastBadgeUnread = unreadComms;
        for (int i = 0; i < keys.Count; i++)
        {
            string code = keys[i].Entry.Code;
            if (code == "OPS") keys[i].SetBadge(activeOps, warning: true);
            else if (code == "COM") keys[i].SetBadge(unreadComms, warning: false);
            else keys[i].SetBadge(0, warning: false);
        }
    }

    private static int CountActiveOps(bool warUp, byte localSide, out bool hasTimed)
    {
        hasTimed = false;
        if (!warUp || localSide == 0) return 0;
        var sites = WarState.OpsSites;
        float now = WarState.GameTime;
        int count = 0;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView site = sites[i];
            if (site.Side != localSide || !site.Alive) continue;
            bool timed = site.ActiveUntil > now;
            if (timed) hasTimed = true;
            if (!string.IsNullOrEmpty(site.ActiveActionLabel) || timed) count++;
        }
        return count;
    }

    private static void RefreshFactionRole()
    {
        string tag = null;
        if (GameAccess.TryGetLocalFaction(out FactionHQ hq) && hq != null && hq.faction != null)
            tag = string.IsNullOrWhiteSpace(hq.faction.factionTag) ? hq.faction.factionName : hq.faction.factionTag;
        bool server = GameAccess.IsServer();
        if (lastNetLabel != null && lastFactionTag == tag && lastServer == server) return;
        lastFactionTag = tag;
        lastServer = server;
        string role = server ? MfdStrings.Rail.Host : MfdStrings.Rail.Client;
        lastNetLabel = string.IsNullOrWhiteSpace(tag) ? role : tag.Trim() + " · " + role;
        AvText.Set(netHostText, lastNetLabel);
    }

    private static void Lay()
    {
        if (rail == null) return;
        float width = rail.sizeDelta.x;
        float height = rail.sizeDelta.y;
        float footerH = laidCompact ? CompactFooterHeight : laidNamesOnly ? 96f : FooterHeight;
        float viewportH = Mathf.Max(1f, height - footerH - 12f);
        int groupCount = 0;
        for (int i = 0; i < keys.Count; i++)
            if (i == 0 || keys[i].Entry.Group != keys[i - 1].Entry.Group) groupCount++;

        // Keep all pages reachable without scrolling on short displays.
        // Folded icon dock uses centered dividers between groups (none above group 0) and generous square icon hits.
        float dividerH = laidCompact ? 11f : 0f;
        int dividerCount = Mathf.Max(0, groupCount - 1);
        float headH = laidCompact ? 0f : Mathf.Clamp(
            Mathf.Floor((viewportH - 4f - keys.Count * (KeyHeight + KeyGap)) / Mathf.Max(1, groupCount)), 21f, HeaderHeight);
        float headersH = laidCompact ? dividerCount * dividerH : groupCount * headH;
        float maxKeyH = laidCompact ? 46f : KeyHeight;
        float keyH = Mathf.Clamp(Mathf.Floor((viewportH - headersH - 8f) / Mathf.Max(1, keys.Count)) - KeyGap, 30f, maxKeyH);
        float contentH = 8f + headersH + keys.Count * (keyH + KeyGap);
        bool overflow = contentH > viewportH;
        float padX = laidCompact ? 6f : PadX;
        float keyW = Mathf.Max(1f, width - padX * 2f - (overflow ? 6f : 0f));
        MfdChromeLay.Place(pages, new Rect(0f, -4f, width, viewportH));
        navigation.Place(width, viewportH);
        RectTransform content = navigation.Content;
        float offset = Mathf.Clamp(content.anchoredPosition.y, 0f, Mathf.Max(0f, contentH - viewportH));
        MfdChromeLay.Place(content, new Rect(0f, offset, width, Mathf.Max(viewportH, contentH)));
        navigation.Scroll.vertical = overflow;

        float y = laidCompact ? 4f : 2f;
        int group = 0;
        for (int i = 0; i < keys.Count; i++)
        {
            MfdRailKey key = keys[i];
            if (i == 0 || key.Entry.Group != keys[i - 1].Entry.Group)
            {
                if (group < MaxHeaders)
                {
                    TMP_Text caption = headers[group];
                    Image rule = foldedDividers[group++];
                    AvBind.Active(caption.gameObject, !laidCompact);
                    if (!laidCompact)
                    {
                        float ruleX = padX + 8f;
                        AvText.Set(caption, MfdRailCatalog.GroupName(key.Entry.Group));
                        float captionW = Mathf.Min(keyW - 16f, AvText.Width(caption) + 2f);
                        MfdChromeLay.Place(caption.rectTransform, new Rect(ruleX, -y, captionW, headH));
                        ruleX += captionW + 10f;
                        AvBind.Active(rule.gameObject, true);
                        MfdChromeLay.Place(rule.rectTransform, new Rect(ruleX, -y - Mathf.Floor(headH * .5f), Mathf.Max(0f, padX + keyW - ruleX - 8f), 1f));
                        y += headH;
                    }
                    else if (i > 0)
                    {
                        float ruleW = Mathf.Min(24f, Mathf.Max(12f, keyW - 16f));
                        float ruleX = padX + (keyW - ruleW) * 0.5f;
                        AvBind.Active(rule.gameObject, true);
                        MfdChromeLay.Place(rule.rectTransform, new Rect(ruleX, -y - Mathf.Floor(dividerH * .5f), ruleW, 1f));
                        y += dividerH;
                    }
                    else
                    {
                        AvBind.Active(rule.gameObject, false);
                    }
                }
                else
                {
                    y += laidCompact ? (i > 0 ? dividerH : 0f) : headH;
                }
            }
            key.Lay(new Rect(padX, -y, keyW, keyH), laidCompact, laidNamesOnly);
            y += keyH + KeyGap;
        }

        for (int i = group; i < MaxHeaders; i++)
        {
            AvBind.Active(headers[i].gameObject, false);
            AvBind.Active(foldedDividers[i].gameObject, false);
        }

        LayFooter(width, height, footerH);
        RefreshFooterAndBadges();
        Restyle();
    }

    private static void LayFooter(float width, float height, float footerH)
    {
        float padX = laidCompact ? 6f : PadX;
        float w = width - padX * 2f;
        MfdChromeLay.Place(footerRoot, new Rect(padX, -(height - footerH - 4f), w, footerH));
        MfdChromeLay.Place(footerRule.rectTransform, new Rect(0f, 0f, w, 1f));
        AvBind.Active(footerRule.gameObject, laidCompact);
        AvBind.Active(footerWell.gameObject, !laidCompact);
        AvBind.Active(clockText.gameObject, !laidCompact);
        AvBind.Active(localText.gameObject, !laidCompact);
        AvBind.Active(netHostText.gameObject, !laidCompact);
        foldBtn.SetIcon(laidFolded ? AvIcon.ChevronRight : AvIcon.ChevronLeft);
        foldBtn.Label = laidCompact ? "" : MfdStrings.Rail.FoldConsole;
        AvTip.Set(foldBtn.Rect, laidFolded ? MfdStrings.Chrome.RailExpandTip : MfdStrings.Chrome.RailFoldTip);
        float buttonH = laidCompact ? 34f : 32f;
        MfdChromeLay.Place(foldBtn.Rect, new Rect(0f, -(footerH - buttonH - 2f), w, buttonH));
        if (laidCompact) return;

        float wellH = Mathf.Max(42f, footerH - buttonH - 12f);
        MfdChromeLay.Place(footerWell.rectTransform, new Rect(0f, -5f, w, wellH));
        MfdChromeLay.Place(statusLed.rectTransform, new Rect(8f, laidNamesOnly ? -10f : -12f, 4f, 4f));
        localText.alignment = laidNamesOnly ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
        if (laidNamesOnly)
        {
            MfdChromeLay.Place(clockText.rectTransform, new Rect(16f, -6f, w - 22f, 18f));
            MfdChromeLay.Place(localText.rectTransform, new Rect(8f, -25f, w - 14f, 16f));
            MfdChromeLay.Place(netHostText.rectTransform, new Rect(8f, -41f, w - 14f, 16f));
            return;
        }
        float clockW = Mathf.Floor(w * .48f);
        MfdChromeLay.Place(clockText.rectTransform, new Rect(16f, -8f, clockW - 16f, 22f));
        MfdChromeLay.Place(localText.rectTransform, new Rect(clockW, -8f, w - clockW - 8f, 22f));
        MfdChromeLay.Place(netHostText.rectTransform, new Rect(16f, -30f, w - 24f, 18f));
    }

    internal static void WakeMotion() => motionActive = true;

    private static void StepKeyMotion()
    {
        // Also with a dropdown open: its scope lies on top and takes the presses.
        if (DynamicMap.mapMaximized && focusScope != null)
        {
            RectTransform activeRoot = !MfdColumnFold.Folded && MfdPanelDock.ActiveConsole() is AvConsole c ? c.Root : rail;
            if (activeRoot != null && focusScope.Root != activeRoot)
            {
                focusScope.Root = activeRoot;
                focusScope.LastRect = default;
            }
            focusTicked = true;
            AvFocusNav.Tick(focusScope);
        }
        else if (focusTicked)
        {
            focusTicked = false;
            AvFocusNav.PopScope(focusScope);
        }
        if (!motionActive) return;
        float dt = Time.unscaledDeltaTime;
        bool any = false;
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].StepMotion(dt)) any = true;
        motionActive = any;
    }

    private static void Restyle()
    {
        if (rail == null) return;
        lastStyleGen = AvStyleHost.FuiGeneration;
        lastMotionGen = AvMotion.Revision;

        plate.Paint(Role("surface-inert", AvTheme.SurfaceInert).WithAlpha(.98f), Role("hairline", AvTheme.Hairline).WithAlpha(.55f));
        plate.Stroke = 1f;
        plate.SetBracket(6f, Role("select", AvTheme.Accent).WithAlpha(.42f));
        plate.SetTopSpecular(Role("ink", AvTheme.TextPrimary).WithAlpha(.07f));
        navigation.Restyle();
        Color rule = Role("hairline", AvTheme.Hairline);
        Color secondary = Role("ink-dim", AvTheme.Dim);
        for (int i = 0; i < MaxHeaders; i++)
        {
            headers[i].color = secondary;
            foldedDividers[i].color = rule.WithAlpha(.65f);
        }
        footerRule.color = Role("select", AvTheme.Accent).WithAlpha(.55f);
        Color select = Role("select", AvTheme.Accent);
        footerWell.Paint(Role("ground", AvTheme.Ground).WithAlpha(.55f), rule.WithAlpha(.55f));
        footerWell.SetLeftBar(2f, select.WithAlpha(.80f));
        statusLed.color = Role("ready", AvTheme.Accent);
        clockText.color = select;
        localText.color = secondary;
        netHostText.color = secondary;
        foldBtn.Restyle();
        for (int i = 0; i < keys.Count; i++) keys[i].Restyle(snap: true);
    }

    public static void Park()
    {
        AvConsoleLook.SetDockedInRail(false);
        focusTicked = false;
        if (focusScope != null) AvFocusNav.PopScope(focusScope);
        if (rail == null) return;
        ReleaseStowed();
        rail.gameObject.SetActive(false);
    }

    private static void ReleaseStowed()
    {
        while (stowage != null && stowage.childCount > 0)
            stowage.GetChild(0).SetParent(rail.parent, worldPositionStays: false);
    }

    public static void Reset()
    {
        AvConsoleLook.SetDockedInRail(false);
        if (rail != null)
        {
            MapUiPointer.Unregister(rail);
            ReleaseStowed();
            Kill(rail.gameObject);
        }
        rail = null;
        stowage = null;
        footerRoot = null;
        plate = null;
        footerWell = null;
        footerRule = null;
        statusLed = null;
        clockText = localText = netHostText = null;
        if (focusScope != null) AvFocusNav.PopScope(focusScope);
        focusScope = null;
        focusTicked = false;
        pages = null;
        navigation = null;
        foldBtn = null;
        ticker = null;
        for (int i = 0; i < MaxHeaders; i++) { headers[i] = null; foldedDividers[i] = null; }
        laidSize = new Vector2(-1f, -1f);
        lastStyleGen = -1;
        lastMotionGen = -1;
        lastLogRevision = -1;
        unreadComms = 0;
        lastOpsBadgeRev = int.MinValue;
        lastActiveOps = -1;
        lastBadgeUnread = -1;
        lastBadgeSide = 0;
        hadTimedOps = false;
        badgesDirty = true;
        motionActive = false;
        lastClockRaw = lastLocalRaw = lastNetLabel = lastFactionTag = null;
        keys.Clear();
        slots.Clear();
    }

    private static void Kill(GameObject go)
    {
        go.SetActive(false);
        if (Application.isPlaying) UnityEngine.Object.Destroy(go);
        else UnityEngine.Object.DestroyImmediate(go);
    }

    internal static Color Role(string role, Color fallback) => AvStyleHost.FuiColor(role, fallback);
}

/// <summary>
/// One page button on the map's left navigation rail: icon, name, count badge, tooltip and hover colours; a click presses
/// the hidden stock bezel button behind it.
/// </summary>
internal sealed class MfdRailKey
{
    private const float IconSize = 20f;

    public readonly MfdRailEntry Entry;
    public readonly Button Source;
    public readonly MFDScreen Screen;

    private readonly AvFrame frame;
    private readonly AvHit hit;
    private readonly TMP_Text icon;
    private readonly TMP_Text name;
    private readonly AvFrame badgePill;
    private readonly TMP_Text badgeText;
    private readonly string enabledTip;
    private readonly string titleText;

    private bool hover;
    private bool pressed;
    private bool available = true;
    private bool folded, namesOnly;
    private int badgeCount;
    private bool badgeWarning;
    private bool hasPainted, animating;
    private Color currentFill, targetFill;
    private Color currentName, targetName;
    private Color currentIcon, targetIcon;
    private float motionDuration = AvMotion.HoverSeconds;

    public RectTransform Rect { get; }
    public bool Latched { get; private set; }

    public MfdRailKey(RectTransform parent, MfdRailEntry entry, Button source, MFDScreen screen)
    {
        Entry = entry;
        Source = source;
        Screen = screen;

        Rect = AvLay.Child(parent, "Key " + entry.Code);
        string tipDesc = entry.Code switch
        {
            "WMC" => MfdStrings.Chrome.TipWmc,
            "SQD" or "PILOT" => MfdStrings.Chrome.TipSqd,
            "STR" => MfdStrings.Chrome.TipStr,
            "MIS" => MfdStrings.Chrome.TipMis,
            "OPS" => MfdStrings.Chrome.TipOps,
            "FAC" => MfdStrings.Chrome.TipFac,
            "COM" => MfdStrings.Chrome.TipCom,
            "MAP" => MfdStrings.Chrome.TipMap,
            "TGT" => MfdStrings.Chrome.TipTgt,
            "DRN" => MfdStrings.Chrome.TipDrn,
            "SET" => MfdStrings.Chrome.TipSet,
            "ENV" => MfdStrings.Chrome.TipEnv,
            "RAD" => MfdStrings.Chrome.TipRad,
            "HUD" => MfdStrings.Chrome.TipHud,
            "ENC" => MfdStrings.Chrome.TipEnc,
            "MISC" => MfdStrings.Chrome.TipMisc,
            _ => ""
        };
        titleText = entry.HasName ? entry.Name : entry.Code;
        enabledTip = MfdStrings.Chrome.RailKeyTip(titleText, tipDesc);
        AvTip.Set(Rect, enabledTip);
        frame = AvFrame.Add(Rect, "Frame", default);
        AvLay.Fill(frame.rectTransform);
        frame.Radius = 3f;
        frame.TacticalCut = 0f;
        frame.Stroke = 0f;
        frame.Shade = 0f;
        frame.Bracket = 0f;
        frame.Shadow = 0f;

        icon = AvIcons.Make(Rect, entry.Glyph, IconSize, Color.white);
        icon.raycastTarget = false;

        name = AvText.Make(Rect, "Name", AvTextRole.Title, entry.HasName ? entry.Name : entry.Code, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(name, false);
        name.raycastTarget = false;

        badgePill = AvFrame.Add(Rect, "Badge", default);
        badgePill.Radius = 3f;
        badgePill.Stroke = 0f;
        badgePill.raycastTarget = false;
        badgeText = AvText.Make(badgePill.rectTransform, "Text", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
        badgeText.fontStyle = FontStyles.Normal;
        badgeText.characterSpacing = 0f;
        badgeText.raycastTarget = false;
        AvText.Fit(badgeText, false);
        badgePill.gameObject.SetActive(false);

        hit = AvHit.On(frame);
        hit.Cue = AvUiCue.Navigate;
        hit.Refuses = true;
        hit.Hover = on => { hover = on; Restyle(); };
        hit.FocusChanged = on => { hover = on; Restyle(); };
        hit.Press = on => { pressed = on; Restyle(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) Press(); };
        Restyle(snap: true);
    }

    public void Press()
    {
        RefreshAvailability();
        if (!available) return;
        Source.onClick.Invoke();
        MfdRail.Refresh();
    }

    public bool Open()
    {
        RefreshAvailability();
        if (!available || Screen == null) return false;
        if (!Screen.isActive) Press();
        return Screen.isActive;
    }

    public void RefreshAvailability()
    {
        bool next = CanSelect(Source, Screen);
        if (available == next) return;
        available = next;
        hit.Interactable = next;
        AvTip.Set(Rect, next ? enabledTip : MfdStrings.Chrome.RailKeyDisabledTip(titleText, MfdStrings.Chrome.RailRequiresAircraftTip));
        Restyle();
    }

    internal static bool CanSelect(Button source, MFDScreen page)
    {
        if (source == null || !source.enabled || !source.interactable || page == null) return false;
        if (!page.aircraftOnly) return true;
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        return hud != null && hud.aircraft != null;
    }

    public void SetLatched(bool on)
    {
        if (Latched == on) return;
        Latched = on;
        Restyle();
    }

    public void SetBadge(int count, bool warning)
    {
        if (badgeCount == count && badgeWarning == warning) return;
        badgeCount = count;
        badgeWarning = warning;
        UpdateBadgeText();
        SyncBadgeVisibility();
        Restyle();
    }

    private void UpdateBadgeText()
    {
        if (badgeCount <= 0) return;
        AvText.Set(badgeText, folded && badgeCount > 9 ? "9+" : AvNum.Fixed(badgeCount, 0));
    }

    public void Lay(Rect slot, bool isFolded, bool useNamesOnly)
    {
        folded = isFolded;
        namesOnly = useNamesOnly;
        float w = slot.width, h = slot.height;
        MfdChromeLay.Place(Rect, slot);

        float iconSize = isFolded ? IconSize : namesOnly ? 18f : IconSize;
        AvText.Size(icon, iconSize);
        AvBind.Active(icon.gameObject, true);
        if (isFolded)
        {
            // Sleek icon-only vertical dock: crisp centered 20px icon, compact corner count pill.
            AvBind.Active(name.gameObject, false);
            MfdChromeLay.Place(icon.rectTransform, new Rect((w - iconSize) * 0.5f, -(h - iconSize) * 0.5f, iconSize, iconSize));
            AvText.Size(badgeText, AvTypeScale.Floor);
            MfdChromeLay.Place(badgePill.rectTransform, new Rect(w - 18f, -2f, 17f, 15f));
            UpdateBadgeText();
        }
        else
        {
            AvBind.Active(name.gameObject, true);
            AvType.Apply(name, AvTextRole.Title);
            AvText.Fit(name, false);
            AvType.Apply(badgeText, AvTextRole.DataStrong);
            AvText.Fit(badgeText, false);
            float idWidth = Entry.Code == "OPS" || Entry.Code == "COM" ? 24f : 0f;
            float nameX = namesOnly ? 32f : 38f;
            MfdChromeLay.Place(icon.rectTransform, new Rect(8f, -(h - iconSize) * .5f, iconSize, iconSize));
            MfdChromeLay.Place(name.rectTransform, new Rect(nameX, 0f, Mathf.Max(1f, w - nameX - 12f - idWidth), h));
            MfdChromeLay.Place(badgePill.rectTransform, new Rect(w - 30f, -(h - 20f) * .5f, 24f, 20f));
            UpdateBadgeText();
        }
        AvLay.Fill(badgeText.rectTransform);
        SyncBadgeVisibility();
    }

    private void SyncBadgeVisibility()
    {
        AvBind.Active(badgePill.gameObject, badgeCount > 0);
        AvBind.Active(badgeText.gameObject, badgeCount > 0);
    }

    public void Restyle(bool snap = false)
    {
        Color ink = MfdRail.Role("ink", AvTheme.TextPrimary);
        Color dim = MfdRail.Role("ink-dim", AvTheme.Dim);
        Color muted = MfdRail.Role("ink-muted", AvTheme.Disabled);
        Color accent = MfdRail.Role("select", AvTheme.Accent);
        Color raised = MfdRail.Role("surface-raised", AvTheme.SurfaceRaised);
        bool selected = available && Latched;
        bool focused = available && (hover || pressed);
        targetFill = selected ? Color.Lerp(raised, accent, pressed ? .28f : hover ? .18f : .10f)
            : focused ? raised.WithAlpha(pressed ? 1f : .65f) : Color.clear;
        targetName = !available ? muted : selected || focused ? ink : Color.Lerp(ink, dim, .2f);
        targetIcon = selected || focused ? accent : available ? dim : muted;
        motionDuration = pressed ? AvMotion.PressSeconds : AvMotion.HoverSeconds;
        frame.SetLeftBar(selected ? 3f : 0f, accent);
        frame.SetBracket(0f, Color.clear);
        frame.SetTopSpecular(selected ? MfdRail.Role("ink", AvTheme.TextPrimary).WithAlpha(.12f) : Color.clear);
        if (!hasPainted || snap || AvMotion.ReducedMotion)
        {
            hasPainted = true;
            animating = false;
            currentFill = targetFill;
            currentName = targetName;
            currentIcon = targetIcon;
            frame.Paint(currentFill, Color.clear);
            if (name.color != currentName) name.color = currentName;
            if (icon.color != currentIcon) icon.color = currentIcon;
        }
        else
        {
            animating = !AvMotion.ColorEqual(currentFill, targetFill) ||
                        !AvMotion.ColorEqual(currentName, targetName) ||
                        !AvMotion.ColorEqual(currentIcon, targetIcon);
            if (animating) MfdRail.WakeMotion();
        }
        if (badgeCount == 0) return;
        Color badgeTone = badgeWarning ? MfdRail.Role("caution", AvTheme.Warning) : accent;
        bool outline = folded || badgeWarning;
        badgePill.Paint(folded ? badgeTone.WithAlpha(.24f) : badgeTone.WithAlpha(.16f),
            outline ? badgeTone.WithAlpha(.65f) : Color.clear);
        badgePill.Stroke = outline ? 1f : 0f;
        if (badgeText.color != badgeTone) badgeText.color = badgeTone;
    }

    public bool StepMotion(float dt)
    {
        if (!hasPainted || !animating) return false;
        currentFill = AvMotion.StepColor(currentFill, targetFill, dt, motionDuration);
        currentName = AvMotion.StepColor(currentName, targetName, dt, motionDuration);
        currentIcon = AvMotion.StepColor(currentIcon, targetIcon, dt, motionDuration);
        if (AvMotion.ColorEqual(currentFill, targetFill) &&
            AvMotion.ColorEqual(currentName, targetName) &&
            AvMotion.ColorEqual(currentIcon, targetIcon))
        {
            currentFill = targetFill;
            currentName = targetName;
            currentIcon = targetIcon;
            animating = false;
        }
        frame.Paint(currentFill, Color.clear);
        if (name.color != currentName) name.color = currentName;
        if (icon.color != currentIcon) icon.color = currentIcon;
        return animating;
    }
}
