using System;
using System.Collections.Generic;
using System.Globalization;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Ai.Strategic;

namespace BoscaliSummer.Core.State;

internal enum TheaterThreatWhy : byte { None = 0, Nominal = 1, AirContact = 2, AirOutnumbered = 3, GroundContact = 4, BaseContested = 5, BasesContested = 6 }

internal struct TheaterCensus
{
    public bool Known;
    public short AirFriendly, AirParked, AirHostileTracked, GroundFriendly, GroundHostileTracked, ShipsFriendly, ShipsHostileTracked;
    public short BasesFriendly, BasesHostile, BasesNeutral, BasesContested, Radars;
    public short SectorsFriendly, SectorsHostile, SectorsContested, SectorsNeutral;
    public short SortieCap, SortieSead, SortieCas, SortieStrike, SortieTransit;
    public float FrontMetres;
    public byte Threat;
    public TheaterThreatWhy ThreatWhy;

    public static TheaterCensus Unmeasured => new TheaterCensus
    {
        AirFriendly = -1, AirParked = -1, AirHostileTracked = -1, GroundFriendly = -1, GroundHostileTracked = -1,
        ShipsFriendly = -1, ShipsHostileTracked = -1, BasesFriendly = -1, BasesHostile = -1, BasesNeutral = -1,
        BasesContested = -1, Radars = -1, SectorsFriendly = -1, SectorsHostile = -1, SectorsContested = -1, SectorsNeutral = -1,
        SortieCap = -1, SortieSead = -1, SortieCas = -1, SortieStrike = -1, SortieTransit = -1, FrontMetres = -1f,
    };
}

internal static class TheaterWords
{
    internal static string Threat(byte level, TheaterThreatWhy why)
    {
        if (level == 0) return "-";
        string title = ThreatTitle(why);
        return "DEFCON " + level.ToString(CultureInfo.InvariantCulture) + (title.Length == 0 ? "" : " - " + title);
    }

    internal static string ThreatTitle(TheaterThreatWhy why) => why switch
    {
        TheaterThreatWhy.Nominal => "NOMINAL",
        TheaterThreatWhy.AirContact => "TRACKED HOSTILE AIR",
        TheaterThreatWhy.AirOutnumbered => "TRACKED HOSTILE AIR OUTNUMBERS OURS",
        TheaterThreatWhy.GroundContact => "GROUND CONTACT ALONG THE FRONT",
        TheaterThreatWhy.BaseContested => "ONE AIRBASE CONTESTED",
        TheaterThreatWhy.BasesContested => "SEVERAL AIRBASES CONTESTED",
        _ => "",
    };
}

internal enum CommanderLogTone : byte { Staff = 0, Economy = 1, Order = 2, Contact = 3, Loss = 4, Alert = 5 }

internal sealed class CommanderLogLine
{
    public int TargetId { get; }
    public CommanderLogTone Tone { get; }
    public string Text { get; }
    public float Age { get; }
    public CommanderLogLine(int targetId, CommanderLogTone tone, string text, float age)
    { TargetId = targetId; Tone = tone; Text = text ?? ""; Age = age; }
}

internal sealed class CommanderView
{
    public int Id { get; }
    public int Tier { get; }
    public int ParentId { get; }
    public bool IsFriendly { get; }
    public bool Alert { get; }
    public string Name { get; }
    public string Rank { get; }
    public string Role { get; }
    public string Site { get; }
    public string Bonus { get; }
    public string Bio { get; }
    public int PortraitSeed { get; }
    public Sprite Portrait { get; }
    public float IntelAge { get; }
    public float X { get; }
    public float Z { get; }
    public int Bounty { get; }
    public bool BountyClaimed { get; }

