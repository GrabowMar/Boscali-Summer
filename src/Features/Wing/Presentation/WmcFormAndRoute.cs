using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Guidance;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

using BoscaliSummer.Core.Ai.Tactical;

namespace BoscaliSummer.Features.Wing.Presentation;

/// <summary>
/// The Wing panel's FORMATION tab: pick a shape for the selected element, set spacing and height stack for the whole wing,
/// and see how far each wingman is from its slot.
/// </summary>
internal sealed class WmcForm : IWmcPage
{
    private const int MaxShapes = 12, MaxFamilies = 4, Favourites = 5;
    private static readonly string[] FavouriteIds = { "finger-four-right", "vic", "diamond", "echelon-right", "trail" };
    private static readonly float[] StackMetres = { 30f, 10f, 0f, -10f, -30f };
    private static readonly string[] StackWords = { "+30", "+10", "LEVEL", "-10", "-30" };
    private static readonly string[] StackTexts = { "Going up thirty metres", "Going up ten metres", "Level with you", "Going down ten metres", "Going down thirty metres" };

    private AvFlow flow;
    private WmcContext last;
    private AvSection stationSection, shapeSection, spacingSection, memberSection;
    private WmcPlanCard planCard;
    private WmcStationRows memberRows;
    private WmcShapeCells favourites;
    private AvControl allShapes;
    private WmcSpacingRow spacingRow;
    private WmcLabeledButtons stackRow;
    private readonly StationData data = new StationData();
    private readonly List<FormationDefinition> shapes = new List<FormationDefinition>(), favourite = new List<FormationDefinition>(Favourites);
    private readonly List<string> families = new List<string>();
    private readonly float[] presets = { FormationCatalog.Close, FormationCatalog.Standard, FormationCatalog.Open, FormationCatalog.Spread };
    private FormationDefinition shownShape;
    private string captionShown, memberCaptionShown, spacingCaptionShown;
    private int shapesKey = int.MinValue, stackShown = -1;
    private ShapeWindow window;
    private readonly uint[] ids3 = new uint[StationData.Max];

    public string Hint => last != null && last.Client ? "Formation is host only for now." : "";

    public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
    {
        flow = pageFlow;
        stationSection = flow.Section(AvIcon.LayersSubtract, MfdStrings.Wing.Station, "");
        planCard = flow.Add(new WmcPlanCard(flow.Content));
        shapeSection = flow.Section(AvIcon.LayersSubtract, MfdStrings.Wing.Shape, MfdStrings.Wing.Favourites);
        favourites = flow.Add(new WmcShapeCells(flow.Content, Favourites, Favourites, 58f, i => () => PickFavourite(i)));
        allShapes = flow.Buttons(new AvControl.Spec(MfdStrings.Wing.AllShapes, OpenShapes, AvButtonStyle.Default, AvIcon.Formation)).Controls[0];
        spacingSection = flow.Section(AvIcon.LayersSubtract, MfdStrings.Wing.Spacing, MfdStrings.Wing.WholeWing);
        spacingRow = flow.Add(new WmcSpacingRow(flow.Content, () => StepSpacing(-1), () => StepSpacing(1)));
        AvTip.Set(spacingRow.Rect, "Adjust spacing for the whole wing.");
        AvTip.Set(favourites.Rect, "Choose a shape for the selected element.");
        var stackSpecs = new AvControl.Spec[StackWords.Length];
        for (int i = 0; i < stackSpecs.Length; i++) { int k = i; stackSpecs[i] = new AvControl.Spec(StackWords[i], () => PickStack(k)); }
        stackRow = flow.Add(new WmcLabeledButtons(flow.Content, MfdStrings.Wing.Stack, stackSpecs, AvIcon.Stack2));
        AvTip.Set(stackRow.Rect, "Offset the whole wing above or below you, in metres.");
        memberSection = flow.Section(AvIcon.Stack2, MfdStrings.Wing.Members, MfdStrings.Wing.ErrorState);
        memberRows = flow.Add(new WmcStationRows(flow.Content));
    }

    public void Shown(WmcContext c) { }
    public void Refresh(WmcContext c) { last = c; RefreshFormation(c); }
    private void PickFavourite(int i) { if (i >= 0 && i < favourite.Count) WmcPostureActions.Shape(last, favourite[i].Id); }
    private void PickStack(int i) { float metres = StackMetres[i]; string what = StackTexts[i]; WmcUi.Order(last, () => WingCommands.Stack(metres, what)); }

    private void StepSpacing(int dir)
    {
        WingService w = last?.Wing; FormationSelection sel = w?.Selection;
        if (sel == null || last.Client) return;
        FormationDefinition shape = w.ShapeOf(last.ScopeElement) ?? sel.Current;
        float shown = shape.ClampSpacing(FormationSelection.Metres(sel.Spacing));
        for (int k = (int)sel.Spacing + dir; k >= 0 && k < presets.Length; k += dir)
            if (presets[k] >= shape.SpacingMin - 0.5f && presets[k] <= shape.SpacingMax + 0.5f && (presets[k] - shown) * dir > 0.5f)
            { WmcPostureActions.Spacing(last, k); return; }
        WingToast.Show(dir < 0 ? MfdStrings.Wing.AlreadyAsCloseAsThisShapeGoes : MfdStrings.Wing.AlreadyAsWideAsThisShapeGoes);
    }

    private void RefreshFormation(WmcContext c)
    {
        WingService w = c.Wing; FormationSelection sel = w?.Selection;
        bool host = w != null && !c.Client && sel != null;
        int e = c.ScopeElement;
        FormationDefinition shape = host ? w.ShapeOf(e) ?? sel.Current : null;
        float spacing = host ? shape.ClampSpacing(FormationSelection.Metres(sel.Spacing)) : 0f;
        Collect(c, host ? w : null, shape, spacing, e);
        Show(c, data, host, e);
        bool stackOn = c.CanOrder; int stackNow = -1;
        if (host) { float stack = w.Stack; for (int i = 0; i < StackMetres.Length; i++) if (Mathf.Abs(stack - StackMetres[i]) < 0.5f) stackNow = i; }
        if (stackNow != stackShown) { stackShown = stackNow; for (int i = 0; i < StackWords.Length; i++) stackRow.Controls[i].Latched = i == stackNow; }
        foreach (AvControl b in stackRow.Controls) if (b.Interactable != stackOn) b.Interactable = stackOn;
        spacingRow.Minus.Interactable = spacingRow.Plus.Interactable = stackOn;
        allShapes.Interactable = host && c.CanOrder;
        if (host) RefreshShapes(sel, shape); else ClearShapes();
    }

    private void Collect(WmcContext c, WingService w, FormationDefinition shape, float spacing, int e)
    {
        data.Reset(); data.Shape = shape; data.Spacing = spacing; int n = 0;
        for (int i = 0; i < c.Count && n < StationData.Max; i++)
        {
            if (c.Rows[i].Element != e) continue;
            SnapshotMember m = c.Rows[i]; int at = n++;
            while (at > 0 && data.Slot[at - 1] > m.Slot) { Move(at - 1, at); at--; }
            data.Slot[at] = m.Slot; data.Who[at] = WingRows.Number(m.Slot); data.Phase[at] = m.Phase;
            data.ErrorM[at] = StationMath.Error(m.Err10); data.Picked[at] = c.Selection.Contains(m.Id);
            data.Right[at] = data.Aft[at] = 0f; ids3[at] = m.Id;
        }
        data.Count = n; data.HaveLive = n > 0;
        if (w == null || n == 0 || shape == null || !LeaderFrame(w, e, out Vec3 at0, out float heading, out bool you)) return;
        data.HeadingDeg = heading; data.LeadIsYou = you; data.HavePos = true;
        Vec3 fwd = Vec3.FromHeading(heading), right = new Vec3(fwd.Z, 0f, -fwd.X);
        for (int i = 0; i < n; i++)
        {
            WingMember m = c.MemberOf(ids3[i]);
            if (m == null) { data.Right[i] = data.Aft[i] = 0f; continue; }
            Vec3 d = m.Last.Pos - at0;
            data.Right[i] = Vec3.Dot(d, right); data.Aft[i] = -Vec3.Dot(d, fwd);
        }
    }

    private void Move(int from, int to)
    {
        data.Slot[to] = data.Slot[from]; data.Who[to] = data.Who[from]; data.Phase[to] = data.Phase[from];
        data.ErrorM[to] = data.ErrorM[from]; data.Picked[to] = data.Picked[from]; ids3[to] = ids3[from];
    }

    internal void Show(WmcContext c, StationData d, bool host, int e)
    {
        string note = host ? null : c != null && c.Client ? "Formation is the host's" : "NO WING";
        planCard.Show(d, note); memberRows.Show(d);
        string stationCaption = d.Shape != null ? d.Shape.Name.ToUpperInvariant() + " · " + AvNum.Fixed(d.Spacing, 0) + " M · "
            + (c != null && c.CanOrder ? StackWord(c.Wing.Stack) : "LEVEL") : note != null ? note.ToUpperInvariant() : "";
        if (stationCaption != captionShown) { captionShown = stationCaption; stationSection.SetCaption(stationCaption); }
        string memberCaption = d.Count == 0 ? MfdStrings.Wing.NoMembers : MfdStrings.Wing.ElementErrorState(ElementRoster.Letter(e));
        if (memberCaption != memberCaptionShown) { memberCaptionShown = memberCaption; memberSection.SetCaption(memberCaption); }
        if (d.Shape != null)
        {
            string range = AvNum.Fixed(d.Shape.SpacingMin, 0) + "-" + AvNum.Fixed(d.Shape.SpacingMax, 0) + " m range";
            if (range != spacingCaptionShown) { spacingCaptionShown = range; spacingSection.SetCaption(range); }
            spacingRow.Show(d.Shape.SpacingMin, d.Shape.SpacingMax, d.Spacing, presets);
        }
    }

    private static string StackWord(float stack) => Mathf.Abs(stack) < 0.5f ? "LEVEL" : (stack > 0f ? "+" : "") + AvNum.Fixed(stack, 0) + " M";

