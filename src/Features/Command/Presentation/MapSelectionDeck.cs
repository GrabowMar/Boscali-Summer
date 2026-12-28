using TMPro;
using UnityEngine;
using BoscaliSummer.Features.Command;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The selection controls of the big map: number of selected tracks, FRAME, SAME TYPE, CLEAR and TAKE CONTROL buttons, and
/// the CLICK, DRAG and BOX choices for the mouse.
/// </summary>
internal static class MapSelectionDeck
{
    internal const float Width = 396f, HeadH = 30f, ViewRowH = 24f;
    private const float Pad = 8f, RowH = 22f, SegH = 20f, LineH = 14f, Gap = 4f, SegGap = 2f, GroupGap = 12f;

    private static RectTransform root, body, viewSlot, chromeLayer;
    private static AvFrame back;
    private static TMP_Text count, split, clickKey, dragKey, sideKey;
    private static AvFooter line;
    private static AvControl frameButton, typeButton, clearButton, controlButton, fold;
    private static readonly AvControl[] click = new AvControl[2], drag = new AvControl[2], side = new AvControl[3];
    private static float nextRead, modesBottom, contentWidth = -1f;
    private static int lastTotal = -1, lastHostile = -1, lastOwn = -1;
    private static bool lastControlAvail, lastControlRelease;
    private static UnitControlKind lastControlKind;
    private static PersistentID lastSingleUnitId = PersistentID.None;
    private static string lastControlLabel = "", lastPossessor = "";
    private static Unit controlTarget;
    private static bool folded, viewShown, embedded;

    internal static bool Contains(Vector2 screen) =>
        root != null && root.gameObject.activeInHierarchy &&
        MapUiPointer.Contains(embedded ? MfdMapControls.Root : root, screen);


    internal static RectTransform ViewSlot => MfdMapControls.Shown ? MfdMapControls.ViewSlot : viewSlot;

    private const string ChromeName = "NOAvionics.MapChrome";

    internal static RectTransform ChromeLayer(RectTransform viewport)
    {
        if (chromeLayer != null && chromeLayer.parent == viewport) return chromeLayer;
        if (viewport.Find(ChromeName) is RectTransform found)
        {
            AvLay.Nest(found, true);
            return chromeLayer = found;
        }
        chromeLayer = AvLay.Child(viewport, ChromeName);
        AvLay.Fill(chromeLayer);
        AvLay.Nest(chromeLayer, true);
        return chromeLayer;
    }

    internal static void Tick(DynamicMap map)
    {
        if (MfdColumnFold.CardsHidden) { Hide(); return; } // HIDE CARDS clears the map, so no stand-alone deck either
        RectTransform viewport = map.mapBackground.rectTransform;
        bool docked = MfdMapControls.Shown;
        RectTransform mapChrome = ChromeLayer(viewport);
        RectTransform host = docked ? MfdMapControls.SelectionSlot : mapChrome;
        if (host == null) { Hide(); return; }
        if (docked && !host.gameObject.activeInHierarchy)
        {
            if (mapChrome.GetSiblingIndex() < viewport.childCount - 2) mapChrome.SetAsLastSibling();
            return;
        }
        if (root == null || root.parent != host || embedded != docked) Build(host, docked);
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        if (embedded)
        {
            if (!root.gameObject.activeInHierarchy) return;
            if (Mathf.Abs(contentWidth - host.rect.width) >= .5f) LayoutEmbedded(host.rect.width);

            if (!MfdTerrainRelief.IsDrawing) MfdMapOrbitControls.Tick(map);
            if (Time.unscaledTime < nextRead) return;
            nextRead = Time.unscaledTime + .1f;

            if (mapChrome.GetSiblingIndex() < viewport.childCount - 2) mapChrome.SetAsLastSibling();
            Counts(map);
            Choices();
            return;
        }
        bool view = MfdTerrainRelief.IsDrawing;
        if (view != viewShown) { viewShown = view; Apply(); }
        if (Time.unscaledTime < nextRead) return;
        nextRead = Time.unscaledTime + .1f;

        Transform layer = root.parent;
        if (layer.GetSiblingIndex() < viewport.childCount - 2) layer.SetAsLastSibling();

        if (root.GetSiblingIndex() != layer.childCount - 1) root.SetAsLastSibling();
        Counts(map);
        if (folded) return;
        Choices();
        line.Set(Line());
    }

