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
using BoscaliSummer.Features.Wing.Networking;
using BoscaliSummer.Features.Wing.Runtime;

using BoscaliSummer.Core.Ai.Tactical;

namespace BoscaliSummer.Features.Wing.Presentation.Wmc;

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

    public string Hint => "Shapes are the scope element's; spacing and stack are the whole wing's.";
    public string Alert => null;

    public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
    {
        flow = pageFlow;
        var stationCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "FORMATION STATION"));
        stationSection = stationCard.Flow.Section(AvIcon.Formation, "STATION", "");
        planCard = stationCard.Flow.Add(new WmcPlanCard(stationCard.Flow.Content));

        var shapeCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "SHAPE & SPACING"));
        shapeSection = shapeCard.Flow.Section(AvIcon.LayersSubtract, "SHAPE", "FAVOURITES");
        favourites = shapeCard.Flow.Add(new WmcShapeCells(shapeCard.Flow.Content, Favourites, Favourites, 58f, i => () => PickFavourite(i)));
        for (int i = 0; i < Favourites; i++) favourites[i].Help = "Fly this shape with the scope's element.";
        allShapes = shapeCard.Flow.Buttons(new AvControl.Spec("ALL SHAPES ›", OpenShapes, AvButtonStyle.Default, AvIcon.LayersSubtract)).Controls[0];
        allShapes.Help = "Every shape that suits the wing, by family, drawn: pick one and apply it.";
        spacingSection = shapeCard.Flow.Section(AvIcon.Ruler2, "SPACING", "WHOLE WING");
        spacingRow = shapeCard.Flow.Add(new WmcSpacingRow(shapeCard.Flow.Content, () => StepSpacing(-1), () => StepSpacing(1)));
        spacingRow.Minus.Help = "Close the formation up to the next closer spacing.";
        spacingRow.Plus.Help = "Open the formation out to the next wider spacing.";
        var stackSpecs = new AvControl.Spec[StackWords.Length];
        for (int i = 0; i < stackSpecs.Length; i++) { int k = i; stackSpecs[i] = new AvControl.Spec(StackWords[i], () => PickStack(k)); }
        stackRow = shapeCard.Flow.Add(new WmcLabeledButtons(shapeCard.Flow.Content, "STACK", AvState.Info, stackSpecs));
        for (int i = 0; i < StackWords.Length; i++)
            stackRow.Controls[i].Help = "The wing flies " + (StackMetres[i] > 0f ? AvNum.Fixed(StackMetres[i], 0) + " m above you."
                : StackMetres[i] < 0f ? AvNum.Fixed(-StackMetres[i], 0) + " m below you." : "level with you.");

        var memberCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "ELEMENT MEMBERS"));
        memberSection = memberCard.Flow.Section(AvIcon.Stack2, "MEMBERS", "ERROR · STATE");
        memberRows = memberCard.Flow.Add(new WmcStationRows(memberCard.Flow.Content));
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
        WingToast.Show(dir < 0 ? "Already as close as this shape goes" : "Already as wide as this shape goes");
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
        string memberCaption = d.Count == 0 ? "NO MEMBERS" : "ELEMENT " + ElementRoster.Letter(e) + " · ERROR · STATE";
        if (memberCaption != memberCaptionShown) { memberCaptionShown = memberCaption; memberSection.SetCaption(memberCaption); }
        if (d.Shape != null)
        {
            string range = "SHAPE RANGE " + AvNum.Fixed(d.Shape.SpacingMin, 0) + " - " + AvNum.Fixed(d.Shape.SpacingMax, 0) + " M";
            if (range != spacingCaptionShown) { spacingCaptionShown = range; spacingSection.SetCaption(range); }
            spacingRow.Show(d.Shape.SpacingMin, d.Shape.SpacingMax, d.Spacing, presets);
        }
    }

    private static string StackWord(float stack) => Mathf.Abs(stack) < 0.5f ? "LEVEL" : (stack > 0f ? "+" : "") + AvNum.Fixed(stack, 0) + " M";

    private void ClearShapes()
    {
        if (shapesKey == -2) return;
        shapesKey = -2; shownShape = null; favourite.Clear(); favourites.SetShown(0); families.Clear();
        shapeSection.SetCaption("HOST ONLY"); flow.RequestRelayout();
    }

    private void RefreshShapes(FormationSelection sel, FormationDefinition current)
    {
        int key = ((current.Id?.GetHashCode() ?? 0) * 31 + (sel.Current?.Id?.GetHashCode() ?? 0)) * 31 + last.ScopeElement;
        if (key == shapesKey) return;
        shapesKey = key; shownShape = current; sel.Suitable(shapes); FormationSelection.Families(shapes, families);
        SetFavourites(current); shapeSection.SetCaption("FAVOURITES · ELEMENT " + ElementRoster.Letter(last.ScopeElement));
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
            apply = applied; window = AvWindow.Build(root, "wmc-shapes", "FORMATION · ALL SHAPES", 440f, 620f, 220);
            AvFlow body = window.Body; title = body.Section(AvIcon.LayersSubtract, "FAMILY", "");
            familyTabs = body.Add(new AvButtonGrid(body.Content, MaxFamilies));
            for (int i = 0; i < MaxFamilies; i++) { int k = i; familyTabs.Add(new AvControl.Spec("", () => PickFamilyTab(k))); }
            body.Section(AvIcon.LayersSubtract, "SHAPES", "TAP A CARD");
            cards = body.Add(new WmcShapeCells(body.Content, 3, MaxShapes, 84f, i => () => PickCard(i)));
            AvControl[] buttons = body.Buttons(new AvControl.Spec("APPLY", Apply, AvButtonStyle.Primary, AvIcon.CircleCheck), new AvControl.Spec("CLOSE", window.Hide, AvButtonStyle.Quiet)).Controls;
            applyButton = buttons[0]; applyButton.Help = "Fly the picked shape with the scope's element."; buttons[1].Help = "Close this window.";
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
                cards[i].Help = d.Name + ": " + AvNum.Fixed(d.SpacingMin, 0) + " - " + AvNum.Fixed(d.SpacingMax, 0) + " m between slots.";
            }
            title.SetCaption(string.IsNullOrEmpty(family) ? "" : family.ToUpperInvariant());
            applyButton.Interactable = picked != null && picked != current; window.Body.RequestRelayout();
        }
    }
}