    private void ClearShapes()
    {
        if (shapesKey == -2) return;
        shapesKey = -2; shownShape = null; favourite.Clear(); favourites.SetShown(0); families.Clear();
        shapeSection.SetCaption(MfdStrings.Wing.HostOnly); flow.RequestRelayout();
    }

    private void RefreshShapes(FormationSelection sel, FormationDefinition current)
    {
        int key = ((current.Id?.GetHashCode() ?? 0) * 31 + (sel.Current?.Id?.GetHashCode() ?? 0)) * 31 + last.ScopeElement;
        if (key == shapesKey) return;
        shapesKey = key; shownShape = current; sel.Suitable(shapes); FormationSelection.Families(shapes, families);
        SetFavourites(current); shapeSection.SetCaption(MfdStrings.Wing.FavouritesElement(ElementRoster.Letter(last.ScopeElement)));
        if (window != null && window.Visible) window.Fill(shapes, families, current);
        flow.RequestRelayout();
    }

    private void SetFavourites(FormationDefinition current)
    {
        favourite.Clear();
        foreach (string id in FavouriteIds) { FormationDefinition d = shapes.Find(s => s.Id == id); if (d != null) favourite.Add(d); }
        foreach (FormationDefinition d in shapes) if (favourite.Count < Favourites && !favourite.Contains(d)) favourite.Add(d);
        if (!favourite.Contains(current) && favourite.Count > 0) favourite[favourite.Count - 1] = current;
        else if (!favourite.Contains(current)) favourite.Add(current);
        FillFavourites(current);
    }

    internal void FillFavourites(FormationDefinition current)
    {
        favourites.SetShown(favourite.Count);
        for (int i = 0; i < favourite.Count; i++) { FormationDefinition d = favourite[i]; favourites.Set(i, d, WmcWords.Shape(d.Id, d.Name), current != null && d.Id == current.Id); }
    }

    private void OpenShapes() { if (last != null && last.CanOrder) OpenShapeWindow(shapes, families, shownShape); }

    internal void OpenShapeWindow(List<FormationDefinition> list, List<string> familyList, FormationDefinition current)
    {
        if (window == null) { Canvas root = flow.Content.GetComponentInParent<Canvas>(); window = new ShapeWindow(root != null ? root.rootCanvas.transform : flow.Content, PickFromWindow); }
        window.Fill(list, familyList, current); window.Show();
    }

    public void CloseShapes(bool drop = false) { if (window == null) return; window.Close(drop); if (drop) window = null; }
    private void PickFromWindow(string id) { if (!string.IsNullOrEmpty(id)) WmcPostureActions.Shape(last, id); }

    private static bool LeaderFrame(WingService w, int e, out Vec3 at, out float heading, out bool you)
    {
        at = Vec3.Zero; heading = 0f; you = false;
        if (e == 0 && !w.Planner.Active)
        {
            Unit u = w.LeaderUnit != null ? w.LeaderUnit : w.Player;
            if (u == null) return false;
            you = ReferenceEquals(u, w.Player); at = u.GlobalPosition().ToVec3();
            Vector3 f = u.transform.forward; heading = Vec3.HeadingDeg(new Vec3(f.x, 0f, f.z));
            return true;
        }
        WingPlanner planner = e == 0 ? w.Planner : w.Roster.InUse(e) ? w.PlannerOf(e) : null;
        if (planner?.Lead == null) return false;
        at = planner.Lead.Position; heading = planner.Lead.HeadingDeg; return true;
    }

    private sealed class ShapeWindow
    {
        private readonly AvWindow window;
        private readonly Action<string> apply;
        private readonly AvButtonGrid familyTabs;
        private readonly WmcShapeCells cards;
        private readonly AvSection title;
        private readonly AvControl applyButton;
        private readonly List<FormationDefinition> all = new List<FormationDefinition>(), inFamily = new List<FormationDefinition>(MaxShapes);
        private readonly List<string> familyNames = new List<string>();
        private string family, picked, current;
        public bool Visible => window.Visible;

        public ShapeWindow(Transform root, Action<string> applied)
        {
            apply = applied; window = AvWindow.Build(root, "wmc-shapes", MfdStrings.Wing.FormationAllShapes, 440f, 620f, 220);
            AvFlow body = window.Body; title = body.Section(AvIcon.LayersSubtract, MfdStrings.Wing.Family, "");
            familyTabs = body.Add(new AvButtonGrid(body.Content, MaxFamilies));
            for (int i = 0; i < MaxFamilies; i++) { int k = i; familyTabs.Add(new AvControl.Spec("", () => PickFamilyTab(k))); }
            body.Section(AvIcon.LayersSubtract, MfdStrings.Wing.Shapes);
            cards = body.Add(new WmcShapeCells(body.Content, 3, MaxShapes, 84f, i => () => PickCard(i)));
            AvControl[] buttons = body.Buttons(new AvControl.Spec(MfdStrings.Wing.Apply, Apply, AvButtonStyle.Primary, AvIcon.CircleCheck), new AvControl.Spec(MfdStrings.Wing.Close, window.Hide, AvButtonStyle.Quiet)).Controls;
            applyButton = buttons[0];
        }

        public void Show() => window.Show();
        public void Close(bool drop) { if (window.Root == null) return; if (window.Visible) window.Hide(); if (drop) UnityEngine.Object.Destroy(window.Root.gameObject); }

        public void Fill(List<FormationDefinition> list, List<string> familyList, FormationDefinition now)
        {
            all.Clear(); all.AddRange(list); familyNames.Clear(); familyNames.AddRange(familyList);
            current = now != null ? now.Id : null; picked = current;
            if (family == null || !familyNames.Contains(family)) family = now != null ? now.Family : familyNames.Count > 0 ? familyNames[0] : null;
            Paint();
        }

        private void PickFamilyTab(int i) { if (i < familyNames.Count) { family = familyNames[i]; Paint(); } }
        private void PickCard(int i) { if (i < inFamily.Count) { picked = inFamily[i].Id; Paint(); } }
        private void Apply() { if (picked != null) { apply(picked); window.Hide(); } }

        private void Paint()
        {
            int fam = Mathf.Min(familyNames.Count, MaxFamilies);
            for (int i = 0; i < MaxFamilies; i++)
            {
                bool on = i < fam;
                AvBind.Active(familyTabs[i], on);
                if (on) { familyTabs[i].Label = familyNames[i].ToUpperInvariant(); familyTabs[i].Latched = familyNames[i] == family; }
            }
            familyTabs.Changed();
            inFamily.Clear(); foreach (FormationDefinition d in all) if (d.Family == family && inFamily.Count < MaxShapes) inFamily.Add(d);
            cards.SetShown(inFamily.Count);
            for (int i = 0; i < inFamily.Count; i++)
            {
                FormationDefinition d = inFamily[i];
                cards.Set(i, d, WmcWords.Shape(d.Id, d.Name) + (d.Id == current ? " · NOW" : ""), d.Id == picked);
            }
            title.SetCaption(string.IsNullOrEmpty(family) ? "" : family.ToUpperInvariant());
            applyButton.Interactable = picked != null && picked != current; window.Body.RequestRelayout();
        }
    }
}

/// <summary>
/// The Wing panel's ROUTE tab: draw waypoints on the map, set altitude, speed, arrival action and looping, send the route
/// to the wing, skip a leg, or fly it with your own autopilot.
/// </summary>
internal sealed class WmcRoute : IWmcPage
{
    private AvFlow flow;
    private WmcContext last;
    private AvSection legsSection, apSection;
    private WmcRouteStatusStrip statusStrip;
    private WmcLegTable legs;
    private AvStepper altStepper, spdStepper;
    private AvSegmented loopRow;
    private AvRow apRow;
    private AvControl apNav, apOff, draw, action, del, skip, send, undo, clear;
    private readonly RouteData data = new RouteData();
    private string altText = "", spdText = "", legsShown, apNoteShown;
    private int loopValue = -1;

    public string Hint => "";

    public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
    {
        flow = pageFlow;
        legsSection = flow.Section(AvIcon.MapPin, MfdStrings.Wing.Route, MfdStrings.Wing.Standby);
        AvControl[] tools = flow.Buttons(new AvControl.Spec(MfdStrings.Wing.Draw, ToggleDraw, AvButtonStyle.Default, AvIcon.MapPin),
            new AvControl.Spec(MfdStrings.Wing.Undo, () => EditDraft(d => d.Undo()), AvButtonStyle.Default, AvIcon.ArrowBackUp),
            new AvControl.Spec(MfdStrings.Wing.Clear, () => EditDraft(d => d.Clear()), AvButtonStyle.Default, AvIcon.Eraser)).Controls;
        draw = tools[0]; undo = tools[1]; clear = tools[2];
        AvTip.Set(draw.Rect, "Start drawing, then right-click the map to add waypoints.");
        statusStrip = flow.Add(new WmcRouteStatusStrip(flow.Content));
        legs = flow.Add(new WmcLegTable(flow.Content, PickPoint));
        flow.Section(AvIcon.Pencil, MfdStrings.Wing.Waypoint, "");
        altStepper = new AvStepper(flow.Content, MfdStrings.Wing.Altitude, () => altText, () => EditDraft(d => d.StepAltitude(-1)), () => EditDraft(d => d.StepAltitude(+1)));
        spdStepper = new AvStepper(flow.Content, MfdStrings.Wing.Speed, () => spdText, () => EditDraft(d => d.StepSpeed(-1)), () => EditDraft(d => d.StepSpeed(+1)));
        flow.Row(altStepper, spdStepper);
        AvControl[] edit = flow.Buttons(new AvControl.Spec(MfdStrings.Wing.Action, () => EditDraft(d => d.CycleAction()), AvButtonStyle.Default, AvIcon.Bolt),
            new AvControl.Spec(MfdStrings.Wing.DelPt, () => EditDraft(d => d.RemoveSelected()), AvButtonStyle.Default, AvIcon.X)).Controls;
        action = edit[0]; del = edit[1];
        flow.Section(AvIcon.PlayerPlay, MfdStrings.Wing.FlightMode);
        loopRow = flow.Add(AvSegmented.Strip(flow.Content, new[] { MfdStrings.Wing.Once, MfdStrings.Wing.Loop, MfdStrings.Wing.PingPong }, () => loopValue, SetLoop));
        AvTip.Set(loopRow.Options[0].Rect, "Fly the route once.");
        AvTip.Set(loopRow.Options[1].Rect, "Repeat from the first point.");
        AvTip.Set(loopRow.Options[2].Rect, "Fly the route back and forth.");
        AvControl[] fly = flow.Buttons(new AvControl.Spec(MfdStrings.Wing.SendToWing, Send, AvButtonStyle.Primary, AvIcon.CircleCheck),
            new AvControl.Spec(MfdStrings.Wing.SkipLeg, () => WmcUi.Order(last, () => WingOrders.Run(WingOrder.Of(OrderKind.SkipLeg, last.Scope))), AvButtonStyle.Default, AvIcon.ChevronRight)).Controls;
        send = fly[0]; skip = fly[1];
        apSection = flow.Section(AvIcon.Plane, MfdStrings.Wing.MyAutopilot);
        apRow = flow.Add(new AvRow(flow.Content));
        apNav = apRow.AddTrailing(new AvControl.Spec(MfdStrings.Wing.Nav, PressNav));
        apOff = apRow.AddTrailing(new AvControl.Spec(MfdStrings.Wing.ApOff, PressOff, AvButtonStyle.Quiet));
        AvTip.Set(apNav.Rect, "Follow the plotted or active wing route with your own aircraft.");
        AvTip.Set(apOff.Rect, "Disengage your autopilot.");

    }

