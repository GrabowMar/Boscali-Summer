using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Core.State;

internal enum PortraitRole
{
    Pilot = 0,
    Commander = 1,
    Soldier = 2,
    Civilian = 3,
}

internal readonly struct PilotView
{
    public readonly string Name, Callsign, Status, Background;
    public readonly bool Respawns;
    public readonly int Deaths, Generation, Persona;

    public PilotView(string name, string callsign, string status, bool respawns,
        int deaths, int generation, string background = "", int persona = 0)
    {
        Name = name;
        Callsign = callsign;
        Status = status;
        Respawns = respawns;
        Deaths = deaths;
        Generation = generation;
        Background = background;
        Persona = persona;
    }
}

internal readonly struct EnemyWingView
{
    public readonly string Symbol, WingName, AceName, Skill, Status, TargetName;
    public readonly int Tier, MembersAlive, MemberCount, Returns, AbilityMask;

    public EnemyWingView(string symbol, string wingName, string aceName, int tier,
        string skill, string status, int membersAlive, int memberCount, string targetName, int returns, int abilityMask = 0)
    {
        Symbol = symbol;
        WingName = wingName;
        AceName = aceName;
        Tier = tier;
        Skill = skill;
        Status = status;
        MembersAlive = membersAlive;
        MemberCount = memberCount;
        TargetName = targetName;
        Returns = returns;
        AbilityMask = abilityMask;
    }
}

internal enum WingSortieIntent : byte { None, Destroy, Cover, Observe }

internal enum WingSortieState : byte { None, Tasked, OnStation, Done, Failed, Recalled }

internal readonly struct WingSortieOrder
{
    public readonly int SortieId;
    public readonly WingSortieIntent Intent;
    public readonly bool Accepted;
    public readonly float X, Z;
    public readonly uint TargetId;
    public readonly float SecondsRemaining;
    public readonly string Why;

    public WingSortieOrder(int sortieId, WingSortieIntent intent, bool accepted, float x, float z,
        uint targetId, float secondsRemaining, string why)
    {
        SortieId = sortieId;
        Intent = intent;
        Accepted = accepted;
        X = x;
        Z = z;
        TargetId = targetId;
        SecondsRemaining = secondsRemaining;
        Why = why ?? "";
    }
}

internal readonly struct WingSortieStatus
{
    public readonly int SortieId;
    public readonly WingSortieState State;
    public readonly int Wingmen;
    public readonly bool TargetDown;
    public readonly string Words;

    public WingSortieStatus(int sortieId, WingSortieState state, int wingmen, bool targetDown, string words)
    {
        SortieId = sortieId;
        State = state;
        Wingmen = wingmen;
        TargetDown = targetDown;
        Words = words ?? "";
    }
}

internal struct MapMenuRow
{
    internal string Key, Value;
    internal Color Tone;
}

internal struct MapMenuAction
{
    internal string Label, Group;
    internal AvIcon Icon;
    internal Action Invoke;
    internal bool Half;
}

internal static class WingRosterState
{
    internal interface ISquadHandler
    {
        bool TryCreatePilot(int seed, out string name, out string callsign, out string background, out int persona);
        Sprite PersonnelPortrait(string name, string callsign, PortraitRole role, int faction = -1);
        Sprite PortraitForSelection(int body, int face, int hair, int uniform, int accessory, int backdrop, bool preview = false);
        bool TryGetCustomPilot(string callsign, out WingPilotRecord record);
        void BuildSquadron(int page, AvFlow flow, AvConsole console, Action<AvFlow> buildInsignia = null);
        string SquadronLine { get; }
    }

    internal interface ISquadRosterView
    {
        bool HuntActive { get; }
        float Heat { get; }
        bool TryAce(out Aircraft ace, out string callsign);
    }

    internal interface IOrdersHandler
    {
        int Members { get; }
        bool IsMember(Aircraft aircraft);
        string Shape { get; }
        void FormUp();
        void Engage();
        void BreakOff();
        void ClearMySix();
        void BogeyDope();
        void EscortMe();
        void ReturnToBase();
        bool SkywellAvailable { get; }
        bool SkywellActive { get; }
        void SkywellRearm(bool cancel);
        int ShapeCount { get; }
        string ShapeLabel(int index);
        string ShapeFamily(int index);
        bool ShapeActive(int index);
        void SelectShape(int index);
    }

    internal interface ISortieOrdersHandler
    {
        string Refusal(in WingSortieOrder order);
        bool Send(in WingSortieOrder order, out string answer);
        bool Recall(int sortieId, out string answer);
        void Release(int sortieId);
        bool TryGetStatus(int sortieId, out WingSortieStatus status);
    }

    internal interface IMapMenuHandler
    {
        void Fill(Unit clicked, GlobalPosition ground, List<MapMenuRow> rows, List<MapMenuAction> actions);
        bool TakesRightClick { get; }
    }