    public CommanderView(int id, int tier, bool isFriendly, bool alert, string name, string rank, string role, string site,
        string bonus, string bio, int portraitSeed, Sprite portrait, float intelAge, float x, float z, int bounty, bool bountyClaimed, int parentId = -1)
    {
        Id = id; Tier = tier; IsFriendly = isFriendly; Alert = alert; Name = name ?? ""; Rank = rank ?? ""; Role = role ?? "";
        Site = site ?? ""; Bonus = bonus ?? ""; Bio = bio ?? ""; PortraitSeed = portraitSeed; Portrait = portrait;
        IntelAge = intelAge; X = x; Z = z; Bounty = bounty; BountyClaimed = bountyClaimed; ParentId = parentId;
    }
}

internal readonly struct CommandPostTarget
{
    public readonly int Id;
    public readonly Unit Post;
    public readonly float X, Y, Z;
    public readonly string Rank, Name, Role, Site;
    public readonly int Bounty;

    public CommandPostTarget(int id, Unit post, float x, float y, float z, string rank, string name, string role, string site, int bounty)
    { Id = id; Post = post; X = x; Y = y; Z = z; Rank = rank; Name = name; Role = role; Site = site; Bounty = bounty; }
}

internal enum UrbanSiegeEventKind : byte { FloorHeld, StrongpointCollapsed, BreachStarted, BreachCleared, StrongpointSurrendered, CityCleared }

internal readonly struct UrbanZoneSummary
{
    public readonly string AirbaseName;
    public readonly int UrbanTier, IntactStrongpoints, InitialStrongpoints, ActiveBreaches;
    public readonly float SiegeFloor, DefenseMultiplier, ArmorMultiplier;
    public readonly bool IsHostile, IsContested;

    public UrbanZoneSummary(string airbaseName, int urbanTier, int intactStrongpoints, int initialStrongpoints,
        float siegeFloor, float defenseMultiplier, float armorMultiplier, int activeBreaches, bool isHostile, bool isContested)
    {
        AirbaseName = airbaseName; UrbanTier = urbanTier; IntactStrongpoints = intactStrongpoints;
        InitialStrongpoints = initialStrongpoints; SiegeFloor = siegeFloor; DefenseMultiplier = defenseMultiplier;
        ArmorMultiplier = armorMultiplier; ActiveBreaches = activeBreaches; IsHostile = isHostile; IsContested = isContested;
    }
}

internal readonly struct StrongpointPip
{
    public readonly GlobalPosition Position;
    public readonly bool IsFriendly, IsBreaching, IsSpotted;
    public readonly int DamageStage;

    public StrongpointPip(GlobalPosition position, bool isFriendly, int damageStage, bool isBreaching, bool isSpotted)
    { Position = position; IsFriendly = isFriendly; DamageStage = damageStage; IsBreaching = isBreaching; IsSpotted = isSpotted; }
}

internal sealed class ActiveEventStep
{
    public string Label { get; }
    public int AtSeconds { get; }
    public ActiveEventStep(string label, int atSeconds) { Label = label ?? ""; AtSeconds = atSeconds; }
}

internal sealed class ActiveEventView
{
    private static readonly IReadOnlyList<ActiveEventStep> NoSteps = Array.Empty<ActiveEventStep>();
    public string Id { get; }
    public string Title { get; }
    public string FlavorText { get; }
    public string Category { get; }
    public string IconKey { get; }
    public string Tier { get; }
    public string Target { get; }
    public bool TargetResolved { get; }
    public bool IsSuper { get; }
    public string EffectSummary { get; }
    public string TempoSummary { get; }
    public IReadOnlyList<ActiveEventStep> Steps { get; }
    public float StartedAtMissionTime { get; }
    public float EndsAtMissionTime { get; }

    public ActiveEventView(string id, string title, string flavorText, string category,
        string tier, string target, bool isSuper, string iconKey, string effectSummary,
        IReadOnlyList<ActiveEventStep> steps, float startedAtMissionTime, float endsAtMissionTime,
        bool targetResolved = true, string tempoSummary = "")
    {
        Id = id; Title = title; FlavorText = flavorText; Category = category; Tier = tier;
        Target = target; TargetResolved = targetResolved; IsSuper = isSuper; IconKey = iconKey;
        EffectSummary = effectSummary; TempoSummary = tempoSummary ?? ""; Steps = steps ?? NoSteps;
        StartedAtMissionTime = startedAtMissionTime; EndsAtMissionTime = endsAtMissionTime;
    }
}