    public void Shown(WmcContext c) { }
    public void Refresh(WmcContext c) { last = c; RefreshRoute(c); }
    private void ToggleDraw() { if (last != null) last.Map.Arm(last, last.Map.Mode == MapMode.Route ? MapMode.Off : MapMode.Route); }
    private void EditDraft(Action<RouteDraft> edit) { if (last != null) edit(last.Draft); }
    private void SetLoop(int target) { if (last != null) for (int i = 0; i < 3 && (int)last.Draft.Loop != target; i++) last.Draft.CycleLoop(); }
    private void PickPoint(int item) { if (last != null && !data.ReadOnly) last.Draft.Select(item); }

    private void Send()
    {
        WmcUi.Order(last, () =>
        {
            if (!last.Draft.TryTask(out WingTask task, out string why)) { WingToast.Show(why); return; }
            if (!WingOrders.Run(WingOrder.Tasked(task, last.Scope)).Accepted) return;
            last.Draft.Clear();
            if (last.Map.Mode == MapMode.Route) last.Map.Disarm();
        });
    }

    private void PressOff()
    {
        if (!CockpitState.Autopilot.Available) WingToast.Show(MfdStrings.Wing.AutopilotUnavailable);
        else CockpitState.Autopilot.Command(AutopilotCommand.Off);
    }

    private void PressNav()
    {
        if (!CockpitState.Autopilot.Available) { WingToast.Show(MfdStrings.Wing.AutopilotUnavailable); return; }
        RouteDraft d = last?.Draft;
        if (d != null && d.Count > 0)
        {
            var pts = new NavPoint[d.Count];
            for (int i = 0; i < pts.Length; i++) pts[i] = ToNav(d[i]);
            CockpitState.Autopilot.EngageNav(pts, pts.Length);
            return;
        }
        WingPlanner p = last?.Wing != null && !last.Client && last.Wing.Roster.InUse(last.ScopeElement) ? last.Wing.PlannerOf(last.ScopeElement) : null;
        WingTask task = p != null && p.Active ? p.Current : null;
        bool path = task != null && (task.Kind == TaskKind.Move || task.Kind == TaskKind.Route || task.Kind == TaskKind.Patrol);
        NavPoint[] route = null;
        if (path) { route = new NavPoint[task.Points.Length]; for (int i = 0; i < route.Length; i++) route[i] = ToNav(task.Points[i]); }
        CockpitState.Autopilot.EngageNav(route, route != null ? route.Length : 0);
    }

    private static NavPoint ToNav(Waypoint w) => new NavPoint { X = w.X, Z = w.Z, Altitude = w.Altitude, Speed = w.Speed };

    private void Collect(WmcContext c, WingPlanner p)
    {
        data.Reset(); RouteDraft d = c.Draft; Waypoint[] task = null;
        if (d.Count == 0 && p != null && p.Active && p.Current != null && p.Current.Points != null && p.Current.Points.Length > 0
            && (p.Current.Kind == TaskKind.Move || p.Current.Kind == TaskKind.Route || p.Current.Kind == TaskKind.Patrol))
            task = p.Current.Points;
        int n = task != null ? Mathf.Min(task.Length, RouteData.Max) : d.Count;
        data.Count = n; data.ReadOnly = task != null; data.Selected = task != null ? -1 : d.Selected;
        data.Current = task != null ? Mathf.Clamp(p.Leg, 0, n - 1) : -1;
        float distM = 0f;
        for (int i = 0; i < n; i++)
        {
            Waypoint wp = task != null ? task[i] : d[i];
            if (i > 0)
            {
                Waypoint prevWp = task != null ? task[i - 1] : d[i - 1];
                float dx = wp.X - prevWp.X, dz = wp.Z - prevWp.Z;
                distM += Mathf.Sqrt(dx * dx + dz * dz);
            }
            data.Alt[i] = float.IsNaN(wp.Altitude) ? "AUTO" : AvNum.Fixed(wp.Altitude, 0);
            data.Spd[i] = float.IsNaN(wp.Speed) ? "AUTO" : AvNum.Fixed(wp.Speed * 3.6f, 0);
            data.At[i] = RouteDraft.ActionText(wp);
        }
        data.TotalDistanceM = distM;
    }

    private void RefreshRoute(WmcContext c)
    {
        WingService w = c.Wing;
        WingPlanner p = w != null && !c.Client && w.Roster.InUse(c.ScopeElement) ? w.PlannerOf(c.ScopeElement) : null;
        RouteDraft d = c.Draft; draw.Latched = c.Map.Mode == MapMode.Route; draw.Interactable = c.CanOrder;
        Collect(c, p); Show(d, c.Map.Mode == MapMode.Route);
        bool any = d.Count > 0, picked = d.Selected >= 0, canSkip = c.CanOrder && p != null && p.Active && p.Leg >= 0;
        Gate(action, picked, MfdStrings.Wing.ClickAPointRowFirst, "Cycle the arrival action for the selected point.");
        Gate(del, picked, MfdStrings.Wing.ClickAPointRowFirst, "Remove the selected point.");
        send.SetStyle(any ? AvButtonStyle.Primary : AvButtonStyle.Default);
        Gate(send, any && c.CanOrder, !c.CanOrder ? MfdStrings.Wing.OrdersAreHostOnlyForNow : MfdStrings.Wing.AddPointsFirst, "Assign the route and flight mode to the selected wing members.");
        Gate(undo, any, MfdStrings.Wing.TheDraftIsEmpty, "Remove the last point.");
        Gate(clear, any, MfdStrings.Wing.TheDraftIsEmpty, "Empty the draft.");
        Gate(skip, canSkip, MfdStrings.Wing.TheScopeHasNoRouteLegTo, "Move the scope's task to its next point.");
        foreach (AvControl o in loopRow.Options) if (o.Interactable != any) o.Interactable = any;
        RefreshAutopilot();
    }

    private void Show(RouteDraft d, bool drawing)
    {
        legs.Show(data);
        statusStrip.Set(data, d, drawing);
        string note = data.Count == 0 ? (drawing ? "Drawing" : "Standby")
            : data.ReadOnly ? "Flying · Leg " + AvNum.Fixed(data.Current + 1, 0) + "/" + AvNum.Fixed(data.Count, 0)
            : AvNum.Fixed(data.Count, 0) + (data.Count == 1 ? " waypoint" : " waypoints") + " · " + RouteDraft.LoopText(d.Loop);
        if (note != legsShown) { legsShown = note; legsSection.SetCaption(note); }
        float alt = d.Selected >= 0 ? d[d.Selected].Altitude : d.Altitude, spd = d.Selected >= 0 ? d[d.Selected].Speed : d.Speed;
        string altNow = RouteDraft.AltitudeText(alt), spdNow = RouteDraft.SpeedText(spd);
        if (altNow != altText) { altText = altNow; altStepper.Refresh(); }
        if (spdNow != spdText) { spdText = spdNow; spdStepper.Refresh(); }
        if ((int)d.Loop != loopValue) { loopValue = (int)d.Loop; loopRow.Refresh(); }
    }

    private static void Gate(AvControl b, bool on, string why, string tip) { b.Interactable = on; AvTip.Set(b.Rect, on ? tip : why); }

    private void RefreshAutopilot()
    {
        bool available = CockpitState.Autopilot.Available;
        if (apSection.Shown != available) { apSection.SetShown(available); apRow.SetShown(available); flow.RequestRelayout(); }
        if (!available) return;
        bool hasRoute = data.Count > 0;
        bool engaged = CockpitState.Autopilot.Engaged;
        apNav.Latched = CockpitState.Autopilot.NavActive;
        Gate(apNav, hasRoute, MfdStrings.Wing.AddPointsFirst, "Follow the plotted or active wing route with your own aircraft.");
        apOff.Latched = false;
        Gate(apOff, engaged, MfdStrings.Wing.AutopilotDisengaged, "Disengage your autopilot.");
        string text = CockpitState.Autopilot.Status;
        SetApNote(text.Length > 0 ? text : MfdStrings.Wing.AutopilotDisengaged, text.Length > 0 ? AvState.Ready : AvState.Inert);
    }

    private void SetApNote(string text, AvState state) { if (text == apNoteShown) return; apNoteShown = text; apRow.Set(text, "", "", state); flow.RequestRelayout(); }
}

/// <summary>
/// Strip on the ROUTE tab that shows whether the route is a draft or being flown, its waypoint count and length, and a line
/// of numbered points with done, current and selected legs.
/// </summary>
internal sealed class WmcRouteStatusStrip : AvPart
{
    private const float PadX = 10f, PadY = 6f, TapeH = 22f, MinTopH = 18f;
    private const int MaxTapeNodes = 10;
    private static readonly string[] NodeTexts = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12", "13", "14", "15", "16" };
    private readonly AvFrame frame;
    private readonly Image rail;
    private readonly AvVector tape;
    private readonly TMP_Text leftText, rightText;
    private readonly TMP_Text[] nodeLabels = new TMP_Text[MaxTapeNodes];
    private AvState state = AvState.Inert;
    private string lastLeft = "", lastRight = "";
    private int lastCount = -1, lastSelected = -2, lastCurrent = -2;
    private bool lastDrawing, lastReadOnly, placed;
    private AvSlot lastSlot;

