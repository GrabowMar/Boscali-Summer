using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.Ui;

public readonly struct AvPopupEntry
{
    public readonly string Text;
    public readonly string Detail;
    public readonly bool Selected;
    public readonly bool Enabled;

    public AvPopupEntry(string text, string detail = null, bool selected = false, bool enabled = true)
    {
        Text = text;
        Detail = detail;
        Selected = selected;
        Enabled = enabled;
    }
}

/// <summary>
/// Opens a drop-down list over a panel page, with a MORE row when it is too long; picking a row or clicking outside closes
/// it, and only one can be open at a time.
/// </summary>
public sealed class AvPopup
{
    public const int MaxRows = 7; // rows per page unless Show gets a taller area
    private const float RowH = 32f, Inset = 4f;
    private static AvPopup open;

    private readonly GameObject root;
    private readonly RectTransform list;
    private readonly AvFrame ground;
    private readonly List<Row> rows = new List<Row>(MaxRows);
    private readonly AvFocusScope focusScope;
    private int page;

    public AvPopup(RectTransform pageRoot, float panelWidth)
    {
        root = new GameObject("AvPopup", typeof(RectTransform));
        var rt = (RectTransform)root.transform;
        rt.SetParent(pageRoot, false);
        AvLay.Fill(rt);

        var catcherGo = new GameObject("CloseCatcher", typeof(RectTransform), typeof(CanvasRenderer));
        catcherGo.transform.SetParent(rt, false);
        var catcher = catcherGo.AddComponent<UnityEngine.UI.Image>();
        catcher.color = Color.clear;
        AvLay.Fill((RectTransform)catcherGo.transform);
        AvHit catcherHit = AvHit.On(catcher);
        catcherHit.Focusable = false;
        catcherHit.Click = _ => Close();

        list = AvLay.Child(rt, "PopupList");
        ground = AvFrame.Add(list, "Ground", AvChamfer.Diagonal(6f));
        ground.Shade = 0.05f;
        AvLay.Fill(ground.rectTransform);
        ground.raycastTarget = true;
        focusScope = new AvFocusScope { Root = list, Modal = true, Context = "popup", OnCancel = Close };
        root.SetActive(false);
    }

    public static void CloseAny() => open?.Close();

    public void Show(Rect area, IReadOnlyList<AvPopupEntry> entries, Action<int> onPick)
    {
        page = 0;
        Render(area, entries, onPick);
    }

    public void Close()
    {
        if (root == null) return;
        if (root.activeSelf) AvFocusNav.PopScope(focusScope);
        root.SetActive(false);
        if (ReferenceEquals(open, this)) open = null;
    }

    private void Render(Rect area, IReadOnlyList<AvPopupEntry> entries, Action<int> onPick)
    {
        if (root == null) return;
        if (open != null && !ReferenceEquals(open, this)) open.Close();
        open = this;

        int total = entries?.Count ?? 0;
        int capacity = Mathf.Max(MaxRows, Mathf.FloorToInt((area.height - Inset * 2f) / RowH));
        bool paged = total > capacity;
        int perPage = paged ? capacity - 1 : capacity;
        int pages = paged ? Mathf.CeilToInt(total / (float)perPage) : 1;
        page = pages > 0 ? ((page % pages) + pages) % pages : 0;
        int first = page * perPage;
        int shown = Mathf.Max(0, Mathf.Min(perPage, total - first));
        int used = shown + (paged ? 1 : 0);

        float height = Mathf.Max(RowH, RowH * used) + Inset * 2f;
        list.anchorMin = list.anchorMax = list.pivot = new Vector2(0f, 1f);
        list.anchoredPosition = new Vector2(area.x, area.y);
        list.sizeDelta = new Vector2(area.width, height);
        ground.PaintCard("card raised", AvTheme.SurfaceRaised, AvTheme.Frame);
        ground.Stroke = 1f;
        ground.SetBracket(6f, AvInk.Select.WithAlpha(0.65f));
        ground.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));

        while (rows.Count < capacity) rows.Add(new Row(list, rows.Count));
        for (int i = 0; i < rows.Count; i++)
        {
            float y = Inset + i * RowH;
            if (i < shown)
            {
                int index = first + i;
                rows[i].Bind(entries[index], area.width, y, () => { Close(); onPick?.Invoke(index); });
            }
            else if (paged && i == shown)
            {
                rows[i].Bind(new AvPopupEntry(AvStyleHost.ConsoleText.More, AvStyleHost.ConsoleText.PageOf(page + 1, pages)), area.width, y,
                    () => { page++; Render(area, entries, onPick); });
            }
            else rows[i].Hide();
        }
        root.SetActive(true);
        root.transform.SetAsLastSibling();
        AvFocusNav.PushScope(focusScope);
    }

    private sealed class Row
    {
        private readonly RectTransform rect;
        private readonly AvFrame frame;
        private readonly TMP_Text text, detail;
        private readonly AvHit hit;
        private AvPopupEntry entry;
        private bool hover, focused;
        private Action click;

        public Row(RectTransform parent, int index)
        {
            rect = AvLay.Child(parent, "PopupRow" + index);
            frame = AvFrame.Add(rect, "Frame", default);
            AvLay.Fill(frame.rectTransform);
            text = AvText.Make(rect, "Text", AvTextRole.Label);
            detail = AvText.Make(rect, "Detail", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineRight);
            AvText.Fit(text, false);
            AvText.Fit(detail, false);
            hit = AvHit.On(frame);
            hit.Hover = h => { hover = h; Paint(); };
            hit.FocusChanged = f => { focused = f; Paint(); };
            hit.Click = e => { if (e == null || e.button == PointerEventData.InputButton.Left) click?.Invoke(); };
        }

        public void Bind(AvPopupEntry e, float width, float y, Action onClick)
        {
            entry = e;
            click = onClick;
            rect.gameObject.SetActive(true);
            AvLay.Place(rect, Inset, y, width - 2f * Inset, RowH - 2f);
            float w = width - 2f * Inset;
            bool hasDetail = !string.IsNullOrEmpty(e.Detail);
            AvLay.Place(text.rectTransform, 10f, 0f, hasDetail ? w * 0.55f - 10f : w - 20f, RowH - 2f);
            AvLay.Place(detail.rectTransform, w * 0.55f, 0f, w * 0.45f - 10f, RowH - 2f);
            AvText.Set(text, e.Text);
            AvText.Set(detail, e.Detail);
            hit.Interactable = e.Enabled;
            Paint();
        }

        public void Hide() => rect.gameObject.SetActive(false);

        private void Paint()
        {
            string state = !entry.Enabled ? "disabled" : entry.Selected ? "armed" : (hover || focused) ? "hover" : null;
            AvStyle s = AvStyleHost.FuiStyle("row", state);
            Color edge = focused && entry.Enabled ? AvInk.Select : s.Border.HasValue ? AvStyleHost.Resolve(s.Border, Color.clear) : Color.clear;
            frame.Stroke = edge.a > 0f ? 1f : 0f;
            frame.SetLeftBar(entry.Selected || focused ? 2f : 0f, entry.Selected || focused ? AvInk.Select : Color.clear);
            frame.Paint(AvStyleHost.Resolve(s.Background, AvTheme.SurfaceInert), edge);
            text.color = !entry.Enabled ? AvTheme.Disabled : AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
            detail.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        }
    }
}