    private static void Counts(DynamicMap map)
    {
        int total = map.selectedIcons != null ? map.selectedIcons.Count : 0, hostile = 0, own = 0;
        Unit singleUnit = null;
        for (int i = 0; i < total; i++)
        {
            if (!(map.selectedIcons[i] is UnitMapIcon icon) || icon.unit == null || icon.unit.NetworkHQ == null) continue;
            if (icon.unit.NetworkHQ == map.HQ) own++;
            else hostile++;
            if (total == 1 && !icon.unit.disabled) singleUnit = icon.unit;
        }

        PersistentID singleId = singleUnit != null ? singleUnit.persistentID : PersistentID.None;
        string possessor = singleUnit != null ? UnitControlState.GetPossessorName(singleId) : "";
        UnitControlAction controlAction = default;
        bool controlAvail = singleUnit != null &&
            UnitControlState.TryGetMapAction(singleUnit, out controlAction) &&
            controlAction.Available;
        bool controlRelease = controlAvail && controlAction.IsRelease;
        UnitControlKind controlKind = controlAvail ? controlAction.Kind : UnitControlKind.None;
        string controlLabel = controlAvail
            ? (string.IsNullOrEmpty(controlAction.Label)
                ? (controlRelease ? "RELEASE" : "TAKE CONTROL")
                : controlAction.Label)
            : "";

        if (total == lastTotal && hostile == lastHostile && own == lastOwn &&
            singleId == lastSingleUnitId &&
            controlAvail == lastControlAvail && controlRelease == lastControlRelease &&
            controlKind == lastControlKind &&
            string.Equals(controlLabel, lastControlLabel, System.StringComparison.Ordinal) &&
            string.Equals(possessor, lastPossessor, System.StringComparison.Ordinal))
            return;

        bool controlVisibilityChanged = controlAvail != lastControlAvail;
        lastTotal = total;
        lastHostile = hostile;
        lastOwn = own;
        lastSingleUnitId = singleId;
        lastControlAvail = controlAvail;
        lastControlRelease = controlRelease;
        lastControlKind = controlKind;
        lastControlLabel = controlLabel;
        lastPossessor = possessor;
        controlTarget = controlAvail ? singleUnit : null;

        count.text = AvNum.Fixed(total, 0) + (total == 1 ? " TRACK" : " TRACKS");
        count.color = total > 0 ? AvStyleHost.FuiColor("ink", AvTheme.TextPrimary) : AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);
        int other = total - hostile - own;
        string splitText = total == 0 ? MfdStrings.Map.NothingSelected
            : Tinted(MfdStrings.Map.Hostile(hostile), AvStyleHost.FuiColor("danger", AvTheme.Alert)) + "  ·  " +
              Tinted(MfdStrings.Map.Own(own), AvStyleHost.FuiColor("friendly", AvTheme.Friendly)) +
              (other > 0 ? "  ·  " + MfdStrings.Map.Other(other) : "");
        if (!string.IsNullOrEmpty(possessor))
            splitText += "  ·  " + Tinted("CTRL: " + possessor.ToUpperInvariant(), AvStyleHost.FuiColor("select", AvTheme.Accent));
        split.text = splitText;

        frameButton.Interactable = typeButton.Interactable = clearButton.Interactable = total > 0;
        clearButton.Label = total > 0 ? MfdStrings.Map.Clear(AvNum.Fixed(total, 0)) : MfdStrings.Map.ClearUpper;