    public WmcRouteStatusStrip(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "RouteStatusStrip");
        frame = AvFrame.Add(Rect, "Frame", default(AvChamfer));
        frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 3.5f; frame.raycastTarget = false;
        AvLay.Fill(frame.rectTransform);
        rail = AvLay.Solid(Rect, "Rail", Color.clear);
        tape = AvVector.Create(Rect, "CorridorTape", 160);
        leftText = AvText.Make(Rect, "Left", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft, true);
        rightText = AvText.Make(Rect, "Right", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineRight);
        AvText.Fit(rightText, false);
        for (int i = 0; i < MaxTapeNodes; i++)
        {
            nodeLabels[i] = AvText.Make(Rect, "WpNode" + i, AvTextRole.Micro, "", TextAlignmentOptions.Center);
            nodeLabels[i].characterSpacing = 1f;
            nodeLabels[i].gameObject.SetActive(false);
        }
        Restyle();
    }

    public void Set(RouteData data, RouteDraft draft, bool drawing)
    {
        string left;
        string right;
        AvState next;
        int cnt = data != null ? data.Count : 0;
        int sel = data != null ? data.Selected : -1;
        int cur = data != null ? data.Current : -1;
        bool ro = data != null && data.ReadOnly;

        if (cnt == 0)
        {
            left = drawing ? "Right-click the map to drop waypoints" : "";
            right = "0 WPT";
            next = drawing ? AvState.Caution : AvState.Inert;
        }
        else if (ro)
        {
            left = "Active wing route · Leg " + AvNum.Fixed(cur + 1, 0) + " of " + AvNum.Fixed(cnt, 0);
            right = FormatSummary(cnt, data.TotalDistanceM);
            next = AvState.Ready;
        }
        else
        {
            left = "Draft route · " + RouteDraft.LoopText(draft != null ? draft.Loop : RouteLoop.Once);
            right = FormatSummary(cnt, data.TotalDistanceM);
            next = AvState.Info;
        }

        bool textChanged = false;
        if (!string.Equals(left, lastLeft, StringComparison.Ordinal)) { lastLeft = left; textChanged |= AvText.Set(leftText, left); }
        if (!string.Equals(right, lastRight, StringComparison.Ordinal)) { lastRight = right; textChanged |= AvText.Set(rightText, right); }
        bool tapeChanged = cnt != lastCount || sel != lastSelected || cur != lastCurrent || drawing != lastDrawing || ro != lastReadOnly;
        lastCount = cnt; lastSelected = sel; lastCurrent = cur; lastDrawing = drawing; lastReadOnly = ro;
        if (next != state) { state = next; Restyle(); }
        if (textChanged)
        {
            if (placed) Place(lastSlot);
            Changed();
        }
        else if (tapeChanged && placed)
        {
            DrawTape(lastSlot);
        }
    }

    private static string FormatSummary(int count, float distM)
    {
        string pts = AvNum.Fixed(count, 0) + (count == 1 ? " WPT" : " WPTS");
        return count > 1 ? MfdStrings.Wing.Km(pts, AvNum.Fixed(distM / 1000f, 1)) : pts;
    }

    public override float Measure(float width)
    {
        float rw = rightText.text.Length > 0 ? Mathf.Min(width * 0.42f, AvText.Width(rightText) + 4f) : 0f;
        float lw = Mathf.Max(40f, width - 2f * PadX - 4f - (rw > 0f ? rw + 8f : 0f));
        float topH = Mathf.Max(MinTopH, AvText.Height(leftText, lw));
        return PadY + topH + 4f + TapeH + PadY;
    }

    public override void Place(AvSlot s)
    {
        base.Place(s);
        lastSlot = s; placed = true;
        AvLay.Place(rail.rectTransform, 0f, 0f, 2f, s.H);
        float rw = rightText.text.Length > 0 ? Mathf.Min(s.W * 0.42f, AvText.Width(rightText) + 4f) : 0f;
        float lw = Mathf.Max(40f, s.W - 2f * PadX - 4f - (rw > 0f ? rw + 8f : 0f));
        float topH = Mathf.Max(MinTopH, s.H - 2f * PadY - TapeH - 4f);
        AvLay.Place(leftText.rectTransform, PadX + 4f, PadY, lw, topH);
        AvLay.Place(rightText.rectTransform, s.W - PadX - rw, PadY, rw, topH);
        DrawTape(s);
    }

    private void DrawTape(AvSlot s)
    {
        AvQuadBuffer b = tape.Buffer;
        b.Clear();
        float x0 = PadX + 4f, x1 = s.W - PadX, tw = Mathf.Max(40f, x1 - x0);
        float tapeTop = s.H - PadY - TapeH;
        float vyMid = s.H - (tapeTop + TapeH * 0.5f);
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline);
        Color frameC = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        Color surfaceSunken = AvStyleHost.FuiColor("surface-sunken", AvTheme.Ground);
        Color infoC = AvInk.State(AvState.Info);
        Color readyC = AvInk.State(AvState.Ready);
        Color cautionC = AvInk.State(AvState.Caution);
        Color pickedC = AvInk.Select;

        int count = Mathf.Max(0, lastCount);
        if (count == 0)
        {
            for (int i = 0; i < MaxTapeNodes; i++) AvBind.Active(nodeLabels[i], false);
            Rgba railC = (lastDrawing ? cautionC : hair).WithAlpha(lastDrawing ? 0.65f : 0.40f).ToRgba();
            Rgba endC = (lastDrawing ? cautionC : frameC).WithAlpha(lastDrawing ? 0.65f : 0.45f).ToRgba();
            AvStrokes.DashedLine(b, x0, vyMid + 8f, x1, vyMid + 8f, 6f, 5f, 0.9f, railC);
            AvStrokes.DashedLine(b, x0, vyMid - 8f, x1, vyMid - 8f, 6f, 5f, 0.9f, railC);
            AvStrokes.Line(b, x0, vyMid - 8f, x0, vyMid + 8f, 1.2f, endC);
            AvStrokes.Line(b, x1, vyMid - 8f, x1, vyMid + 8f, 1.2f, endC);
            AvStrokes.Chevron(b, x0 + 10f, vyMid, 6f, 0f, 1.1f, endC);
            AvStrokes.Chevron(b, x1 - 10f, vyMid, 6f, 0f, 1.1f, endC);
            tape.Commit();
            return;
        }

        int shown = Mathf.Min(count, MaxTapeNodes);
        const float nodeR = 8f;
        float startX = x0 + 14f;
        float step = shown > 1 ? Mathf.Min(46f, (tw - 28f) / (shown - 1)) : 0f;
        float prevX = 0f;
        Rgba fillRgba = surfaceSunken.WithAlpha(0.9f).ToRgba();
        Rgba corridorBg = hair.WithAlpha(0.28f).ToRgba();
        AvStrokes.DashedLine(b, x0, vyMid, x1, vyMid, 4f, 4f, 0.8f, corridorBg);

        for (int i = 0; i < shown; i++)
        {
            int wpIdx = (count > MaxTapeNodes && i == shown - 1) ? count - 1 : i;
            float nx = shown == 1 ? startX + 12f : startX + i * step;
            bool isSel = wpIdx == lastSelected;
            bool isCur = lastCurrent >= 0 && wpIdx == lastCurrent;
            bool isDone = lastCurrent >= 0 && wpIdx < lastCurrent;
            Color nodeColor = isSel ? pickedC : isCur ? readyC : isDone ? AvInk.Muted : infoC;

            if (i > 0)
            {
                float lx0 = prevX + nodeR + 2f, lx1 = nx - nodeR - 2f;
                bool jump = count > MaxTapeNodes && i == shown - 1;
                Color legColor = isDone ? AvInk.Muted : isCur ? readyC : infoC;
                Rgba legRgba = legColor.WithAlpha(isDone ? 0.5f : 0.85f).ToRgba();
                if (lx1 > lx0 + 4f)
                {
                    if (jump) AvStrokes.DashedLine(b, lx0, vyMid, lx1, vyMid, 3f, 3f, 1.1f, legRgba);
                    else
                    {
                        AvStrokes.Line(b, lx0, vyMid, lx1, vyMid, 1.2f, legRgba);
                        if (lx1 - lx0 >= 12f)
                            AvStrokes.Chevron(b, (lx0 + lx1) * 0.5f, vyMid, 5.5f, 0f, 1.2f, legRgba);
                    }
                }
            }

            AvStrokes.Fill(b, nx - nodeR, vyMid - nodeR, nodeR * 2f, nodeR * 2f, fillRgba);
            Rgba edgeRgba = nodeColor.WithAlpha(isDone ? 0.55f : 0.92f).ToRgba();
            if (isSel || isCur) AvStrokes.Diamond(b, nx, vyMid, nodeR + 1.5f, 1.3f, edgeRgba);
            else AvStrokes.Bracket(b, nx - nodeR, vyMid - nodeR, nodeR * 2f, nodeR * 2f, 4.5f, 1.2f, edgeRgba);

            TMP_Text lbl = nodeLabels[i];
            AvBind.Active(lbl, true);
            string numText = wpIdx < NodeTexts.Length ? NodeTexts[wpIdx] : AvNum.Fixed(wpIdx + 1, 0);
            AvText.Set(lbl, numText);
            AvBind.Color(lbl, isDone ? AvInk.Muted : nodeColor);
            AvLay.Place(lbl.rectTransform, nx - 12f, tapeTop + (TapeH - 18f) * 0.5f, 24f, 18f);
            prevX = nx;
        }
        for (int i = shown; i < MaxTapeNodes; i++) AvBind.Active(nodeLabels[i], false);
        tape.Commit();
    }

    public override void Restyle()
    {
        Color accent = state == AvState.Inert ? AvInk.Hairline : AvInk.State(state);

        frame.Paint(AvStyleHost.FuiColor("surface", AvTheme.Surface), Color.clear);

        rail.color = accent;
        leftText.color = state == AvState.Inert ? AvInk.Dim : AvInk.Ink;
        rightText.color = state == AvState.Inert ? AvInk.Muted : AvInk.State(state);
        if (placed) DrawTape(lastSlot);
    }
}

