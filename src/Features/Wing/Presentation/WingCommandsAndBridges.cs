using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Ai.Tactical;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Wing.Domain;
using BoscaliSummer.Features.Wing.Runtime;

namespace BoscaliSummer.Features.Wing.Presentation;

internal static class WingToast
{
    public static string Last { get; private set; }
    public static float LastAt { get; private set; } = float.NegativeInfinity;

    public static void Show(string text)
    {
        Last = text;
        LastAt = Time.unscaledTime;
        MessageUI ui = SceneSingleton<MessageUI>.i;
        if (ui != null) ui.GameMessage(text);
        WingLog.Verbose("[Toast] " + text);
    }

    public static void Clear()
    {
        Last = null;
        LastAt = float.NegativeInfinity;
    }
}

internal static class WingAcks
{
    public static readonly AckFeed Feed = new AckFeed();

    public static void Push(WingOrder o, OrderResult r)
    {
        if (o == null || o.Source != OrderSource.Player) return;
        string what = r.Accepted && !string.IsNullOrEmpty(r.Ack) ? r.Ack : LogRows.Words(o.Kind.ToString()).ToUpperInvariant();
        Feed.Push(Time.unscaledTime, Who(o.Scope), what, r.Accepted, r.Accepted ? null : r.Reason);
    }

    private static string Who(WingScope s)
    {
        int first = 0, count = s.Members?.Length ?? 0;
        WingService w = WingService.Instance;
        if (s.Kind == ScopeKind.Members && count > 0 && w != null)
            foreach (WingMember m in w.Members)
                if (m.Aircraft != null && Array.IndexOf(s.Members, m.Aircraft.persistentID.Id) >= 0)
                    first = first == 0 ? m.Number : Math.Min(first, m.Number);
        return AckWords.Who((byte)s.Kind, s.Element, first, count);
    }
}

internal static class LogRows
{
    internal static string Words(string pascal)
    {
        var sb = new StringBuilder(pascal.Length + 4);
        for (int i = 0; i < pascal.Length; i++)
        {
            char c = pascal[i];
            if (char.IsUpper(c) && i > 0) sb.Append(' ');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}

internal static class WingOrders
{
    internal static event Action<WingOrder> PlayerOrdered;

    public static OrderResult Run(WingOrder o)
    {
        OrderResult r = OrderExecutor.Execute(o);
        WingAcks.Push(o, r);
        string text = r.Accepted ? r.Ack : r.Reason;
        if (!string.IsNullOrEmpty(text)) WingToast.Show(text);
        if (r.Accepted && o.Source == OrderSource.Player) PlayerOrdered?.Invoke(o);
        return r;
    }
}

/// <summary>
/// Turns each player order (form up, engage, splash, orbit, RTB, buddy attack, bogey dope) into a wing order, reading the
/// player's position and selected targets for hotkeys, menus and the command card.
/// </summary>
internal static class WingCommands
{
    public static void Autopilot(AutopilotCommand c) => CockpitState.Autopilot.Command(c);
    public static void Call(int n) => WingOrders.Run(new WingOrder { Kind = OrderKind.Call, Number = n });

    public static void NextField()
    {
        if (!Ready(out WingService w) || w.Player == null) return;
        Airbase field = w.NextField(w.Player);
        WingToast.Show(field != null
            ? $"Launch field: {field.name} ({(field.transform.position - w.Player.transform.position).magnitude / 1000f:0} km)"
            : "No friendly field to launch from");
    }

    public static void FormUp() => FormUp(default);
    public static void FormUp(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.FormUp, scope));
    public static void TakeOff(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.TakeOff, scope));
    public static void NextShape() => WingOrders.Run(WingOrder.Of(OrderKind.NextShape));
    public static void SetSpacing(SpacingPreset preset) => WingOrders.Run(new WingOrder { Kind = OrderKind.SetSpacing, Number = (int)preset });

    public static void CycleSpacing()
    {
        WingService w = WingService.Instance;
        if (w?.Selection != null) SetSpacing((SpacingPreset)(((int)w.Selection.Spacing + 1) % 4));
    }

