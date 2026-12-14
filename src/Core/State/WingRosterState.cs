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
    public readonly int Deaths, Generation;

    public PilotView(string name, string callsign, string status, bool respawns,
        int deaths, int generation, string background = "")
    {
        Name = name;
        Callsign = callsign;
        Status = status;
        Respawns = respawns;
        Deaths = deaths;
        Generation = generation;
        Background = background;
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
        Aircraft[] SpawnWingAt(Aircraft target, FactionHQ enemyHq, int seed, int tier,
            int count, string callsign, float ingressX, float ingressZ);
        bool SetWingTarget(Aircraft[] wing, Aircraft target);
        void ReleaseWing(Aircraft[] wing, bool destroy);
        void Chatter(string callsign, string context, string message);
        int SurvivorStatus(PersistentID aircraftId);
        bool RecoverSurvivor(PersistentID aircraftId);
        int AbilityMask(Aircraft aircraft);
        Sprite PortraitForSelection(int body, int face, int hair, int uniform, int accessory, int backdrop, bool preview = false);
        bool TryGetCustomPilot(string callsign, out WingPilotRecord record);
        string[] SavedPilotCallsigns();
        void BuildSquadron(int page, AvFlow flow, AvConsole console, Action<AvFlow> buildInsignia = null);
        string SquadronLine { get; }
    }

    internal interface ISquadRosterView
    {
        PilotView Pilot { get; }
        bool HuntActive { get; }
        float Heat { get; }
        string Status { get; }
        string LastChatter { get; }
        int EnemyWingCount { get; }
        int ActiveEnemyWingIndex { get; }
        int ActiveHuntId { get; }
        EnemyWingView GetEnemyWing(int index);
        int GetBonusPoints(ulong playerId);
        int GetPilotGeneration(ulong playerId);
        int GetScoreOrigin(ulong playerId);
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

    private static ISquadHandler squad;
    private static ISquadRosterView rosterView;
    private static IOrdersHandler orders;
    private static ISortieOrdersHandler sortieOrders;
    private static IMapMenuHandler mapMenu;

    public static Func<int, bool> TaskExclusionPredicate;
    public static Func<IReadOnlyList<PilotView>> PilotsProvider;
    public static Func<int, string> SpawnDebugWing;
    public static Func<string> ClearDebugWings;
    public static string WingGuid { get; set; } = string.Empty;

    public static int Count => memberOrder.Count;
    public static bool Available => !string.IsNullOrEmpty(WingGuid) || squad != null;
    public static bool SquadAvailable => squad != null;
    public static string SquadUnavailableReason => squad != null ? string.Empty : "The Wing feature is not installed.";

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

    public static bool TryIsMember(int persistentIdHash, out bool member)
    {
        member = memberHashes.Contains(persistentIdHash);
        return memberOrder.Count > 0 || !string.IsNullOrEmpty(WingGuid);
    }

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

    public static Sprite PersonnelPortrait(string name, string callsign, PortraitRole role, int faction = -1) =>
        squad != null ? squad.PersonnelPortrait(name, callsign, role, faction) : null;

    public static bool TryCreatePilot(int seed, out string name, out string callsign, out string background, out int persona)
    {
        if (squad != null) return squad.TryCreatePilot(seed, out name, out callsign, out background, out persona);
        name = callsign = background = string.Empty;
        persona = 0;
        return false;
    }

    public static Aircraft[] SpawnAceWing(Aircraft target, FactionHQ enemyHq, int seed, int tier, int count,
        string callsign, float ingressX, float ingressZ) =>
        squad != null ? squad.SpawnWingAt(target, enemyHq, seed, tier, count, callsign, ingressX, ingressZ) ?? Array.Empty<Aircraft>() : Array.Empty<Aircraft>();

    public static bool SetAceWingTarget(Aircraft[] wing, Aircraft target) =>
        squad != null && squad.SetWingTarget(wing, target);

    public static void ReleaseAceWing(Aircraft[] wing, bool destroy) => squad?.ReleaseWing(wing, destroy);

    public static void EnemyChatter(string callsign, string context, string message) =>
        squad?.Chatter(callsign, context, message);

    public static int SurvivorStatus(PersistentID aircraftId) =>
        squad != null ? squad.SurvivorStatus(aircraftId) : 0;

    public static bool RecoverSurvivor(PersistentID aircraftId) =>
        squad != null && squad.RecoverSurvivor(aircraftId);

    public static int AceAbilityMask(Aircraft aircraft) =>
        aircraft != null && squad != null ? (squad.AbilityMask(aircraft) & 15) : 0;

    public static Sprite PilotPortraitForSelection(int body, int face, int hair, int uniform, int accessory, int backdrop, bool preview = false) =>
        squad != null ? squad.PortraitForSelection(body, face, hair, uniform, accessory, backdrop, preview) : null;

    public static bool TryGetCustomPilot(string callsign, out WingPilotRecord record)
    {
        if (squad != null && !string.IsNullOrEmpty(callsign))
            return squad.TryGetCustomPilot(callsign, out record);
        record = default;
        return false;
    }

    public static string[] SavedPilotCallsigns() =>
        squad != null ? squad.SavedPilotCallsigns() ?? Array.Empty<string>() : Array.Empty<string>();

    public static void BuildSquadron(int page, AvFlow flow, AvConsole console, Action<AvFlow> buildInsignia = null) =>
        squad?.BuildSquadron(page, flow, console, buildInsignia);

    public static string SquadronLine => squad != null ? squad.SquadronLine : string.Empty;

    public static bool TryGetPilots(out IReadOnlyList<PilotView> pilots)
    {
        pilots = PilotsProvider != null ? PilotsProvider() : null;
        if (pilots != null) return true;
        if (rosterView != null)
        {
            pilots = new[] { rosterView.Pilot };
            return true;
        }
        pilots = Array.Empty<PilotView>();
        return false;
    }

    public static bool TryGetEnemyWing(out EnemyWingView enemyWing)
    {
        if (rosterView != null && rosterView.EnemyWingCount > 0)
        {
            int idx = rosterView.ActiveEnemyWingIndex;
            if (idx < 0 || idx >= rosterView.EnemyWingCount) idx = 0;
            enemyWing = rosterView.GetEnemyWing(idx);
            return true;
        }
        enemyWing = default;
        return false;
    }

    public static bool RosterAvailable => rosterView != null;
    public static PilotView Pilot => rosterView != null ? rosterView.Pilot : default;
    public static bool HuntActive => rosterView != null && rosterView.HuntActive;
    public static float Heat => rosterView != null ? rosterView.Heat : 0f;
    public static string SquadStatus => rosterView != null ? rosterView.Status : string.Empty;
    public static string LastChatter => rosterView != null ? rosterView.LastChatter : string.Empty;
    public static int EnemyWingCount => rosterView != null ? rosterView.EnemyWingCount : 0;
    public static int ActiveEnemyWingIndex => rosterView != null ? rosterView.ActiveEnemyWingIndex : -1;
    public static int ActiveHuntId => rosterView != null ? rosterView.ActiveHuntId : -1;
    public static EnemyWingView GetEnemyWing(int index) => rosterView != null ? rosterView.GetEnemyWing(index) : default;
    public static int GetBonusPoints(ulong playerId) => rosterView != null ? rosterView.GetBonusPoints(playerId) : 0;
    public static int GetPilotGeneration(ulong playerId) => rosterView != null ? rosterView.GetPilotGeneration(playerId) : 0;
    public static int GetScoreOrigin(ulong playerId) => rosterView != null ? rosterView.GetScoreOrigin(playerId) : 0;

    public static bool TryAce(out Aircraft ace, out string callsign)
    {
        if (rosterView != null) return rosterView.TryAce(out ace, out callsign);
        ace = null;
        callsign = string.Empty;
        return false;
    }

    public static void BindSquad(ISquadHandler handler) => squad = handler;
    public static void BindRosterView(ISquadRosterView view) => rosterView = view;
    public static void BindOrders(IOrdersHandler handler) => orders = handler;
    public static void BindSortieOrders(ISortieOrdersHandler handler) => sortieOrders = handler;
    public static void BindMapMenu(IMapMenuHandler handler) => mapMenu = handler;

    internal static class WingOrders
    {
        public static bool Available => orders != null;
        public static int Members => orders != null ? orders.Members : 0;
        public static bool IsMember(Aircraft aircraft) => orders != null && orders.IsMember(aircraft);
        public static string Shape => orders != null ? orders.Shape : string.Empty;
        public static void FormUp() => orders?.FormUp();
        public static void Engage() => orders?.Engage();
        public static void BreakOff() => orders?.BreakOff();
        public static void ClearMySix() => orders?.ClearMySix();
        public static void BogeyDope() => orders?.BogeyDope();
        public static void EscortMe() => orders?.EscortMe();
        public static void ReturnToBase() => orders?.ReturnToBase();
        public static bool SkywellAvailable => orders != null && orders.SkywellAvailable;
        public static bool SkywellActive => orders != null && orders.SkywellActive;
        public static void SkywellRearm(bool cancel) => orders?.SkywellRearm(cancel);
        public static int ShapeCount => orders != null ? orders.ShapeCount : 0;
        public static string ShapeLabel(int index) => orders != null ? orders.ShapeLabel(index) : string.Empty;
        public static string ShapeFamily(int index) => orders != null ? orders.ShapeFamily(index) : string.Empty;
        public static bool ShapeActive(int index) => orders != null && orders.ShapeActive(index);
        public static void SelectShape(int index) => orders?.SelectShape(index);
    }

    internal static class ExtendedOrders
    {
        private static Func<bool> canCallWingman;
        private static Action callWingman;
        private static Func<string> launchFieldName;
        private static Action nextLaunchField;
        private static Func<bool> hasParkedWing;
        private static Action launchParked;
        private static Action engageMyTarget;
        private static Func<bool> hasSecondElement;
        private static Action buddyAttack;
        private static Action scoutAhead;
        private static Action orbitHere;
        private static Func<string> spacingLabel;
        private static Action cycleSpacing;
        private static Action refitWing;
        private static Func<bool> rescueAvailable;
        private static Action orderRescue;

        public static bool Available =>
            canCallWingman != null || callWingman != null || launchFieldName != null || nextLaunchField != null ||
            hasParkedWing != null || launchParked != null || engageMyTarget != null || hasSecondElement != null ||
            buddyAttack != null || scoutAhead != null || orbitHere != null || spacingLabel != null ||
            cycleSpacing != null || refitWing != null || rescueAvailable != null || orderRescue != null;

        public static bool CanCallWingman => canCallWingman != null && canCallWingman();
        public static void CallWingman() => callWingman?.Invoke();
        public static string LaunchFieldName => launchFieldName != null ? launchFieldName() : string.Empty;
        public static void NextLaunchField() => nextLaunchField?.Invoke();
        public static bool HasParkedWing => hasParkedWing != null && hasParkedWing();
        public static void LaunchParked() => launchParked?.Invoke();
        public static void EngageMyTarget() => engageMyTarget?.Invoke();
        public static bool HasSecondElement => hasSecondElement != null && hasSecondElement();
        public static void BuddyAttack() => buddyAttack?.Invoke();
        public static void ScoutAhead() => scoutAhead?.Invoke();
        public static void OrbitHere() => orbitHere?.Invoke();
        public static string SpacingLabel => spacingLabel != null ? spacingLabel() : string.Empty;
        public static void CycleSpacing() => cycleSpacing?.Invoke();
        public static void RefitWing() => refitWing?.Invoke();
        public static bool RescueAvailable => rescueAvailable != null && rescueAvailable();
        public static void OrderRescue() => orderRescue?.Invoke();

        public static void Bind(
            Func<bool> onCanCallWingman,
            Action onCallWingman,
            Func<string> onLaunchFieldName,
            Action onNextLaunchField,
            Func<bool> onHasParkedWing,
            Action onLaunchParked,
            Action onEngageMyTarget,
            Func<bool> onHasSecondElement,
            Action onBuddyAttack,
            Action onScoutAhead,
            Action onOrbitHere,
            Func<string> onSpacingLabel,
            Action onCycleSpacing,
            Action onRefitWing,
            Func<bool> onRescueAvailable,
            Action onOrderRescue)
        {
            canCallWingman = onCanCallWingman;
            callWingman = onCallWingman;
            launchFieldName = onLaunchFieldName;
            nextLaunchField = onNextLaunchField;
            hasParkedWing = onHasParkedWing;
            launchParked = onLaunchParked;
            engageMyTarget = onEngageMyTarget;
            hasSecondElement = onHasSecondElement;
            buddyAttack = onBuddyAttack;
            scoutAhead = onScoutAhead;
            orbitHere = onOrbitHere;
            spacingLabel = onSpacingLabel;
            cycleSpacing = onCycleSpacing;
            refitWing = onRefitWing;
            rescueAvailable = onRescueAvailable;
            orderRescue = onOrderRescue;
        }

        public static void Unbind()
        {
            canCallWingman = null;
            callWingman = null;
            launchFieldName = null;
            nextLaunchField = null;
            hasParkedWing = null;
            launchParked = null;
            engageMyTarget = null;
            hasSecondElement = null;
            buddyAttack = null;
            scoutAhead = null;
            orbitHere = null;
            spacingLabel = null;
            cycleSpacing = null;
            refitWing = null;
            rescueAvailable = null;
            orderRescue = null;
        }
    }

    internal static class SortieOrders
    {
        public static bool Available => sortieOrders != null;
        public static string Refusal(in WingSortieOrder order) => sortieOrders != null ? sortieOrders.Refusal(in order) : null;
        public static bool Issue(in WingSortieOrder order, out string answer) => Send(in order, out answer);

        public static bool Send(in WingSortieOrder order, out string answer)
        {
            if (sortieOrders != null) return sortieOrders.Send(in order, out answer);
            answer = string.Empty;
            return false;
        }

        public static bool Cancel(int sortieId, out string answer) => Recall(sortieId, out answer);

        public static bool Recall(int sortieId, out string answer)
        {
            if (sortieOrders != null) return sortieOrders.Recall(sortieId, out answer);
            answer = string.Empty;
            return false;
        }

        public static void Release(int sortieId) => sortieOrders?.Release(sortieId);

        public static bool Query(int sortieId, out WingSortieStatus status) => TryGetStatus(sortieId, out status);

        public static bool TryGetStatus(int sortieId, out WingSortieStatus status)
        {
            if (sortieOrders != null) return sortieOrders.TryGetStatus(sortieId, out status);
            status = default;
            return false;
        }
    }

    internal static class MapMenu
    {
        public static bool Available => mapMenu != null;
        public static bool TakesRightClick => mapMenu != null && mapMenu.TakesRightClick;

        public static void Fill(Unit clicked, GlobalPosition ground, List<MapMenuRow> rows, List<MapMenuAction> actions) =>
            mapMenu?.Fill(clicked, ground, rows, actions);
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
        squad = null;
        rosterView = null;
        orders = null;
        ExtendedOrders.Unbind();
        sortieOrders = null;
        mapMenu = null;
        TaskExclusionPredicate = null;
        PilotsProvider = null;
        SpawnDebugWing = null;
        ClearDebugWings = null;
    }
}