internal sealed class WmcRoute : IWmcPage
{
    private const string EmptyLegs = "NO POINTS · PRESS DRAW, THEN RIGHT-CLICK THE MAP";
    private AvFlow flow;
    private WmcContext last;
    private AvSection legsSection;
    private WmcLegTable legs;
    private AvStepper altStepper, spdStepper;
    private AvSegmented loopRow;
    private AvRow apRow;
    private AvControl apNav, apOff, draw, action, del, skip, send, undo, clear;
    private readonly RouteData data = new RouteData();
    private string altText = "", spdText = "", legsShown, apNoteShown;
    private int loopValue = -1;

    public string Hint => "DRAW, then right-click the map to add points; SEND flies them. NAV flies your own aircraft along them.";
    public string Alert => null;

    public void Build(AvFlow pageFlow, AvTicker ticker, int pageIndex)
    {
        flow = pageFlow;
        var routeCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "ROUTE PLANNER"));
        legsSection = routeCard.Flow.Section(AvIcon.MapPin, "ROUTE", EmptyLegs);
        AvControl[] tools = routeCard.Flow.Buttons(new AvControl.Spec("DRAW", ToggleDraw, AvButtonStyle.Default, AvIcon.MapPin),
            new AvControl.Spec("UNDO", () => EditDraft(d => d.Undo())), new AvControl.Spec("CLEAR", () => EditDraft(d => d.Clear()))).Controls;
        draw = tools[0]; undo = tools[1]; clear = tools[2];
        draw.Help = "Right-click the map to add route points while DRAW is lit.";
        legs = routeCard.Flow.Add(new WmcLegTable(routeCard.Flow.Content, PickPoint));

        var pointCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "WAYPOINT PARAMETERS"));
        pointCard.Flow.Section(AvIcon.Pencil, "POINT", "THE SELECTED ONE, OR NEW POINTS");
        altStepper = new AvStepper(pointCard.Flow.Content, "ALTITUDE", () => altText, () => EditDraft(d => d.StepAltitude(-1)), () => EditDraft(d => d.StepAltitude(+1)));
        spdStepper = new AvStepper(pointCard.Flow.Content, "SPEED", () => spdText, () => EditDraft(d => d.StepSpeed(-1)), () => EditDraft(d => d.StepSpeed(+1)));
        pointCard.Flow.Row(altStepper, spdStepper);
        altStepper.Minus.Help = altStepper.Plus.Help = "Altitude of the selected point, or of new route points (AUTO: the task's own).";
        spdStepper.Minus.Help = spdStepper.Plus.Help = "Speed of the selected point, or of new route points (AUTO: cruise).";
        AvControl[] edit = pointCard.Flow.Buttons(new AvControl.Spec("ACTION", () => EditDraft(d => d.CycleAction())),
            new AvControl.Spec("DEL PT", () => EditDraft(d => d.RemoveSelected()), AvButtonStyle.Default, AvIcon.X)).Controls;
        action = edit[0]; del = edit[1];

        var flyCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "FLIGHT EXECUTION"));
        flyCard.Flow.Section(AvIcon.PlayerPlay, "FLY", "THE WING FLIES THE DRAFT");
        loopRow = flyCard.Flow.Add(AvSegmented.Strip(flyCard.Flow.Content, new[] { "ONCE", "LOOP", "PING-PONG" }, () => loopValue, SetLoop));
        string[] loopTips = { "Fly the route once.", "Fly the route round and round.", "Fly the route back and forth." };
        for (int i = 0; i < loopTips.Length; i++) loopRow.Options[i].Help = loopTips[i];
        AvControl[] fly = flyCard.Flow.Buttons(new AvControl.Spec("SEND TO WING", Send, AvButtonStyle.Primary, AvIcon.CircleCheck),
            new AvControl.Spec("SKIP LEG", () => WmcUi.Order(last, () => WingOrders.Run(WingOrder.Of(OrderKind.SkipLeg, last.Scope))))).Controls;
        send = fly[0]; skip = fly[1];

        var apCard = flow.Add(new AvCard(flow.Content, ticker, flow.Inner, "OWNSHIP AUTOPILOT"));
        apCard.Flow.Section(AvIcon.Plane, "MY AUTOPILOT", "NAV · COUPLED TO ROUTE");
        apRow = apCard.Flow.Add(new AvRow(apCard.Flow.Content));
        apNav = apRow.AddTrailing(new AvControl.Spec("NAV", PressNav));
        apOff = apRow.AddTrailing(new AvControl.Spec("AP OFF", PressOff, AvButtonStyle.Quiet));
        apNav.Help = "Fly the route you drew (or the scope's route when the draft is empty)."; apOff.Help = "Autopilot off.";
    }

    public void Shown(WmcContext c) { }
    public void Refresh(WmcContext c) { last = c; RefreshRoute(c); }
    private void ToggleDraw() { if (last != null) last.Map.Arm(last, last.Map.Mode == MapMode.Route ? MapMode.Off : MapMode.Route); }
    private void EditDraft(Action<RouteDraft> edit) { if (last != null) edit(last.Draft); }
    private void SetLoop(int target) { if (last != null) for (int i = 0; i < 3 && (int)last.Draft.Loop != target; i++) last.Draft.CycleLoop(); }
    private void PickPoint(int item) { if (last != null && !data.ReadOnly) last.Draft.Select(item); }

    private void Send()
    {
        WmcMotion.Punch(send);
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
        if (!CockpitState.Autopilot.Available) WingToast.Show("Autopilot unavailable");
        else CockpitState.Autopilot.Command(AutopilotCommand.Off);
    }

    private void PressNav()
    {
        if (!CockpitState.Autopilot.Available) { WingToast.Show("Autopilot unavailable"); return; }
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
        for (int i = 0; i < n; i++)
        {
            Waypoint wp = task != null ? task[i] : d[i];
            data.Alt[i] = float.IsNaN(wp.Altitude) ? "AUTO" : AvNum.Fixed(wp.Altitude, 0);
            data.Spd[i] = float.IsNaN(wp.Speed) ? "AUTO" : AvNum.Fixed(wp.Speed * 3.6f, 0);
            data.At[i] = RouteDraft.ActionText(wp);
        }
    }

    private void RefreshRoute(WmcContext c)
    {
        WingService w = c.Wing;
        WingPlanner p = w != null && !c.Client && w.Roster.InUse(c.ScopeElement) ? w.PlannerOf(c.ScopeElement) : null;
        RouteDraft d = c.Draft; draw.Latched = c.Map.Mode == MapMode.Route; draw.Interactable = c.CanOrder;
        Collect(c, p); Show(d);
        bool any = d.Count > 0, picked = d.Selected >= 0, canSkip = c.CanOrder && p != null && p.Active && p.Leg >= 0;
        Gate(action, picked, "Click a point row first", "The selected point's arrival: orbit 2 min, land, cargo, none.");
        Gate(del, picked, "Click a point row first", "Remove the selected point.");
        Gate(send, any && c.CanOrder, !c.CanOrder ? "Orders are host only for now" : "Add points first", "Fly the draft: one point is a MOVE, more a ROUTE; LOOP or PING-PONG makes a patrol.");
        Gate(undo, any, "The draft is empty", "Remove the last point.");
        Gate(clear, any, "The draft is empty", "Empty the draft.");
        Gate(skip, canSkip, "The scope has no route leg to skip", "The scope's task goes on to its next point now.");
        foreach (AvControl o in loopRow.Options) if (o.Interactable != any) o.Interactable = any;
        RefreshAutopilot();
    }

    private void Show(RouteDraft d)
    {
        legs.Show(data);
        string note = data.Count == 0 ? EmptyLegs
            : data.ReadOnly ? "FLYING · LEG " + AvNum.Fixed(data.Current + 1, 0) + "/" + AvNum.Fixed(data.Count, 0)
            : AvNum.Fixed(data.Count, 0) + " PTS · " + RouteDraft.LoopText(d.Loop);
        if (note != legsShown) { legsShown = note; legsSection.SetCaption(note); }
        float alt = d.Selected >= 0 ? d[d.Selected].Altitude : d.Altitude, spd = d.Selected >= 0 ? d[d.Selected].Speed : d.Speed;
        string altNow = RouteDraft.AltitudeText(alt), spdNow = RouteDraft.SpeedText(spd);
        if (altNow != altText) { altText = altNow; altStepper.Refresh(); }
        if (spdNow != spdText) { spdText = spdNow; spdStepper.Refresh(); }
        if ((int)d.Loop != loopValue) { loopValue = (int)d.Loop; loopRow.Refresh(); }
    }

    private static void Gate(AvControl b, bool on, string why, string tip) { b.Interactable = on; string help = on ? tip : why; if (!string.Equals(b.Help, help, StringComparison.Ordinal)) b.Help = help; }

    private void RefreshAutopilot()
    {
        if (!CockpitState.Autopilot.Available) { SetApNote("AUTOPILOT UNAVAILABLE", AvState.Inert); return; }
        apNav.Latched = CockpitState.Autopilot.NavActive;
        apOff.Latched = !CockpitState.Autopilot.Engaged;
        string text = CockpitState.Autopilot.Status;
        SetApNote(text.Length > 0 ? text : "AUTOPILOT DISENGAGED", text.Length > 0 ? AvState.Ready : AvState.Inert);
    }

    private void SetApNote(string text, AvState state) { if (text == apNoteShown) return; apNoteShown = text; apRow.Set(text, "", "", state); flow.RequestRelayout(); }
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