internal sealed class StationData
{
    public const int Max = WcSnapshot.MaxMembers;
    public FormationDefinition Shape;
    public float Spacing = 80f, HeadingDeg;
    public bool HaveLive, HavePos, LeadIsYou = true;
    public int Count;
    public readonly string[] Who = new string[Max];
    public readonly int[] Slot = new int[Max];
    public readonly float[] Right = new float[Max], Aft = new float[Max], ErrorM = new float[Max];
    public readonly byte[] Phase = new byte[Max];
    public readonly bool[] Picked = new bool[Max];
    public void Reset() { Shape = null; HaveLive = false; HavePos = false; LeadIsYou = true; Count = 0; }
}

internal static class ShapeGlyph
{
    public static void Draw(AvQuadBuffer b, FormationDefinition shape, float w, float h, float pad, Rgba lead, Rgba slot)
    {
        if (shape == null) return;
        float right = 0.2f, aft = 0.2f, ahead = 0f;
        foreach (SlotDef s in shape.Slots) { right = Math.Max(right, Math.Abs(s.Right)); if (s.Aft >= 0f) aft = Math.Max(aft, s.Aft); else ahead = Math.Max(ahead, -s.Aft); }
        float span = aft + ahead, avail = h - 2f * pad, k = Math.Min(40f, Math.Min((w * 0.5f - pad) / right, span > 0.05f ? avail / span : 1000f));
        float cx = w * 0.5f, top = pad + ahead * k + Math.Max(0f, (avail - span * k) * 0.5f);
        Mark(b, cx, h - top, 3.5f, lead, true);
        foreach (SlotDef s in shape.Slots) Mark(b, cx + s.Right * k, h - (top + s.Aft * k), 3.5f, slot, false);
    }

    private static void Mark(AvQuadBuffer b, float x, float y, float r, Rgba c, bool leader)
    { if (leader) AvStrokes.Fill(b, x - r, y - r, 2f * r, 2f * r, c); else AvStrokes.Chevron(b, x, y, 2.6f * r, 90f, 1.4f, c); }
}

/// <summary>
/// Top-down drawing on the FORMATION tab of the leader, the shape's slots and where each wingman really flies, with a
/// distance grid, scale and heading marks.
/// </summary>
internal sealed class WmcPlanCard : AvPart
{
    private const float CardH = 248f, EmptyH = 44f, SlotBox = 11f, Ring = 16f;
    private static readonly float[] GridSteps = { 20f, 40f, 80f, 160f, 320f, 640f };
    private static readonly string[] AzimuthNames = { "N", "90°", "180°", "270°" };
    private static readonly float[] AzCos = { 1f, 0.8660254f, 0.5f, 0f, -0.5f, -0.8660254f, -1f, -0.8660254f, -0.5f, 0f, 0.5f, 0.8660254f };
    private static readonly float[] AzSin = { 0f, 0.5f, 0.8660254f, 1f, 0.8660254f, 0.5f, 0f, -0.5f, -0.8660254f, -1f, -0.8660254f, -0.5f };
    private readonly AvFrame card;
    private readonly AvVector vector;
    private readonly TMP_Text caption, scaleWord, leaderWord, empty;
    private readonly TMP_Text[] azWords = new TMP_Text[4];
    private readonly TMP_Text[] slotWords = new TMP_Text[StationData.Max], liveWords = new TMP_Text[StationData.Max];
    private float width = AvTokens.PanelWidth - 16f, drawnWidth = -1f;
    private StationData data;
    private int lastHdg = int.MinValue, drawnKey = int.MinValue, drawnTheme = -1;
    private float lastStepM = -1f, lastBarM = -1f;
    private bool drawnBlank;