    public static void Rtb() => Rtb(default);
    public static void Rtb(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Rtb, scope));
    public static void Refit(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Refit, scope));
    public static void Dismiss() => WingOrders.Run(WingOrder.Of(OrderKind.Dismiss));

    public static void RunGrid(GridOrder order, WingScope scope)
    {
        switch (order)
        {
            case GridOrder.Splash: Splash(scope); break;
            case GridOrder.Engage: Engage(scope); break;
            case GridOrder.MyTarget: AttackTarget(scope); break;
            case GridOrder.Scout: ScoutAhead(scope); break;
            case GridOrder.Break: Disengage(scope); break;
            case GridOrder.ClearSix: ClearMySix(); break;
            case GridOrder.FormUp: FormUp(scope); break;
            case GridOrder.Patrol: PatrolHere(scope); break;
            case GridOrder.Escort: EscortMe(); break;
            case GridOrder.Call: Call(1); break;
            case GridOrder.Bogey: BogeyDope(); break;
            case GridOrder.Rtb: Rtb(scope); break;
            case GridOrder.Refit: Refit(scope); break;
            case GridOrder.TakeOff: TakeOff(scope); break;
            case GridOrder.Rescue: Rescue(scope); break;
            case GridOrder.Ecm: WingOrders.Run(WingOrder.Of(OrderKind.Ecm, scope)); break;
        }
    }

    public static float MoveAheadMetres = 10000f, PatrolHalfMetres = 10000f, OrderHeightMin = 50f, ScoutAheadMetres = 20000f;

    public static void OrbitHere() => OrbitHere(default);
    public static void OrbitHere(WingScope scope) => Order(p => WingTask.Orbit(Point(p, 0f, 0f)), scope);
    public static void HoldHere(WingScope scope) => Order(p => WingTask.Hold(Point(p, 0f, 0f), Vec3.HeadingDeg(p.transform.forward.ToVec3())), scope);
    public static void Rescue(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Rescue, scope));
    public static void MoveAhead() => MoveAhead(default);
    public static void MoveAhead(WingScope scope) => Order(p => WingTask.Move(Point(p, MoveAheadMetres, 0f)), scope);

    public static void ScoutAhead(WingScope scope) => Order(p =>
    {
        WingTask t = WingTask.Move(Point(p, ScoutAheadMetres, 0f));
        t.Scout = true;
        return t;
    }, scope);

    public static void PatrolHere(WingScope scope) =>
        Order(p => WingTask.Patrol(false, Point(p, -PatrolHalfMetres, 0f), Point(p, PatrolHalfMetres, 0f)), scope);

    private static Waypoint Point(Aircraft p, float forward, float right)
    {
        Vec3 at = p.GlobalPosition().ToVec3();
        Vec3 f = p.transform.forward.ToVec3().Horizontal;
        f = f.SqrLength > 1e-4f ? f.Normalized : Vec3.Forward;
        Vec3 there = at + f * forward + new Vec3(f.Z, 0f, -f.X) * right;
        Waypoint w = Waypoint.At(there.X, there.Z);
        w.Altitude = p.radarAlt > OrderHeightMin ? at.Y : float.NaN;
        return w;
    }

    private static void Order(Func<Aircraft, WingTask> make, WingScope scope)
    {
        if (!Ready(out WingService w)) return;
        if (w.Player == null) { WingToast.Show("Not flying"); return; }
        WingOrders.Run(WingOrder.Tasked(make(w.Player), scope));
    }

    public static void Engage() => Engage(default);
    public static void Engage(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.Engage, scope));
    public static float GoHighMetres = 300f, GoLowMetres = -150f;
    public static void Stack(float metres, string what) => WingOrders.Run(new WingOrder { Kind = OrderKind.Stack, Number = metres, Text = what });
    public static void Afterburner(bool allowed) => WingOrders.Run(new WingOrder { Kind = OrderKind.Afterburner, Flag = allowed });

    public static void BuddyAttack()
    {
        if (!Ready(out WingService w) || w.Player == null) return;
        List<Unit> targets = SelectedEnemies(w.Player);
        if (targets.Count == 0) { WingToast.Show("Select a target for buddy attack"); return; }
        var pair = new List<uint>();
        foreach (WingMember m in w.Members)
            if (m.Sendable && w.PairOf(m) == 1 && m.Aircraft != null) pair.Add(m.Aircraft.persistentID.Id);
        if (pair.Count == 0) { WingToast.Show("No second element for buddy attack"); return; }
        WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = Ids(targets), Scope = WingScope.OfMembers(pair.ToArray()) });
    }

    public static void AttackTarget() => AttackTarget(default);

    public static void AttackTarget(WingScope scope)
    {
        if (!Ready(out WingService w) || w.Player == null) return;
        List<Unit> targets = SelectedEnemies(w.Player);
        if (targets.Count == 0) { WingToast.Show("No enemy target selected"); return; }
        WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = Ids(targets), Scope = scope });
    }

    private static uint[] Ids(List<Unit> units)
    {
        int n = Math.Min(units.Count, WingOrder.MaxUnits);
        var ids = new uint[n];
        for (int i = 0; i < n; i++) ids[i] = units[i].persistentID.Id;
        return ids;
    }

    public static void Splash() => Splash(default);

    public static void Splash(WingScope scope)
    {
        if (!Ready(out WingService w) || w.Player == null) return;
        List<Unit> targets = SelectedEnemies(w.Player);
        if (targets.Count == 0) { WingToast.Show("Select a target for Splash"); return; }
        WingOrders.Run(new WingOrder { Kind = OrderKind.Splash, Units = new[] { targets[0].persistentID.Id }, Scope = scope });
    }

    public static void ClearMySix() => WingOrders.Run(WingOrder.Of(OrderKind.ClearSix));
    public static void BogeyDope() => WingOrders.Run(WingOrder.Of(OrderKind.BogeyDope));

    public static bool BogeyDopeCall(WingService w, out string answer)
    {
        WingChatter radio = WingChatter.Instance;
        if (radio != null) return radio.BogeyDope(w, out answer);
        answer = "No wingmen to ask";
        return false;
    }

    public static void Disengage() => Disengage(default);
    public static void Disengage(WingScope scope) => WingOrders.Run(WingOrder.Of(OrderKind.BreakOff, scope));

    private static List<Unit> SelectedEnemies(Aircraft player)
    {
        var enemies = new List<Unit>();
        List<Unit> targets = player.weaponManager != null ? player.weaponManager.GetTargetList() : null;
        if (targets == null) return enemies;
        foreach (Unit u in targets)
            if (u != null && !u.disabled && u.NetworkHQ != null && u.NetworkHQ != player.NetworkHQ) enemies.Add(u);
        return enemies;
    }

    public static void EscortMe() => WingOrders.Run(WingOrder.Of(OrderKind.EscortMe));

    public static AircraftDefinition CallAirframe()
    {
        string name = WingSettings.Instance.CallAirframe.Value;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var catalogue = Encyclopedia.i != null ? Encyclopedia.i.aircraft : null;
        if (catalogue != null)
            foreach (AircraftDefinition d in catalogue)
                if (d != null && string.Equals(d.unitName, name.Trim(), StringComparison.OrdinalIgnoreCase)) return d;
        WingToast.Show($"Unknown airframe '{name}'; calling your own type");
        return null;
    }

    private static bool Ready(out WingService w)
    {
        w = WingService.Instance;
        if (w?.Selection != null) return true;
        WingToast.Show("Wing Command is not ready");
        return false;
    }
}

