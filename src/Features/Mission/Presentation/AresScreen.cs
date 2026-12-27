using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Mission.Runtime;

namespace BoscaliSummer.Features.Mission.Presentation;

// The live editor's windows: the ARES tabs on the right, the units in the mission on the left, and what one can do to the selection.
internal sealed class AresScreen
{
    private const int Order = 250, ListRows = 14;
    private const float Pad = 8f, TitleBar = 30f, CreateWidth = 440f, CreateHeight = 1010f, SideWidth = 330f;

    private static readonly string[] Sides = { MfdStrings.Ares.All, AresHost.SideLabels[0], AresHost.SideLabels[1], AresHost.SideLabels[2], AresHost.SideLabels[3] };
    private static readonly string[] Kinds = { MfdStrings.Ares.Units, MfdStrings.Extras.Air, MfdStrings.Extras.Ground, MfdStrings.Extras.Naval, MfdStrings.Extras.Struct };

    private readonly AresEditor editor;
    private readonly AresHost host;
    private readonly AresMarks marks;
    private readonly AvWindow create, units, details;
    private readonly List<Unit> listed = new List<Unit>(256);
    private AvConsole console;
    private AresTabs.AresScrollCatalog list;
    private int side, kind, shownCount = -1;
    private Unit shownFirst;
    private string query = "";