internal sealed class WmcPlanCard : AvPart
{
    private const float CardH = 248f, EmptyH = 44f, SlotBox = 11f, Ring = 16f;
    private static readonly float[] GridSteps = { 20f, 40f, 80f, 160f, 320f, 640f };
    private readonly AvFrame card;
    private readonly AvVector vector;
    private readonly TMP_Text caption, scaleWord, leaderWord, empty;
    private readonly TMP_Text[] slotWords = new TMP_Text[StationData.Max], liveWords = new TMP_Text[StationData.Max];
    private float width = AvTokens.PanelWidth - 16f;
    private StationData data;
    private int lastHdg = int.MinValue;
    private float lastStepM = -1f, lastBarM = -1f;

    public WmcPlanCard(RectTransform parent)
    {
        Rect = AvLay.Child(parent, "PlanCard"); card = AvFrame.Add(Rect, "Card", AvChamfer.Diagonal(6f)); card.Bracket = 6f; AvLay.Fill(card.rectTransform);
        vector = AvVector.Create(Rect, "Plan", 720);
        caption = Word("Caption", TextAlignmentOptions.TopLeft); scaleWord = Word("Scale", TextAlignmentOptions.BottomRight);
        leaderWord = Word("Leader", TextAlignmentOptions.TopLeft); empty = Word("Empty", TextAlignmentOptions.Center);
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
        AvBind.Place(caption.rectTransform, 12f, 6f, Mathf.Max(0f, s.W - 24f), 16f);
        AvBind.Place(scaleWord.rectTransform, s.W - 92f, s.H - 22f, 80f, 16f);
        AvBind.Place(empty.rectTransform, 12f, s.H * 0.5f - 10f, s.W - 24f, 20f);
        if (data != null) Draw();
    }