/// <summary>
/// The wing's side of the orders port other extensions use for a radial menu: whole-wing orders, formation shapes, Skywell
/// resupply and recalling fighters to the carrier bay.
/// </summary>
internal sealed class WingRadialOrders : WingRosterState.IOrdersHandler
{
    private readonly List<FormationDefinition> shapes = new List<FormationDefinition>(24);
    private readonly WingService owner;

    public WingRadialOrders(WingService wing = null) => owner = wing;
    private WingService Wing => owner ?? WingService.Instance;

    public int Members => Wing != null ? Wing.Members.Count : 0;
    public bool IsMember(Aircraft aircraft) => aircraft != null && Wing?.MemberOf(aircraft) != null;

    public string Shape
    {
        get
        {
            FormationSelection selection = Wing?.Selection;
            return selection?.Current?.Name?.ToUpperInvariant() ?? "";
        }
    }

    public void FormUp() => WingCommands.FormUp(WingScope.Wing);
    public void Engage() => WingCommands.Engage(WingScope.Wing);
    public void BreakOff() => WingCommands.Disengage(WingScope.Wing);
    public void ClearMySix() => WingCommands.ClearMySix();
    public void BogeyDope() => WingCommands.BogeyDope();
    public void EscortMe() => WingCommands.EscortMe();
    public void ReturnToBase() => WingCommands.Rtb(WingScope.Wing);
    public bool SkywellAvailable => Wing != null && Wing.SkywellAvailable;
    public bool SkywellActive => Wing != null && Wing.SkywellActive;
    public void SkywellRearm(bool cancel) =>
        WingOrders.Run(WingOrder.Of(cancel ? OrderKind.SkywellCancel : OrderKind.SkywellRearm));

