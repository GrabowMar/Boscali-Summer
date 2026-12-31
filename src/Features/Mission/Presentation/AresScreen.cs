using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

/// <summary>
/// Manages the ARES live editor windows, the top-center Zeus command bar, and the right-click context menu overlay.
/// </summary>
internal sealed class AresScreen
{
    private const int WindowOrder = 255, TopBarOrder = 258, ListRows = 20;
    private const float Pad = 8f, TitleBar = 30f, CreateWidth = 440f, CreateHeight = 1010f, SideWidth = 330f;
    private const float TopBarH = 38f, UnitsHeight = 880f, DetailsHeight = 480f;

    private static readonly string[] Sides = { MfdStrings.Ares.All, AresHost.SideLabels[0], AresHost.SideLabels[1], AresHost.SideLabels[2], AresHost.SideLabels[3] };
    private static readonly string[] Kinds = { MfdStrings.Ares.Units, MfdStrings.Extras.Air, MfdStrings.Extras.Ground, MfdStrings.Extras.Naval, MfdStrings.Extras.Struct };
    private static readonly string[] SortLabels = { MfdStrings.Ares.SortSide, MfdStrings.Ares.SortDist, MfdStrings.Ares.SortName };
    private static readonly float[] SkillPresets = { 0.25f, 0.5f, 0.75f, 1f };
    private static readonly string[] SkillPresetLabels = { "25%", "50%", "75%", "100%" };

    private readonly AresEditor editor;
    private readonly AresHost host;
    private readonly AresMarks marks;
    private readonly AvWindow create, units, details;
    private readonly TopCommandBar topBar;
    private readonly AresContextMenu contextMenu;
    private readonly List<Unit> listed = new List<Unit>(256);
    private AvConsole console;
    private AresTabs.AresScrollCatalog list;
    private AresUnitSort sortMode;
    private int side, kind, shownCount = -1;
    private Unit shownFirst;
    private Vector3 sortEye;
    private string query = "";
    private bool drawnOnce, wasOn;

    internal RectTransform Root { get; }
    internal bool ContextMenuOpen => contextMenu != null && contextMenu.Visible;

    internal AresScreen(AresEditor editor, AresHost host, AresTabs tabs, Transform parent)
    {
        this.editor = editor;
        this.host = host;
        Root = (RectTransform)new GameObject("AresScreen", typeof(RectTransform)).transform;
        Root.SetParent(parent, false);
        marks = new AresMarks(editor, host, Root);
        create = BuildCreate(tabs);
        units = BuildUnits();
        details = BuildDetails();
        topBar = new TopCommandBar(editor, host, Root);
        contextMenu = new AresContextMenu(editor, host, Root);
    }

    internal void Destroy()
    {
        console.Unregister();
        contextMenu.Destroy();
        topBar.Destroy();
        Show(create, false);
        Show(units, false);
        Show(details, false);
        marks.Destroy();
        UnityEngine.Object.Destroy(Root.gameObject);
    }

    // No camera = nothing to draw: the editor is closed, away in a unit, or under the map.
    internal void Draw(Camera camera)
    {
        bool on = camera != null && !editor.Hidden;
        if (!on) contextMenu.Hide();
        if (!on && drawnOnce && !wasOn) return;
        drawnOnce = true;
        wasOn = on;
        marks.SetVisible(on);
        topBar.SetVisible(on);
        Show(create, on);
        Show(units, on);
        Show(details, on && editor.Details);
        if (on)
        {
            topBar.Refresh(camera);
            marks.Paint(camera);
        }
    }

    internal void OpenUnitMenu(Unit unit, Vector2 screenPos)
    {
        if (unit == null || unit.disabled || editor.Hidden)
        {
            CloseContextMenu();
            return;
        }
        contextMenu.ShowUnit(unit, screenPos);
    }

    internal void OpenGroundMenu(GlobalPosition at, Vector2 screenPos)
    {
        if (editor.Hidden)
        {
            CloseContextMenu();
            return;
        }
        contextMenu.ShowGround(at, screenPos);
    }