    private static readonly HashSet<int> memberHashes = new HashSet<int>();
    private static readonly List<int> memberOrder = new List<int>(16);

    internal static readonly StateSlot<ISquadHandler> SquadSlot = new StateSlot<ISquadHandler>("Wing.Squad");
    internal static readonly StateSlot<ISquadRosterView> RosterViewSlot = new StateSlot<ISquadRosterView>("Wing.RosterView");
    internal static readonly StateSlot<IOrdersHandler> OrdersSlot = new StateSlot<IOrdersHandler>("Wing.Orders");
    internal static readonly StateSlot<IMapMenuHandler> MapMenuSlot = new StateSlot<IMapMenuHandler>("Wing.MapMenu");
    internal static readonly StateSlot<IWingExtendedOrdersPort> ExtendedOrdersSlot = new StateSlot<IWingExtendedOrdersPort>("Wing.ExtendedOrders");

    public static Func<int, bool> TaskExclusionPredicate;
    public static Func<Aircraft, bool> AutoAdoptFighter;
    public static Func<int, string> SpawnDebugWing;
    public static Func<string> ClearDebugWings;
    public static string WingGuid { get; set; } = string.Empty;

    public static int Count => memberOrder.Count;
    public static bool Available => !string.IsNullOrEmpty(WingGuid) || SquadSlot.Available;
    public static bool SquadAvailable => SquadSlot.Available;
    public static string SquadUnavailableReason => SquadSlot.Available ? string.Empty : "The Wing feature is not installed.";

    public static void PublishMembers(IEnumerable<int> persistentIdHashes)
    {
        memberHashes.Clear();
        memberOrder.Clear();
        if (persistentIdHashes == null) return;
        foreach (int hash in persistentIdHashes)
        {
            if (memberHashes.Add(hash)) memberOrder.Add(hash);
        }
    }

    public static bool IsMember(int persistentIdHash) => memberHashes.Contains(persistentIdHash);

    public static void ResolveAircraft(List<Aircraft> dest)
    {
        if (dest == null) return;
        dest.Clear();
        if (memberOrder.Count == 0) return;
        List<Aircraft> all = UnitRegistry.allAircraft;
        for (int i = 0; i < memberOrder.Count && i < 16; i++)
        {
            Aircraft match = null;
            int hash = memberOrder[i];
            for (int j = 0; j < all.Count; j++)
            {
                Aircraft aircraft = all[j];
                if (aircraft != null && aircraft.persistentID.GetHashCode() == hash)
                {
                    match = aircraft;
                    break;
                }
            }
            dest.Add(match);
        }
    }

    public static bool IsTaskExcluded(int persistentIdHash) =>
        TaskExclusionPredicate != null && TaskExclusionPredicate(persistentIdHash);

    public static Sprite PersonnelPortrait(string name, string callsign, PortraitRole role, int faction = -1)
    {
        ISquadHandler s = SquadSlot.Current;
        return s != null ? s.PersonnelPortrait(name, callsign, role, faction) : null;
    }

    public static bool TryCreatePilot(int seed, out string name, out string callsign, out string background, out int persona)
    {
        ISquadHandler s = SquadSlot.Current;
        if (s != null) return s.TryCreatePilot(seed, out name, out callsign, out background, out persona);
        name = callsign = background = string.Empty;
        persona = 0;
        return false;
    }

    public static Sprite PilotPortraitForSelection(int body, int face, int hair, int uniform, int accessory, int backdrop, bool preview = false)
    {
        ISquadHandler s = SquadSlot.Current;
        return s != null ? s.PortraitForSelection(body, face, hair, uniform, accessory, backdrop, preview) : null;
    }

    public static bool TryGetCustomPilot(string callsign, out WingPilotRecord record)
    {
        ISquadHandler s = SquadSlot.Current;
        if (s != null && !string.IsNullOrEmpty(callsign))
            return s.TryGetCustomPilot(callsign, out record);
        record = default;
        return false;
    }

    public static void BuildSquadron(int page, AvFlow flow, AvConsole console, Action<AvFlow> buildInsignia = null)
    {
        ISquadHandler s = SquadSlot.Current;
        if (s != null) s.BuildSquadron(page, flow, console, buildInsignia);
    }

    public static string SquadronLine
    {
        get { ISquadHandler s = SquadSlot.Current; return s != null ? s.SquadronLine : string.Empty; }
    }

    public static bool RosterAvailable => RosterViewSlot.Available;
    public static bool HuntActive { get { ISquadRosterView r = RosterViewSlot.Current; return r != null && r.HuntActive; } }
    public static float Heat { get { ISquadRosterView r = RosterViewSlot.Current; return r != null ? r.Heat : 0f; } }

    public static bool TryAce(out Aircraft ace, out string callsign)
    {
        ISquadRosterView r = RosterViewSlot.Current;
        if (r != null) return r.TryAce(out ace, out callsign);
        ace = null;
        callsign = string.Empty;
        return false;
    }

