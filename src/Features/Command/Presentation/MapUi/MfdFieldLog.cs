using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Features.Command.Runtime;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static class MfdFieldLog
{
    private const float HeadH = 32f, BodyH = 120f, Pad = 8f;
    private const int Lines = 8;

    private static RectTransform root;
    private static AvFrame back;
    private static Image headerRule;
    private static TMP_Text icon, title, caption, body;
    private static AvControl fold;
    private static bool folded;
    private static int revision = int.MinValue;
    private static int lastStyleGen = -1;
    private static float width = -1f;
    private static readonly StringBuilder text = new StringBuilder(1024);

    internal static float Height => folded ? HeadH : HeadH + BodyH;

    internal static bool Shown => root != null && root.gameObject.activeInHierarchy;

    internal static void Ensure(Canvas canvas, MfdLayout.Columns columns)
    {
        if (canvas == null || columns.Log.width <= 0f) { Hide(); return; }
        if (root == null || root.parent != canvas.transform) Build((RectTransform)canvas.transform);
        root.anchoredPosition = MfdLayout.TopLeftOf(columns.Log);
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        float w = columns.Log.width;
        if (Mathf.Abs(w - width) > 0.5f) { width = w; Apply(); revision = int.MinValue; }
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
    }

    internal static void Tick(DynamicMap map)
    {
        if (!MfdRailPatch.IsApplied || MfdColumnFold.Folded) { Hide(); return; }
        if (!Shown) return;
        if (lastStyleGen != AvStyleHost.FuiGeneration) Restyle();
        if (folded) return;

        int now = TacticalLog.Revision;
        if (now == revision) return;
        revision = now;
        Fill();
    }

    private static void Fill()
    {
        text.Length = 0;
        var entries = TacticalLog.Entries;
        int total = entries.Count;
        float fitW = Mathf.Max(40f, body.rectTransform.rect.width);
        float fitH = BodyH - Pad;
        float fontSize = body.fontSize > 0f ? body.fontSize : 13f;
        float avgCharW = fontSize * 0.52f;
        float lineH = fontSize * 1.18f;
        float paraGap = body.paragraphSpacing;
        float usedH = 0f;

        for (int i = 0; i < total && i < Lines; i++)
        {
            TacticalLogEntry entry = entries[i];
            float entryH = EstimateEntryHeight(entry, fitW, avgCharW, lineH, paraGap);
            if (i > 0 && usedH + entryH > fitH) break;
            if (i > 0) text.Append('\n');
            AppendRichEntry(text, entry);
            usedH += entryH;
        }
        if (total == 0)
            text.Append("<color=#").Append(LogLine.StampHex).Append('>')
                .Append("NO LINES YET · KILLS, CAPTURES, CHAT, THE RADIO AND THE WIRE FILE HERE").Append("</color>");
        body.text = text.ToString();
        AvText.Set(caption, AvNum.Fixed(total, 0) + " LINES · NEWEST FIRST");
    }

    private static float EstimateEntryHeight(TacticalLogEntry entry, float fitW, float avgCharW, float lineH, float paraGap)
    {
        int chars = entry.Stamp.Length + 2 + entry.Category.Length + 4 + entry.Text.Length;
        int explicitBreaks = 0;
        string bodyText = entry.Text;
        for (int i = 0; i < bodyText.Length; i++)
            if (bodyText[i] == '\n') explicitBreaks++;
        int wrappedLines = Mathf.Max(1, Mathf.CeilToInt((chars * avgCharW) / fitW)) + explicitBreaks;
        return wrappedLines * lineH + paraGap;
    }

    private static void AppendRichEntry(StringBuilder sb, TacticalLogEntry entry)
    {
        sb.Append("<color=#").Append(LogLine.StampHex).Append('>').Append(entry.Stamp)
          .Append("</color>  <color=#").Append(LogLine.Hex(LogLine.Tone(entry.Text))).Append('>').Append(entry.Category)
          .Append(" //</color>  <color=#").Append(LogLine.NeutralHex).Append("><noparse>").Append(entry.Text).Append("</noparse></color>");
    }

    private static void Build(RectTransform layer)
    {
        Reset();
        root = AvLay.Child(layer, "NOAvionics.FieldLog");
        AvLay.Nest(root, true);
        root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
        root.pivot = new Vector2(0f, 1f);
        back = MfdChromeLay.Panel(root, "Back", new Rect(0f, 0f, AvTokens.PanelWidth, Height),
            AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(.92f),
            AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(.9f), AvChamfer.Diagonal(6f));
        back.Bracket = 6f;
        back.raycastTarget = true;

        headerRule = MfdChromeLay.Rule(root, "HeaderRule", new Rect(Pad, -HeadH + 1f, AvTokens.PanelWidth - 2f * Pad, 1f), Color.clear);
        icon = AvIcons.Make(root, AvIcon.ListDetails, AvGridTokens.IconHead, Color.white);
        MfdChromeLay.Place(icon.rectTransform, new Rect(Pad, -(HeadH - 14f) * 0.5f, 14f, 14f));
        title = Label("Title", AvTextRole.Head, "FIELD LOG", AvInk.Ink);
        MfdChromeLay.Place(title.rectTransform, new Rect(Pad + 20f, 0f, 76f, HeadH));
        caption = Label("Caption", AvTextRole.Micro, "", AvStyleHost.FuiColor("ink-dim", AvTheme.Dim));

        fold = AvControl.Make(root, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronUp));
        fold.Bracket = 0f;
        fold.Help = "Fold the field log to its header, or open it again.";

        body = AvText.Make(root, "Body", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
        body.richText = true;
        body.raycastTarget = false;
        body.paragraphSpacing = 3f;
        body.overflowMode = TextOverflowModes.Masking;

        MapUiPointer.Register(root);
        Restyle();
        revision = int.MinValue;
        width = -1f;
    }

    private static void Restyle()
    {
        lastStyleGen = AvStyleHost.FuiGeneration;
        if (root == null) return;
        Color key = AvStyleHost.FuiColor("key", AvTheme.RailInfo);
        Color select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        if (back != null)
        {
            back.Paint(
                AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(.92f),
                AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(.9f));
            back.BracketColor = select.WithAlpha(0.6f);
            back.SetVerticesDirty();
        }
        if (icon != null) icon.color = key;
        if (title != null) title.color = AvInk.Ink;
        if (caption != null) caption.color = AvStyleHost.FuiColor("ink-dim", AvTheme.Dim);
        if (body != null) body.color = AvInk.Ink;
        if (headerRule != null) headerRule.color = AvStyleHost.FuiColor("hairline", AvTheme.Hairline).WithAlpha(0.7f);
        if (fold != null) fold.Restyle();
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
        float w = width > 0f ? width : AvTokens.PanelWidth, h = Height;
        root.sizeDelta = new Vector2(w, h);
        back.rectTransform.sizeDelta = new Vector2(w, h);
        float foldX = w - HeadH;
        MfdChromeLay.Place(fold.Rect, new Rect(foldX, 0f, HeadH, HeadH));
        float captionX = Pad + 100f;
        MfdChromeLay.Place(caption.rectTransform, new Rect(captionX, 0f, Mathf.Max(0f, foldX - 6f - captionX), HeadH));
        MfdChromeLay.Place(body.rectTransform, new Rect(Pad + 2f, -HeadH, w - 2f * Pad - 2f, BodyH - Pad));
        if (headerRule != null)
        {
            headerRule.gameObject.SetActive(!folded);
            MfdChromeLay.Place(headerRule.rectTransform, new Rect(Pad, -HeadH + 1f, w - 2f * Pad, 1f));
        }
        body.gameObject.SetActive(!folded);
        if (folded) AvText.Set(caption, "EXPAND TO READ");
        fold.SetIcon(folded ? AvIcon.ChevronDown : AvIcon.ChevronUp);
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
        headerRule = null;
        icon = title = caption = body = null;
        fold = null;
        revision = int.MinValue;
        lastStyleGen = -1;
        width = -1f;
    }
}