internal readonly struct FrontlineTracePoint
{
    public readonly float X, Z;
    public FrontlineTracePoint(float x, float z) { X = x; Z = z; }
}

internal static class FrontlineTraceLimits
{
    public const int MaximumTraces = 64;
    public const int MaximumPoints = 4096 + MaximumTraces;
}

internal static class PoliticsWire
{
    public static event Action<string> Posted;
    public static void Post(string headline)
    {
        if (string.IsNullOrEmpty(headline)) return;
        try { Posted?.Invoke(headline); }
        catch (Exception ex) { ModLog.WarnOnce("PoliticsWire.Post", ex); }
    }
    internal static void Clear() => Posted = null;
}

internal static class TheaterState
{
    internal interface IHighCommandHandler
    {
        bool Available { get; }
        string Status { get; }
        float AgeSeconds { get; }
        IReadOnlyList<CommanderView> Commanders { get; }
        IReadOnlyList<CommanderLogLine> Log { get; }
        bool TryPickStrikePost(FactionHQ attacker, float nearX, float nearZ, float maxMetres, Predicate<int> skip, out CommandPostTarget target);
    }

    internal interface IUrbanSiegeHandler
    {
        bool TryGetZoneAt(GlobalPosition point, FactionHQ viewer, out UrbanZoneSummary summary);
        bool TryGetApproachStatus(out UrbanZoneSummary summary);
        void CopyVisibleStrongpoints(FactionHQ viewer, List<StrongpointPip> buffer);
        /// <summary>Kind, zone, nests left, and the side whose strongpoints they are.</summary>
        event Action<UrbanSiegeEventKind, string, int, FactionHQ> OnSiegeEvent;
    }

    internal interface IActiveEventsHandler
    {
        event Action<ActiveEventView> EventStarted;
        bool Available { get; }
        ActiveEventView Current { get; }
        float SupportCostMultiplierFor(ulong playerId);
        float SupportCooldownMultiplierFor(ulong playerId);
        bool AffectsFaction(string factionName);
        string PriceSummaryForFaction(string factionName);
    }