    private List<FormationDefinition> Shapes()
    {
        shapes.Clear();
        Wing?.Selection?.Suitable(shapes);
        return shapes;
    }

    public int ShapeCount => Shapes().Count;
    public string ShapeLabel(int index) => index >= 0 && index < Shapes().Count ? shapes[index].Name.ToUpperInvariant() : "";
    public string ShapeFamily(int index) => index >= 0 && index < Shapes().Count ? shapes[index].Family.ToUpperInvariant() : "";
    public bool ShapeActive(int index) => index >= 0 && index < Shapes().Count && Wing?.Selection != null && shapes[index] == Wing.Selection.Current;

    public void SelectShape(int index)
    {
        if (index >= 0 && index < Shapes().Count) WingOrders.Run(new WingOrder { Kind = OrderKind.SetShape, Text = shapes[index].Id });
    }

    internal IWingExtendedOrdersPort CreateExtendedPort() =>
        new WingExtendedOrdersAdapter(this);

    private sealed class WingExtendedOrdersAdapter : IWingExtendedOrdersPort
    {
        private readonly WingRadialOrders owner;

        public WingExtendedOrdersAdapter(WingRadialOrders owner) => this.owner = owner;

        public bool CanCallWingman => owner.CanCallWingman();
        public void CallWingman() => WingCommands.Call(1);
        public string LaunchFieldName => owner.LaunchFieldName();
        public void NextLaunchField() => WingCommands.NextField();
        public bool HasParkedWing => owner.HasParkedWing();
        public void LaunchParked() => WingCommands.TakeOff(WingScope.Wing);
        public void EngageMyTarget() => WingCommands.AttackTarget(WingScope.Wing);
        public bool HasSecondElement => owner.HasSecondElement();
        public void BuddyAttack() => WingCommands.BuddyAttack();
        public void ScoutAhead() => WingCommands.ScoutAhead(WingScope.Wing);
        public void OrbitHere() => WingCommands.OrbitHere(WingScope.Wing);
        public string SpacingLabel => owner.SpacingLabel();
        public void CycleSpacing() => WingCommands.CycleSpacing();
        public void RefitWing() => WingCommands.Refit(WingScope.Wing);
        public bool RescueAvailable => owner.Wing != null && owner.Wing.CanRescue(null, out _);
        public void OrderRescue() => WingCommands.Rescue(WingScope.Wing);
        public bool CanRecallToBay => owner.CanRecallToBay();
        public string RecallToBayBlock => owner.RecallToBayBlock();
        public void RecallToBay() => owner.RecallToBay();
    }

    private bool CanRecallToBay() =>
        AircraftCapabilityState.CarrierBay.Available && AircraftCapabilityState.CarrierBay.TryRead(out _);

