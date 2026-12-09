using System;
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

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// Left vertical navigation rail: grouped page buttons, active badges, clock/net/fold footer.
internal static class MfdRail
{
    public const string RailName = "NOAvionics.Rail";
    private const float PadX = 8f;
    private const float PadTop = 6f;
    private const float PadBot = 8f;
    private const float KeyGap = 2f;
    private const float KeyHeight = 38f;
    private const float GroupHeadFirst = 20f;
    private const float GroupHeadHeight = 28f;
    private const float FoldedDividerHeight = 9f;
    private const float FooterExpandedHeight = 98f;
    private const float FooterFoldedHeight = 42f;
    private const int MaxHeaders = 5;

    private static RectTransform rail;
    private static RectTransform stowage;
    private static RectTransform footerRoot;
    private static AvFrame plate;
    private static Image footerRule;
    private static TMP_Text busLabel, clockText, localText, netHostText;
    private static AvFrame netPill, netDot;
    private static TMP_Text netPillText;
    private static AvControl foldBtn;
    private static AvTicker ticker;

    private static readonly TMP_Text[] headers = new TMP_Text[MaxHeaders];
    private static readonly Image[] foldedDividers = new Image[MaxHeaders];
    private static readonly List<MfdRailKey> keys = new List<MfdRailKey>();
    private static readonly List<Slot> slots = new List<Slot>(16);

    private static Vector2 laidSize = new Vector2(-1f, -1f);
    private static bool laidFolded;
    private static int lastStyleGen = -1;
    private static int lastLogRevision = -1;
    private static int unreadComms;
    private static string lastClockRaw, lastLocalRaw, lastNetLabel;

    public static IReadOnlyList<MfdRailKey> Keys => keys;

    public static RectTransform Stowage => stowage;

    public static bool TryGetRail(out RectTransform rect)
    {
        rect = rail;
        return rail != null && rail.gameObject.activeInHierarchy;
    }

    internal static bool MenuContains(Vector2 screenPoint) => false;

    internal static void CloseMenu() { }