    internal RectTransform Root { get; }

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
    }

    internal void Destroy()
    {
        console.Unregister();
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
        marks.SetVisible(on);
        Show(create, on);
        Show(units, on);
        Show(details, on && editor.Details);
        if (on) marks.Paint(camera);
    }

    internal bool Covers(Vector2 mouse) => Covers(create, mouse) || Covers(units, mouse) || Covers(details, mouse);

    private static bool Covers(AvWindow window, Vector2 mouse) =>
        window.Visible && RectTransformUtility.RectangleContainsScreenPoint(window.Root, mouse, null);

    private static void Show(AvWindow window, bool on)
    {
        if (on) window.Show();
        else window.Hide();
    }

    private AvWindow Panel(string id, string title, float width, float height, float edge, float inset, bool closes)
    {
        AvWindow window = AvWindow.Build(Root, id, title, width, height, Order);
        window.Footer.SetShown(false);
        if (!closes) AvLay.Show(window.CloseControl, false);
        window.Root.anchorMin = window.Root.anchorMax = window.Root.pivot = new Vector2(edge, 1f);
        window.Root.anchoredPosition = new Vector2(edge > 0f ? -inset : inset, -Pad);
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
        AvWindow window = Panel("ares-units", MfdStrings.Ares.UnitsTitle, SideWidth, 740f, 0f, Pad, closes: false);
        AvFlow flow = window.Body;
        flow.Add(AvSegmented.Strip(flow.Content, Sides, () => side, v => { side = v; List(true); }));
        flow.Add(AvSegmented.Strip(flow.Content, Kinds, () => kind, v => { kind = v; List(true); }));
        flow.Add(new AresTabs.AresSearchBar(flow.Content, MfdStrings.Ares.FilterUnits, q => { query = q; List(true); }));
        list = flow.Add(new AresTabs.AresScrollCatalog(flow.Content, ListRows, PickListed));
        AvButtons actions = flow.Buttons(
            new AvControl.Spec(MfdStrings.Ares.Attributes, () => editor.Details = editor.Selection.Count > 0, AvButtonStyle.Default, AvIcon.AdjustmentsHorizontal),
            new AvControl.Spec(MfdStrings.Ares.Follow, () => { if (editor.Selection.Count > 0) editor.Focus(editor.Selection[0]); }, AvButtonStyle.Default, AvIcon.Focus2));
        window.Ticker.Add(-1, AvTickRate.Slow, () => List(false));
        window.Ticker.Add(-1, AvTickRate.Fast, () =>
        {
            int count = editor.Selection.Count;
            Unit first = count > 0 ? editor.Selection[0] : null;
            actions.Controls[0].Interactable = actions.Controls[1].Interactable = count > 0;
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
        listed.Sort(BySideKindName);
        units.SetTitle(MfdStrings.Ares.UnitsCount(listed.Count));
        shownCount = editor.Selection.Count;
        shownFirst = shownCount > 0 ? editor.Selection[0] : null;
        list.Bind(listed.Count, i => editor.Selection.Contains(listed[i]), query, i => AresHost.KindOf(listed[i]),
            i => AresHost.NameOf(listed[i]), i => Tag(listed[i]) + " · " + Range(listed[i]), false, fromTop);
    }

    private void PickListed(int index)
    {
        if (index >= listed.Count) return;
        Unit unit = listed[index];
        bool add = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl), twice = editor.Twice(unit);
        editor.Pick(unit, add);
        if (twice && !add) editor.Details = true;
        List(false);
    }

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
        if (unit == null) return "";   // paged to before the slow refresh dropped it
        float metres = Vector3.Distance(SceneSingleton<CameraStateManager>.i.transform.position, unit.transform.position);
        return metres < 1000f ? Mathf.RoundToInt(metres / 10f) * 10 + " m" : (metres / 1000f).ToString(metres < 10000f ? "0.0" : "0") + " km";
    }

    private AvWindow BuildDetails()
    {
        AvWindow window = Panel("ares-attributes", MfdStrings.Ares.AttributesTitle, SideWidth, 430f, 0f, 2f * Pad + SideWidth, closes: true);
        window.CloseControl.Clicked += () => editor.Details = false;
        AvFlow flow = window.Body;
        List<Unit> chosen = editor.Selection;
        var about = flow.Add(new AvNote(flow.Content));
        AvSegmented owner = flow.Add(new AvSegmented(flow.Content, MfdStrings.Extras.Side, AresHost.SideLabels,
            () => chosen.Count > 0 ? AresHost.SideOf(chosen[0]) : -1, v => host.GiveTo(chosen, v)));
        AvStepper skill = flow.Add(new AvStepper(flow.Content, MfdStrings.Ares.Skill, () => SkillText(chosen), () => AddSkill(chosen, -0.1f), () => AddSkill(chosen, 0.1f)));
        AvStepper height = flow.Add(new AvStepper(flow.Content, MfdStrings.Ares.RouteHeight, () => HeightText(chosen), () => AddHeight(chosen, -1f), () => AddHeight(chosen, 1f)));
        Button(flow, MfdStrings.Ares.Hold, () => host.Halt(chosen), AvIcon.PlayerPause, MfdStrings.Ares.HoldTip,
            MfdStrings.Ares.Free, () => host.Release(chosen), AvIcon.PlayerPlay, MfdStrings.Ares.FreeTip);
        Button(flow, MfdStrings.Ares.Repair, () => host.Repair(chosen), AvIcon.Refresh, MfdStrings.Ares.RepairTip,
            MfdStrings.Ares.Rearm, () => host.Rearm(chosen), AvIcon.Bolt, MfdStrings.Ares.RearmTip);
        Button(flow, MfdStrings.Ares.Follow, () => editor.Focus(chosen[0]), AvIcon.Focus2, MfdStrings.Ares.FollowTip,
            MfdStrings.Ares.TakeControl, () => editor.TakeControl(chosen[0]), AvIcon.Pilot, MfdStrings.Ares.TakeControlTip);
        Button(flow, MfdStrings.Ares.Destroy, () => host.Destroy(chosen), AvIcon.Skull, MfdStrings.Ares.DestroyTip,
            MfdStrings.Ares.Delete, () => host.Delete(chosen), AvIcon.Trash, MfdStrings.Ares.DeleteTip, AvButtonStyle.Danger);
        window.Ticker.Add(-1, AvTickRate.Fast, () =>
        {
            if (chosen.Count == 0 || chosen[0] == null) return;
            window.SetTitle(chosen.Count == 1 ? AresHost.NameOf(chosen[0]).ToUpperInvariant() : MfdStrings.Ares.UnitsTitleCount(chosen.Count));
            about.Set(Describe(chosen[0]));
            owner.Refresh();
            for (int i = 0; i < owner.Options.Length; i++) owner.Options[i].Interactable = AresHost.SideHq(i) != null;
            skill.Refresh();
            skill.Minus.Interactable = skill.Plus.Interactable = AresHost.SkillOf(chosen[0]) >= 0f;
            height.Refresh();
            height.Minus.Interactable = height.Plus.Interactable = AresHost.RouteHeight(chosen[0]) > 0f;
        });
        return window;
    }

    private void Button(AvFlow flow, string left, Action doLeft, AvIcon leftIcon, string leftTip,
        string right, Action doRight, AvIcon rightIcon, string rightTip, AvButtonStyle style = AvButtonStyle.Default)
    {
        AvButtons row = flow.Buttons(new AvControl.Spec(left, () => Act(doLeft), style, leftIcon), new AvControl.Spec(right, () => Act(doRight), style, rightIcon));
        AvTip.Set(row.Controls[0].Rect, leftTip);
        AvTip.Set(row.Controls[1].Rect, rightTip);
    }

    // The last unit can die between two frames.
    private void Act(Action action)
    {
        if (editor.Selection.Count > 0 && editor.Selection[0] != null) action();
    }

    private static string SkillText(List<Unit> chosen)
    {
        float skill = chosen.Count > 0 ? AresHost.SkillOf(chosen[0]) : -1f;
        return skill < 0f ? "–" : Mathf.RoundToInt(skill * 100f) + "%";
    }

    private void AddSkill(List<Unit> chosen, float by)
    {
        if (chosen.Count > 0) host.SetSkill(chosen, Mathf.Clamp01(AresHost.SkillOf(chosen[0]) + by));
    }

    private static string HeightText(List<Unit> chosen)
    {
        float height = chosen.Count > 0 ? AresHost.RouteHeight(chosen[0]) : 0f;
        return height > 0f ? Mathf.RoundToInt(height / 10f) * 10 + " m" : "–";
    }

    private static void AddHeight(List<Unit> chosen, float direction)
    {
        if (chosen.Count == 0) return;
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
        string pace = unit is Building ? "" : " · " + Mathf.RoundToInt(unit.speed * 3.6f) + " km/h";
        if (AresHost.Airborne(unit)) pace += " · " + Mathf.RoundToInt(AresHost.Agl(unit) / 10f) * 10 + " m";
        return Tag(unit) + pace + "\n" + orders;
    }
}