    private string RecallToBayBlock()
    {
        if (!AircraftCapabilityState.CarrierBay.Available || !AircraftCapabilityState.CarrierBay.TryRead(out CarrierBayStatus status))
            return "NO CARRIER BAY";
        if (!GameAccess.IsServer()) return status.RecallBlocked;
        if (AircraftCapabilityState.CarrierBay.OpenDockSlots() <= 0)
            return status.RecallBlocked ?? "NO OPEN BAY SLOTS";
        WingService w = Wing;
        if (w != null)
        {
            for (int i = 0; i < w.Members.Count; i++)
            {
                WingMember m = w.Members[i];
                if (m != null && !m.Released && m.Alive && m.Aircraft != null &&
                    AircraftCapabilityState.CarrierBay.CanDockAircraft(m.Aircraft))
                    return null;
            }
        }
        return status.RecallBlocked ?? "NO DOCKABLE FIGHTER";
    }

    private void RecallToBay()
    {
        if (!AircraftCapabilityState.CarrierBay.Available || !AircraftCapabilityState.CarrierBay.TryRead(out CarrierBayStatus status))
            return;
        if (!GameAccess.IsServer())
        {
            AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.Recall);
            return;
        }
        int open = AircraftCapabilityState.CarrierBay.OpenDockSlots();
        int docked = 0;
        WingService w = Wing;
        if (open > 0 && w != null && w.Members.Count > 0)
        {
            var candidates = new List<WingMember>(w.Members.Count);
            for (int i = 0; i < w.Members.Count; i++)
            {
                WingMember m = w.Members[i];
                if (m != null && !m.Released && m.Alive && m.Aircraft != null &&
                    AircraftCapabilityState.CarrierBay.CanDockAircraft(m.Aircraft))
                    candidates.Add(m);
            }
            if (candidates.Count > 1 && w.Player != null)
            {
                Vector3 carrierPos = w.Player.transform.position;
                candidates.Sort((a, b) =>
                    (a.Aircraft.transform.position - carrierPos).sqrMagnitude
                        .CompareTo((b.Aircraft.transform.position - carrierPos).sqrMagnitude));
            }
            for (int i = 0; i < candidates.Count && docked < open; i++)
            {
                WingMember m = candidates[i];
                Aircraft fighter = m.Aircraft;
                w.Release(m, "docking in Groza");
                if (AircraftCapabilityState.CarrierBay.DockAircraft(fighter))
                    docked++;
            }
        }
        if (docked > 0)
            WingToast.Show(docked == 1 ? "Fighter returning to bay" : $"{docked} fighters returning to bay");
        if (docked < open && status.RecallBlocked == null)
            AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.Recall);
        else if (docked == 0)
            AircraftCapabilityState.CarrierBay.Request(CarrierBayAction.Recall);
    }

    private bool CanCallWingman()
    {
        WingService w = Wing;
        return !WingNet.ClientOnly && w != null && w.Selection != null && w.Player != null && !w.Player.disabled &&
            OrderExecutor.CallBlocker(w, out _) == null;
    }

    private string LaunchFieldName()
    {
        WingService w = Wing;
        if (w == null) return string.Empty;
        Airbase field = w.LaunchField != null ? w.LaunchField : (w.Player != null ? w.FieldFor(w.Player) : null);
        return field != null ? field.name : string.Empty;
    }

    private bool HasParkedWing()
    {
        WingService w = Wing;
        if (w == null) return false;
        foreach (WingMember m in w.Members)
            if (!m.Released && m.Alive && m.Settle != null && m.Settle.Phase != SettlePhase.Done) return true;
        return false;
    }

    private bool HasSecondElement()
    {
        WingService w = Wing;
        if (w == null) return false;
        foreach (WingMember m in w.Members)
            if (m.Sendable && w.PairOf(m) == 1 && m.Aircraft != null) return true;
        return false;
    }

    private string SpacingLabel()
    {
        FormationSelection selection = Wing?.Selection;
        return selection != null ? selection.Spacing.ToString().ToUpperInvariant() : string.Empty;
    }
}