    internal void CloseContextMenu() => contextMenu.Hide();

    internal bool Covers(Vector2 mouse) =>
        Covers(create, mouse) || Covers(units, mouse) || Covers(details, mouse) ||
        topBar.Covers(mouse) || contextMenu.Covers(mouse);

    private static bool Covers(AvWindow window, Vector2 mouse) =>
        window.Visible && RectTransformUtility.RectangleContainsScreenPoint(window.Root, mouse, null);

    private static void Show(AvWindow window, bool on)
    {
        if (on) window.Show();
        else window.Hide();
    }

    private AvWindow Panel(string id, string title, float width, float height, float edge, float inset, bool closes, float top = Pad)
    {
        AvWindow window = AvWindow.Build(Root, id, title, width, height, WindowOrder);
        window.Opaque = true;
        window.Footer.SetShown(false);
        if (!closes) AvLay.Show(window.CloseControl, false);
        window.Root.anchorMin = window.Root.anchorMax = window.Root.pivot = new Vector2(edge, 1f);
        window.Root.anchoredPosition = new Vector2(edge > 0f ? -inset : inset, -top);
        return window;
    }

    private AvWindow BuildCreate(AresTabs tabs)
    {
        AvWindow window = Panel("ares-create", MfdStrings.Ares.Title, CreateWidth + 2f * Pad, CreateHeight, 1f, Pad, closes: false);
        RectTransform body = AvLay.Child(window.Root, "Tabs");
        float height = CreateHeight - TitleBar - 2f * Pad;
        AvLay.Place(body, Pad, TitleBar + Pad, CreateWidth, height);
        console = AvConsole.Build(body, "", MfdStrings.Ares.Title, tabs.Count, CreateWidth, height);
        var items = new (AvIcon icon, string label)[tabs.Count];
        for (int i = 0; i < items.Length; i++) items[i] = (tabs.Icon(i), tabs.Label(i));
        AvTabBar bar = console.Tabs(items);
        for (int i = 0; i < items.Length; i++)
        {
            bar.SetTip(i, tabs.Help(i));
            tabs.Build(i, i, console.Page(i), console);
        }
        console.PageChanged += page => console.SetTitle(tabs.Title(page));
        console.SetTitle(tabs.Title(0));
        console.Finish();
        return window;
    }

    private AvWindow BuildUnits()
    {
        AvWindow window = Panel("ares-units", MfdStrings.Ares.UnitsTitle, SideWidth, UnitsHeight, 0f, Pad, closes: false);
        AvFlow flow = window.Body;
        flow.Add(AvSegmented.Strip(flow.Content, Sides, () => side, v => { side = v; List(true); }));
        flow.Add(AvSegmented.Strip(flow.Content, Kinds, () => kind, v => { kind = v; List(true); }));
        flow.Add(AvSegmented.Strip(flow.Content, SortLabels, () => (int)sortMode, v => { sortMode = (AresUnitSort)v; List(true); }));
        flow.Add(new AresTabs.AresSearchBar(flow.Content, MfdStrings.Ares.FilterUnits, q => { query = q; List(true); }));
        list = flow.Add(new AresTabs.AresScrollCatalog(flow.Content, ListRows, PickListed, RightPickListed));
        AvButtons primaryActions = flow.Buttons(
            new AvControl.Spec(MfdStrings.Ares.Attributes, () => editor.Details = editor.Selection.Count > 0, AvButtonStyle.Default, AvIcon.AdjustmentsHorizontal),
            new AvControl.Spec(MfdStrings.Ares.Follow, () => { if (editor.Selection.Count > 0 && editor.Selection[0] != null) editor.Focus(editor.Selection[0]); }, AvButtonStyle.Default, AvIcon.Focus2));
        AvButtons secondaryActions = flow.Buttons(
            new AvControl.Spec(MfdStrings.Ares.TakeControl, () => { if (editor.Selection.Count > 0 && editor.Selection[0] != null) editor.TakeControl(editor.Selection[0], false); }, AvButtonStyle.Default, AvIcon.Pilot),
            new AvControl.Spec(MfdStrings.Ares.Delete, () => { if (editor.Selection.Count > 0) host.Delete(editor.Selection); }, AvButtonStyle.Danger, AvIcon.Trash));
        window.Ticker.Add(-1, AvTickRate.Slow, () => List(false));
        window.Ticker.Add(-1, AvTickRate.Fast, () =>
        {
            int count = editor.Selection.Count;
            Unit first = count > 0 ? editor.Selection[0] : null;
            bool hasSel = count > 0 && first != null;
            primaryActions.Controls[0].Interactable = primaryActions.Controls[1].Interactable = hasSel;
            secondaryActions.Controls[0].Interactable = secondaryActions.Controls[1].Interactable = hasSel;
            if (count != shownCount || first != shownFirst) List(false);
        });
        return window;
    }