    public void Show(StationData d, string note) { bool was = Blank; data = d; AvBind.Text(empty, Blank ? note ?? "" : ""); if (was != Blank) Changed(); Draw(); }
    private static Rgba Rg(Color c) => c.ToRgba();

    private void Draw()
    {
        AvQuadBuffer b = vector.Buffer; b.Clear(); StationData d = data; float w = width, h = CardH;
        Color hair = AvStyleHost.FuiColor("hairline", AvTheme.Hairline), frame = AvStyleHost.FuiColor("frame", AvTheme.Frame);
        Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo), caution = AvStyleHost.FuiColor("caution", AvTheme.RailCaution);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary), dim = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        if (d == null || d.Shape == null)
        {
            for (int i = 0; i < StationData.Max; i++) { AvBind.Active(slotWords[i], false); AvBind.Active(liveWords[i], false); }
            AvBind.Active(leaderWord, false); AvBind.Text(caption, ""); AvBind.Text(scaleWord, "");
            lastHdg = int.MinValue; lastStepM = lastBarM = -1f;
            vector.Commit(); return;
        }
        const float mx = 46f, mt = 34f, mb = 30f;
        float up = h * 0.3f - mt, down = h * 0.7f - mb, half = w * 0.5f - mx, mRight = 1f, mAft = 1f, mAhead = 0f;
        foreach (SlotDef s in d.Shape.Slots) { mRight = Math.Max(mRight, Math.Abs(s.Right * d.Spacing)); if (s.Aft >= 0f) mAft = Math.Max(mAft, s.Aft * d.Spacing); else mAhead = Math.Max(mAhead, -s.Aft * d.Spacing); }
        float mpp = Math.Max(Math.Max(mRight / half, mAft / down), Math.Max(mAhead / up, d.Spacing / 70f)); if (!(mpp > 0f)) mpp = 1f;
        float cx = w * 0.5f, cy = h * 0.3f, stepM = 20f;
        for (int i = 0; i < GridSteps.Length; i++) { stepM = GridSteps[i]; if (stepM / mpp >= 28f) break; }
        float step = stepM / mpp; Rgba gridC = Rg(hair).WithAlpha(0.4f);
        for (float x = cx % step; x < w; x += step) AvStrokes.Line(b, x, 0f, x, h, 0.7f, gridC);
        for (float y = (h - cy) % step; y < h; y += step) AvStrokes.Line(b, 0f, y, w, y, 0.7f, gridC);
        int hdg = Mathf.RoundToInt(Mathf.Repeat(d.HeadingDeg, 360f));
        if (hdg != lastHdg || stepM != lastStepM)
        {
            lastHdg = hdg; lastStepM = stepM;
            AvBind.Text(caption, "HDG " + AvNum.Fixed(hdg, 0).PadLeft(3, '0') + "   GRID " + AvNum.Fixed(stepM, 0) + " M");
        }
        float bar = Math.Max(d.Spacing, stepM); AvStrokes.Line(b, w - 12f - bar / mpp, 26f, w - 12f, 26f, 1.2f, Rg(dim));
        if (bar != lastBarM) { lastBarM = bar; AvBind.Text(scaleWord, AvNum.Fixed(bar, 0) + " m"); }
        int slots = Math.Min(d.Shape.Slots.Length, StationData.Max);
        for (int i = 0; i < slots; i++)
        {
            SlotDef s = d.Shape.Slots[i]; float sx = cx + s.Right * d.Spacing / mpp, sy = cy + s.Aft * d.Spacing / mpp;
            int mi = Member(d, i); bool out_ = mi >= 0 && d.Phase[mi] != (byte)StationPhase.InSlot; Rgba boxC = Rg(out_ ? caution : frame);
            Dashed(b, sx - SlotBox, h - (sy - SlotBox), sx + SlotBox, h - (sy - SlotBox), boxC);
            Dashed(b, sx + SlotBox, h - (sy - SlotBox), sx + SlotBox, h - (sy + SlotBox), boxC);
            Dashed(b, sx + SlotBox, h - (sy + SlotBox), sx - SlotBox, h - (sy + SlotBox), boxC);
            Dashed(b, sx - SlotBox, h - (sy + SlotBox), sx - SlotBox, h - (sy - SlotBox), boxC);
            if (mi >= 0) AvStrokes.Ring(b, sx, h - sy, Ring, 28, 0.9f, Rg(out_ ? caution : key).WithAlpha(0.55f));
            TMP_Text sw = slotWords[i]; AvBind.Active(sw, true); AvBind.Text(sw, "S" + (i + 1)); AvBind.Color(sw, dim);
            AvBind.Place(sw.rectTransform, Mathf.Clamp(sx + 15f, 12f, Mathf.Max(12f, w - 42f)), Mathf.Clamp(sy - 22f, 24f, Mathf.Max(24f, h - 42f)), 30f, 18f);
        }
        for (int i = slots; i < StationData.Max; i++) AvBind.Active(slotWords[i], false);
        int liveShown = d.HavePos ? Math.Min(d.Count, StationData.Max) : 0;
        for (int m = 0; m < liveShown; m++)
        {
            float lx = Mathf.Clamp(cx + d.Right[m] / mpp, 12f, w - 12f), ly = Mathf.Clamp(cy + d.Aft[m] / mpp, 24f, h - 32f);
            bool outSlot = d.Phase[m] != (byte)StationPhase.InSlot;
            Color c = d.Picked[m] ? AvStyleHost.FuiColor("select", AvTheme.Accent) : outSlot ? caution : key;
            int si = d.Slot[m];
            if (outSlot && si >= 0 && si < slots)
            { SlotDef s = d.Shape.Slots[si]; AvStrokes.DashedLine(b, lx, h - ly, cx + s.Right * d.Spacing / mpp, h - (cy + s.Aft * d.Spacing / mpp), 4f, 3f, 1.1f, Rg(caution)); }
            AvStrokes.Chevron(b, lx, h - ly, 12f, 90f, 1.6f, Rg(c));
            TMP_Text lw = liveWords[m]; AvBind.Active(lw, true);
            AvBind.Text(lw, outSlot ? d.Who[m] + " " + StationBoard.ErrorText(d.ErrorM[m]) : d.Who[m]); AvBind.Color(lw, outSlot ? caution : ink);
            AvBind.Place(lw.rectTransform, Mathf.Clamp(lx + 9f, 12f, Mathf.Max(12f, w - 122f)), Mathf.Clamp(ly + 4f, 24f, Mathf.Max(24f, h - 42f)), 110f, 18f);
        }
        for (int m = liveShown; m < StationData.Max; m++) AvBind.Active(liveWords[m], false);
        AvStrokes.Fill(b, cx - 4f, h - cy - 4f, 8f, 8f, Rg(ink));
        AvBind.Active(leaderWord, true); AvBind.Text(leaderWord, d.LeadIsYou ? "YOU" : "LEAD"); AvBind.Color(leaderWord, ink);
        AvBind.Place(leaderWord.rectTransform, cx + 8f, cy - 20f, 40f, 18f); vector.Commit();
    }

    private static int Member(StationData d, int slot) { if (!d.HaveLive) return -1; for (int m = 0; m < d.Count; m++) if (d.Slot[m] == slot) return m; return -1; }
    private static void Dashed(AvQuadBuffer b, float x0, float y0, float x1, float y1, Rgba c) => AvStrokes.DashedLine(b, x0, y0, x1, y1, 3f, 2f, 0.9f, c);

    public override void Restyle()
    {
        card.PaintCard("card inert", AvTheme.SurfaceInert, AvTheme.Hairline);
        Color bc = AvStyleHost.FuiFill("card-bracket", AvTheme.Frame);
        if (card.BracketColor != bc) { card.BracketColor = bc; card.SetVerticesDirty(); }
        Color subInk = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        AvBind.Color(caption, subInk); AvBind.Color(scaleWord, subInk); AvBind.Color(empty, subInk);
        if (data != null) Draw();
    }
}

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
            var r = new Row { Frame = AvFrame.Add(Rect, "Row" + i, AvChamfer.Diagonal(3f)), Rail = AvLay.Solid(Rect, "Rail" + i, Color.clear) };
            r.Frame.raycastTarget = false;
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
            AvText.Set(r.Who, d.Who[i]); AvText.Set(r.Slot, "SLOT " + (d.Slot[i] + 1)); AvText.Set(r.Err, StationBoard.ErrorText(d.ErrorM[i]));
            AvText.Set(r.Word, StationMath.Word(phase)); r.Rail.color = c;
            r.Word.color = phase == StationPhase.InSlot ? key : c; r.Err.color = phase == StationPhase.InSlot ? AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary) : c;
        }
        if (n == shown) return; shown = n; Changed();
    }

    public override void Restyle()
    {
        AvStyle rowStyle = AvStyleHost.FuiStyle("row");
        Color back = AvStyleHost.Resolve(rowStyle.Background, AvTheme.SurfaceInert), border = AvStyleHost.Resolve(rowStyle.Border, AvTheme.Hairline);
        Color name = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary);
        foreach (Row r in rows) { r.Frame.Paint(back, border); r.Who.color = AvStyleHost.FuiInk("row-sub", AvTheme.Dim); r.Slot.color = AvStyleHost.FuiColor("info", AvTheme.RailInfo); r.Err.color = name; }
    }
}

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