/// <summary>
/// Sends the wing on a sortie another extension asks for (destroy, cover or scout), says why it cannot go, tracks progress
/// on the host and orders form up when it is done or recalled.
/// </summary>
internal sealed class WingSortieOrders : WingRosterState.ISortieOrdersHandler, IWingService
{
    private readonly WingSortieTally tally = new WingSortieTally();
    private readonly WingService owner;
    private Unit target;
    private float x, z, accumulated;
    private bool own, attacking;

    public WingSortieOrders(WingService wing = null) => owner = wing;
    private WingService Wing => owner ?? WingService.Instance;

    internal int AutoFormUps { get; private set; }
    internal float OrbitMax { get; private set; }
    public string Name => "Sorties";

    public void Activate()
    {
        WingOrders.PlayerOrdered -= OnPlayerOrder;
        WingOrders.PlayerOrdered += OnPlayerOrder;
        tally.Clear(); target = null; AutoFormUps = 0; OrbitMax = 0f; accumulated = 0f;
    }

    public void Deactivate()
    {
        WingOrders.PlayerOrdered -= OnPlayerOrder;
        tally.Clear(); target = null;
    }

    public void FixedTick(float dt) { }

    private void OnPlayerOrder(WingOrder order)
    {
        if (own || !tally.Active || tally.Ended || !PlanRules.Holds(order.Kind)) return;
        tally.End(WingSortieState.Recalled);
    }

    public string Refusal(in WingSortieOrder order)
    {
        if (WingNet.ClientOnly) return WingSortieRules.HostOnly;
        if (order.Intent == WingSortieIntent.None) return string.IsNullOrEmpty(order.Why) ? WingSortieRules.NoTask : order.Why;
        WingService w = Wing;
        if (w?.Selection == null) return WingSortieRules.NotReady;
        if (w.Player == null) return WingSortieRules.NotFlying;
        int sendable = 0;
        foreach (WingMember m in w.Members) if (m.Sendable) sendable++;
        if (sendable == 0) return w.Members.Count == 0 ? WingSortieRules.NoWing : WingSortieRules.NoneFlying;
        if (!order.Accepted) return WingSortieRules.NotAccepted;
        if (!float.IsFinite(order.X) || !float.IsFinite(order.Z)) return WingSortieRules.NoPosition;
        if (order.Intent != WingSortieIntent.Destroy) return null;
        if (!new PersistentID { Id = order.TargetId }.TryGetUnit(out Unit u) || u == null || u.disabled) return WingSortieRules.TargetDown;
        FactionHQ hq = w.Player.NetworkHQ;
        if (u.NetworkHQ == null || u.NetworkHQ == hq) return WingSortieRules.NotHostile;
        if (!Tracked(hq, u)) return null;
        if (!w.CanAttackAny(u)) return WingSortieRules.NoWeapon;
        float reach = WingSortieRules.AttackReach(CombatSupervisor.LeashMetres);
        GlobalPosition lead = (w.LeaderUnit != null ? w.LeaderUnit : w.Player).GlobalPosition(), at = u.GlobalPosition();
        float distance = (float)Math.Sqrt((lead.x - at.x) * (lead.x - at.x) + (lead.z - at.z) * (lead.z - at.z));
        return distance > reach ? WingSortieRules.TooFar(distance, reach) : null;
    }

    private static bool Tracked(FactionHQ hq, Unit u) =>
        hq != null && hq.GetTrackingData(u.persistentID) != null && hq.IsTargetPositionAccurate(u, WingService.TargetAccuracyMetres);

