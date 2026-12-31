using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Context menu overlay for the ARES live editor: opens a smoked-glass chamfered card on right-clicked units or ground
/// points with possess, order, tactic, logistics, and terrain actions, pooling all rows and clamping inside the screen.
/// </summary>
internal sealed class AresContextMenu
{
    private const int SortOrder = 265;
    private const float Width = 296f, Inner = Width - 16f, Lead = 20f, Margin = 8f;
    private const float HeadH = 44f, HpBarH = 2f, CellH = 25f, SectionH = 17f, RowH = 26f, Gap = 2f;
    private const int HalfChars = 16;

    private enum RowKind : byte
    {
        Default = 0,
        Primary = 1,
        Active = 2,
        Danger = 3,
        Disabled = 4,
    }

    private sealed class Row
    {
        internal RectTransform Rect;
        internal AvFrame Back;
        internal Image Rail;
        internal TMP_Text Icon, Label;
        internal AvHit Hit;
        internal Action Invoke;
        internal RowKind Kind;
        internal bool Hover;
    }

    private readonly AresEditor editor;
    private readonly AresHost host;
    private readonly GameObject canvasGo;
    private readonly RectTransform canvasRt, cardRect;
    private readonly Image leader, rail, split, hpTrack, hpFill;
    private readonly AvFrame pin, back, invulnBadge;
    private readonly TMP_Text title, kindText, invulnText;
    private readonly List<TMP_Text> factKeys = new List<TMP_Text>(8);
    private readonly List<TMP_Text> factValues = new List<TMP_Text>(8);
    private readonly List<TMP_Text> sectionLabels = new List<TMP_Text>(8);
    private readonly List<Image> sectionRules = new List<Image>(8);
    private readonly List<Row> rows = new List<Row>(24);
    private readonly List<Unit> targets = new List<Unit>(32);

    private float layoutY;
    private int factsUsed, sectionsUsed, rowsUsed;
    private bool hasActiveSection;
    private Color accentTone;

    internal bool Visible => canvasGo != null && canvasGo.activeSelf;

    internal AresContextMenu(AresEditor editor, AresHost host, Transform parent)
    {
        this.editor = editor;
        this.host = host;

        canvasGo = new GameObject("AresContextMenu", typeof(RectTransform));
        canvasRt = (RectTransform)canvasGo.transform;
        canvasRt.SetParent(parent, false);
        AvLay.Fill(canvasRt);
        Canvas canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.overrideSorting = true;
        canvas.sortingOrder = SortOrder;
        CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        canvasGo.AddComponent<GraphicRaycaster>();

        cardRect = AvLay.Child(canvasRt, "Card");
        cardRect.anchorMin = cardRect.anchorMax = Vector2.zero;
        cardRect.pivot = new Vector2(0f, 1f);

        leader = AvLay.Solid(cardRect, "Leader", Color.clear);
        leader.raycastTarget = false;

        pin = AvFrame.Add(cardRect, "Pin", default);
        pin.Radius = 0f;
        pin.Stroke = 1.6f;
        pin.Fill = false;
        pin.Shade = 0f;
        pin.raycastTarget = false;

        back = AvFrame.Add(cardRect, "Back", AvChamfer.Diagonal(6f));
        back.TacticalCut = 6f;
        back.Stroke = 1f;
        back.Shade = 0.04f;
        back.raycastTarget = true;
        AvHit blocker = AvHit.On(back);
        blocker.Focusable = false;

        rail = AvLay.Solid(cardRect, "AccentRail", Color.clear);
        rail.raycastTarget = false;

        title = AvText.Make(cardRect, "Title", AvTextRole.Head, "", TextAlignmentOptions.MidlineLeft);
        title.overflowMode = TextOverflowModes.Ellipsis;
        title.raycastTarget = false;
        AvText.Fit(title, false);

        invulnBadge = AvFrame.Add(cardRect, "InvulnBadge", default);
        invulnBadge.Stroke = 1f;
        invulnBadge.Shade = 0f;
        invulnBadge.raycastTarget = false;
        invulnText = AvText.Make(invulnBadge.rectTransform, "Text", AvTextRole.Micro, MfdStrings.Ares.Invulnerable, TextAlignmentOptions.Center);
        invulnText.overflowMode = TextOverflowModes.Ellipsis;
        invulnText.raycastTarget = false;
        AvText.Size(invulnText, AvTypeScale.Floor);
        AvText.Fit(invulnText, false);
        AvLay.Fill(invulnText.rectTransform);
        AvLay.Show(invulnBadge, false);

        kindText = AvText.Make(cardRect, "Kind", AvTextRole.Micro, "", TextAlignmentOptions.MidlineLeft);
        kindText.overflowMode = TextOverflowModes.Ellipsis;
        kindText.raycastTarget = false;
        AvText.Fit(kindText, false);

        hpTrack = AvLay.Solid(cardRect, "HpTrack", Color.clear);
        hpTrack.raycastTarget = false;
        hpFill = AvLay.Solid(cardRect, "HpFill", Color.clear);
        hpFill.raycastTarget = false;

        split = AvLay.Solid(cardRect, "Split", Color.clear);
        split.raycastTarget = false;

        canvasGo.SetActive(false);
    }