    public WmcPlanCard(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "PlanCard"); card = AvFrame.Add(Rect, "Card", default(AvChamfer)); card.Radius = 0f; card.Stroke = 0f; card.Bracket = 0f; AvLay.Fill(card.rectTransform);
        vector = AvVector.Create(Rect, "Plan", 1024);
        caption = Word("Caption", TextAlignmentOptions.TopLeft); scaleWord = Word("Scale", TextAlignmentOptions.BottomRight);
        leaderWord = Word("Leader", TextAlignmentOptions.TopLeft); empty = Word("Empty", TextAlignmentOptions.Center);
        for (int i = 0; i < azWords.Length; i++)
        {
            TextAlignmentOptions align = i == 1 ? TextAlignmentOptions.MidlineLeft : i == 3 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center;
            azWords[i] = AvText.Make(Rect, "Az" + i, AvTextRole.Micro, AzimuthNames[i], align);
            azWords[i].characterSpacing = 1.5f;
            azWords[i].gameObject.SetActive(false);
        }
        for (int i = 0; i < StationData.Max; i++)
        {
            slotWords[i] = Word("Slot" + i, TextAlignmentOptions.TopLeft); liveWords[i] = Word("Live" + i, TextAlignmentOptions.TopLeft);
            slotWords[i].gameObject.SetActive(false); liveWords[i].gameObject.SetActive(false);
        }
        Restyle();
    }

    private TMP_Text Word(string name, TextAlignmentOptions align)
    {
        TextMeshProUGUI t = AvText.Make(Rect, name, AvTextRole.Micro, "", align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private bool Blank => data == null || data.Shape == null;
    public override float Measure(float w) => Blank ? EmptyH : CardH;

    public override void Place(AvSlot s)
    {
        base.Place(s); width = s.W; AvBind.Place(card.rectTransform, 0f, 0f, s.W, s.H);
        AvBind.Place(caption.rectTransform, 8f, 3f, s.W - 16f, 18f);
        AvBind.Place(scaleWord.rectTransform, s.W - 88f, s.H - 22f, 78f, 16f);
        AvBind.Place(empty.rectTransform, 12f, s.H * 0.5f - 10f, s.W - 24f, 20f);
        if (data != null) Draw();
    }

    public void Show(StationData d, string note) { bool was = Blank; data = d; AvBind.Text(empty, Blank ? note ?? "" : ""); if (was != Blank) { SyncScopeBacking(); Changed(); } Draw(); }
    private static Rgba Rg(Color c) => c.ToRgba();

    private void Draw()
    {
        StationData d = data; float w = width, h = CardH;
        if (d == null || d.Shape == null)
        {
            if (drawnBlank) return;
            drawnBlank = true; drawnKey = int.MinValue; drawnTheme = -1;
            vector.Buffer.Clear();
            for (int i = 0; i < StationData.Max; i++) { AvBind.Active(slotWords[i], false); AvBind.Active(liveWords[i], false); }
            for (int i = 0; i < azWords.Length; i++) AvBind.Active(azWords[i], false);
            AvBind.Active(leaderWord, false); AvBind.Text(caption, ""); AvBind.Text(scaleWord, "");
            lastHdg = int.MinValue; lastStepM = lastBarM = -1f;
            vector.Commit(); return;
        }
        int hdg = Mathf.RoundToInt(Mathf.Repeat(d.HeadingDeg, 360f));
        int theme = AvStyleHost.FuiGeneration;
        int key = DrawKey(d, hdg);
        if (!drawnBlank && key == drawnKey && theme == drawnTheme && Mathf.Abs(w - drawnWidth) < 0.5f) return;
        drawnBlank = false; drawnKey = key; drawnTheme = theme; drawnWidth = w;
        AvQuadBuffer b = vector.Buffer; b.Clear();
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline), frame = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        Color keyColor = AvStyleHost.FuiColor("info", AvTheme.RailInfo), caution = AvStyleHost.FuiColor("caution", AvTheme.RailCaution);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary), dim = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        const float mx = 46f, mt = 34f, mb = 30f;
        float up = h * 0.3f - mt, down = h * 0.7f - mb, half = w * 0.5f - mx, mRight = 1f, mAft = 1f, mAhead = 0f;
        foreach (SlotDef s in d.Shape.Slots) { mRight = Math.Max(mRight, Math.Abs(s.Right * d.Spacing)); if (s.Aft >= 0f) mAft = Math.Max(mAft, s.Aft * d.Spacing); else mAhead = Math.Max(mAhead, -s.Aft * d.Spacing); }
        float mpp = Math.Max(Math.Max(mRight / half, mAft / down), Math.Max(mAhead / up, d.Spacing / 70f)); if (!(mpp > 0f)) mpp = 1f;
        float cx = w * 0.5f, cy = h * 0.3f, syCenter = h - cy, stepM = 20f;
        for (int i = 0; i < GridSteps.Length; i++) { stepM = GridSteps[i]; if (stepM / mpp >= 28f) break; }
        float step = stepM / mpp;
        Rgba axisC = Rg(hair).WithAlpha(0.42f);
        Rgba ringC = Rg(hair).WithAlpha(0.55f);
        // Diegetic HSD radar scope: faint crosshair axes, dashed concentric range rings, and cardinal azimuth lubber/micro-ticks.
        AvStrokes.Line(b, 6f, syCenter, w - 6f, syCenter, 0.8f, axisC);
        AvStrokes.Line(b, cx, 6f, cx, h - 22f, 0.8f, axisC);
        for (int ring = 1; ring <= 3; ring++)
            DrawClippedDashedRing(b, cx, syCenter, step * ring, 24 + ring * 8, w, h, ringC);
        float azR = Mathf.Min(Mathf.Max(step * 1.4f, 44f), syCenter - 10f);
        azR = Mathf.Min(azR, h - syCenter - 26f);
        if (azR >= 24f)
        {
            for (int idx = 0; idx < 12; idx++)
            {
                float cos = AzCos[idx], sin = AzSin[idx];
                bool isNorth = idx == 3;
                bool isCardinal = (idx % 3) == 0;
                float tickLen = isNorth ? 7f : isCardinal ? 5f : 3f;
                float tickW = isNorth ? 1.4f : isCardinal ? 1.1f : 0.85f;
                Rgba tickC = isNorth ? Rg(keyColor).WithAlpha(0.85f) : isCardinal ? Rg(frame).WithAlpha(0.70f) : Rg(frame).WithAlpha(0.42f);
                AvStrokes.Line(b, cx + cos * (azR - tickLen), syCenter + sin * (azR - tickLen),
                    cx + cos * azR, syCenter + sin * azR, tickW, tickC);
            }
            // Inverted lubber triangle at North (12 o'clock)
            float ny = syCenter + azR;
            AvStrokes.Line(b, cx - 3.5f, ny + 4f, cx + 3.5f, ny + 4f, 1.2f, Rg(keyColor).WithAlpha(0.85f));
            AvStrokes.Line(b, cx - 3.5f, ny + 4f, cx, ny + 0.5f, 1.2f, Rg(keyColor).WithAlpha(0.85f));
            AvStrokes.Line(b, cx + 3.5f, ny + 4f, cx, ny + 0.5f, 1.2f, Rg(keyColor).WithAlpha(0.85f));
            for (int i = 0; i < azWords.Length; i++) AvBind.Active(azWords[i], true);
            AvBind.Color(azWords[0], keyColor.WithAlpha(0.90f));
            AvBind.Color(azWords[1], dim.WithAlpha(0.78f));
            AvBind.Color(azWords[2], dim.WithAlpha(0.78f));
            AvBind.Color(azWords[3], dim.WithAlpha(0.78f));
            AvBind.Place(azWords[0].rectTransform, cx - 12f, cy - azR - 19f, 24f, 16f);
            AvBind.Place(azWords[1].rectTransform, cx + azR + 3f, cy - 8f, 34f, 16f);
            AvBind.Place(azWords[2].rectTransform, cx + 3f, cy + azR + 1f, 34f, 16f);
            AvBind.Place(azWords[3].rectTransform, cx - azR - 37f, cy - 8f, 34f, 16f);
        }
        else
        {
            for (int i = 0; i < azWords.Length; i++) AvBind.Active(azWords[i], false);
        }
        if (hdg != lastHdg || stepM != lastStepM)
        {
            lastHdg = hdg; lastStepM = stepM;
            AvBind.Text(caption, MfdStrings.Wing.HdgGridM(AvNum.Fixed(hdg, 0).PadLeft(3, '0'), AvNum.Fixed(stepM, 0)));
        }
        float bar = Math.Max(d.Spacing, stepM), right = w - 10f, left = right - bar / mpp;
        AvStrokes.Line(b, left, 24f, right, 24f, 1.2f, Rg(dim));
        AvStrokes.Line(b, left, 24f, left, 28f, 1.2f, Rg(dim));
        AvStrokes.Line(b, right, 24f, right, 28f, 1.2f, Rg(dim));
        if (bar != lastBarM) { lastBarM = bar; AvBind.Text(scaleWord, MfdStrings.Wing.M(AvNum.Fixed(bar, 0))); }
        int slots = Math.Min(d.Shape.Slots.Length, StationData.Max);
        for (int i = 0; i < slots; i++)
        {
            SlotDef s = d.Shape.Slots[i]; float sx = cx + s.Right * d.Spacing / mpp, sy = cy + s.Aft * d.Spacing / mpp;
            int mi = Member(d, i); bool out_ = mi >= 0 && d.Phase[mi] != (byte)StationPhase.InSlot; Rgba boxC = Rg(out_ ? caution : frame);
            Dashed(b, sx - SlotBox, h - (sy - SlotBox), sx + SlotBox, h - (sy - SlotBox), boxC);
            Dashed(b, sx + SlotBox, h - (sy - SlotBox), sx + SlotBox, h - (sy + SlotBox), boxC);
            Dashed(b, sx + SlotBox, h - (sy + SlotBox), sx - SlotBox, h - (sy + SlotBox), boxC);
            Dashed(b, sx - SlotBox, h - (sy + SlotBox), sx - SlotBox, h - (sy - SlotBox), boxC);
            if (mi >= 0) AvStrokes.Ring(b, sx, h - sy, Ring, 28, 0.9f, Rg(out_ ? caution : keyColor).WithAlpha(0.55f));
            TMP_Text sw = slotWords[i]; AvBind.Active(sw, true); AvBind.Text(sw, MfdStrings.Wing.S((i + 1))); AvBind.Color(sw, dim);
            AvBind.Place(sw.rectTransform, Mathf.Min(sx + 15f, w - 34f), Mathf.Max(0f, sy - 22f), 30f, 18f);
        }
        for (int i = slots; i < StationData.Max; i++) AvBind.Active(slotWords[i], false);
        int liveShown = d.HavePos ? Math.Min(d.Count, StationData.Max) : 0;
        for (int m = 0; m < liveShown; m++)
        {
            float lx = Mathf.Clamp(cx + d.Right[m] / mpp, 8f, w - 8f), ly = Mathf.Clamp(cy + d.Aft[m] / mpp, 8f, h - 8f);
            bool outSlot = d.Phase[m] != (byte)StationPhase.InSlot;
            Color c = d.Picked[m] ? AvInk.Select : outSlot ? caution : keyColor;
            int si = d.Slot[m];
            if (outSlot && si >= 0 && si < slots)
            { SlotDef s = d.Shape.Slots[si]; AvStrokes.DashedLine(b, lx, h - ly, cx + s.Right * d.Spacing / mpp, h - (cy + s.Aft * d.Spacing / mpp), 4f, 3f, 1.1f, Rg(caution)); }
            DrawWingmanDelta(b, lx, h - ly, Rg(c));
            TMP_Text lw = liveWords[m]; AvBind.Active(lw, true);
            AvBind.Text(lw, outSlot ? d.Who[m] + " " + StationBoard.ErrorText(d.ErrorM[m]) : d.Who[m]); AvBind.Color(lw, outSlot ? caution : ink);
            AvBind.Place(lw.rectTransform, Mathf.Clamp(lx + 9f, 0f, w - 112f), Mathf.Clamp(ly + 4f, 0f, h - 18f), 110f, 18f);
        }
        for (int m = liveShown; m < StationData.Max; m++) AvBind.Active(liveWords[m], false);
        DrawFighterDelta(b, cx, syCenter, Rg(ink));
        AvBind.Active(leaderWord, true); AvBind.Text(leaderWord, d.LeadIsYou ? MfdStrings.Wing.You : MfdStrings.Wing.Lead); AvBind.Color(leaderWord, ink);
        AvBind.Place(leaderWord.rectTransform, cx + 12f, cy - 18f, 40f, 18f); vector.Commit();
    }

    private static int DrawKey(StationData d, int hdg)
    {
        unchecked
        {
            int k = (d.Shape.Id != null ? d.Shape.Id.GetHashCode() : 0) * 31 + Mathf.RoundToInt(d.Spacing * 2f);
            k = k * 31 + hdg;
            k = k * 31 + ((d.LeadIsYou ? 1 : 0) | (d.HaveLive ? 2 : 0) | (d.HavePos ? 4 : 0) | (d.Count << 4));
            int n = Math.Min(d.Count, StationData.Max);
            for (int i = 0; i < n; i++)
            {
                k = k * 31 + d.Slot[i] * 7 + d.Phase[i] * 13 + (d.Picked[i] ? 1 : 0) + (d.Who[i] != null ? d.Who[i].GetHashCode() : 0);
                if (d.HavePos)
                    k = k * 31 + Mathf.RoundToInt(d.Right[i] * 2f) * 17 + Mathf.RoundToInt(d.Aft[i] * 2f) * 31 + Mathf.RoundToInt(d.ErrorM[i]);
            }
            return k;
        }
    }

    private static void DrawClippedDashedRing(AvQuadBuffer b, float cx, float cy, float radius, int dashes, float w, float h, Rgba c)
    {
        if (radius <= 2f || dashes < 4) return;
        float stepDeg = 360f / dashes;
        float spanDeg = stepDeg * 0.52f;
        for (int i = 0; i < dashes; i++)
        {
            float midDeg = i * stepDeg + spanDeg * 0.5f;
            double rad = midDeg * Math.PI / 180.0;
            float mx = cx + (float)Math.Cos(rad) * radius;
            float my = cy + (float)Math.Sin(rad) * radius;
            if (mx < 4f || mx > w - 4f || my < 4f || my > h - 20f) continue;
            AvStrokes.Arc(b, cx, cy, radius, i * stepDeg, i * stepDeg + spanDeg, 2, 0.8f, c);
        }
    }

    private static void DrawFighterDelta(AvQuadBuffer b, float cx, float cy, Rgba c)
    {
        const float nose = 10f, wingX = 9.5f, wingY = -5.5f, rootX = 3f, rootY = -3.5f, tailX = 3.5f, tailY = -8.5f, aftY = -6.5f;
        AvStrokes.Line(b, cx, cy + nose, cx - wingX, cy + wingY, 1.5f, c);
        AvStrokes.Line(b, cx - wingX, cy + wingY, cx - rootX, cy + rootY, 1.4f, c);
        AvStrokes.Line(b, cx - rootX, cy + rootY, cx - tailX, cy + tailY, 1.3f, c);
        AvStrokes.Line(b, cx - tailX, cy + tailY, cx, cy + aftY, 1.3f, c);
        AvStrokes.Line(b, cx, cy + aftY, cx + tailX, cy + tailY, 1.3f, c);
        AvStrokes.Line(b, cx + tailX, cy + tailY, cx + rootX, cy + rootY, 1.3f, c);
        AvStrokes.Line(b, cx + rootX, cy + rootY, cx + wingX, cy + wingY, 1.4f, c);
        AvStrokes.Line(b, cx + wingX, cy + wingY, cx, cy + nose, 1.5f, c);
        AvStrokes.Line(b, cx, cy + nose - 1f, cx, cy + aftY, 1.1f, c.WithAlpha(c.A * 0.7f));
    }

    private static void DrawWingmanDelta(AvQuadBuffer b, float cx, float cy, Rgba c)
    {
        const float tipY = 6.5f, wingX = 5.5f, wingY = -4.5f, notchY = -2f;
        AvStrokes.Line(b, cx, cy + tipY, cx - wingX, cy + wingY, 1.5f, c);
        AvStrokes.Line(b, cx - wingX, cy + wingY, cx, cy + notchY, 1.3f, c);
        AvStrokes.Line(b, cx, cy + notchY, cx + wingX, cy + wingY, 1.3f, c);
        AvStrokes.Line(b, cx + wingX, cy + wingY, cx, cy + tipY, 1.5f, c);
    }

    private static int Member(StationData d, int slot) { if (!d.HaveLive) return -1; for (int m = 0; m < d.Count; m++) if (d.Slot[m] == slot) return m; return -1; }
    private static void Dashed(AvQuadBuffer b, float x0, float y0, float x1, float y1, Rgba c) => AvStrokes.DashedLine(b, x0, y0, x1, y1, 3f, 2f, 0.9f, c);

    private void SyncScopeBacking()
    {
        Color scopeTint = Blank
            ? Color.clear
            : AvTextures.ScopeTint.WithAlpha(0.16f);
        AvTextures.AttachBacking(Rect, "PhosphorScope", AvTextures.PhosphorScope, scopeTint);
        card.rectTransform.SetAsFirstSibling();
    }

    public override void Restyle()
    {
        card.Paint(AvStyleHost.FuiColor("surface-sunken", AvInk.Ground), Color.clear);
        SyncScopeBacking();
        Color subInk = AvInk.Dim;
        AvBind.Color(caption, subInk); AvBind.Color(scaleWord, subInk); AvBind.Color(empty, subInk);
        drawnTheme = -1;
        if (data != null) Draw();
    }
}