    public bool Send(in WingSortieOrder order, out string answer)
    {
        string why = Refusal(in order);
        if (why != null) { answer = why; return false; }
        WingService w = Wing;
        Unit unit = null;
        bool tracked = false;
        if (order.Intent == WingSortieIntent.Destroy)
        {
            new PersistentID { Id = order.TargetId }.TryGetUnit(out unit);
            tracked = Tracked(w.Player.NetworkHQ, unit);
        }
        bool attack = WingSortieRules.ActionFor(order.Intent, tracked) == SortieAction.Attack;
        WingOrder wingOrder;
        if (attack) wingOrder = new WingOrder { Kind = OrderKind.Attack, Units = new[] { order.TargetId }, Scope = WingScope.Wing };
        else if (order.Intent == WingSortieIntent.Cover)
            wingOrder = WingOrder.Tasked(WingTask.Cap(Waypoint.At(order.X, order.Z), WingSortieRules.CoverRadius), WingScope.Wing);
        else
        {
            WingTask scout = WingTask.Move(Waypoint.At(order.X, order.Z));
            scout.Scout = true;
            wingOrder = WingOrder.Tasked(scout, WingScope.Wing);
        }
        tally.End(WingSortieState.Recalled);
        own = true;
        OrderResult r;
        try { r = WingOrders.Run(wingOrder); }
        finally { own = false; }
        if (!r.Accepted) { answer = string.IsNullOrEmpty(r.Reason) ? WingSortieRules.NoTask : r.Reason; return false; }
        tally.Begin(order.SortieId, order.Intent, order.SecondsRemaining > 0f ? w.MissionTime + order.SecondsRemaining : 0f);
        target = unit; x = order.X; z = order.Z; attacking = attack; OrbitMax = 0f; accumulated = 0f;
        answer = order.Intent == WingSortieIntent.Destroy && !tracked ? WingSortieRules.NotTracked : (r.Ack ?? "");
        return true;
    }

    public bool Recall(int sortieId, out string answer)
    {
        if (tally.Active && tally.SortieId == sortieId && tally.End(WingSortieState.Recalled))
        { FormUp(); answer = "Wing recalled and forming up."; return true; }
        answer = "The wing is not on this sortie.";
        return false;
    }

    public void Release(int sortieId) { if (tally.Active && tally.SortieId == sortieId && tally.End(WingSortieState.Done)) FormUp(); }

    public bool TryGetStatus(int sortieId, out WingSortieStatus status)
    {
        status = default;
        if (WingNet.ClientOnly || !tally.Active || tally.SortieId != sortieId) return false;
        status = new WingSortieStatus(sortieId, tally.State, tally.Wingmen, tally.TargetDown, WingSortieRules.Words(tally.State, tally.Intent, tally.Wingmen));
        return true;
    }

    public void Tick(float dt)
    {
        accumulated += dt;
        if (accumulated < 1f) return;
        accumulated = 0f;
        WingService w = Wing;
        if (w == null || !tally.Active || tally.Ended) return;
        int flying = 0; bool onStation = false;
        foreach (WingMember m in w.Members)
        {
            if (!m.Sendable) continue;
            flying++;
            float dx = m.Last.Pos.X - x, dz = m.Last.Pos.Z - z;
            float d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d > OrbitMax) OrbitMax = d;
            onStation |= attacking ? m.Engaged && ReferenceEquals(m.AssignedTarget, target) : d <= WingSortieRules.CoverRadius;
        }
        bool gone = tally.Intent == WingSortieIntent.Destroy && (target == null || target.disabled);
        tally.Step(w.MissionTime, flying, gone, onStation);
        if (tally.Ended && tally.State == WingSortieState.Done) FormUp();
    }

    private void FormUp()
    {
        AutoFormUps++; own = true;
        try { WingOrders.Run(WingOrder.Of(OrderKind.FormUp)); }
        finally { own = false; }
    }
}

/// <summary>
/// Fills the wing's entries in the map's right-click menu: orders for a clicked wingman, attack for an enemy track, move or
/// orbit for empty ground, plus callsign and fuel state.
/// </summary>
internal sealed class WingMapMenu : WingRosterState.IMapMenuHandler
{
    public bool TakesRightClick => WmcMapInput.TakesRightClick;
    private readonly WingService owner;
    private static string group;

    public WingMapMenu(WingService wing = null) => owner = wing;
    private WingService Wing => owner ?? WingService.Instance;