    internal bool Covers(Vector2 screenPos) =>
        Visible && cardRect != null && RectTransformUtility.RectangleContainsScreenPoint(cardRect, screenPos, null);

    internal void ShowUnit(Unit unit, Vector2 screenPos)
    {
        if (unit == null || unit.disabled)
        {
            Hide();
            return;
        }

        Color tone = SideTone(unit);
        bool invuln = AresCheats.IsInvulnerable(unit);
        float hp = Mathf.Clamp01(AresHost.Health01(unit));
        float fuel = AresHost.Fuel01(unit);
        string name = AresHost.NameOf(unit);
        string subtitle = FactionTag(unit) + "  ·  " + KindLabel(unit);

        BeginCard(name, subtitle, tone, showInvuln: invuln, hp01: hp);

        AddFact("HP", Mathf.RoundToInt(hp * 100f) + "%", HealthTone(hp), false);
        AddFact("SPD", unit is Building ? "–" : Mathf.RoundToInt(unit.speed * 3.6f) + " km/h", Color.clear, false);
        if (AresHost.Airborne(unit))
            AddFact("ALT", Mathf.RoundToInt(AresHost.Agl(unit) / 10f) * 10 + " m", Color.clear, false);
        else if (fuel >= 0f)
            AddFact("FUEL", Mathf.RoundToInt(fuel * 100f) + "%", fuel < 0.2f ? AvInk.State(AvState.Caution) : Color.clear, false);
        AddFact("ORD", ShortOrder(unit), Color.clear, true);
        FinishFacts();

        // Orders section: only when another selection can be tasked onto this unit.
        if (editor.Selection.Count > 0 && !editor.Selection.Contains(unit))
        {
            BeginSection("ORDERS");
            int selCount = editor.Selection.Count;
            bool hostile = AresHost.Hostile(editor.Selection[0], unit);
            string label = hostile ? MfdStrings.Ares.AttackTarget(name, selCount) : MfdStrings.Ares.FollowTarget(name, selCount);
            AddFullRow(label, hostile ? AvIcon.Crosshair : AvIcon.Focus2, hostile ? RowKind.Danger : RowKind.Primary, () =>
            {
                if (unit != null && !unit.disabled && editor.Selection.Count > 0)
                    host.Order(editor.Selection, default, unit, queue: false, cycle: false);
            });
        }

        // Control section: primary Zeus action.
        BeginSection("CONTROL");
        UnitControlState.TryGetMapAction(unit, out UnitControlAction ctrl);
        if (ctrl.Available)
        {
            string label = !string.IsNullOrEmpty(ctrl.Label) ? ctrl.Label : MfdStrings.Ares.Possess;
            AvIcon icon = unit is Aircraft ? AvIcon.Pilot : AvIcon.Joystick;
            AddFullRow(label, icon, RowKind.Primary, () =>
            {
                if (unit != null && !unit.disabled) editor.TakeControl(unit, false);
            });
        }
        else if (AresHost.CanCaptureAndFly(unit))
        {
            AddFullRow(MfdStrings.Ares.CaptureAndFly, AvIcon.Plane, RowKind.Primary, () =>
            {
                if (unit != null && !unit.disabled) editor.TakeControl(unit, true);
            });
        }
        else
        {
            string reason = !string.IsNullOrEmpty(ctrl.Reason) ? ctrl.Reason : MfdStrings.Ares.PossessUnavailable;
            AddFullRow(MfdStrings.Ares.Possess + " · " + reason, AvIcon.Pilot, RowKind.Disabled, null);
        }

        AddPairRow(
            MfdStrings.Ares.Follow, AvIcon.Focus2, RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) editor.Focus(unit);
            },
            MfdStrings.Ares.Attributes, AvIcon.AdjustmentsHorizontal, RowKind.Default, () =>
            {
                if (unit == null || unit.disabled) return;
                if (!editor.Selection.Contains(unit)) editor.Pick(unit, add: false);
                editor.Details = true;
            });

        // Tactics section for mobile/non-building units.
        if (!(unit is Building))
        {
            BeginSection("TACTICS");
            AddPairRow(
                MfdStrings.Ares.Hold, AvIcon.PlayerPause, RowKind.Default, () =>
                {
                    if (unit != null && !unit.disabled) host.Halt(TargetsFor(unit));
                },
                MfdStrings.Ares.Free, AvIcon.PlayerPlay, RowKind.Default, () =>
                {
                    if (unit != null && !unit.disabled) host.Release(TargetsFor(unit));
                });
            AddPairRow(
                MfdStrings.Ares.SelectNearby, AvIcon.Stack2, RowKind.Default, () =>
                {
                    if (unit != null && !unit.disabled) editor.SelectNearby(unit, 300f);
                },
                MfdStrings.Ares.SelectSameType, AvIcon.Filter, RowKind.Default, () =>
                {
                    if (unit != null && !unit.disabled) editor.SelectSameType(unit);
                });
        }

        // Logistics & State section.
        BeginSection("STATE");
        AddPairRow(
            MfdStrings.Ares.Repair, AvIcon.Refresh, RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) host.Repair(TargetsFor(unit));
            },
            MfdStrings.Ares.Rearm, AvIcon.Bolt, RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) host.Rearm(TargetsFor(unit));
            });
        AddPairRow(
            invuln ? MfdStrings.Ares.InvulnOn : MfdStrings.Ares.InvulnOff, AvIcon.Shield, invuln ? RowKind.Active : RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) host.ToggleInvulnerable(TargetsFor(unit));
            },
            MfdStrings.Ares.SwitchSide, AvIcon.Flag, RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) host.CycleSide(TargetsFor(unit));
            });
        AddPairRow(
            MfdStrings.Ares.FullRestore, AvIcon.Wrench, RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) host.FullRestore(TargetsFor(unit));
            },
            MfdStrings.Ares.CopyUnit, AvIcon.Copy, RowKind.Default, () =>
            {
                if (unit != null && !unit.disabled) host.Copy(TargetsFor(unit));
            });

        // Danger section.
        BeginSection("DANGER");
        AddPairRow(
            MfdStrings.Ares.Destroy, AvIcon.Skull, RowKind.Danger, () =>
            {
                if (unit != null && !unit.disabled) host.Destroy(TargetsFor(unit));
            },
            MfdStrings.Ares.Delete, AvIcon.Trash, RowKind.Danger, () =>
            {
                if (unit != null && !unit.disabled) host.Delete(TargetsFor(unit));
            });

        FinishCard(screenPos, tone);
    }

    internal void ShowGround(GlobalPosition at, Vector2 screenPos)
    {
        Vector3 g = AresHost.Ground(at, out bool water);
        int asl = Mathf.RoundToInt(g.y - Datum.LocalSeaY);
        Color tone = water ? AvInk.Key : AvInk.Select;
        string surface = water ? "WATER" : "LAND";

        BeginCard(MfdStrings.Ares.GroundPoint, surface + "  ·  " + asl + " m ASL", tone, showInvuln: false, hp01: -1f);

        AddFact("GRID", (at.x * 0.001f).ToString("0.0") + " E  " + (at.z * 0.001f).ToString("0.0") + " N", Color.clear, false);
        AddFact("ASL", asl + " m", water ? AvInk.Key : Color.clear, false);
        FinishFacts();

        GlobalPosition point = at;
        BeginSection("ACTIONS");
        AddFullRow(MfdStrings.Ares.SpawnHere, AvIcon.MapPin, RowKind.Primary, () => host.PlaceAt(point, host.Heading));
        AddFullRow(MfdStrings.Ares.PasteHere, AvIcon.Clipboard, RowKind.Default, () => host.Paste(point));
        AddPairRow(
            MfdStrings.Ares.TeleportHere, AvIcon.ArrowUpRight, RowKind.Default, () => host.TeleportMe(point),
            MfdStrings.Ares.JumpHere, AvIcon.Camera, RowKind.Default, () => editor.Jump(point));

        BeginSection("POWERS");
        AddPairRow(
            MfdStrings.Ares.StrikeHere, AvIcon.Bomb, RowKind.Default, () => host.StrikeAt(point),
            MfdStrings.Ares.FireHere, AvIcon.Flame, RowKind.Default, () => host.FireAt(point));
        AddPairRow(
            MfdStrings.Ares.RepairHere, AvIcon.Wrench, RowKind.Default, () => host.RepairAreaAt(point),
            MfdStrings.Ares.LevelHere, AvIcon.Building, RowKind.Danger, () => host.LevelAt(point));

        FinishCard(screenPos, tone);
    }

    internal void Hide()
    {
        if (canvasGo == null || !canvasGo.activeSelf) return;
        canvasGo.SetActive(false);
        for (int i = 0; i < rows.Count; i++) rows[i].Invoke = null;
    }

    internal void Destroy()
    {
        if (canvasGo != null) UnityEngine.Object.Destroy(canvasGo);
        factKeys.Clear();
        factValues.Clear();
        sectionLabels.Clear();
        sectionRules.Clear();
        rows.Clear();
        targets.Clear();
    }

    private List<Unit> TargetsFor(Unit unit)
    {
        targets.Clear();
        if (editor.Selection.Contains(unit))
        {
            for (int i = 0; i < editor.Selection.Count; i++)
            {
                Unit selected = editor.Selection[i];
                if (selected != null && !selected.disabled) targets.Add(selected);
            }
        }
        if (targets.Count == 0 && unit != null && !unit.disabled) targets.Add(unit);
        return targets;
    }

    private void BeginCard(string head, string subtitle, Color tone, bool showInvuln, float hp01)
    {
        accentTone = tone;
        factsUsed = sectionsUsed = rowsUsed = 0;
        hasActiveSection = false;
        factCol = 0;
        factRowY = hp01 >= 0f ? HeadH + 4f : HeadH - 4f;

        Color fill = Color.Lerp(AvInk.Ground, AvInk.Surface, 0.25f).WithAlpha(0.985f);
        Color rim = AvInk.Hairline.WithAlpha(0.95f);
        back.Paint(fill, rim);
        back.SetBracket(6f, tone.WithAlpha(0.55f));
        back.SetTopSpecular(AvInk.Ink.WithAlpha(0.10f));
        rail.color = tone;

        float badgeW = 0f;
        if (showInvuln)
        {
            AvText.Set(invulnText, MfdStrings.Ares.Invulnerable);
            badgeW = Mathf.Clamp(AvText.Width(invulnText) + 12f, 52f, 96f);
        }
        float titleW = showInvuln ? Inner - 10f - badgeW : Inner - 4f;
        AvLay.Place(title.rectTransform, 12f, 5f, titleW, 19f);
        AvText.Set(title, head);
        title.color = AvInk.Ink;

        AvLay.Show(invulnBadge, showInvuln);
        if (showInvuln)
        {
            Color caution = AvInk.State(AvState.Caution);
            AvLay.Place(invulnBadge.rectTransform, Width - 10f - badgeW, 7f, badgeW, 15f);
            invulnBadge.Paint(caution.WithAlpha(0.18f), caution.WithAlpha(0.8f));
            invulnText.color = caution;
        }

        AvLay.Place(kindText.rectTransform, 12f, 23f, Inner - 4f, 13f);
        AvText.Set(kindText, subtitle);
        kindText.color = tone;

        bool showHp = hp01 >= 0f;
        AvLay.Show(hpTrack, showHp);
        AvLay.Show(hpFill, showHp);
        if (showHp)
        {
            AvLay.Place(hpTrack.rectTransform, 12f, 39f, Inner - 8f, HpBarH);
            AvLay.Place(hpFill.rectTransform, 12f, 39f, Mathf.Max(2f, (Inner - 8f) * hp01), HpBarH);
            hpTrack.color = AvInk.Hairline.WithAlpha(0.35f);
            hpFill.color = HealthTone(hp01);
        }
    }

    private int factCol;
    private float factRowY;

    private void AddFact(string key, string value, Color tone, bool forceWide)
    {
        float colW = (Inner - 12f) * 0.5f;
        bool wide = forceWide || (value != null && value.Length > HalfChars);
        if (wide && factCol == 1)
        {
            factRowY += CellH;
            factCol = 0;
        }

        TMP_Text k = PoolText(factKeys, factsUsed, AvTextRole.Micro, "FactKey");
        TMP_Text v = PoolText(factValues, factsUsed, AvTextRole.DataSmall, "FactVal");
        factsUsed++;

        float x = 12f + factCol * (colW + 8f);
        float w = wide ? Inner - 8f : colW;
        AvLay.Place(k.rectTransform, x, factRowY, w, 11f);
        AvLay.Place(v.rectTransform, x, factRowY + 10f, w, 14f);
        AvText.Set(k, key);
        k.color = AvInk.Key;
        AvText.Set(v, value);
        v.color = tone.a > 0f ? tone : AvInk.Ink;

        if (wide || factCol == 1)
        {
            factRowY += CellH;
            factCol = 0;
        }
        else factCol = 1;
    }

    private void FinishFacts()
    {
        if (factCol == 1) factRowY += CellH;
        ParkText(factKeys, factsUsed);
        ParkText(factValues, factsUsed);

        layoutY = factRowY + 4f;
        AvLay.Place(split.rectTransform, 8f, layoutY, Inner, 1f);
        split.color = AvInk.Hairline.WithAlpha(0.6f);
        layoutY += 5f;
    }

    private void BeginSection(string label)
    {
        if (hasActiveSection) layoutY += 3f;
        hasActiveSection = true;
        TMP_Text text = PoolText(sectionLabels, sectionsUsed, AvTextRole.Micro, "Section");
        Image rule = PoolRule(sectionsUsed);
        sectionsUsed++;
        AvText.Set(text, label);
        text.color = AvInk.Muted;
        AvLay.Place(text.rectTransform, 12f, layoutY, Inner - 8f, SectionH - 2f);
        float labelW = Mathf.Min(Inner - 16f, AvText.Width(text) + 8f);
        AvLay.Place(rule.rectTransform, 12f + labelW, layoutY + (SectionH - 2f) * 0.5f, Mathf.Max(0f, Inner - labelW - 12f), 1f);
        rule.color = AvInk.Hairline.WithAlpha(0.32f);
        layoutY += SectionH;
    }

    private void AddFullRow(string label, AvIcon icon, RowKind kind, Action action)
    {
        FillRow(RowAt(rowsUsed++), label, icon, kind, action, 8f, layoutY, Inner);
        layoutY += RowH + Gap;
    }

    private void AddPairRow(string leftLabel, AvIcon leftIcon, RowKind leftKind, Action leftAction,
        string rightLabel, AvIcon rightIcon, RowKind rightKind, Action rightAction)
    {
        float halfW = (Inner - Gap) * 0.5f;
        FillRow(RowAt(rowsUsed++), leftLabel, leftIcon, leftKind, leftAction, 8f, layoutY, halfW);
        FillRow(RowAt(rowsUsed++), rightLabel, rightIcon, rightKind, rightAction, 8f + halfW + Gap, layoutY, halfW);
        layoutY += RowH + Gap;
    }

    private void FinishCard(Vector2 screenPos, Color tone)
    {
        ParkText(sectionLabels, sectionsUsed);
        for (int i = sectionsUsed; i < sectionRules.Count; i++) AvLay.Show(sectionRules[i], false);
        for (int i = rowsUsed; i < rows.Count; i++)
        {
            rows[i].Invoke = null;
            AvLay.Show(rows[i].Rect, false);
        }

        float height = layoutY + 7f;
        cardRect.sizeDelta = new Vector2(Width, height);
        AvLay.Place(back.rectTransform, 0f, 0f, Width, height);
        AvLay.Place(rail.rectTransform, 1f, 9f, 3f, Mathf.Max(0f, height - 18f));

        canvasGo.SetActive(true);
        canvasRt.SetAsLastSibling();

        if (ToCanvas(screenPos, out Vector2 point) && canvasRt.rect.width > 1f && canvasRt.rect.height > 1f)
        {
            Vector2 bounds = canvasRt.rect.size;
            bool flipX = point.x + Lead + Width + Margin > bounds.x;
            bool flipY = point.y - Lead - height < Margin && point.y + Lead + height <= bounds.y - Margin;
            float maxX = Mathf.Max(Margin, bounds.x - Width - Margin);
            float minY = height + Margin;
            float maxY = Mathf.Max(minY, bounds.y - Margin);
            float targetX = flipX ? point.x - Lead - Width : point.x + Lead;
            float targetY = flipY ? point.y + Lead + height : point.y - Lead;
            var corner = new Vector2(Mathf.Clamp(targetX, Margin, maxX), Mathf.Clamp(targetY, minY, maxY));
            cardRect.anchoredPosition = corner;
            Pin(point - corner, new Vector2(flipX ? Width : 0f, flipY ? -height : 0f), tone);
        }
        else
        {
            AvLay.Show(leader, false);
            AvLay.Show(pin, false);
        }
    }

    private void Pin(Vector2 point, Vector2 corner, Color tone)
    {
        AvLay.Show(leader, true);
        AvLay.Show(pin, true);
        Vector2 run = corner - point;
        RectTransform line = leader.rectTransform;
        line.anchorMin = line.anchorMax = new Vector2(0f, 1f);
        line.pivot = new Vector2(0f, 0.5f);
        line.anchoredPosition = point;
        line.sizeDelta = new Vector2(run.magnitude, 1.5f);
        line.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(run.y, run.x) * Mathf.Rad2Deg);
        leader.color = tone.WithAlpha(0.85f);

        RectTransform ring = pin.rectTransform;
        ring.anchorMin = ring.anchorMax = new Vector2(0f, 1f);
        ring.pivot = new Vector2(0.5f, 0.5f);
        ring.anchoredPosition = point;
        ring.sizeDelta = new Vector2(12f, 12f);
        pin.Paint(Color.clear, tone);
    }

    private bool ToCanvas(Vector2 screenPos, out Vector2 point)
    {
        if (canvasRt == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, screenPos, null, out Vector2 local))
        {
            point = default;
            return false;
        }
        point = local + Vector2.Scale(canvasRt.rect.size, canvasRt.pivot);
        return true;
    }

    private TMP_Text PoolText(List<TMP_Text> pool, int index, AvTextRole role, string prefix)
    {
        while (pool.Count <= index)
        {
            TMP_Text t = AvText.Make(cardRect, prefix + " " + pool.Count, role, "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(t, false);
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.raycastTarget = false;
            pool.Add(t);
        }
        TMP_Text slot = pool[index];
        AvLay.Show(slot, true);
        return slot;
    }

    private Image PoolRule(int index)
    {
        while (sectionRules.Count <= index)
        {
            Image r = AvLay.Solid(cardRect, "SectionRule " + sectionRules.Count, Color.clear);
            r.raycastTarget = false;
            sectionRules.Add(r);
        }
        Image slot = sectionRules[index];
        AvLay.Show(slot, true);
        return slot;
    }

    private static void ParkText(List<TMP_Text> pool, int from)
    {
        for (int i = from; i < pool.Count; i++) AvLay.Show(pool[i], false);
    }

    private Row RowAt(int index)
    {
        while (rows.Count <= index)
        {
            var row = new Row();
            row.Rect = AvLay.Child(cardRect, "Row " + rows.Count);
            row.Back = AvFrame.Add(row.Rect, "Back", default);
            row.Back.Radius = 0f;
            row.Back.Shade = 0f;
            AvLay.Fill(row.Back.rectTransform);
            row.Rail = AvLay.Solid(row.Rect, "Rail", Color.clear);
            row.Rail.raycastTarget = false;
            row.Icon = AvIcons.Make(row.Rect, AvIcon.Target, 14f, Color.white);
            row.Icon.raycastTarget = false;
            row.Label = AvText.Make(row.Rect, "Label", AvTextRole.Label, "", TextAlignmentOptions.MidlineLeft);
            row.Label.overflowMode = TextOverflowModes.Ellipsis;
            row.Label.raycastTarget = false;
            AvText.Fit(row.Label, false);

            row.Hit = AvHit.On(row.Back);
            Row captured = row;
            row.Hit.Hover = h => { captured.Hover = h; PaintRow(captured); };
            row.Hit.Click = e =>
            {
                if (e.button != PointerEventData.InputButton.Left || captured.Kind == RowKind.Disabled) return;
                Action invoke = captured.Invoke;
                AvInput.Deselect();
                Hide();
                invoke?.Invoke();
            };
            rows.Add(row);
        }
        return rows[index];
    }

    private void FillRow(Row row, string label, AvIcon icon, RowKind kind, Action action, float x, float y, float width)
    {
        AvLay.Show(row.Rect, true);
        AvLay.Place(row.Rect, x, y, width, RowH);
        AvLay.Place(row.Rail.rectTransform, 0f, 3f, 2f, RowH - 6f);
        AvLay.Place(row.Icon.rectTransform, 7f, (RowH - 14f) * 0.5f, 15f, 15f);
        AvLay.Place(row.Label.rectTransform, 26f, 0f, Mathf.Max(1f, width - 32f), RowH);
        AvIcons.Set(row.Icon, icon, 14f);
        AvText.Set(row.Label, label);
        row.Kind = kind;
        row.Invoke = kind == RowKind.Disabled ? null : action;
        row.Hover = false;
        row.Hit.Interactable = kind != RowKind.Disabled;
        row.Hit.Refuses = false;
        row.Hit.Cue = kind == RowKind.Danger ? AvUiCue.Caution : kind == RowKind.Primary ? AvUiCue.Engage : AvUiCue.Press;
        PaintRow(row);
    }

    private void PaintRow(Row row)
    {
        Color danger = AvInk.State(AvState.Danger);
        Color caution = AvInk.State(AvState.Caution);
        Color select = AvInk.Select;

        switch (row.Kind)
        {
            case RowKind.Primary:
                row.Back.Stroke = row.Hover ? 1f : 0f;
                row.Back.Paint(select.WithAlpha(row.Hover ? 0.28f : 0.14f), row.Hover ? select.WithAlpha(0.85f) : Color.clear);
                row.Back.SetBottomBar(1f, select.WithAlpha(0.55f));
                row.Rail.color = select;
                row.Icon.color = Color.white;
                row.Label.color = Color.white;
                break;

            case RowKind.Active:
                row.Back.Stroke = 0f;
                row.Back.Paint(caution.WithAlpha(row.Hover ? 0.24f : 0.12f), Color.clear);
                row.Back.SetBottomBar(1f, caution.WithAlpha(0.45f));
                row.Rail.color = caution;
                row.Icon.color = caution;
                row.Label.color = row.Hover ? Color.white : AvInk.Ink;
                break;

            case RowKind.Danger:
                row.Back.Stroke = 0f;
                row.Back.Paint(danger.WithAlpha(row.Hover ? 0.26f : 0.08f), Color.clear);
                row.Back.SetBottomBar(1f, danger.WithAlpha(row.Hover ? 0.7f : 0.28f));
                row.Rail.color = row.Hover ? danger : danger.WithAlpha(0.6f);
                row.Icon.color = row.Hover ? Color.white : danger;
                row.Label.color = row.Hover ? Color.white : danger;
                break;

            case RowKind.Disabled:
                row.Back.Stroke = 0f;
                row.Back.Paint(Color.clear, Color.clear);
                row.Back.SetBottomBar(1f, AvInk.Hairline.WithAlpha(0.22f));
                row.Rail.color = Color.clear;
                row.Icon.color = AvInk.Muted;
                row.Label.color = AvInk.Muted;
                break;

            default:
                AvRowChrome.Flat(row.Back, false, row.Hover);
                row.Rail.color = row.Hover ? accentTone : Color.clear;
                row.Icon.color = row.Hover ? Color.white : select;
                row.Label.color = row.Hover ? Color.white : AvInk.Ink;
                break;
        }
    }

    private static Color SideTone(Unit unit) =>
        unit != null && unit.NetworkHQ != null && unit.NetworkHQ.faction != null
            ? Color.Lerp(unit.NetworkHQ.faction.color, Color.white, 0.2f)
            : AvInk.Dim;

    private static string FactionTag(Unit unit) =>
        unit != null && unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionTag : "–";

    private static string KindLabel(Unit unit) => AresHost.KindOf(unit) switch
    {
        AresKind.Air => MfdStrings.Extras.Air,
        AresKind.Naval => MfdStrings.Extras.Naval,
        AresKind.Structure => MfdStrings.Extras.Struct,
        _ => MfdStrings.Extras.Ground,
    };

    private static Color HealthTone(float hp01) =>
        hp01 < 0.3f ? AvInk.State(AvState.Danger) : hp01 < 0.65f ? AvInk.State(AvState.Caution) : AvInk.State(AvState.Ready);

    private static string ShortOrder(Unit unit)
    {
        AresRoute<AresHost.Leg> route = AresHost.RouteOf(unit);
        if (route == null) return MfdStrings.Ares.NoOrders;
        if (route.Done) return unit is Aircraft ? MfdStrings.Ares.AtLastWaypoint : MfdStrings.Ares.Holding;
        string state = route.Current.Attack ? MfdStrings.Ares.Attacking
            : route.Current.Target != null ? MfdStrings.Ares.Following
            : route.Cycles ? MfdStrings.Ares.OnPatrol
            : MfdStrings.Ares.OnItsWay;
        return route.Count > 1 ? state + MfdStrings.Ares.WaypointProgress(route.Index + 1, route.Count) : state;
    }
}