    internal interface ITerritoryHandler
    {
        TacticalSectorGrid Read(FactionHQ hq);
        bool TryNearestEdge(int factionId, float playerX, float playerZ, out float x, out float z);
        bool TryGetHoldStrength(int factionId, float x, float z, out float hold);
        int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure);
    }

    internal interface IAirAssaultHandler
    {
        bool ObservationAvailable { get; }
        event Action<int, float, float, int> Landed;
        bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ);
        bool IsRooftopAvailable(int shellId);
        bool CanRequestExfil { get; }
        void RequestExfil();
    }

    public delegate bool CensusMeasureHandler(FactionHQ hq, out TheaterCensus census);
    public delegate bool CensusLatestHandler(out TheaterCensus census, out float appliedAtUnscaled);
    public delegate bool MoraleValueHandler(int factionId, out float morale);
    public delegate bool ShownMoraleHandler(int factionId, out float morale, out float contractMultiplier);
    public delegate bool MainEffortHandler(string factionName, out string objectiveLabel);
    public delegate bool FortifyRequesterHandler(Airbase airbase, FactionHQ owner, Player requester, int shells);
    public delegate bool FortifyAiHandler(Airbase airbase, FactionHQ owner, int shells);
    public delegate bool FortifyZoneHandler(int zoneId, byte side);
    public delegate bool QueryZoneUrbanHandler(int zoneId, out int tier, out int intactNests, out int initialNests);

    private static IHighCommandHandler highCommand;
    private static IUrbanSiegeHandler urbanSiege;
    private static IActiveEventsHandler activeEvents;
    private static ITerritoryHandler territory;
    private static IAirAssaultHandler airAssault;
    private static CensusMeasureHandler censusMeasure;
    private static CensusLatestHandler censusLatest;
    private static MoraleValueHandler contractMultiplierReader, moraleReader;
    private static ShownMoraleHandler shownMoraleReader;
    private static Action<int, float> awardMorale;
    private static MainEffortHandler mainEffortReader;
    private static Func<bool> baseUnderAttackReader;
    private static FortifyRequesterHandler fortifyPlayer;
    private static FortifyAiHandler fortifyAi;
    private static FortifyZoneHandler fortifyZone;
    private static QueryZoneUrbanHandler queryZoneUrban;

    public static bool TryMeasureCensus(FactionHQ hq, out TheaterCensus census)
    {
        if (censusMeasure != null) return censusMeasure(hq, out census);
        census = TheaterCensus.Unmeasured;
        return false;
    }

    public static bool TryGetLatestCensus(out TheaterCensus census, out float appliedAtUnscaled)
    {
        if (censusLatest != null) return censusLatest(out census, out appliedAtUnscaled);
        census = TheaterCensus.Unmeasured;
        appliedAtUnscaled = 0f;
        return false;
    }

    public static void BindCensus(CensusMeasureHandler measure, CensusLatestHandler latest)
    { censusMeasure = measure; censusLatest = latest; }

    public static bool TryGetContractMultiplier(int factionId, out float multiplier)
    {
        if (contractMultiplierReader != null) return contractMultiplierReader(factionId, out multiplier);
        multiplier = 1f;
        return false;
    }

    public static bool TryGetMorale(int factionId, out float morale)
    {
        if (moraleReader != null) return moraleReader(factionId, out morale);
        if (WarState.Available && WarState.LocalSide != 0)
        {
            morale = WarState.GetMorale(WarState.LocalSide);
            return true;
        }
        morale = 0f;
        return false;
    }

    public static bool TryGetShownMorale(int factionId, out float morale, out float contractMultiplier)
    {
        if (shownMoraleReader != null) return shownMoraleReader(factionId, out morale, out contractMultiplier);
        if (WarState.Available && WarState.LocalSide != 0)
        {
            morale = WarState.GetMorale(WarState.LocalSide);
            contractMultiplier = 1f;
            return true;
        }
        morale = 0f;
        contractMultiplier = 1f;
        return false;
    }

    public static void AwardMorale(int factionId, float delta) => awardMorale?.Invoke(factionId, delta);

    public static void BindMorale(MoraleValueHandler contractMultiplier, MoraleValueHandler morale,
        ShownMoraleHandler shownMorale, Action<int, float> award)
    { contractMultiplierReader = contractMultiplier; moraleReader = morale; shownMoraleReader = shownMorale; awardMorale = award; }

    public static bool TryGetMainEffort(string factionName, out string objectiveLabel)
    {
        if (mainEffortReader != null) return mainEffortReader(factionName, out objectiveLabel);
        objectiveLabel = null;
        return false;
    }

    public static void BindMainEffort(MainEffortHandler handler) => mainEffortReader = handler;

    public static TacticalSectorGrid TerritoryRead(FactionHQ hq) => territory?.Read(hq);

    public static bool TryNearestFrontlineEdge(int factionId, float playerX, float playerZ, out float x, out float z)
    {
        if (territory != null) return territory.TryNearestEdge(factionId, playerX, playerZ, out x, out z);
        x = z = 0f;
        return false;
    }

    public static bool TryGetHoldStrength(int factionId, float x, float z, out float hold)
    {
        if (territory != null) return territory.TryGetHoldStrength(factionId, x, z, out hold);
        hold = 0f;
        return false;
    }

    public static int CopyFrontlineTraces(int factionId, FrontlineTracePoint[] points, int[] lengths, float[] pressure) =>
        territory != null ? territory.CopyFrontlineTraces(factionId, points, lengths, pressure) : 0;

    public static void BindTerritory(ITerritoryHandler handler) => territory = handler;

    public static bool TryFortify(Airbase airbase, FactionHQ owner, Player requester, int shells) =>
        fortifyPlayer != null && fortifyPlayer(airbase, owner, requester, shells);

    public static bool TryFortifyFor(Airbase airbase, FactionHQ owner, int shells) =>
        fortifyAi != null && fortifyAi(airbase, owner, shells);

    public static void BindFortification(FortifyRequesterHandler player, FortifyAiHandler ai)
    { fortifyPlayer = player; fortifyAi = ai; }

    public static bool TryFortifyZone(int zoneId, byte side) =>
        fortifyZone != null && zoneId > 0 && side != 0 && fortifyZone(zoneId, side);

    public static bool QueryZoneUrban(int zoneId, out int tier, out int intactNests, out int initialNests)
    {
        if (queryZoneUrban != null && zoneId > 0)
            return queryZoneUrban(zoneId, out tier, out intactNests, out initialNests);
        tier = 0;
        intactNests = 0;
        initialNests = 0;
        return false;
    }

    public static void BindZoneUrban(FortifyZoneHandler fortify, QueryZoneUrbanHandler query)
    {
        fortifyZone = fortify;
        queryZoneUrban = query;
    }

    public static void UnbindZoneUrban()
    {
        fortifyZone = null;
        queryZoneUrban = null;
    }

    public static bool IsBaseUnderAttack => baseUnderAttackReader != null && baseUnderAttackReader();
    public static void BindBaseDefenseAlarm(Func<bool> reader) => baseUnderAttackReader = reader;

    public static IHighCommandHandler HighCommand => highCommand;
    public static bool TryGetHighCommand(out IHighCommandHandler handler) { handler = highCommand; return handler != null; }
    public static void BindHighCommand(IHighCommandHandler handler) => highCommand = handler;

    public static IUrbanSiegeHandler UrbanSiege => urbanSiege;
    public static bool TryGetUrbanSiege(out IUrbanSiegeHandler handler) { handler = urbanSiege; return handler != null; }
    public static void BindUrbanSiege(IUrbanSiegeHandler handler) => urbanSiege = handler;

    public static IActiveEventsHandler ActiveEvents => activeEvents;
    public static bool TryGetActiveEvents(out IActiveEventsHandler handler) { handler = activeEvents; return handler != null; }
    public static void BindActiveEvents(IActiveEventsHandler handler) => activeEvents = handler;

    internal static class AirAssault
    {
        public static bool ObservationAvailable => airAssault != null && airAssault.ObservationAvailable;
        public static bool CanRequestExfil => airAssault != null && airAssault.CanRequestExfil;
        public static void RequestExfil() => airAssault?.RequestExfil();

        public static bool TryRooftop(float x, float z, out int shellId, out float roofX, out float roofZ)
        {
            if (airAssault != null) return airAssault.TryRooftop(x, z, out shellId, out roofX, out roofZ);
            shellId = 0; roofX = roofZ = 0f;
            return false;
        }

        public static bool IsRooftopAvailable(int shellId) => airAssault != null && airAssault.IsRooftopAvailable(shellId);
        public static IAirAssaultHandler Events => airAssault;
        public static void Bind(IAirAssaultHandler handler) => airAssault = handler;
    }

    public static void ResetForScene() { }

    public static void ClearBindings()
    {
        highCommand = null; urbanSiege = null; activeEvents = null;
        territory = null; airAssault = null; censusMeasure = null; censusLatest = null;
        contractMultiplierReader = null; moraleReader = null; shownMoraleReader = null;
        awardMorale = null; mainEffortReader = null; baseUnderAttackReader = null;
        fortifyPlayer = null; fortifyAi = null; UnbindZoneUrban(); PoliticsWire.Clear();
    }
}