    public static bool Open(string code)
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Entry.Code != code) continue;
            if (!keys[i].Latched) keys[i].Press();
            return true;
        }
        return false;
    }

    public static bool OpenFirst()
    {
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Source == null || !keys[i].Source.enabled || !keys[i].Source.interactable) continue;
            if (!keys[i].Latched) keys[i].Press();
            return true;
        }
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
            MfdRailEntry entry = MfdRailCatalog.For(CodeOf(buttons[i], screens[i]));
            if (!MfdRailCatalog.OffRail(entry.Code)) count++;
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
            plate.Radius = MfdLayout.CardRadius;
            plate.Stroke = 1f;
            plate.Bracket = 0f;
            plate.Shadow = 0f;
            plate.raycastTarget = true;
            AvLay.Fill(plate.rectTransform);

            for (int i = 0; i < MaxHeaders; i++)
            {
                TMP_Text h = AvText.Make(rail, "Group " + i, AvTextRole.Micro, "", TextAlignmentOptions.BottomLeft);
                AvText.Fit(h, false);
                h.raycastTarget = false;
                h.gameObject.SetActive(false);
                headers[i] = h;

                Image div = AvLay.Solid(rail, "GroupDivider " + i, Color.clear);
                div.raycastTarget = false;
                div.gameObject.SetActive(false);
                foldedDividers[i] = div;
            }

            BuildFooter();

            stowage = AvLay.Child(rail, "Stowed bezel");
            stowage.gameObject.SetActive(false);

            ticker = go.AddComponent<AvTicker>();
            ticker.Add(-1, AvTickRate.Fast, Refresh);
            ticker.Add(-1, AvTickRate.Slow, RefreshFooterAndBadges);
            MapUiPointer.Register(rail);
            lastStyleGen = -1;
        }

        if (!rail.gameObject.activeSelf) rail.gameObject.SetActive(true);
        AvConsoleLook.SetDockedInRail(true);
        rail.anchorMin = rail.anchorMax = new Vector2(0.5f, 0.5f);
        rail.pivot = new Vector2(0f, 1f);
        rail.anchoredPosition = MfdLayout.TopLeftOf(columns.Rail);
        rail.sizeDelta = columns.Rail.size;
        rail.localScale = Vector3.one;
        rail.SetAsLastSibling();

        bool folded = MfdColumnFold.Folded;
        if (!MfdLayout.Near(laidSize, columns.Rail.size) || laidFolded != folded)
        {
            laidSize = columns.Rail.size;
            laidFolded = folded;
            Lay();
        }
        if (lastStyleGen != AvStyleHost.FuiGeneration)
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

        busLabel = AvText.Make(footerRoot, "BusLabel", AvTextRole.Micro, "BUS-A // MFD", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(busLabel, false);
        busLabel.raycastTarget = false;

        clockText = AvText.Make(footerRoot, "Clock", AvTextRole.DataStrong, "T+0:00", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(clockText, false);
        clockText.raycastTarget = false;

        localText = AvText.Make(footerRoot, "Local", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(localText, false);
        localText.raycastTarget = false;

        netHostText = AvText.Make(footerRoot, "Host", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        AvText.Fit(netHostText, false);
        netHostText.raycastTarget = false;

        netPill = AvFrame.Add(footerRoot, "NetPill", default);
        netPill.Radius = 9f;
        netPill.Stroke = 0f;
        netPill.raycastTarget = false;
        netDot = AvFrame.Add(netPill.rectTransform, "Dot", default);
        netDot.Radius = 3f;
        netDot.Stroke = 0f;
        netDot.raycastTarget = false;
        netPillText = AvText.Make(netPill.rectTransform, "Text", AvTextRole.Micro, "Net", TextAlignmentOptions.MidlineLeft);
        netPillText.fontStyle = FontStyles.Normal;
        netPillText.characterSpacing = 0f;
        netPillText.raycastTarget = false;
        AvText.Fit(netPillText, false);

        foldBtn = AvControl.Make(footerRoot, new AvControl.Spec("Fold console", MfdColumnFold.Toggle, AvButtonStyle.Quiet, AvIcon.ChevronLeft));
        foldBtn.Rect.name = "FoldButton";
        foldBtn.Bracket = 0f;
        foldBtn.SingleLine();
        foldBtn.SetLabelRole(AvTextRole.ProseSmall);
        foldBtn.Help = "Fold the docked console and feed to expand the map; click again to reopen.";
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
            keys.Add(new MfdRailKey(rail, slots[i].Entry, slots[i].Button, slots[i].Screen));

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
            if (MfdRailCatalog.OffRail(entry.Code)) continue;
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
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();

        bool commsActive = false;
        for (int i = 0; i < keys.Count; i++)
        {
            keys[i].RefreshAvailability();
            bool active = keys[i].Screen != null && keys[i].Screen.isActive;
            keys[i].SetLatched(active);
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
                if (keys[i].Entry.Code == "COM" && keys[i].Latched) { commsOpen = true; break; }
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

        if (!laidFolded)
        {
            string clock = AvAmbient.Line(0);
            if (string.IsNullOrEmpty(clock)) clock = "T+0:00";
            if (clock != lastClockRaw)
            {
                lastClockRaw = clock;
                AvText.Set(clockText, clock);
            }

            string local = AvAmbient.Line(1);
            if (local != lastLocalRaw)
            {
                lastLocalRaw = local;
                AvText.Set(localText, FormatLocalTime(local));
            }

            string netLabel = ResolveFactionRoleLabel();
            if (netLabel != lastNetLabel)
            {
                lastNetLabel = netLabel;
                AvText.Set(netHostText, netLabel);
            }
        }
    }

    private static void ApplyBadgeCounts()
    {
        int activeOps = CountActiveOps();
        for (int i = 0; i < keys.Count; i++)
        {
            string code = keys[i].Entry.Code;
            if (code == "OPS") keys[i].SetBadge(activeOps, warning: true);
            else if (code == "COM") keys[i].SetBadge(unreadComms, warning: false);
            else keys[i].SetBadge(0, warning: false);
        }
    }

    private static int CountActiveOps()
    {
        if (!WarState.Available) return 0;
        byte localSide = WarState.LocalSide;
        if (localSide == 0) return 0;
        var sites = WarState.OpsSites;
        float now = WarState.GameTime;
        int count = 0;
        for (int i = 0; i < sites.Count; i++)
        {
            WarOpsSiteView site = sites[i];
            if (site.Side != localSide || !site.Alive) continue;
            if (!string.IsNullOrEmpty(site.ActiveActionLabel) || site.ActiveUntil > now) count++;
        }
        return count;
    }

    private static string ResolveFactionRoleLabel()
    {
        string tag = "";
        if (GameAccess.TryGetLocalFaction(out FactionHQ hq) && hq != null && hq.faction != null)
        {
            tag = !string.IsNullOrWhiteSpace(hq.faction.factionTag)
                ? hq.faction.factionTag.Trim().ToUpperInvariant()
                : (!string.IsNullOrWhiteSpace(hq.faction.factionName) ? hq.faction.factionName.Trim().ToUpperInvariant() : "");
        }
        string role = GameAccess.IsServer() ? "HOST" : "CLIENT";
        return string.IsNullOrEmpty(tag) ? role : tag + " · " + role;
    }

    private static string FormatLocalTime(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        return raw.EndsWith(" LOCAL", StringComparison.OrdinalIgnoreCase)
            ? raw.Substring(0, raw.Length - 6) + " local"
            : raw.ToLowerInvariant();
    }

    private static void Lay()
    {
        if (rail == null) return;
        bool folded = MfdColumnFold.Folded;
        float width = rail.sizeDelta.x > 1f ? rail.sizeDelta.x : (folded ? MfdLayout.RailFoldedWidth : MfdLayout.RailWidth);
        float height = rail.sizeDelta.y > 1f ? rail.sizeDelta.y : 1064f;
        float itemW = Mathf.Max(24f, width - PadX * 2f);
        float footerH = folded ? FooterFoldedHeight : FooterExpandedHeight;

        int mainCount = 0, auxCount = 0, mainGroups = 0;
        MfdRailGroup prevGroup = (MfdRailGroup)(-1);
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Entry.Group == MfdRailGroup.Aux) auxCount++;
            else
            {
                mainCount++;
                if (keys[i].Entry.Group != prevGroup)
                {
                    mainGroups++;
                    prevGroup = keys[i].Entry.Group;
                }
            }
        }

        float availForKeys = Mathf.Max(200f, height - PadTop - PadBot - footerH - 8f);
        float desired = mainCount * (KeyHeight + KeyGap) + auxCount * (KeyHeight + KeyGap) +
                        (folded ? Mathf.Max(0, mainGroups - 1) * FoldedDividerHeight : GroupHeadFirst + Mathf.Max(0, mainGroups - 1) * GroupHeadHeight);
        float scale = desired > availForKeys ? availForKeys / desired : 1f;
        float keyH = Mathf.Floor(Mathf.Clamp(KeyHeight * scale, 26f, KeyHeight));
        float headFirst = Mathf.Floor(GroupHeadFirst * scale);
        float headStep = Mathf.Floor(GroupHeadHeight * scale);

        int headIdx = 0, divIdx = 0;
        float y = PadTop;
        prevGroup = (MfdRailGroup)(-1);

        for (int i = 0; i < keys.Count; i++)
        {
            MfdRailKey key = keys[i];
            if (key.Entry.Group == MfdRailGroup.Aux) continue;

            if (key.Entry.Group != prevGroup)
            {
                bool first = prevGroup == (MfdRailGroup)(-1);
                prevGroup = key.Entry.Group;
                if (!folded && headIdx < MaxHeaders)
                {
                    if (!first && divIdx < MaxHeaders)
                    {
                        Image d = foldedDividers[divIdx++];
                        d.gameObject.SetActive(true);
                        MfdChromeLay.Place(d.rectTransform, new Rect(PadX + 6f, -(y + 3f), itemW - 12f, 1f));
                    }
                    float hh = first ? headFirst : headStep;
                    TMP_Text h = headers[headIdx++];
                    h.gameObject.SetActive(true);
                    AvText.Set(h, MfdRailCatalog.GroupName(key.Entry.Group));
                    MfdChromeLay.Place(h.rectTransform, new Rect(PadX + 10f, -y, itemW - 10f, hh - 4f));
                    y += hh;
                }
                else if (folded && !first && divIdx < MaxHeaders)
                {
                    Image d = foldedDividers[divIdx++];
                    d.gameObject.SetActive(true);
                    MfdChromeLay.Place(d.rectTransform, new Rect(PadX + 4f, -(y + 4f), itemW - 8f, 1f));
                    y += FoldedDividerHeight;
                }
            }

            key.Lay(new Rect(PadX, -y, itemW, keyH), folded);
            y += keyH + KeyGap;
        }

        // Pin bottom Misc / Aux items cleanly above the rail footer.
        float auxBottomY = height - PadBot - footerH - 6f;
        float auxStartY = Mathf.Max(y + 8f, auxBottomY - auxCount * (keyH + KeyGap));
        if (auxCount > 0 && mainCount > 0 && divIdx < MaxHeaders)
        {
            Image d = foldedDividers[divIdx++];
            d.gameObject.SetActive(true);
            float dx = folded ? PadX + 4f : PadX + 6f;
            float dw = folded ? itemW - 8f : itemW - 12f;
            MfdChromeLay.Place(d.rectTransform, new Rect(dx, -(auxStartY - 5f), dw, 1f));
        }

        float ay = auxStartY;
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Entry.Group != MfdRailGroup.Aux) continue;
            keys[i].Lay(new Rect(PadX, -ay, itemW, keyH), folded);
            ay += keyH + KeyGap;
        }

        for (int i = headIdx; i < MaxHeaders; i++) headers[i].gameObject.SetActive(false);
        for (int i = divIdx; i < MaxHeaders; i++) foldedDividers[i].gameObject.SetActive(false);

        LayFooter(width, height, footerH, itemW, folded);
        if (!folded) RefreshFooterAndBadges();
        Restyle();
    }

    private static void LayFooter(float width, float height, float footerH, float itemW, bool folded)
    {
        float fy = height - PadBot - footerH;
        MfdChromeLay.Place(footerRoot, new Rect(PadX, -fy, itemW, footerH));
        MfdChromeLay.Place(footerRule.rectTransform, new Rect(0f, 0f, itemW, 1f));

        busLabel.gameObject.SetActive(!folded);
        clockText.gameObject.SetActive(!folded);
        localText.gameObject.SetActive(!folded);
        netHostText.gameObject.SetActive(!folded);
        netPill.gameObject.SetActive(!folded);

        if (folded)
        {
            foldBtn.SetIcon(AvIcon.ChevronRight);
            foldBtn.Label = "";
            foldBtn.Help = "Unfold the docked console and feed.";
            MfdChromeLay.Place(foldBtn.Rect, new Rect(0f, -6f, itemW, 32f));
        }
        else
        {
            float padInner = 6f;
            float rowW = itemW - padInner * 2f;
            MfdChromeLay.Place(busLabel.rectTransform, new Rect(padInner, -6f, rowW, 14f));
            MfdChromeLay.Place(clockText.rectTransform, new Rect(padInner, -22f, 64f, 18f));
            MfdChromeLay.Place(localText.rectTransform, new Rect(padInner + 64f, -22f, rowW - 64f, 18f));
            MfdChromeLay.Place(netHostText.rectTransform, new Rect(padInner, -44f, rowW - 48f, 18f));

            float pillW = 44f, pillH = 18f;
            MfdChromeLay.Place(netPill.rectTransform, new Rect(itemW - padInner - pillW, -44f, pillW, pillH));
            MfdChromeLay.Place(netDot.rectTransform, new Rect(7f, -6f, 6f, 6f));
            MfdChromeLay.Place(netPillText.rectTransform, new Rect(16f, 0f, pillW - 18f, pillH));

            foldBtn.SetIcon(AvIcon.ChevronLeft);
            foldBtn.Label = "Fold console";
            foldBtn.Help = "Fold the docked console and feed to expand the map.";
            MfdChromeLay.Place(foldBtn.Rect, new Rect(padInner, -68f, rowW, 26f));
            foldBtn.SetLabelInsets(24f, 0f, 6f, 0f);
        }
    }

    private static void Restyle()
    {
        if (rail == null) return;
        lastStyleGen = AvStyleHost.FuiGeneration;

        MfdChromeLay.PaintSurface(plate);
        Color hairline = Role("hairline", AvTheme.Hairline);
        Color muted = Role("ink-muted", AvTheme.Disabled);
        Color ink = Role("ink", AvTheme.TextPrimary);
        Color ready = Role("ready", AvTheme.Friendly);

        Color divColor = laidFolded ? hairline : Color.white.WithAlpha(0.05f);
        for (int i = 0; i < MaxHeaders; i++)
        {
            if (headers[i] != null) headers[i].color = muted;
            if (foldedDividers[i] != null) foldedDividers[i].color = divColor;
        }

        if (footerRule != null) footerRule.color = hairline;
        if (busLabel != null) busLabel.color = Role("select", AvTheme.Accent).WithAlpha(0.65f);
        if (clockText != null) clockText.color = ink;
        if (localText != null) localText.color = muted;
        if (netHostText != null) netHostText.color = muted;
        if (netPill != null) netPill.Paint(ready.WithAlpha(0.12f), Color.clear);
        if (netDot != null) netDot.Paint(ready, Color.clear);
        if (netPillText != null) netPillText.color = ready;
        if (foldBtn != null) foldBtn.Restyle();
        MfdScreenFinish.RefreshBackdrop();

        for (int i = 0; i < keys.Count; i++) keys[i].Restyle();
    }

    public static void Park()
    {
        AvConsoleLook.SetDockedInRail(false);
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
        footerRule = null;
        busLabel = clockText = localText = netHostText = netPillText = null;
        netPill = netDot = null;
        foldBtn = null;
        ticker = null;
        for (int i = 0; i < MaxHeaders; i++) { headers[i] = null; foldedDividers[i] = null; }
        laidSize = new Vector2(-1f, -1f);
        lastStyleGen = -1;
        lastLogRevision = -1;
        unreadComms = 0;
        lastClockRaw = lastLocalRaw = lastNetLabel = null;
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

internal sealed class MfdRailKey
{
    private const float IconSize = 18f;

    public readonly MfdRailEntry Entry;
    public readonly Button Source;
    public readonly MFDScreen Screen;

    private readonly AvFrame frame;
    private readonly AvFx fx;
    private readonly AvHit hit;
    private readonly TMP_Text icon;
    private readonly TMP_Text name;
    private readonly AvFrame badgePill;
    private readonly TMP_Text badgeText;
    private readonly AvFrame badgeDot;
    private readonly AvFrame activePip;

    private bool hover;
    private bool pressed;
    private bool available = true;
    private bool folded;
    private int badgeCount;
    private bool badgeWarning;

    public RectTransform Rect { get; }
    public bool Latched { get; private set; }

    public MfdRailKey(RectTransform parent, MfdRailEntry entry, Button source, MFDScreen screen)
    {
        Entry = entry;
        Source = source;
        Screen = screen;

        Rect = AvLay.Child(parent, "Key " + entry.Code);
        frame = AvFrame.Add(Rect, "Frame", default);
        AvLay.Fill(frame.rectTransform);
        frame.Radius = 0f;
        frame.TacticalCut = 4f;
        frame.Stroke = 0f;
        frame.Bracket = 0f;
        frame.Shadow = 0f;

        icon = AvIcons.Make(Rect, entry.Glyph, IconSize, Color.white);
        icon.raycastTarget = false;

        name = AvText.Make(Rect, "Name", AvTextRole.Head, entry.HasName ? entry.Name : entry.Code, TextAlignmentOptions.MidlineLeft);
        name.fontSize = 13f;
        name.fontStyle = FontStyles.Normal;
        name.characterSpacing = 0f;
        AvText.Fit(name, false);
        name.overflowMode = TextOverflowModes.Ellipsis;
        name.raycastTarget = false;

        badgePill = AvFrame.Add(Rect, "Badge", default);
        badgePill.Radius = 9f;
        badgePill.Stroke = 0f;
        badgePill.raycastTarget = false;
        badgeText = AvText.Make(badgePill.rectTransform, "Text", AvTextRole.Micro, "", TextAlignmentOptions.Center);
        badgeText.fontStyle = FontStyles.Normal;
        badgeText.characterSpacing = 0f;
        badgeText.raycastTarget = false;
        AvText.Fit(badgeText, false);
        badgePill.gameObject.SetActive(false);

        badgeDot = AvFrame.Add(Rect, "BadgeDot", default);
        badgeDot.Radius = 4f;
        badgeDot.Stroke = 0f;
        badgeDot.raycastTarget = false;
        badgeDot.gameObject.SetActive(false);

        activePip = AvFrame.Add(Rect, "ActivePip", default);
        activePip.Radius = 0f;
        activePip.TacticalCut = 1.5f;
        activePip.Stroke = 0f;
        activePip.raycastTarget = false;
        activePip.gameObject.SetActive(false);

        hit = AvHit.On(frame);
        hit.Cue = AvUiCue.Open;
        hit.Refuses = true;
        hit.Hover = on => { hover = on; Restyle(); };
        hit.Press = on => { pressed = on; Restyle(); };
        hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) Press(); };
        fx = AvFx.On(frame);
        Restyle();
    }

    public void Press()
    {
        RefreshAvailability();
        if (!available) return;
        Source.onClick.Invoke();
        MfdRail.Refresh();
    }

    public void RefreshAvailability()
    {
        bool next = Source != null && Source.enabled && Source.interactable;
        if (available == next) return;
        available = next;
        hit.Interactable = next;
        Restyle();
    }

    public void SetLatched(bool on)
    {
        if (Latched == on) return;
        Latched = on;
        if (on) fx.Play(AvFxKind.Shine, 0.2f);
        Restyle();
    }

    public void SetBadge(int count, bool warning)
    {
        if (badgeCount == count && badgeWarning == warning) return;
        badgeCount = count;
        badgeWarning = warning;
        if (count > 0) AvText.Set(badgeText, AvNum.Fixed(count, 0));
        SyncBadgeVisibility();
        Restyle();
    }

    public void Lay(Rect slot, bool isFolded)
    {
        folded = isFolded;
        float w = slot.width, h = slot.height;
        MfdChromeLay.Place(Rect, slot);

        name.gameObject.SetActive(!isFolded);
        if (isFolded)
        {
            MfdChromeLay.Place(icon.rectTransform, new Rect((w - IconSize) * 0.5f, -(h - IconSize) * 0.5f, IconSize, IconSize));
            MfdChromeLay.Place(badgeDot.rectTransform, new Rect(w - 12f, -5f, 8f, 8f));
            MfdChromeLay.Place(activePip.rectTransform, new Rect(w - 5f, -(h - 4f) * 0.5f, 4f, 4f));
        }
        else
        {
            MfdChromeLay.Place(icon.rectTransform, new Rect(10f, -(h - IconSize) * 0.5f, IconSize, IconSize));
            float badgeW = 22f, badgeH = 18f;
            MfdChromeLay.Place(badgePill.rectTransform, new Rect(w - badgeW - 8f, -(h - badgeH) * 0.5f, badgeW, badgeH));
            AvLay.Fill(badgeText.rectTransform);
            MfdChromeLay.Place(activePip.rectTransform, new Rect(w - 6f, -(h - 4f) * 0.5f, 4f, 4f));
            float nameRight = badgeCount > 0 ? badgeW + 14f : 12f;
            MfdChromeLay.Place(name.rectTransform, new Rect(36f, 0f, Mathf.Max(1f, w - 36f - nameRight), h));
        }

        SyncBadgeVisibility();
        Restyle();
    }

    private void SyncBadgeVisibility()
    {
        bool show = badgeCount > 0;
        badgePill.gameObject.SetActive(show && !folded);
        badgeDot.gameObject.SetActive(show && folded);
    }

    public void Restyle()
    {
        Color ink = MfdRail.Role("ink", AvTheme.TextPrimary);
        Color dim = MfdRail.Role("ink-dim", AvTheme.Dim);
        Color muted = MfdRail.Role("ink-muted", AvTheme.Disabled);
        Color accent = MfdRail.Role("select", AvTheme.Accent);
        Color surface = MfdRail.Role("surface", AvTheme.Surface);
        Color raised = MfdRail.Role("surface-raised", AvTheme.SurfaceRaised);

        Color fill;
        Color barColor = Color.clear;
        float barW = 0f;

        if (!available)
        {
            fill = Color.clear;
        }
        else if (Latched)
        {
            fill = pressed ? Color.Lerp(raised, accent, 0.14f) : raised;
            barW = 3f;
            barColor = accent;
        }
        else if (pressed)
        {
            fill = raised;
        }
        else if (hover)
        {
            fill = surface;
        }
        else
        {
            fill = Color.clear;
        }

        frame.SetTopSpecular(available && Latched ? Color.white.WithAlpha(0.08f) : Color.clear);
        if (available && Latched) frame.SetBracket(4f, accent.WithAlpha(0.45f));
        else if (available && hover) frame.SetBracket(3.5f, accent.WithAlpha(0.28f));
        else frame.SetBracket(0f, Color.clear);
        frame.Paint(fill, Color.clear);
        frame.SetLeftBar(barW, barColor);
        bool showPip = available && Latched;
        if (activePip != null)
        {
            if (activePip.gameObject.activeSelf != showPip) activePip.gameObject.SetActive(showPip);
            if (showPip) activePip.Paint(accent, Color.clear);
        }

        if (!available)
        {
            icon.color = muted.WithAlpha(0.45f);
            name.color = muted.WithAlpha(0.45f);
        }
        else if (Latched)
        {
            icon.color = accent;
            name.color = ink;
        }
        else if (hover || pressed)
        {
            icon.color = ink;
            name.color = ink;
        }
        else
        {
            icon.color = muted;
            name.color = dim;
        }

        if (badgeCount > 0)
        {
            Color warn = MfdRail.Role("caution", AvTheme.Warning);
            Color neutralBg = MfdRail.Role("inert", AvTheme.SurfaceRaised).WithAlpha(1f);
            Color darkInk = MfdRail.Role("surface-sunken", AvTheme.Ground).WithAlpha(1f);
            Color pillBg = badgeWarning ? warn : neutralBg;
            Color pillInk = badgeWarning ? darkInk : ink;
            badgePill.Paint(pillBg, Color.clear);
            badgeText.color = pillInk;
            badgeDot.Paint(badgeWarning ? warn : accent, Color.clear);
        }
    }
}