        if (controlButton != null)
        {
            if (controlAvail)
            {
                controlButton.Label = controlLabel;
                controlButton.SetIcon(MfdMapInteractions.IconForControl(controlAction));
                controlButton.SetStyle(controlRelease ? AvButtonStyle.Danger : AvButtonStyle.Primary);
            }
            if (controlVisibilityChanged)
            {
                controlButton.gameObject.SetActive(controlAvail);
                if (embedded && contentWidth > 0f) LayoutEmbedded(contentWidth);
                else if (!embedded) LayoutStandaloneActions();
            }
        }
    }

    private static void InvokeControl()
    {
        if (lastControlRelease)
            MfdMapInteractions.InvokeUnitControl(controlTarget, true, "map-deck");
        else if (controlTarget != null && !controlTarget.disabled)
            MfdMapInteractions.InvokeUnitControl(controlTarget, false, "map-deck");
        nextRead = 0f;
    }

    private static void LayoutStandaloneActions()
    {
        if (frameButton == null || typeButton == null || clearButton == null) return;
        float y = -HeadH;
        float avail = Width - 2f * Pad;
        if (lastControlAvail && controlButton != null)
        {
            float ctrlW = 132f;
            float otherW = (avail - ctrlW - 3f * Gap) / 3f;
            MfdChromeLay.Place(controlButton.Rect, new Rect(Pad, y, ctrlW, RowH));
            float x = Pad + ctrlW + Gap;
            MfdChromeLay.Place(frameButton.Rect, new Rect(x, y, otherW, RowH));
            MfdChromeLay.Place(typeButton.Rect, new Rect(x + otherW + Gap, y, otherW, RowH));
            MfdChromeLay.Place(clearButton.Rect, new Rect(x + 2f * (otherW + Gap), y, otherW, RowH));
            return;
        }
        float third = (avail - 2f * Gap) / 3f;
        MfdChromeLay.Place(frameButton.Rect, new Rect(Pad, y, third, RowH));
        MfdChromeLay.Place(typeButton.Rect, new Rect(Pad + third + Gap, y, third, RowH));
        MfdChromeLay.Place(clearButton.Rect, new Rect(Pad + 2f * (third + Gap), y, third, RowH));
    }

    private static string Tinted(string text, Color color) => "<color=#" + ColorUtility.ToHtmlStringRGB(color) + ">" + text + "</color>";

    private static void Choices()
    {
        var settings = CommandSettings.Current;
        bool adds = settings?.MapClickAdds?.Value != false, boxes = settings?.MapLeftDragBox?.Value == true;
        int sideNow = (int)(settings?.MapBoxSide?.Value ?? MapBoxSide.All);
        Latch(click, adds ? 0 : 1);
        Latch(drag, boxes ? 1 : 0);
        Latch(side, sideNow);
    }

    private static void Latch(AvControl[] options, int on)
    {
        for (int i = 0; i < options.Length; i++)
            if (options[i] != null && options[i].Latched != (i == on)) options[i].Latched = i == on;
    }

    private static string Line()
    {
        if (MfdMapInteractions.Feedback != null) return MfdMapInteractions.Feedback;
        if (ReliefNavigator.Turning) return "TURNING";
        if (MfdTerrainRelief.IsDrawing && MfdTerrainRelief.TryInspectCursor(out GlobalPosition point, out float elevation))
        {
            string leg = MfdMapInteractions.FromMark(point);
            return "X " + AvNum.Signed(point.x / 1000f, 1) + "  Z " + AvNum.Signed(point.z / 1000f, 1) +
                " KM  ·  " + (leg != null ? "MARK " + leg : "TERRAIN ~" + AvNum.Fixed(elevation, 0) + " M");
        }
        return "";
    }

    private static void Build(RectTransform layer, bool docked)
    {
        Reset();
        embedded = docked;
        var go = new GameObject("NOAvionics.MapSelectionDeck", typeof(RectTransform));
        root = go.GetComponent<RectTransform>();
        root.SetParent(layer, false);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(1f, 1f);
        root.anchoredPosition = new Vector2(-12f, -8f);
        if (!embedded)
            back = MfdChromeLay.Panel(root, "Back", new Rect(0f, 0f, Width, HeadH),
                AvStyleHost.FuiColor("ground", AvTheme.Ground).WithAlpha(.96f),
                AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(.9f), AvChamfer.Diagonal(5f));
        Color muted = AvStyleHost.FuiColor("ink-muted", AvTheme.Dim);

        count = Text(root, "Count", AvTextRole.DataStrong, "", new Rect(Pad + 2f, -5f, 100f, 20f), muted);
        split = Text(root, "Split", AvTextRole.DataSmall, "", new Rect(Pad + 106f, -6f, Width - Pad - 106f - 34f, 18f), muted);
        split.richText = true;
        if (!embedded)
        {
            fold = AvControl.Make(root, new AvControl.Spec("", Fold, AvButtonStyle.Quiet, AvIcon.ChevronUp));
            MfdChromeLay.Place(fold.Rect, new Rect(Width - 30f, -5f, 24f, 20f));
            fold.Bracket = 0f;
        }

        var bodyGo = new GameObject("Body", typeof(RectTransform));
        body = bodyGo.GetComponent<RectTransform>();
        body.SetParent(root, false);
        MfdChromeLay.Place(body, new Rect(0f, 0f, Width, HeadH));

        float y = -HeadH, third = (Width - 2f * Pad - 2f * Gap) / 3f;
        frameButton = Tool(MfdStrings.Map.Frame, AvIcon.Focus2, MfdMapInteractions.FrameSelection, Pad, y, third);
        typeButton = Tool(MfdStrings.Map.SameType, AvIcon.Filter, MfdMapInteractions.SelectSameType, Pad + third + Gap, y, third);
        clearButton = Tool(MfdStrings.Map.ClearUpper, AvIcon.Trash, MfdMapInteractions.ClearSelectionTool, Pad + 2f * (third + Gap), y, third);
        controlButton = Tool("TAKE CONTROL", AvIcon.Pilot, InvokeControl, Pad, y, 132f);
        controlButton.SetStyle(AvButtonStyle.Primary);
        controlButton.gameObject.SetActive(false);

        float x = Pad;
        y -= RowH + Gap + 2f;
        clickKey = Group(click, "CLICK", new[] { "ADDS", "ONLY" }, SetClick, ref x, ref y);
        dragKey = Group(drag, "DRAG", new[] { "PANS", "BOXES" }, SetDrag, ref x, ref y);
        sideKey = Group(side, "BOX", new[] { "ALL", "HOSTILE", "OWN" }, SetSide, ref x, ref y);
        modesBottom = -y + SegH + Gap + 2f;

        if (embedded)
        {
            AvLay.Fill(root);
            AvLay.Fill(body);
            nextRead = 0f;
            LayoutEmbedded(layer.rect.width);
            MfdMapControls.RequestRefresh();
            return;
        }

        var slotGo = new GameObject("ViewSlot", typeof(RectTransform));
        viewSlot = slotGo.GetComponent<RectTransform>();
        viewSlot.SetParent(body, false);
        MfdChromeLay.Place(viewSlot, new Rect(0f, -modesBottom, Width, ViewRowH));
        MfdChromeLay.Rule(viewSlot, "Split", new Rect(Pad, 0f, Width - 2f * Pad, 1f),
            AvStyleHost.FuiColor("frame", AvTheme.Frame).WithAlpha(.45f)).raycastTarget = false;

        line = new AvFooter(body);
        nextRead = 0f;
        viewShown = MfdTerrainRelief.IsDrawing;
        Apply();
    }

    private static void Fold()
    {
        folded = !folded;
        Apply();
        nextRead = 0f;
    }

    private static void Apply()
    {
        if (root == null) return;
        float viewH = viewShown ? ViewRowH + Gap : 0f;
        float h = folded ? HeadH : modesBottom + viewH + LineH + Gap;
        root.sizeDelta = new Vector2(Width, h);
        back.rectTransform.sizeDelta = new Vector2(Width, h);
        body.gameObject.SetActive(!folded);
        if (viewSlot.gameObject.activeSelf != viewShown) viewSlot.gameObject.SetActive(viewShown);
        line.Place(new AvSlot(Pad, modesBottom + viewH, Width - 2f * Pad, LineH));
        fold.SetIcon(folded ? AvIcon.ChevronDown : AvIcon.ChevronUp);
    }

    private static void LayoutEmbedded(float width)
    {
        contentWidth = width;
        float usable = Mathf.Max(1f, width), actionX = 94f;
        float third = Mathf.Max(1f, (usable - actionX - Gap * 2f) / 3f);
        MfdChromeLay.Place(count.rectTransform, new Rect(0f, 0f, actionX - Gap, MfdMapControls.RowHeight));

        split.gameObject.SetActive(false);
        if (lastControlAvail && controlButton != null)
        {
            float quarter = Mathf.Max(1f, (usable - actionX - Gap * 3f) / 4f);
            MfdChromeLay.Place(controlButton.Rect, new Rect(actionX, 0f, quarter, MfdMapControls.RowHeight));
            MfdChromeLay.Place(frameButton.Rect, new Rect(actionX + quarter + Gap, 0f, quarter, MfdMapControls.RowHeight));
            MfdChromeLay.Place(typeButton.Rect, new Rect(actionX + (quarter + Gap) * 2f, 0f, quarter, MfdMapControls.RowHeight));
            MfdChromeLay.Place(clearButton.Rect, new Rect(actionX + (quarter + Gap) * 3f, 0f, quarter, MfdMapControls.RowHeight));
        }
        else
        {
            MfdChromeLay.Place(frameButton.Rect, new Rect(actionX, 0f, third, MfdMapControls.RowHeight));
            MfdChromeLay.Place(typeButton.Rect, new Rect(actionX + third + Gap, 0f, third, MfdMapControls.RowHeight));
            MfdChromeLay.Place(clearButton.Rect, new Rect(actionX + (third + Gap) * 2f, 0f, third, MfdMapControls.RowHeight));
        }
        float x = 0f, y = -MfdMapControls.RowPitch;
        PlaceGroup(clickKey, click, usable, ref x, ref y);
        PlaceGroup(dragKey, drag, usable, ref x, ref y);
        PlaceGroup(sideKey, side, usable, ref x, ref y);
    }

    private static void PlaceGroup(TMP_Text key, AvControl[] controls, float width, ref float x, ref float y)
    {
        float keyWidth = Mathf.Ceil(AvText.Width(key)) + 5f, total = GroupWidth(key, controls);
        if (x > 0f && x + total > width) { x = 0f; y -= 32f; }
        MfdChromeLay.Place(key.rectTransform, new Rect(x, y, keyWidth, 28f));
        x += keyWidth;
        for (int i = 0; i < controls.Length; i++)
        {
            float w = Mathf.Max(28f, Mathf.Ceil(controls[i].PreferredWidth));
            MfdChromeLay.Place(controls[i].Rect, new Rect(x, y, w, 28f));
            x += w + SegGap;
        }
        x += GroupGap - SegGap;
    }

    private static float GroupWidth(TMP_Text key, AvControl[] controls)
    {
        float total = Mathf.Ceil(AvText.Width(key)) + 5f;
        for (int i = 0; i < controls.Length; i++) total += Mathf.Max(28f, Mathf.Ceil(controls[i].PreferredWidth)) + (i > 0 ? SegGap : 0f);
        return total;
    }

    private static TMP_Text Text(RectTransform parent, string name, AvTextRole role, string value, Rect area, Color color)
    {
        TMP_Text t = AvText.Make(parent, name, role, value, TextAlignmentOptions.MidlineLeft);
        MfdChromeLay.Place(t.rectTransform, area);
        t.color = color;
        t.raycastTarget = false;
        AvText.Fit(t, false);
        return t;
    }

    private static AvControl Tool(string label, AvIcon icon, System.Action onClick, float x, float y, float width)
    {
        AvControl control = AvControl.Make(body, new AvControl.Spec(label, onClick, AvButtonStyle.Quiet, icon));
        MfdChromeLay.Place(control.Rect, new Rect(x, y, width, RowH));
        control.SingleLine();
        control.Bracket = 0f;
        return control;
    }

    private static TMP_Text Group(AvControl[] slots, string key, string[] names, System.Action<int> set, ref float x, ref float y)
    {
        TMP_Text label = Text(body, key, AvTextRole.Micro, key, new Rect(0f, 0f, 40f, SegH), AvStyleHost.FuiColor("key", AvTheme.RailInfo));
        float keyW = Mathf.Ceil(AvText.Width(label)) + 5f, total = keyW;
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            slots[i] = AvControl.Make(body, new AvControl.Spec(names[i], () => { set(index); nextRead = 0f; }, AvButtonStyle.Quiet));
            slots[i].SingleLine();
            slots[i].Bracket = 0f;
            total += Mathf.Ceil(slots[i].PreferredWidth) + (i > 0 ? SegGap : 0f);
        }
        if (x > Pad && x + total > Width - Pad) { x = Pad; y -= SegH + Gap; }
        MfdChromeLay.Place(label.rectTransform, new Rect(x, y, keyW, SegH));
        x += keyW;
        for (int i = 0; i < names.Length; i++)
        {
            float w = Mathf.Ceil(slots[i].PreferredWidth);
            MfdChromeLay.Place(slots[i].Rect, new Rect(x, y, w, SegH));
            x += w + SegGap;
        }
        x += GroupGap - SegGap;
        return label;
    }

    private static void SetClick(int i) { var e = CommandSettings.Current?.MapClickAdds; if (e != null) e.Value = i == 0; }

    private static void SetDrag(int i) { var e = CommandSettings.Current?.MapLeftDragBox; if (e != null) e.Value = i == 1; }

    private static void SetSide(int i) { var e = CommandSettings.Current?.MapBoxSide; if (e != null) e.Value = (MapBoxSide)i; }

    internal static void Hide()
    {
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    internal static void Reset()
    {
        if (root != null) { root.gameObject.SetActive(false); Object.Destroy(root.gameObject); }
        root = body = viewSlot = null;
        back = null;
        count = split = clickKey = dragKey = sideKey = null;
        line = null;
        frameButton = typeButton = clearButton = controlButton = fold = null;
        controlTarget = null;
        lastControlAvail = lastControlRelease = false;
        lastControlKind = UnitControlKind.None;
        lastSingleUnitId = PersistentID.None;
        lastControlLabel = "";
        lastPossessor = "";
        for (int i = 0; i < click.Length; i++) click[i] = null;
        for (int i = 0; i < drag.Length; i++) drag[i] = null;
        for (int i = 0; i < side.Length; i++) side[i] = null;
        lastTotal = lastHostile = lastOwn = -1;
        contentWidth = -1f;
    }
}