internal sealed class WmcSpacingRow : AvPart
{
    private const float RowH = 46f, ButtonW = 40f, TrackY = 6f, TrackH = 20f;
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
        track = AvFrame.Add(Rect, "Track", AvChamfer.Diagonal(3f)); track.raycastTarget = false;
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
        float x0 = ButtonW + 8f, x1 = Rect.rect.width - ButtonW - 8f, w = x1 - x0;
        AvLay.Place(track.rectTransform, x0, TrackY, w, TrackH);
        for (int i = 0; i < 4; i++)
        {
            bool on = valid[i]; AvBind.Active(ticks[i], on); AvBind.Active(words[i], on); if (!on) continue;
            float x = x0 + w * Mathf.Clamp01((metres[i] - min) / (max - min));
            AvLay.Place(ticks[i].rectTransform, x - 0.5f, TrackY + 6f, 1f, TrackH - 12f); AvText.Set(words[i], AvNum.Fixed(metres[i], 0));
            AvLay.Place(words[i].rectTransform, Mathf.Clamp(x - 20f, x0 - 8f, x1 - 32f), TrackY + TrackH + 1f, 40f, 18f);
        }
        float tx = x0 + w * Mathf.Clamp01((now - min) / (max - min));
        AvLay.Place(thumb.rectTransform, tx - 2f, TrackY - 3f, 4f, TrackH + 6f); AvText.Set(value, AvNum.Fixed(now, 0) + " M");
        value.alignment = tx < x0 + w * 0.5f ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        AvLay.Place(value.rectTransform, tx < x0 + w * 0.5f ? tx + 10f : x0 + 8f, TrackY, tx < x0 + w * 0.5f ? x1 - tx - 14f : tx - x0 - 18f, TrackH);
    }

    public override void Restyle()
    {
        AvStyle c = AvStyleHost.FuiStyle("row");
        track.Paint(AvStyleHost.FuiColor("ground", AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
        thumb.color = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color frame = AvStyleHost.FuiColor("frame", AvTheme.Frame), dim = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        for (int i = 0; i < ticks.Length; i++) { ticks[i].color = frame; words[i].color = dim; }
        value.color = AvStyleHost.FuiInk("row-name", AvTheme.TextPrimary); minus.Restyle(); plus.Restyle();
    }
}

internal sealed class RouteData
{
    public const int Max = RouteDraft.MaxPoints;
    public int Count, Selected = -1, Current = -1;
    public bool ReadOnly;
    public readonly string[] Alt = new string[Max], Spd = new string[Max], At = new string[Max];
    public void Reset() { Count = 0; Selected = Current = -1; ReadOnly = false; }
}

internal sealed class WmcLegTable : AvPart
{
    private const float RowH = 21f, HeadH = 18f, Gap = 1f, Pad = 8f, NumW = 22f, AltW = 46f, SpdW = 42f;
    private sealed class Row { public AvFrame Frame; public Image Rail; public TMP_Text No, Alt, Spd, At; public bool Hover; public int State; }
    private readonly Row[] rows = new Row[RouteData.Max];
    private readonly TMP_Text[] heads = new TMP_Text[4];
    private int shown;
    private readonly Action<int> picked;

    public WmcLegTable(RectTransform parent, Action<int> pick)
    {
        Rect = AvLay.Child(parent, "LegTable"); picked = pick;
        string[] words = { "#", "ALT", "SPD", "AT POINT" };
        for (int i = 0; i < heads.Length; i++) heads[i] = T("Head" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineLeft, words[i]);
        for (int i = 0; i < rows.Length; i++)
        {
            int k = i; var r = new Row { Frame = AvFrame.Add(Rect, "Row" + i, AvChamfer.Diagonal(3f)) };
            AvHit hit = AvHit.On(r.Frame); hit.Hover = h => { r.Hover = h; Paint(r); }; hit.Click = e => picked(k);
            AvHelpTip.Attach(r.Frame.gameObject, "Select this point to change its altitude, speed or arrival action.");
            r.Rail = AvLay.Solid(Rect, "Rail" + i, Color.clear);
            r.No = T("No" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft); r.Alt = T("Alt" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft);
            r.Spd = T("Spd" + i, AvTextRole.DataSmall, TextAlignmentOptions.MidlineLeft); r.At = T("At" + i, AvTextRole.Micro, TextAlignmentOptions.MidlineLeft);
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
        AvBind.Active(r.Frame, on); AvBind.Active(r.Rail, on);
        AvBind.Active(r.No, on); AvBind.Active(r.Alt, on); AvBind.Active(r.Spd, on); AvBind.Active(r.At, on);
    }

    public override float Measure(float width) => shown == 0 ? 0f : HeadH + Gap + shown * (RowH + Gap) - Gap;

    public override void Place(AvSlot s)
    {
        base.Place(s);
        float altX = Pad + NumW + 4f, spdX = altX + AltW + 4f, atX = spdX + SpdW + 4f;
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
            AvBind.Place(r.Frame.rectTransform, 0f, y, s.W, RowH); AvBind.Place(r.Rail.rectTransform, 0f, y, 2f, RowH);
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
        AvStyle rowStyle = AvStyleHost.FuiStyle("row", r.Hover ? "hover" : null);
        Color inert = AvStyleHost.Resolve(rowStyle.Background, AvTheme.SurfaceInert), select = AvStyleHost.FuiColor("select", AvTheme.Accent);
        Color ink = AvStyleHost.FuiColor("ink", AvTheme.TextPrimary), hair = AvStyleHost.Resolve(rowStyle.Border, AvTheme.Hairline);
        Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo), dim = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
        r.Frame.Paint(r.State == 3 ? Color.Lerp(inert, select, 0.18f) : r.Hover ? Color.Lerp(inert, Color.white, 0.07f) : inert, r.State == 3 ? select.WithAlpha(0.7f) : hair);
        AvBind.Color(r.Rail, r.State == 3 ? select : r.State == 2 ? ink : hair);
        Color text = r.State == 1 ? AvStyleHost.FuiColor("muted", AvTheme.Disabled) : ink;
        AvBind.Color(r.Alt, text); AvBind.Color(r.Spd, text);
        AvBind.Color(r.At, r.State == 1 ? text : key); AvBind.Color(r.No, r.State == 1 ? text : dim);
    }

    public override void Restyle() { Color key = AvStyleHost.FuiColor("info", AvTheme.RailInfo); foreach (TMP_Text h in heads) h.color = key; foreach (Row r in rows) Paint(r); }
}