    private void List(bool fromTop)
    {
        FactionHQ only = side > 0 ? AresHost.SideHq(side - 1) : null;
        listed.Clear();
        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (!AresEditor.Shows(unit) || (side > 0 && (only == null || unit.NetworkHQ != only))) continue;
            if (kind == 0 ? !(unit is Building) : (int)AresHost.KindOf(unit) == kind - 1) listed.Add(unit);
        }
        switch (sortMode)
        {
            case AresUnitSort.Distance:
                CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
                sortEye = cam != null ? cam.transform.position : Vector3.zero;
                listed.Sort(ByDistance);
                break;
            case AresUnitSort.Name:
                listed.Sort(ByName);
                break;
            default:
                listed.Sort(BySideKindName);
                break;
        }
        units.SetTitle(MfdStrings.Ares.UnitsCount(listed.Count));
        shownCount = editor.Selection.Count;
        shownFirst = shownCount > 0 ? editor.Selection[0] : null;
        list.Bind(listed.Count, i => editor.Selection.Contains(listed[i]), query, i => AresHost.KindOf(listed[i]),
            i => AresHost.NameOf(listed[i]), i => Tag(listed[i]) + " · " + Range(listed[i]), false, fromTop);
    }

    private void PickListed(int index)
    {
        if (index < 0 || index >= listed.Count) return;
        Unit unit = listed[index];
        bool add = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl), twice = editor.Twice(unit);
        editor.Pick(unit, add);
        if (twice && !add) editor.Details = true;
        List(false);
    }

    private void RightPickListed(int index)
    {
        if (index < 0 || index >= listed.Count) return;
        Unit unit = listed[index];
        if (unit == null || unit.disabled) return;
        OpenUnitMenu(unit, Input.mousePosition);
    }

    private int ByDistance(Unit a, Unit b)
    {
        float da = (a.transform.position - sortEye).sqrMagnitude;
        float db = (b.transform.position - sortEye).sqrMagnitude;
        int c = da.CompareTo(db);
        return c != 0 ? c : a.persistentID.Id.CompareTo(b.persistentID.Id);
    }

    private static readonly Comparison<Unit> ByName = (a, b) =>
    {
        int c = string.CompareOrdinal(AresHost.NameOf(a), AresHost.NameOf(b));
        return c != 0 ? c : a.persistentID.Id.CompareTo(b.persistentID.Id);
    };

    private static readonly Comparison<Unit> BySideKindName = (a, b) =>
    {
        int c = string.CompareOrdinal(Tag(a), Tag(b));
        if (c == 0) c = (int)AresHost.KindOf(a) - (int)AresHost.KindOf(b);
        if (c == 0 && a.definition != null && b.definition != null) c = string.CompareOrdinal(a.definition.unitName, b.definition.unitName);
        return c != 0 ? c : a.persistentID.Id.CompareTo(b.persistentID.Id);
    };

    private static string Tag(Unit unit) => unit != null && unit.NetworkHQ != null && unit.NetworkHQ.faction != null ? unit.NetworkHQ.faction.factionTag : "–";

    private static string Range(Unit unit)
    {
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        if (unit == null || cam == null) return "";   // paged to before the slow refresh dropped it
        float metres = Vector3.Distance(cam.transform.position, unit.transform.position);
        return metres < 1000f ? Mathf.RoundToInt(metres / 10f) * 10 + " m" : (metres / 1000f).ToString(metres < 10000f ? "0.0" : "0") + " km";
    }

    private AvWindow BuildDetails()
    {
        AvWindow window = Panel("ares-attributes", MfdStrings.Ares.AttributesTitle, SideWidth, DetailsHeight, 0f, 2f * Pad + SideWidth, closes: true, top: 2f * Pad + TopBarH);
        window.CloseControl.Clicked += () => editor.Details = false;
        AvFlow flow = window.Body;
        List<Unit> chosen = editor.Selection;
        var about = flow.Add(new AvNote(flow.Content));
        AvSegmented owner = flow.Add(new AvSegmented(flow.Content, MfdStrings.Extras.Side, AresHost.SideLabels,
            () => chosen.Count > 0 && chosen[0] != null ? AresHost.SideOf(chosen[0]) : -1, v => host.GiveTo(chosen, v)));
        AvStepper skill = flow.Add(new AvStepper(flow.Content, MfdStrings.Ares.Skill, () => SkillText(chosen), () => AddSkill(chosen, -0.1f), () => AddSkill(chosen, 0.1f)));
        AvSegmented skillPreset = flow.Add(AvSegmented.Strip(flow.Content, SkillPresetLabels, () => SkillPresetIndex(chosen),
            v => { if (chosen.Count > 0 && chosen[0] != null && AresHost.SkillOf(chosen[0]) >= 0f) host.SetSkill(chosen, SkillPresets[v]); }));
        AvStepper height = flow.Add(new AvStepper(flow.Content, MfdStrings.Ares.RouteHeight, () => HeightText(chosen), () => AddHeight(chosen, -1f), () => AddHeight(chosen, 1f)));
        Button(flow, MfdStrings.Ares.Hold, () => host.Halt(chosen), AvIcon.PlayerPause, MfdStrings.Ares.HoldTip,
            MfdStrings.Ares.Free, () => host.Release(chosen), AvIcon.PlayerPlay, MfdStrings.Ares.FreeTip);
        Button(flow, MfdStrings.Ares.Repair, () => host.Repair(chosen), AvIcon.Refresh, MfdStrings.Ares.RepairTip,
            MfdStrings.Ares.Rearm, () => host.Rearm(chosen), AvIcon.Bolt, MfdStrings.Ares.RearmTip);
        AvButtons stateRow = Button(flow, MfdStrings.Ares.InvulnOff, () => host.ToggleInvulnerable(chosen), AvIcon.Shield, MfdStrings.Ares.Invulnerable,
            MfdStrings.Ares.FullRestore, () => host.FullRestore(chosen), AvIcon.Wrench, MfdStrings.Ares.RepairTip);
        Button(flow, MfdStrings.Ares.Follow, () => editor.Focus(chosen[0]), AvIcon.Focus2, MfdStrings.Ares.FollowTip,
            MfdStrings.Ares.TakeControl, () => editor.TakeControl(chosen[0]), AvIcon.Pilot, MfdStrings.Ares.TakeControlTip);
        Button(flow, MfdStrings.Ares.Destroy, () => host.Destroy(chosen), AvIcon.Skull, MfdStrings.Ares.DestroyTip,
            MfdStrings.Ares.Delete, () => host.Delete(chosen), AvIcon.Trash, MfdStrings.Ares.DeleteTip, AvButtonStyle.Danger);
        window.Ticker.Add(-1, AvTickRate.Fast, () =>
        {
            if (chosen.Count == 0 || chosen[0] == null) return;
            Unit primary = chosen[0];
            window.SetTitle(chosen.Count == 1 ? AresHost.NameOf(primary).ToUpperInvariant() : MfdStrings.Ares.UnitsTitleCount(chosen.Count));
            about.Set(Describe(primary));
            owner.Refresh();
            for (int i = 0; i < owner.Options.Length; i++) owner.Options[i].Interactable = AresHost.SideHq(i) != null;
            bool hasSkill = AresHost.SkillOf(primary) >= 0f;
            skill.Refresh();
            skill.Minus.Interactable = skill.Plus.Interactable = hasSkill;
            skillPreset.Refresh();
            for (int i = 0; i < skillPreset.Options.Length; i++) skillPreset.Options[i].Interactable = hasSkill;
            height.Refresh();
            height.Minus.Interactable = height.Plus.Interactable = AresHost.RouteHeight(primary) > 0f;
            bool invuln = AresCheats.IsInvulnerable(primary);
            stateRow.Controls[0].Latched = invuln;
            stateRow.Controls[0].Label = invuln ? MfdStrings.Ares.InvulnOn : MfdStrings.Ares.InvulnOff;
        });
        return window;
    }

    private AvButtons Button(AvFlow flow, string left, Action doLeft, AvIcon leftIcon, string leftTip,
        string right, Action doRight, AvIcon rightIcon, string rightTip, AvButtonStyle style = AvButtonStyle.Default)
    {
        AvButtons row = flow.Buttons(new AvControl.Spec(left, () => Act(doLeft), style, leftIcon), new AvControl.Spec(right, () => Act(doRight), style, rightIcon));
        AvTip.Set(row.Controls[0].Rect, leftTip);
        AvTip.Set(row.Controls[1].Rect, rightTip);
        return row;
    }

    // The last unit can die between two frames.
    private void Act(Action action)
    {
        if (editor.Selection.Count > 0 && editor.Selection[0] != null) action();
    }

    private static string SkillText(List<Unit> chosen)
    {
        float skill = chosen.Count > 0 && chosen[0] != null ? AresHost.SkillOf(chosen[0]) : -1f;
        return skill < 0f ? "–" : Mathf.RoundToInt(skill * 100f) + "%";
    }

    private static int SkillPresetIndex(List<Unit> chosen)
    {
        float skill = chosen.Count > 0 && chosen[0] != null ? AresHost.SkillOf(chosen[0]) : -1f;
        if (skill < 0f) return -1;
        for (int i = 0; i < SkillPresets.Length; i++)
            if (Mathf.Abs(skill - SkillPresets[i]) <= 0.02f) return i;
        return -1;
    }

    private void AddSkill(List<Unit> chosen, float by)
    {
        if (chosen.Count > 0 && chosen[0] != null) host.SetSkill(chosen, Mathf.Clamp01(AresHost.SkillOf(chosen[0]) + by));
    }

    private static string HeightText(List<Unit> chosen)
    {
        float height = chosen.Count > 0 && chosen[0] != null ? AresHost.RouteHeight(chosen[0]) : 0f;
        return height > 0f ? Mathf.RoundToInt(height / 10f) * 10 + " m" : "–";
    }

    private static void AddHeight(List<Unit> chosen, float direction)
    {
        if (chosen.Count == 0 || chosen[0] == null) return;
        float now = AresHost.RouteHeight(chosen[0]), next = now + direction * (now >= 2000f ? 500f : 100f);
        foreach (Unit unit in chosen) AresHost.SetRouteHeight(unit, next);
    }

    private static string Describe(Unit unit)
    {
        AresRoute<AresHost.Leg> route = AresHost.RouteOf(unit);
        string orders = route == null ? MfdStrings.Ares.NoOrders
            : route.Done ? unit is Aircraft ? MfdStrings.Ares.AtLastWaypoint : MfdStrings.Ares.Holding
            : (route.Current.Attack ? MfdStrings.Ares.Attacking : route.Current.Target != null ? MfdStrings.Ares.Following : route.Cycles ? MfdStrings.Ares.OnPatrol : MfdStrings.Ares.OnItsWay) +
              (route.Count > 1 ? MfdStrings.Ares.WaypointProgress(route.Index + 1, route.Count) : "");
        float hp = Mathf.Clamp01(AresHost.Health01(unit));
        string head = Tag(unit) + " · HP " + Mathf.RoundToInt(hp * 100f) + "%";
        float fuel = AresHost.Fuel01(unit);
        if (fuel >= 0f) head += " · FUEL " + Mathf.RoundToInt(fuel * 100f) + "%";
        if (AresCheats.IsInvulnerable(unit)) head += " · INVULN";
        string pace = unit is Building ? "" : Mathf.RoundToInt(unit.speed * 3.6f) + " km/h";
        if (AresHost.Airborne(unit)) pace += (pace.Length > 0 ? " · " : "") + Mathf.RoundToInt(AresHost.Agl(unit) / 10f) * 10 + " m";
        return pace.Length > 0 ? head + "\n" + pace + " · " + orders : head + "\n" + orders;
    }

    private sealed class TopCommandBar
    {
        private const float BarW = 748f, BarH = TopBarH, ChipH = 26f, ChipGap = 4f, PadX = 10f;

        private readonly AresEditor editor;
        private readonly AresHost host;
        private readonly GameObject canvasGo;
        private readonly RectTransform barRect;
        private readonly AvFrame frame;
        private readonly TMP_Text aglText, hdgText, timeText;
        private readonly AvControl speedBtn, iconBtn;
        private int lastAgl = int.MinValue, lastHdg = int.MinValue, lastMin = int.MinValue, lastSpeed = -1;
        private AresIconMode lastIconMode = (AresIconMode)(-1);

        internal bool Visible => canvasGo != null && canvasGo.activeSelf;

        internal TopCommandBar(AresEditor editor, AresHost host, Transform parent)
        {
            this.editor = editor;
            this.host = host;

            canvasGo = new GameObject("AresTopBar", typeof(RectTransform));
            var canvasRt = (RectTransform)canvasGo.transform;
            canvasRt.SetParent(parent, false);
            AvLay.Fill(canvasRt);
            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = TopBarOrder;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            canvasGo.AddComponent<GraphicRaycaster>();

            barRect = AvLay.Child(canvasRt, "Bar");
            barRect.anchorMin = barRect.anchorMax = barRect.pivot = new Vector2(0.5f, 1f);
            barRect.anchoredPosition = new Vector2(0f, -Pad);
            barRect.sizeDelta = new Vector2(BarW, BarH);

            frame = AvFrame.Add(barRect, "Frame", AvChamfer.Diagonal(5f));
            frame.TacticalCut = 5f;
            frame.Stroke = 1f;
            frame.Shade = 0.04f;
            frame.raycastTarget = true;
            AvLay.Fill(frame.rectTransform);
            AvHit blocker = AvHit.On(frame);
            blocker.Focusable = false;

            Color fill = Color.Lerp(AvInk.Ground, AvInk.Surface, 0.2f).WithAlpha(0.96f);
            frame.Paint(fill, AvInk.Hairline.WithAlpha(0.9f));
            frame.SetTopSpecular(AvInk.Ink.WithAlpha(0.08f));
            frame.SetBottomBar(1.5f, AvInk.Select.WithAlpha(0.45f));

            float x = PadX;
            aglText = MakeTelemetry(barRect, "Agl", x, 86f); x += 86f;
            MakeDivider(barRect, x + 3f); x += 8f;
            hdgText = MakeTelemetry(barRect, "Hdg", x, 64f); x += 64f;
            MakeDivider(barRect, x + 3f); x += 8f;
            timeText = MakeTelemetry(barRect, "Time", x, 48f); x += 48f;
            MakeDivider(barRect, x + 5f); x += 12f;

            float chipY = (BarH - ChipH) * 0.5f;
            speedBtn = MakeChip(barRect, "1x", AvIcon.Gauge, AvButtonStyle.Default, x, chipY, 68f, () => editor.CycleCameraSpeed());
            AvTip.Set(speedBtn.Rect, MfdStrings.Ares.CamSpeed);
            x += 68f + ChipGap;

            iconBtn = MakeChip(barRect, MfdStrings.Ares.IconsAll, AvIcon.LayersSubtract, AvButtonStyle.Default, x, chipY, 92f, () => editor.CycleIconMode());
            x += 92f + ChipGap;

            MakeChip(barRect, MfdStrings.Ares.Nvg, AvIcon.Eye, AvButtonStyle.Default, x, chipY, 66f, () => NightVision.Toggle());
            x += 66f + ChipGap;

            MakeChip(barRect, MfdStrings.Ares.Map, AvIcon.Map2, AvButtonStyle.Default, x, chipY, 68f, () => editor.OpenMap());
            x += 68f + ChipGap;

            MakeChip(barRect, MfdStrings.Ares.HideUi, AvIcon.EyeOff, AvButtonStyle.Default, x, chipY, 84f, () => editor.SetHidden(true));
            x += 84f + ChipGap;

            MakeChip(barRect, MfdStrings.Ares.ExitZeus, AvIcon.X, AvButtonStyle.Danger, x, chipY, BarW - PadX - x, () => editor.Shut(true));

            canvasGo.SetActive(false);
        }

        internal void SetVisible(bool on)
        {
            if (canvasGo != null && canvasGo.activeSelf != on) canvasGo.SetActive(on);
        }

        internal bool Covers(Vector2 mouse) =>
            Visible && barRect != null && RectTransformUtility.RectangleContainsScreenPoint(barRect, mouse, null);

        internal void Refresh(Camera camera)
        {
            if (camera != null)
            {
                Vector3 pos = camera.transform.position;
                int agl = Mathf.RoundToInt(Mathf.Max(0f, pos.y - AresHost.GroundY(pos)));
                if (agl != lastAgl)
                {
                    lastAgl = agl;
                    AvBind.Text(aglText, "AGL " + agl + " m");
                }
            }

            int hdg = Mathf.RoundToInt(((editor.View.Yaw % 360f) + 360f) % 360f);
            if (hdg != lastHdg)
            {
                lastHdg = hdg;
                AvBind.Text(hdgText, AresMath.CompassText(editor.View.Yaw));
            }

            float hour = host.Hour;
            int min = Mathf.FloorToInt(hour * 60f);
            if (min != lastMin)
            {
                lastMin = min;
                AvBind.Text(timeText, AresMath.Hour(hour));
            }

            int preset = Mathf.Clamp(editor.View.SpeedPreset, 0, AresCamera.SpeedMultipliers.Length - 1);
            if (preset != lastSpeed)
            {
                lastSpeed = preset;
                speedBtn.Label = AresCamera.SpeedMultipliers[preset].ToString("0.##") + "x";
            }

            AresIconMode mode = editor.IconMode;
            if (mode != lastIconMode)
            {
                lastIconMode = mode;
                iconBtn.Label = mode switch
                {
                    AresIconMode.Tactical => MfdStrings.Ares.IconsTactical,
                    AresIconMode.Minimal => MfdStrings.Ares.IconsMinimal,
                    _ => MfdStrings.Ares.IconsAll,
                };
            }
        }

        internal void Destroy()
        {
            if (canvasGo != null) UnityEngine.Object.Destroy(canvasGo);
        }

        private static TMP_Text MakeTelemetry(RectTransform parent, string name, float x, float width)
        {
            TMP_Text t = AvText.Make(parent, name, AvTextRole.DataSmall, "", TextAlignmentOptions.Center);
            t.color = AvInk.Ink;
            t.raycastTarget = false;
            AvText.Fit(t, false);
            AvLay.Place(t.rectTransform, x, 0f, width, BarH);
            return t;
        }

        private static void MakeDivider(RectTransform parent, float x)
        {
            Image div = AvLay.Solid(parent, "Div", AvInk.Hairline.WithAlpha(0.5f));
            div.raycastTarget = false;
            AvLay.Place(div.rectTransform, x, 10f, 1f, BarH - 20f);
        }

        private static AvControl MakeChip(RectTransform parent, string label, AvIcon icon, AvButtonStyle style,
            float x, float y, float w, Action onClick)
        {
            AvControl chip = AvControl.Make(parent, new AvControl.Spec(label, onClick, style, icon));
            chip.SingleLine();
            chip.SetLabelRole(AvTextRole.Micro);
            chip.SetGlyphSize(13f);
            chip.SetLabelInsets(22f, 0f, 6f, 0f);
            AvLay.Place(chip.Rect, x, y, w, ChipH);
            return chip;
        }
    }
}

