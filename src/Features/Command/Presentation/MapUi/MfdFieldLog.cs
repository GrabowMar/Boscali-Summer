using System.Text;
using TMPro;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

// The feed card (top right): the tactical log, newest first, filtered to everything, combat or the wire.
internal static class MfdFieldLog
{
    private const float HeadH = 40f, BodyH = 128f, Pad = 10f, FilterW = 64f, FilterGap = 2f;
    private const int Lines = 8;
    private static readonly string[] FilterNames = { "ALL", "COMBAT", "WIRE" };

    private static RectTransform root;
    private static AvFrame back;
    private static TMP_Text caption, body;
    private static AvControl fold;
    private static readonly AvControl[] filters = new AvControl[3];
    private static bool folded;
    private static int filter;
    private static int revision = int.MinValue;
    private static float width = -1f;
    private static readonly StringBuilder text = new StringBuilder(1024);

    internal static bool Hidden { get; set; }

    internal static float Height => folded ? HeadH : HeadH + BodyH;

    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null || columns.Log.width <= 0f || columns.Log.height <= 0f) { Hide(); return; }
        if (root == null || root.parent != canvas.transform) Build((RectTransform)canvas.transform);
        root.anchoredPosition = MfdLayout.TopLeftOf(columns.Log);
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        root.SetAsLastSibling();
        MfdChromeLay.PaintGlass(back);
        float w = columns.Log.width;
        if (Mathf.Abs(w - width) > 0.5f) { width = w; Apply(); revision = int.MinValue; }
    }

    internal static void Tick(DynamicMap map)
    {
        if (!MfdRailPatch.IsApplied || Hidden || MfdColumnFold.CardsHidden) { Hide(); return; }
        if (!Shown || folded) return;

        int now = TacticalLog.Revision;
        if (now == revision) return;
        revision = now;
        Fill();
    }

    private static bool Passes(TacticalLogEntry entry) =>
        filter == 0 ||
        (filter == 1 ? entry.Category == TacticalLogEntry.Air || entry.Category == TacticalLogEntry.Ground
                     : entry.Category == TacticalLogEntry.News);

    private static void Fill()
    {
        text.Length = 0;
        var entries = TacticalLog.Entries;
        int total = entries.Count, matched = 0, shown = 0;
        float fitW = body.rectTransform.rect.width, fitH = BodyH - Pad;
        bool full = false;
        for (int i = 0; i < total; i++)
        {
            if (!Passes(entries[i])) continue;
            matched++;
            if (full || shown >= Lines) continue;
            int mark = text.Length;
            if (shown > 0) text.Append('\n');
            text.Append(LogLine.Rich(entries[i]));
            if (shown > 0 && body.GetPreferredValues(text.ToString(), fitW, 0f).y > fitH) { text.Length = mark; full = true; continue; }
            shown++;
        }
        if (matched == 0)
            text.Append("<color=#").Append(LogLine.StampHex).Append('>')
                .Append(filter == 0 ? "NO LINES YET · KILLS, CAPTURES, CHAT, THE RADIO AND THE WIRE FILE HERE"
                    : filter == 1 ? "NO COMBAT LINES YET · KILLS AND LOSSES FILE HERE"
                    : "NO WIRE LINES YET · THEATER NEWS FILES HERE").Append("</color>");
        body.text = text.ToString();
        AvText.Set(caption, AvNum.Fixed(matched, 0) + (matched == 1 ? " LINE" : " LINES"));
    }

    private static void Build(RectTransform layer)
    {
        Reset();
        root = AvLay.Child(layer, "NOAvionics.FieldLog");
        AvLay.Nest(root, true);
        root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
        root.pivot = new Vector2(0f, 1f);
        back = MfdChromeLay.Glass(root, "Back");
        back.raycastTarget = true;

        Color key = AvStyleHost.FuiColor("key", AvTheme.RailInfo);
        TMP_Text icon = AvIcons.Make(root, AvIcon.ListDetails, AvGridTokens.IconHead, key);
        MfdChromeLay.Place(icon.rectTransform, new Rect(Pad + 2f, -(HeadH - 14f) * 0.5f, 14f, 14f));
        icon.raycastTarget = false;
        TMP_Text title = Label("Title", AvTextRole.Head, "FEED", AvInk.Ink);
        MfdChromeLay.Place(title.rectTransform, new Rect(Pad + 22f, 0f, 48f, HeadH));
        caption = Label("Caption", AvTextRole.Micro, "", AvStyleHost.FuiColor("ink-dim", AvTheme.Dim));

        for (int i = 0; i < filters.Length; i++)
        {
            int index = i;
            filters[i] = AvControl.Make(root, new AvControl.Spec(FilterNames[i], () => SetFilter(index), AvButtonStyle.Quiet));
            filters[i].SingleLine();
            filters[i].Bracket = 0f;
            filters[i].Help = "Show every line, only kills and losses, or only the theater wire.";
        }

        fold = AvControl.Make(root, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronUp));
        fold.Bracket = 0f;
        fold.Help = "Fold the feed to its header, or open it again.";

        body = AvText.Make(root, "Body", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        body.richText = true;
        body.raycastTarget = false;
        body.paragraphSpacing = 3f;
        body.overflowMode = TextOverflowModes.Masking;

        MapUiPointer.Register(root);
        revision = int.MinValue;
        width = -1f;
        Latch();
    }

    private static TMP_Text Label(string name, AvTextRole role, string value, Color color)
    {
        TMP_Text t = AvText.Make(root, name, role, value, TextAlignmentOptions.MidlineLeft);
        AvText.Fit(t, false);
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    private static void Apply()
    {
        if (root == null) return;
        float w = width > 0f ? width : MfdLayout.SideWidth, h = Height;
        root.sizeDelta = new Vector2(w, h);
        AvLay.Fill(back.rectTransform);
        float foldX = w - Pad - 28f;
        MfdChromeLay.Place(fold.Rect, new Rect(foldX, -(HeadH - 28f) * 0.5f, 28f, 28f));
        float filterX = foldX - 6f - FilterNames.Length * (FilterW + FilterGap) + FilterGap;
        for (int i = 0; i < filters.Length; i++)
            MfdChromeLay.Place(filters[i].Rect, new Rect(filterX + i * (FilterW + FilterGap), -(HeadH - 28f) * 0.5f, FilterW, 28f));
        float captionX = Pad + 74f;
        MfdChromeLay.Place(caption.rectTransform, new Rect(captionX, 0f, Mathf.Max(0f, filterX - 6f - captionX), HeadH));
        MfdChromeLay.Place(body.rectTransform, new Rect(Pad + 2f, -HeadH, w - 2f * Pad - 2f, BodyH - Pad));
        body.gameObject.SetActive(!folded);
        if (folded) AvText.Set(caption, "FOLDED");
        fold.SetIcon(folded ? AvIcon.ChevronDown : AvIcon.ChevronUp);
    }

    private static void SetFilter(int index)
    {
        filter = index;
        Latch();
        revision = int.MinValue;
    }

    private static void Latch()
    {
        for (int i = 0; i < filters.Length; i++)
            if (filters[i] != null) filters[i].Latched = i == filter;
    }

    private static void Fold()
    {
        folded = !folded;
        Apply();
        revision = int.MinValue;
        MfdRailPatch.ReLayoutNow();
    }

    internal static void Hide()
    {
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        if (root != null)
        {
            MapUiPointer.Unregister(root);
            Object.Destroy(root.gameObject);
        }
        root = null;
        back = null;
        caption = body = null;
        fold = null;
        for (int i = 0; i < filters.Length; i++) filters[i] = null;
        revision = int.MinValue;
        width = -1f;
    }
}