/// <summary>
/// The member list under the FORMATION tab's drawing: one read-only row per wingman of the element with its number, slot,
/// distance from the slot and state word.
/// </summary>
internal sealed class WmcStationRows : AvPart
{
    private const float RowH = 26f, Gap = 2f, Pad = 8f, WhoW = 26f, SlotW = 52f, ErrW = 64f;
    private sealed class Row { public AvFrame Frame; public Image Rail; public TMP_Text Who, Slot, Err, Word; }
    private readonly Row[] rows = new Row[StationData.Max];
    private int shown;

    public WmcStationRows(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "StationRows");
        for (int i = 0; i < rows.Length; i++)
        {
            var r = new Row { Frame = AvFrame.Add(Rect, "Row" + i, default(AvChamfer)), Rail = AvLay.Solid(Rect, "Rail" + i, Color.clear) };
            r.Frame.Radius = 0f; r.Frame.Stroke = 0f; r.Frame.raycastTarget = false;
            r.Who = T("Who" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft); r.Slot = T("Slot" + i, AvTextRole.Label, TextAlignmentOptions.MidlineLeft);
            r.Err = T("Err" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight); r.Word = T("Word" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
            rows[i] = r; SetShown(r, false);
        }
        Restyle();
    }

    private TMP_Text T(string name, AvTextRole role, TextAlignmentOptions align)
    {
        TextMeshProUGUI t = AvText.Make(Rect, name, role, "", align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private static void SetShown(Row r, bool on)
    {
        AvBind.Active(r.Frame, on); AvBind.Active(r.Rail, on);
        AvBind.Active(r.Who, on); AvBind.Active(r.Slot, on); AvBind.Active(r.Err, on); AvBind.Active(r.Word, on);
    }

    public override float Measure(float width) => shown == 0 ? 0f : shown * (RowH + Gap) - Gap;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        for (int i = 0; i < shown; i++)
        {
            Row r = rows[i]; float y = i * (RowH + Gap), x = Pad;
            AvLay.Place(r.Frame.rectTransform, 0f, y, s.W, RowH); AvLay.Place(r.Rail.rectTransform, 0f, y, 2f, RowH);
            AvLay.Place(r.Who.rectTransform, x, y, WhoW, RowH); x += WhoW + 4f;
            AvLay.Place(r.Slot.rectTransform, x, y, SlotW, RowH); x += SlotW + 4f;
            AvLay.Place(r.Err.rectTransform, x, y, ErrW, RowH); x += ErrW + 12f;
            AvLay.Place(r.Word.rectTransform, x, y, s.W - x - Pad + 2f, RowH);
        }
    }

    public void Show(StationData d)
    {
        int n = d != null && d.HaveLive ? d.Count : 0; Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo);
        for (int i = 0; i < rows.Length; i++)
        {
            SetShown(rows[i], i < n); if (i >= n) continue;
            Row r = rows[i]; var phase = (StationPhase)d.Phase[i];
            Color c = WmcState.Color(phase == StationPhase.InSlot ? "ready" : phase == StationPhase.Behind ? "danger" : "caution");
            AvText.Set(r.Who, d.Who[i]); AvText.Set(r.Slot, MfdStrings.Wing.Slot((d.Slot[i] + 1))); AvText.Set(r.Err, StationBoard.ErrorText(d.ErrorM[i]));
            AvText.Set(r.Word, StationMath.Word(phase)); r.Rail.color = c;
            r.Word.color = phase == StationPhase.InSlot ? key : c; r.Err.color = phase == StationPhase.InSlot ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary) : c;
        }
        if (n == shown) return; shown = n; Changed();
    }

    public override void Restyle()
    {
        Color back = AvStyleHost.FuiColor("surface", AvTheme.Surface), name = AvInk.Ink;
        foreach (Row r in rows) { r.Frame.Paint(back, Color.clear); r.Who.color = AvInk.Dim; r.Slot.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo); r.Err.color = name; }
    }
}

/// <summary>
/// Clickable grid of formation shapes, each with a small drawing of its slots and a name; used for the favourites on the
/// FORMATION tab and in the all-shapes window.
/// </summary>
internal sealed class WmcShapeCells : AvPart
{
    private readonly int columns;
    private readonly float cellH, gap;
    private readonly AvControl[] cells;
    private readonly AvVector[] glyphs;
    private readonly TMP_Text[] names;
    private readonly FormationDefinition[] shapes;
    private int shown;

    public WmcShapeCells(RectTransform parent, int columnCount, int count, float height, Func<int, Action> press, float gapPx = 4f)
    {
        Rect = AvLay.Child(parent, "ShapeCells"); columns = columnCount; cellH = height; gap = gapPx;
        cells = new AvControl[count]; glyphs = new AvVector[count]; names = new TMP_Text[count]; shapes = new FormationDefinition[count];
        for (int i = 0; i < count; i++)
        {
            int k = i; cells[i] = AvControl.Make(Rect, new AvControl.Spec("", () => press(k)()));
            cells[i].Bracket = 0f;
            cells[i].SetRadius(0f);
            glyphs[i] = AvVector.Create(cells[i].Rect, "Glyph", 24);
            names[i] = AvText.Make(cells[i].Rect, "Name", AvTextRole.Micro, "", TextAlignmentOptions.Bottom);
            AvText.Fit(names[i], false); names[i].overflowMode = TextOverflowModes.Ellipsis;
            cells[i].gameObject.SetActive(false);
        }
        Restyle();
    }

    public AvControl this[int i] => cells[i];
    public bool Set(int i, FormationDefinition shape, string name, bool latched) { shapes[i] = shape; AvText.Set(names[i], name); cells[i].Latched = latched; Draw(i); return true; }

    public void SetShown(int n)
    {
        n = Mathf.Clamp(n, 0, cells.Length);
        for (int i = 0; i < cells.Length; i++) AvBind.Active(cells[i], i < n);
        if (n == shown) return; shown = n; Changed();
    }

    private void Draw(int i)
    {
        if (shapes[i] == null) return;
        AvQuadBuffer b = glyphs[i].Buffer; b.Clear();
        float w = cells[i].Rect.rect.width, h = cellH - 20f; if (w <= 1f) w = 80f;
        ShapeGlyph.Draw(b, shapes[i], w, h, 8f, AvStyleHost.FuiColor("ink", AvTheme.TextPrimary).ToRgba(), AvStyleHost.FuiColor("info", AvTheme.RailInfo).ToRgba());
        glyphs[i].Commit();
    }

    public override float Measure(float width) { int rowsUsed = (shown + columns - 1) / Math.Max(1, columns); return rowsUsed == 0 ? 0f : rowsUsed * cellH + (rowsUsed - 1) * gap; }

    public override void Place(AvSlot s)
    {
        base.Place(s); float w = AvFlowMath.ColumnWidth(s.W, columns, gap);
        for (int i = 0; i < cells.Length; i++)
        {
            AvLay.Place(cells[i].Rect, i % columns * (w + gap), i / columns * (cellH + gap), w, cellH);
            AvLay.Place(names[i].rectTransform, 2f, cellH - 19f, w - 4f, 18f);
            glyphs[i].rectTransform.offsetMin = new Vector2(0f, 18f); glyphs[i].rectTransform.offsetMax = Vector2.zero;
            if (shapes[i] != null) Draw(i);
        }
    }

    public override void Restyle() { for (int i = 0; i < cells.Length; i++) { cells[i].Restyle(); names[i].color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary); if (shapes[i] != null) Draw(i); } }
}

/// <summary>
/// The spacing control on the FORMATION tab: minus and plus buttons around a track that marks the preset distances the
/// shape allows and the current one, with the metres beside it.
/// </summary>
internal sealed class WmcSpacingRow : AvPart
{
    private const float RowH = 46f, ButtonW = 40f, TrackY = 6f, TrackH = 20f, ReadoutW = 66f;
    private readonly AvControl minus, plus;
    private readonly AvFrame track;
    private readonly Image thumb;
    private readonly Image[] ticks = new Image[4];
    private readonly TMP_Text[] words = new TMP_Text[4];
    private readonly TMP_Text value;
    private float min = 40f, max = 160f, now = 80f;
    private readonly bool[] valid = new bool[4];
    private readonly float[] metres = new float[4];

    public AvControl Minus => minus;
    public AvControl Plus => plus;