    public static void BindSquad(ISquadHandler handler) => SquadSlot.Bind(handler);
    public static void BindRosterView(ISquadRosterView view) => RosterViewSlot.Bind(view);
    public static void BindOrders(IOrdersHandler handler) => OrdersSlot.Bind(handler);
    public static void BindMapMenu(IMapMenuHandler handler) => MapMenuSlot.Bind(handler);

    internal static class WingOrders
    {
        public static bool Available => OrdersSlot.Available;
        public static int Members { get { IOrdersHandler o = OrdersSlot.Current; return o != null ? o.Members : 0; } }
        public static bool IsMember(Aircraft aircraft) { IOrdersHandler o = OrdersSlot.Current; return o != null && o.IsMember(aircraft); }
        public static string Shape { get { IOrdersHandler o = OrdersSlot.Current; return o != null ? o.Shape : string.Empty; } }
        public static void FormUp() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.FormUp(); }
        public static void Engage() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.Engage(); }
        public static void BreakOff() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.BreakOff(); }
        public static void ClearMySix() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.ClearMySix(); }
        public static void BogeyDope() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.BogeyDope(); }
        public static void EscortMe() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.EscortMe(); }
        public static void ReturnToBase() { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.ReturnToBase(); }
        public static bool SkywellAvailable { get { IOrdersHandler o = OrdersSlot.Current; return o != null && o.SkywellAvailable; } }
        public static bool SkywellActive { get { IOrdersHandler o = OrdersSlot.Current; return o != null && o.SkywellActive; } }
        public static void SkywellRearm(bool cancel) { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.SkywellRearm(cancel); }
        public static int ShapeCount { get { IOrdersHandler o = OrdersSlot.Current; return o != null ? o.ShapeCount : 0; } }
        public static string ShapeLabel(int index) { IOrdersHandler o = OrdersSlot.Current; return o != null ? o.ShapeLabel(index) : string.Empty; }
        public static string ShapeFamily(int index) { IOrdersHandler o = OrdersSlot.Current; return o != null ? o.ShapeFamily(index) : string.Empty; }
        public static bool ShapeActive(int index) { IOrdersHandler o = OrdersSlot.Current; return o != null && o.ShapeActive(index); }
        public static void SelectShape(int index) { IOrdersHandler o = OrdersSlot.Current; if (o != null) o.SelectShape(index); }
    }

    internal static class ExtendedOrders
    {
        public static bool Available => ExtendedOrdersSlot.Available;
        public static bool CanCallWingman { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null && p.CanCallWingman; } }
        public static void CallWingman() { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; if (p != null) p.CallWingman(); }
        public static string LaunchFieldName { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null ? p.LaunchFieldName : string.Empty; } }
        public static bool HasParkedWing { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null && p.HasParkedWing; } }
        public static bool HasSecondElement { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null && p.HasSecondElement; } }
        public static void BuddyAttack() { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; if (p != null) p.BuddyAttack(); }
        public static void ScoutAhead() { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; if (p != null) p.ScoutAhead(); }
        public static void OrbitHere() { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; if (p != null) p.OrbitHere(); }
        public static string SpacingLabel { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null ? p.SpacingLabel : string.Empty; } }
        public static void CycleSpacing() { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; if (p != null) p.CycleSpacing(); }
        public static bool CanRecallToBay { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null && p.CanRecallToBay; } }
        public static string RecallToBayBlock { get { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; return p != null ? p.RecallToBayBlock : null; } }
        public static void RecallToBay() { IWingExtendedOrdersPort p = ExtendedOrdersSlot.Current; if (p != null) p.RecallToBay(); }

        public static void Bind(IWingExtendedOrdersPort port) => ExtendedOrdersSlot.Bind(port);

        public static void Unbind() => ExtendedOrdersSlot.Unbind();
    }

    internal static class MapMenu
    {
        public static bool Available => MapMenuSlot.Available;
        public static bool TakesRightClick { get { IMapMenuHandler m = MapMenuSlot.Current; return m != null && m.TakesRightClick; } }

        public static void Fill(Unit clicked, GlobalPosition ground, List<MapMenuRow> rows, List<MapMenuAction> actions)
        {
            IMapMenuHandler m = MapMenuSlot.Current;
            if (m != null) m.Fill(clicked, ground, rows, actions);
        }
    }

    public static void ResetForScene()
    {
        memberHashes.Clear();
        memberOrder.Clear();
        WingGuid = string.Empty;
    }

    public static void ClearBindings()
    {
        ResetForScene();
        SquadSlot.Unbind();
        RosterViewSlot.Unbind();
        OrdersSlot.Unbind();
        ExtendedOrdersSlot.Unbind();
        MapMenuSlot.Unbind();
        TaskExclusionPredicate = null;
        AutoAdoptFighter = null;
        SpawnDebugWing = null;
        ClearDebugWings = null;
    }
}