    public void Fill(Unit clicked, GlobalPosition ground, List<MapMenuRow> rows, List<MapMenuAction> actions)
    {
        WingService w = Wing;
        if (w == null || w.Selection == null || !AnyFlying(w)) return;
        WingMember member = clicked is Aircraft aircraft ? MemberOf(w, aircraft) : null;
        if (member != null)
        {
            int element = w.ElementOf(member);
            string badge = ElementRoster.Letter(element) + member.Number;
            group = "WING · " + badge;
            string call = WingPilotRoster.Of(member)?.Callsign;
            rows.Add(new MapMenuRow
            {
                Key = "WINGMAN", Tone = WmcMapOverlay.ElementColor(element),
                Value = string.IsNullOrEmpty(call) ? badge : badge + "  ·  " + call.ToUpperInvariant(),
            });
            bool trouble = member.Bingo.Bingo || member.Damage.Damaged;
            rows.Add(new MapMenuRow
            {
                Key = "STATE", Value = State(member),
                Tone = trouble ? AvStyleHost.FuiColor("caution", AvTheme.Warning) : AvStyleHost.FuiColor("ink", AvTheme.TextPrimary),
            });
            if (!member.Sendable) return;
            WingScope one = WingScope.OfMembers(member.Aircraft.persistentID.Id);
            Add(actions, "FORM UP", AvIcon.Formation, () => WingCommands.FormUp(one), true);
            Add(actions, "ENGAGE", AvIcon.Swords, () => WingCommands.Engage(one), true);
            Add(actions, "BREAK", AvIcon.ArrowBackUp, () => WingCommands.Disengage(one), true);
            Add(actions, "RTB", AvIcon.Runway, () => WingCommands.Rtb(one), true);
            return;
        }
        Scope(out WingScope scope, out string who);
        group = "WING · " + who;
        if (clicked != null)
        {
            if (!Hostile(clicked)) return;
            uint id = clicked.persistentID.Id;
            Add(actions, "ATTACK THIS TRACK", AvIcon.Target,
                () => WingOrders.Run(new WingOrder { Kind = OrderKind.Attack, Units = new[] { id }, Scope = scope }));
            return;
        }
        Waypoint at = Waypoint.At(ground.x, ground.z);
        Add(actions, "MOVE HERE", AvIcon.MapPin, () => WingOrders.Run(WingOrder.Tasked(WingTask.Move(at), scope)), true);
        Add(actions, "ORBIT HERE", AvIcon.Refresh, () => WingOrders.Run(WingOrder.Tasked(WingTask.Orbit(at), scope)), true);
    }

    private static void Add(List<MapMenuAction> actions, string label, AvIcon icon, Action invoke, bool half = false) =>
        actions.Add(new MapMenuAction { Label = label, Group = group, Icon = icon, Invoke = invoke, Half = half });

    private static void Scope(out WingScope scope, out string who)
    {
        WmcPanel panel = WmcPanel.Instance;
        if (panel != null && panel.Visible && panel.Context.Selection.Count > 0)
        {
            panel.Context.Rescope();
            scope = panel.Context.Scope;
            who = panel.Context.ScopeLabel;
            return;
        }
        scope = WingScope.Wing; who = "WING";
    }

    private static string State(WingMember m)
    {
        string doing = m.OnGround ? "ON GROUND" : m.Recovery != null ? "RECOVERING" : m.RescueTarget != null ? "ON RESCUE"
            : m.Engaged ? "ENGAGED" : WingMarkers.TargetOf(m) != null ? "ON TARGET" : "WITH FLIGHT";
        if (m.Bingo.Bingo) doing += "  ·  BINGO";
        else if (m.Bingo.Joker) doing += "  ·  JOKER";
        if (m.Damage.Damaged) doing += "  ·  DAMAGED";
        return doing;
    }

    private static bool AnyFlying(WingService w) { foreach (WingMember m in w.Members) if (m.Sendable) return true; return false; }

    private static WingMember MemberOf(WingService w, Aircraft aircraft)
    {
        foreach (WingMember m in w.Members) if (ReferenceEquals(m.Aircraft, aircraft) && m.Alive && !m.Released) return m;
        return null;
    }

    private static bool Hostile(Unit unit) =>
        unit != null && !unit.disabled && unit.NetworkHQ != null &&
        GameManager.GetLocalHQ(out FactionHQ hq) && hq != null && unit.NetworkHQ != hq;
}