    public WmcSpacingRow(RectTransform parent, Action onMinus, Action onPlus)
    {
        Rect = AvLay.Child(parent, "SpacingRow");
        minus = AvControl.Make(Rect, new AvControl.Spec("", onMinus, AvButtonStyle.Quiet, AvIcon.Minus));
        plus = AvControl.Make(Rect, new AvControl.Spec("", onPlus, AvButtonStyle.Quiet, AvIcon.Plus));
        track = AvFrame.Add(Rect, "Track", default(AvChamfer)); track.Radius = 0f; track.Stroke = 0f; track.raycastTarget = false;
        thumb = AvLay.Solid(Rect, "Thumb", Color.clear);
        for (int i = 0; i < ticks.Length; i++)
        {
            ticks[i] = AvLay.Solid(Rect, "Tick" + i, Color.clear);
            TextMeshProUGUI w = AvText.Make(Rect, "Word" + i, AvTextRole.Micro, "", TextAlignmentOptions.Top);
            AvText.Fit(w, false); w.overflowMode = TextOverflowModes.Ellipsis; words[i] = w;
        }
        TextMeshProUGUI val = AvText.Make(Rect, "Value", AvTextRole.DataStrong, "", TextAlignmentOptions.Center);
        AvText.Fit(val, false); val.overflowMode = TextOverflowModes.Ellipsis; value = val; Restyle();
    }

    private bool Worded => valid[0] || valid[1] || valid[2] || valid[3];
    public override float Measure(float width) => Worded ? RowH : TrackY + TrackH + 4f;
    public override void Place(AvSlot s) { base.Place(s); AvLay.Place(minus.Rect, 0f, TrackY - 2f, ButtonW, TrackH + 4f); AvLay.Place(plus.Rect, s.W - ButtonW, TrackY - 2f, ButtonW, TrackH + 4f); Layout(); }

    public void Show(float rangeMin, float rangeMax, float metresNow, float[] presetMetres)
    {
        min = rangeMin; max = Math.Max(rangeMax, rangeMin + 1f); now = metresNow; bool was = Worded;
        for (int i = 0; i < 4; i++) { metres[i] = presetMetres[i]; valid[i] = presetMetres[i] >= min - 0.5f && presetMetres[i] <= max + 0.5f; }
        if (was != Worded) Changed(); Layout();
    }

    private void Layout()
    {
        if (Rect == null || Rect.rect.width <= 1f) return;
        float x0 = ButtonW + 10f, x1 = Rect.rect.width - ButtonW - ReadoutW - 18f, w = x1 - x0;
        if (w <= 0f) return;
        AvLay.Place(track.rectTransform, x0, TrackY + 6f, w, 8f);
        for (int i = 0; i < 4; i++)
        {
            bool on = valid[i]; AvBind.Active(ticks[i], on); AvBind.Active(words[i], on); if (!on) continue;
            float x = x0 + w * Mathf.Clamp01((metres[i] - min) / (max - min));
            AvLay.Place(ticks[i].rectTransform, x - 0.5f, TrackY + 3f, 1f, TrackH - 6f); AvText.Set(words[i], AvNum.Fixed(metres[i], 0));
            AvLay.Place(words[i].rectTransform, x - 20f, TrackY + TrackH + 1f, 40f, 18f);
        }
        float tx = x0 + w * Mathf.Clamp01((now - min) / (max - min));
        AvLay.Place(thumb.rectTransform, tx - 2f, TrackY, 4f, TrackH);
        AvText.Set(value, MfdStrings.Wing.MFormat(AvNum.Fixed(now, 0)));
        AvLay.Place(value.rectTransform, x1 + 8f, TrackY, ReadoutW, TrackH);
    }

    public override void Restyle()
    {
        track.Paint(AvStyleHost.FuiFill("metric-track", AvTheme.Hairline), Color.clear);
        thumb.color = AvInk.Select;
        Color frame = AvInk.Muted, dim = AvInk.Dim;
        for (int i = 0; i < ticks.Length; i++) { ticks[i].color = frame; words[i].color = dim; }
        value.color = AvInk.Ink; minus.Restyle(); plus.Restyle();
    }
}

internal sealed class RouteData
{
    public const int Max = RouteDraft.MaxPoints;
    public int Count, Selected = -1, Current = -1;
    public float TotalDistanceM;
    public bool ReadOnly;
    public readonly string[] Alt = new string[Max], Spd = new string[Max], At = new string[Max];
    public void Reset() { Count = 0; Selected = Current = -1; TotalDistanceM = 0f; ReadOnly = false; }
}

/// <summary>
/// The waypoint table on the ROUTE tab: altitude, speed and arrival action per point, coloured by flown, current or
/// selected; clicking a row selects that point for editing.
/// </summary>
internal sealed class WmcLegTable : AvPart
{
    private const float RowH = 28f, HeadH = 22f, Gap = 0f, Pad = 8f, NumW = 24f, AltW = 68f, SpdW = 60f;
    private sealed class Row { public AvFrame Frame; public Image Rail, Hairline; public TMP_Text No, Alt, Spd, At; public bool Hover; public int State; }
    private readonly Row[] rows = new Row[RouteData.Max];
    private readonly TMP_Text[] heads = new TMP_Text[4];
    private int shown;
    private readonly Action<int> picked;

    public WmcLegTable(RectTransform parent, Action<int> pick)
    {
        Rect = AvLay.Child(parent, "LegTable"); picked = pick;
        string[] words = { "#", "ALT", "SPD", "AT POINT" };
        for (int i = 0; i < heads.Length; i++)
            heads[i] = T("Head" + i, AvTextRole.Label, i == 1 || i == 2 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft, words[i]);
        for (int i = 0; i < rows.Length; i++)
        {
            int k = i; var r = new Row { Frame = AvFrame.Add(Rect, "Row" + i, default(AvChamfer)) }; r.Frame.Stroke = 0f;
            AvHit hit = AvHit.On(r.Frame); hit.Hover = h => { r.Hover = h; Paint(r); }; hit.Click = e => picked(k);
            r.Rail = AvLay.Solid(Rect, "Rail" + i, Color.clear);
            r.Hairline = AvLay.Solid(Rect, "Line" + i, Color.clear);
            r.No = T("No" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft); r.Alt = T("Alt" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight);
            r.Spd = T("Spd" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineRight); r.At = T("At" + i, AvTextRole.Prose, TextAlignmentOptions.MidlineLeft);
            rows[i] = r; SetShown(r, false);
        }
        Restyle();
    }

    private TMP_Text T(string name, AvTextRole role, TextAlignmentOptions align, string text = "")
    {
        TextMeshProUGUI t = AvText.Make(Rect, name, role, text, align);
        AvText.Fit(t, false); t.overflowMode = TextOverflowModes.Ellipsis;
        return t;
    }

    private static void SetShown(Row r, bool on)
    {
        AvBind.Active(r.Frame, on); AvBind.Active(r.Rail, on); AvBind.Active(r.Hairline, on);
        AvBind.Active(r.No, on); AvBind.Active(r.Alt, on); AvBind.Active(r.Spd, on); AvBind.Active(r.At, on);
    }

    public override float Measure(float width) => shown == 0 ? 0f : HeadH + Gap + shown * (RowH + Gap) - Gap;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float altX = Pad + NumW + 4f, spdX = altX + AltW + 10f, atX = spdX + SpdW + 16f;
        float wAt = Math.Max(40f, s.W - atX - Pad);
        for (int i = 0; i < heads.Length; i++)
        {
            AvBind.Active(heads[i], shown > 0);
            float hx = i == 0 ? Pad : i == 1 ? altX : i == 2 ? spdX : atX;
            float hw = i == 0 ? NumW : i == 1 ? AltW : i == 2 ? SpdW : wAt;
            AvBind.Place(heads[i].rectTransform, hx, 0f, hw, HeadH);
        }
        for (int i = 0; i < shown; i++)
        {
            Row r = rows[i]; float y = HeadH + Gap + i * (RowH + Gap);
            AvBind.Place(r.Frame.rectTransform, 0f, y, s.W, RowH); AvBind.Place(r.Rail.rectTransform, 0f, y, 3f, RowH);
            AvBind.Place(r.Hairline.rectTransform, 0f, y + RowH - 1f, s.W, 1f);
            AvBind.Place(r.No.rectTransform, Pad, y, NumW, RowH); AvBind.Place(r.Alt.rectTransform, altX, y, AltW, RowH);
            AvBind.Place(r.Spd.rectTransform, spdX, y, SpdW, RowH); AvBind.Place(r.At.rectTransform, atX, y, wAt, RowH);
        }
    }

    public void Show(RouteData d)
    {
        int n = d != null ? d.Count : 0;
        for (int i = 0; i < rows.Length; i++)
        {
            SetShown(rows[i], i < n); if (i >= n) continue;
            Row r = rows[i]; AvBind.Text(r.No, (i + 1).ToString()); AvBind.Text(r.Alt, d.Alt[i]); AvBind.Text(r.Spd, d.Spd[i]); AvBind.Text(r.At, d.At[i]);
            r.State = i == d.Selected ? 3 : d.Current >= 0 && i == d.Current ? 2 : d.Current >= 0 && i < d.Current ? 1 : 0; Paint(r);
        }
        if (n != shown) { shown = n; Changed(); }
    }

    private void Paint(Row r)
    {
        Color s2 = AvStyleHost.FuiColor("surface", AvTheme.Surface), s3 = AvStyleHost.FuiColor("surface-raised", AvTheme.SurfaceRaised);
        Color pickedColor = AvInk.Select;
        Color ink = AvInk.Ink, hair = AvInk.Hairline.WithAlpha(.5f);
        Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo), dim = AvInk.Dim;
        r.Frame.Paint(r.State == 3 ? s3 : r.Hover ? s2 : Color.clear, Color.clear);
        AvBind.Color(r.Hairline, hair);
        AvBind.Color(r.Rail, r.State == 3 ? pickedColor : r.State == 2 ? AvInk.State(AvState.Ready) : Color.clear);
        Color text = r.State == 1 ? AvInk.Muted : ink;
        AvBind.Color(r.Alt, text); AvBind.Color(r.Spd, text);
        AvBind.Color(r.At, r.State == 1 ? text : key); AvBind.Color(r.No, r.State == 3 ? pickedColor : r.State == 1 ? text : dim);
    }

    public override void Restyle() { foreach (TMP_Text h in heads) h.color = AvInk.Dim; foreach (Row r in rows) Paint(r); }
}
