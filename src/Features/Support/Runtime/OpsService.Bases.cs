using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Support.Domain;
using BoscaliSummer.Features.Support.Patches;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// Forward operating bases. Every player may found one base (and an AI side with no players gets one), then grow
/// it a module at a time along the doctrine (<see cref="OpsDoctrine"/>). A module is a stock truck that drives up
/// from the rear, in through the base's lane and onto its plot (<see cref="OpsBaseLayout"/>), where it unpacks the
/// plot's field kit. A base's modules are its owner's OPS sites; the battery and the EW truck drive out of the
/// base for each mission and come back after it.
/// </summary>
internal sealed partial class OpsService
{
    internal const string TruckUniquePrefix = SupportFrontState.TruckPrefix;
    internal const string DefenderUniquePrefix = SupportFrontState.DefenderPrefix;
    internal const byte OrderFound = 1, OrderBuild = 2, OrderRelocate = 3, OrderDismantle = 4, OrderReinforce = 5, OrderRepositionSat = 6, OrderDroneTruck = 7;
    internal const byte ModuleEnRoute = 0, ModuleStanding = 1, ModuleLost = 2, ModuleOut = 3;
    private const int MaxBasesPerSide = 16;
    private const float BaseSpacingM = 1500f, BaseSpacingSq = BaseSpacingM * BaseSpacingM;
    private const float AirbaseClearM = 2500f, AirbaseClearSq = AirbaseClearM * AirbaseClearM;
    private const float AiGrowEveryS = 20f, AiFoundRetryS = 300f;
    private const float SortieOutM = 260f, SortieLingerS = 90f, LeaveDespawnM = 500f;
    private const float BastionRepairIntervalS = 15f, BastionRepairHp = 6f;
    // Off-road pace assumed for ETAs, and how long past one a truck may take before it is placed at its spot.
    private const float WaypointM = 12f, ParkM = 16f, TruckPaceMps = 12f, StuckSlackS = 90f;
    // The game drops a waypoint up to 60 m behind a truck that went past it; the truck needs some 20 m more to stop.
    private const float OverrunM = 80f;
    // A base's trucks set off one at a time, this far apart; new ones wait their turn in a column at the rear staging spot.
    private const float DepartGapS = 12f, ColumnGapM = 22f;
    private const float LongMoveM = 1500f; // past this a moved module comes in by a fresh truck

    private sealed class BaseTruck
    {
        public GroundVehicle Unit;
        public VehicleDefinition Def;
        public bool Parked;
        /// <summary>Waypoints in world space; the last is where the truck stops.</summary>
        public GlobalPosition[] Route = Array.Empty<GlobalPosition>();
        public int Leg;
        public OpsTruckProgress Progress;
        public float DueAt, EtaGameTime;
        // When a hold the player ordered from the map began (0 when none): its deadline waits with it.
        public float HeldAt;
        /// <summary>Game time the truck sets off while it waits its turn (see <see cref="TakeDepartSlot"/>), 0 once it drives.</summary>
        public float StartAt;
        public bool Corrected;
        public float RetryParkingAt;
        public bool NeedRedrive;
        public int QueueIndex;
        /// <summary>Leaving the base for good (dismantled): despawned at the end of the route.</summary>
        public bool Leaving;
        /// <summary>How many times its stock blast tolerance the unit has now (see <see cref="PadCover"/>).</summary>
        public float Cover = 1f;
    }

    /// <summary>
    /// How much more blast a truck stands on its pad than on the road, by Fortification level. A shell's 100 kg kills a stock
    /// truck 21 m away, so one barrage would take most of a base; with these it takes 3.3, 2.3, 1.8 or 1.2 on average, more once they are damaged.
    /// A bomb still kills the truck it hits.
    /// </summary>
    private static readonly float[] PadCover = { 12f, 25f, 45f, 80f };

    private sealed class Sortie
    {
        public OpsActionDef Def;
        public int ZoneId, LinkId, UnitId;
        public float X, Z, RadiusM;
        public float PendingOpCost;
        public ulong PendingOpOwner;
        public string TargetName;
        public bool IsAi;
    }

    private sealed class BaseModule
    {
        public OpsModule Module;
        public OpsPlot Plot;
        public BaseTruck Truck;
        public byte State;
        /// <summary>The mission waiting for this truck to reach its firing point.</summary>
        public Sortie Sortie;
        /// <summary>Game time a truck out on a mission heads home, if no new one comes in.</summary>
        public float ReturnAt;
        /// <summary>Unscaled time this module was destroyed, used to filter Nuclear Option's own vehicle-death blast from cascading.</summary>
        public float LostAt;
    }

    private sealed class BaseDefender
    {
        public int SlotId;
        public OpsDefenseKind Kind;
        public OpsModule SourceModule;
        public float PlacedX, PlacedZ;
        public Unit Unit;
        public bool WasAlive;
        public bool Skipped;
        public float NextRetryAt;
    }

    // shortcut: a base outlives its owner leaving (it keeps its slot, trucks and sites until destroyed); hand it to the AI or pack it up if abandoned FOBs pile up in long sessions.
    private sealed class ServerBase
    {
        public int Id;
        public ulong Owner;
        /// <summary>The owner while they are in the game: what the base's units kill pays them and counts for their contracts.</summary>
        public Player Player;
        public string OwnerName = string.Empty;
        public byte Side;
        public float X, Z, Heading;
        public int Seed, ZoneId;
        public bool Moving;
        /// <summary>Game time the base's next truck may set off.</summary>
        public float NextDepartAt;
        public int NextQueueIndex;
        /// <summary>Game time of the next Hardened Bastion automatic field-repair pulse.</summary>
        public float NextRepairAt;
        /// <summary>12-bit mask of damaged localized field-work seats (bits 0..11 of WorkSlots).</summary>
        public ushort BreachedMask;
        /// <summary>Modules this ground had no plot for, by number: the AI builds something else instead.</summary>
        public uint NoRoomFor;
        public float LastRaidWarnAt;
        /// <summary>AI only: the town its general last wanted hit, and when.</summary>
        public GlobalPosition Asked;
        public float AskedAt = float.NegativeInfinity;
        /// <summary>The base's drone launcher; it is a free unit, not a module.</summary>
        /// <summary>Game time by which a nuclear shock front has passed; until then the trucks have no cover.</summary>
        public float ShockUntil;
        public byte BastionRepairTicks;
        public readonly List<BaseModule> Modules = new List<BaseModule>(16);
        public readonly List<BaseDefender> Defenders = new List<BaseDefender>(16);
        /// <summary>The base's OPS sites by <see cref="WarOpsSiteKind"/> (none for the satellite).</summary>
        public readonly ServerSite[] Sites = new ServerSite[6];
        /// <summary>What the owner's authorizations let this base do (see <see cref="OpsService.ResolveAuthority"/>); refreshed every tick.</summary>
        public OpsAuthority Authority = OpsAuthority.Cleared;
    }

    private readonly List<ServerBase> serverBases = new List<ServerBase>(8);
    private readonly List<OpsBaseWire> baseCache = new List<OpsBaseWire>(8);
    private readonly List<OpsPlot> plotScratch = new List<OpsPlot>(20);
    private readonly List<OpsPlot> bestPlotsScratch = new List<OpsPlot>(20);
    private readonly Dictionary<int, BatchedOpsGround> surveyedScratch = new Dictionary<int, BatchedOpsGround>(16);
    private readonly Stack<BatchedOpsGround> groundPool = new Stack<BatchedOpsGround>(16);
    private readonly List<long> probeKeysScratch = new List<long>(256);
    private readonly HashSet<long> probeSeenScratch = new HashSet<long>();
    private RaycastRequest[] rayRequestScratch = new RaycastRequest[256];
    private RaycastHit[] rayHitScratch = new RaycastHit[256];
    private readonly List<BaseModule> moduleScratch = new List<BaseModule>(20);
    private readonly List<OpsDefenseSlot> defenseSlotScratch = new List<OpsDefenseSlot>(16);
    private readonly List<OpsWorkSlot> workSlotScratch = new List<OpsWorkSlot>(OpsBaseLayout.WorkSlotCount);
    private readonly List<(float X, float Z)> waypointScratch = new List<(float X, float Z)>(16);
    private readonly List<OpsSiteRecord> ownerSites = new List<OpsSiteRecord>(8);
    private readonly byte[] levelScratch = new byte[OpsDoctrine.BranchCount];
    // Perks each owner's standing SKILL buildings grant, published to Wing through BaseBenefitState; rebuilt each tick.
    private readonly Dictionary<ulong, uint> perkMasks = new Dictionary<ulong, uint>(8), perkScratch = new Dictionary<ulong, uint>(8);
    private int nextBaseId = 1, truckSerial, defenderSerial;
    private struct PendingCookoff
    {
        public int BaseId;
        public GlobalPosition Pos;
        public float DueAt;
        public float Yield;
    }

    private readonly List<PendingCookoff> pendingCookoffs = new List<PendingCookoff>(8);
    private float nextAiGrowAt, nextAiCounterAt;
    private readonly Dictionary<byte, float> aiFoundRetryAt = new Dictionary<byte, float>(2);

    /// <summary>Every base the local machine knows (own side's, and the enemy's for the world art; see Tracked).</summary>
    internal IReadOnlyList<OpsBaseWire> Bases => baseCache;

    private readonly List<WarOpsBaseView> baseViews = new List<WarOpsBaseView>(8);
    private readonly List<OpsFobModule> fobModules = new List<OpsFobModule>(10);
    private int baseViewsRevision = -1, baseViewsCount = -1;
    private byte baseViewsSide;
    private ulong baseViewsOwner;

    /// <summary>
    /// The bases a map should draw: the local player's own, the side's others and the enemy's once found. Other
    /// features read these through <see cref="WarState.OpsBases"/>; the list is rebuilt only when the OPS state moves on.
    /// </summary>
    internal IReadOnlyList<WarOpsBaseView> BaseViews()
    {
        byte side = WarState.LocalSide;
        ulong owner = LocalOwner();
        if (baseViewsRevision == opsRevision && baseViewsCount == baseCache.Count && baseViewsSide == side && baseViewsOwner == owner)
            return baseViews;
        baseViewsRevision = opsRevision;
        baseViewsCount = baseCache.Count;
        baseViewsSide = side;
        baseViewsOwner = owner;
        baseViews.Clear();
        if (side == 0) return baseViews;
        for (int i = 0; i < baseCache.Count; i++)
        {
            OpsBaseWire b = baseCache[i];
            bool own = owner != PlayerIdentity.None && b.Side == side && b.Owner == owner;
            if (!own && b.Side != side && !b.Tracked) continue;
            // The map may show a disclosed opposing position without exposing its construction progress.
            OpsFobStatus status = b.Side == side ? b.Status(fobModules) : default;
            baseViews.Add(new WarOpsBaseView(b.Id, b.Side, own, b.Tracked, b.ZoneId, b.X, b.Z, b.Heading,
                status.Phase, status.StandingCore, status.Inbound, status.FirstEta, status.LastEta, b.SiteIds));
        }
        return baseViews;
    }

    internal static ulong LocalOwner() =>
        GameManager.GetLocalPlayer<Player>(out Player p) && p != null ? PlayerIdentity.Of(p) : PlayerIdentity.None;

    /// <summary>The local player's own base, if they have founded one.</summary>
    internal bool TryGetOwnBase(out OpsBaseWire wire) => TryGetBase(WarState.LocalSide, LocalOwner(), out wire);

    internal bool TryGetBase(byte side, ulong owner, out OpsBaseWire wire)
    {
        for (int i = 0; i < baseCache.Count; i++)
        {
            if (baseCache[i].Side != side || baseCache[i].Owner != owner) continue;
            wire = baseCache[i];
            return true;
        }
        wire = default;
        return false;
    }

    // ---------------------------------------------------------------- orders

    /// <summary>A base order from the panel. A client asks the host; the host answers through feedback.</summary>
    internal bool RequestBaseOrder(byte order, OpsModule module, float x, float z)
    {
        if (!IsEnabled || !WarState.Available) return false;
        byte side = WarState.LocalSide;
        if (side == 0) return false;
        if (!GameAccess.IsServer())
        {
            bool sent = net != null && net.SendBaseOrder(side, order, (byte)module, x, z);
            if (sent) Notify(side, HudTone.Info, "Order sent, awaiting host");
            return sent;
        }
        string name = GameManager.GetLocalPlayer<Player>(out Player p) && p != null ? p.GetDisplayName(PlayerNameContext.ChatOrLeaderboard) : "HOST";
        bool ok = BaseOrderServer(side, LocalOwner(), name, order, (byte)module, x, z, out string sentence);
        Notify(side, ok ? HudTone.Ready : HudTone.Caution, sentence);
        return ok;
    }

    internal bool BaseOrderServer(byte side, ulong owner, string ownerName, byte order, byte module, float x, float z, out string sentence)
    {
        if (!GameAccess.IsServer() || !IsEnabled || !WarState.Available || side == 0) { sentence = "OPS offline"; return false; }
        if (!float.IsFinite(x) || !float.IsFinite(z)) return Fail("Invalid map position", out sentence);
        ServerBase b = FindBase(side, owner);
        bool ok;
        switch (order)
        {
            case OrderFound:
                ok = b != null ? Fail("You already have a FOB. Move it instead", out sentence)
                    : x == 0f && z == 0f ? Fail("Pick a site for the FOB on the map", out sentence)
                    : TryFoundBase(side, owner, ownerName, x, z, out sentence);
                break;
            case OrderBuild:
                ok = b == null ? Fail("Found a FOB first", out sentence)
                    : !OpsDoctrine.IsValid(module) ? Fail("Unknown module", out sentence)
                    : TryBuildModule(b, (OpsModule)module, out sentence);
                break;
            case OrderRelocate:
                ok = b == null ? Fail("Found a FOB first", out sentence)
                    : x == 0f && z == 0f ? Fail("Pick the new site on the map", out sentence)
                    : TryRelocateBase(b, x, z, out sentence);
                break;
            case OrderDismantle:
                ok = b == null ? Fail("Found a FOB first", out sentence)
                    : !OpsDoctrine.IsValid(module) ? Fail("Unknown module", out sentence)
                    : TryDismantleModule(b, (OpsModule)module, out sentence);
                break;
            case OrderReinforce:
                ok = b == null ? Fail("Found a FOB first", out sentence)
                    : TryReinforceDefenses(b, out sentence);
                break;
            case OrderDroneTruck:
                ok = b == null ? Fail("Found a FOB first", out sentence)
                    : TryCallDroneTruck(b, out sentence);
                break;
            case OrderRepositionSat:
                ok = SpaceOpsHandler.Active != null
                    ? SpaceOpsHandler.Active.TryRepositionSatellite(
                        side, owner, b != null && !b.Moving && DoctrineState(b).Space >= 1,
                        SupportFrontState.OpsWithoutFob, x, z, out sentence)
                    : Fail("Space ops offline", out sentence);
                break;
            default:
                ok = Fail("Unknown order", out sentence);
                break;
        }
        if (ok)
        {
            RefreshLedgerMetrics(side, owner);
            MarkDirtyAndSync();
        }
        return ok;
    }

    /// <summary>How much of an orbital rod's open blast a unit takes: a fortified FOB takes it in <see cref="DamageFobs"/> instead.</summary>
    internal float RodBlastScale(Unit unit) => FobBlastScale(unit, 1);

    /// <summary>The same for a battery's round, which no FOB takes in the open: one shell must not wipe a base out.</summary>
    internal float ShellBlastScale(Unit unit) => FobBlastScale(unit, 0);

    private float FobBlastScale(Unit unit, byte minFortify)
    {
        if (unit == null) return 1f;
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            if (b.Moving) continue;
            bool belongs = false;
            // Only what stands on its plot: a truck out on a mission has no walls round it.
            for (int k = 0; k < b.Modules.Count; k++)
            {
                BaseTruck truck = b.Modules[k].Truck;
                if (truck != null && ReferenceEquals(truck.Unit, unit) && OnPad(b, b.Modules[k])) { belongs = true; break; }
            }
            if (!belongs)
            {
                for (int k = 0; k < b.Defenders.Count; k++)
                    if (ReferenceEquals(b.Defenders[k].Unit, unit)) { belongs = true; break; }
            }
            if (!belongs) continue;
            return DoctrineState(b).Fortify >= minFortify ? 0f : 1f;
        }
        return 1f;
    }

    internal bool IsInFriendlySafeZone(byte side, float x, float z)
    {
        float safeSq = OpsOrbit.FriendlySafeRadiusM * OpsOrbit.FriendlySafeRadiusM;
        if (WarState.Available)
        {
            IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
            for (int i = 0; i < zones.Count; i++)
            {
                WarZoneView zv = zones[i];
                if (zv.Owner != side || zv.Kind != WarZoneKind.Airbase) continue;
                float dx = x - zv.X, dz = z - zv.Z;
                if (dx * dx + dz * dz <= safeSq) return true;
            }
        }
        for (int i = 0; i < baseCache.Count; i++)
        {
            OpsBaseWire bw = baseCache[i];
            if (bw.Side != side) continue;
            float dx = x - bw.X, dz = z - bw.Z;
            if (dx * dx + dz * dz <= safeSq) return true;
        }
        return false;
    }

    private static bool Fail(string why, out string sentence)
    {
        sentence = why;
        return false;
    }

    private bool CanAffordFobFunds(byte side, ulong owner, float costM, bool founding, out string failReason)
    {
        failReason = string.Empty;
        if (!float.IsFinite(costM) || costM < 0f)
        {
            failReason = "Invalid FOB cost";
            return false;
        }
        if (IsBypassActive) return true;

        if (owner != PlayerIdentity.None)
        {
            Player p = FindPlayer(side, owner);
            if (p == null)
            {
                failReason = "Player not found";
                return false;
            }
            if (!float.IsFinite(p.Allocation) || p.Allocation < costM)
            {
                string need = OpsEconomy.FormatMoney(costM);
                string have = OpsEconomy.FormatMoney(p.Allocation);
                failReason = founding
                    ? MfdStrings.Operations.NeedFundsToFound(need, have)
                    : MfdStrings.Operations.NeedFunds(need, have);
                return false;
            }
            return true;
        }

        FactionHQ hq = FindHqForSide(side);
        if (hq == null || !OpsEconomy.CanAiSpendFunds(hq.factionFunds, costM))
        {
            string need = OpsEconomy.FormatMoney(costM);
            string have = OpsEconomy.FormatMoney(hq != null ? hq.factionFunds : 0f);
            failReason = founding
                ? MfdStrings.Operations.NeedFundsToFound(need, have)
                : MfdStrings.Operations.NeedFunds(need, have);
            return false;
        }
        return true;
    }

    private bool TryDebitFobFunds(byte side, ulong owner, float costM, bool founding, out string failReason)
    {
        if (!CanAffordFobFunds(side, owner, costM, founding, out failReason)) return false;
        if (IsBypassActive || costM <= 0f) return true;

        if (owner != PlayerIdentity.None)
        {
            Player p = FindPlayer(side, owner);
            if (p == null || !float.IsFinite(p.Allocation) || p.Allocation < costM)
            {
                string need = OpsEconomy.FormatMoney(costM);
                string have = OpsEconomy.FormatMoney(p != null ? p.Allocation : 0f);
                failReason = founding
                    ? MfdStrings.Operations.NeedFundsToFound(need, have)
                    : MfdStrings.Operations.NeedFunds(need, have);
                return false;
            }
            p.AddAllocation(-costM);
            return true;
        }

        FactionHQ hq = FindHqForSide(side);
        if (hq == null || !OpsEconomy.CanAiSpendFunds(hq.factionFunds, costM))
        {
            string need = OpsEconomy.FormatMoney(costM);
            string have = OpsEconomy.FormatMoney(hq != null ? hq.factionFunds : 0f);
            failReason = founding
                ? MfdStrings.Operations.NeedFundsToFound(need, have)
                : MfdStrings.Operations.NeedFunds(need, have);
            return false;
        }
        hq.AddFunds(-costM);
        return true;
    }

    private bool TryFoundBase(byte side, ulong owner, string ownerName, float x, float z, out string sentence)
    {
        int onSide = 0;
        for (int i = 0; i < serverBases.Count; i++) if (serverBases[i].Side == side) onSide++;
        if (onSide >= MaxBasesPerSide) return Fail("Every FOB slot on this side is taken", out sentence);
        if (!ForestIndex.SharedCurrent && Time.timeSinceLevelLoad < 30f) return Fail("Surveying the ground. Try again in a moment", out sentence);

        // The ground survey is by far the dearest step, so it comes after the check that needs none of it.
        float costM = OpsEconomy.FoundCost;
        if (!CanAffordFobFunds(side, owner, costM, founding: true, out string fundsFail))
            return Fail(fundsFail, out sentence);

        int id = nextBaseId;
        int seed = (int)(owner * 2654435761UL ^ (ulong)id * 40503UL);
        // Ground with room to grow to the true max 16-module roster first; cramped ground only when none is near.
        // The three tries share their survey, so they look round one centre: with none given, a spot behind the front.
        ResetSurveyed();
        float bx, bz, heading;
        int zoneId;
        try
        {
            var centre = new GlobalPosition(x, 0f, z);
            int first = 0;
            GlobalPosition? attack = OpsPlanner.TryResolveTargetZone(WarState.Snapshot, side, ref first, out float ax, out float az, out _)
                ? new GlobalPosition(ax, 0f, az) : (GlobalPosition?)null;
            if (x == 0f && z == 0f && !OpsPlacement.TryPlace(domainSites, side, WarOpsSiteKind.Artillery, 0, out centre, out _, out _, attack) ||
                !TrySiteBase(side, centre.x, centre.z, seed, null, OpsBaseLayout.MaxBase, surveyedScratch, out bx, out bz, out heading, out zoneId) &&
                !TrySiteBase(side, centre.x, centre.z, seed, null, OpsBaseLayout.FullBase, surveyedScratch, out bx, out bz, out heading, out zoneId) &&
                !TrySiteBase(side, centre.x, centre.z, seed, null, CommandPostOnly, surveyedScratch, out bx, out bz, out heading, out zoneId))
                return Fail(x == 0f && z == 0f ? "No open ground for a FOB behind the front" : "No open ground for a FOB there. Pick flat, open ground in your territory", out sentence);
        }
        finally
        {
            ResetSurveyed();
        }

        nextBaseId++;
        var b = new ServerBase
        {
            Id = id, Owner = owner, OwnerName = string.IsNullOrEmpty(ownerName) ? "COMMAND" : ownerName, Side = side,
            X = bx, Z = bz, Heading = heading, Seed = seed, ZoneId = zoneId, Authority = ResolveAuthority(owner),
            Player = FindPlayer(side, owner),
        };
        serverBases.Add(b);
        var m = new BaseModule { Module = OpsModule.CommandPost, Plot = plotScratch[0] };
        b.Modules.Add(m);
        if (!SendTruck(b, m))
        {
            serverBases.Remove(b);
            return Fail("No truck available for the command post", out sentence);
        }
        // Debit Money only after all siting and truck-spawn checks have succeeded.
        if (!TryDebitFobFunds(side, owner, costM, founding: true, out fundsFail))
        {
            Despawn(m);
            serverBases.Remove(b);
            return Fail(fundsFail, out sentence);
        }
        float snapped = MathF.Sqrt((bx - x) * (bx - x) + (bz - z) * (bz - z));
        string shifted = (x != 0f || z != 0f) && snapped > 150f ? $", shifted {(int)snapped} m to open ground" : string.Empty;
        // With no ground behind the site the truck is set straight on its pad and has no arrival time.
        string progress = m.State == ModuleStanding ? "command post in place"
            : $"building the command post ({(int)MathF.Ceiling(m.Truck.EtaGameTime - WarState.GameTime)}s)";
        sentence = $"FOB site marked near {ResolveZoneName(zoneId)}, {progress}{shifted}";
        logger?.LogInfo($"[Support.Ops] Side-{side} FOB #{id} ({b.OwnerName}) at ({bx:0}, {bz:0}) facing {heading:0}");
        return true;
    }

    private bool TryBuildModule(ServerBase b, OpsModule module, out string sentence)
    {
        ref readonly OpsModuleDef def = ref OpsDoctrine.Def(module);
        if (b.Moving) return Fail("The FOB is on the move", out sentence);
        if (OpsPlanner.EnemyHeld(WarState.Snapshot.Zones, b.Side, b.X, b.Z))
            return Fail("The enemy holds your FOB ground. Move the FOB first", out sentence);
        BaseModule existing = FindModule(b, module);
        bool rebuild = existing != null && existing.State == ModuleLost;
        if (existing != null && !rebuild) return Fail(def.Name + " is built", out sentence);
        if (!rebuild)
        {
            byte core = BuiltLevels(b, levelScratch);
            OpsAuthority auth = SupportFrontState.OpsWithoutFob ? OpsAuthority.Maximum : b.Authority;
            if (!OpsDoctrine.CanBuild(core, levelScratch, module, auth, out string why)) return Fail(why, out sentence);
        }

        BaseModule m = existing;
        if (m == null)
        {
            Plots(b, plotScratch);
            if (!OpsBaseLayout.TryPlan(new OpsTerrain(b.X, b.Z, b.Heading), plotScratch, module, b.Seed, out OpsPlot plot))
            {
                b.NoRoomFor |= 1u << (int)module;
                return Fail("No room left at the FOB. Move it to open ground", out sentence);
            }
            m = new BaseModule { Module = module, Plot = plot };
        }

        float costM = rebuild ? OpsEconomy.RebuildCostM(module) : OpsEconomy.ModuleCostM(module);
        if (!CanAffordFobFunds(b.Side, b.Owner, costM, founding: false, out string fundsFail))
            return Fail(fundsFail, out sentence);

        if (existing == null) b.Modules.Add(m);
        // Charge Money only after truck spawns; on rebuild clear stale timers so inbound truck never reports ModuleOut.
        m.ReturnAt = 0f;
        if (m.Sortie != null)
        {
            RefundPendingSortie(b, m, "module rebuilt");
            m.Sortie = null;
        }
        if (!SendTruck(b, m))
        {
            if (existing == null) b.Modules.Remove(m);
            return Fail("No truck available for the " + def.Name, out sentence);
        }
        if (!TryDebitFobFunds(b.Side, b.Owner, costM, founding: false, out fundsFail))
        {
            Despawn(m);
            if (existing == null) b.Modules.Remove(m);
            else m.State = ModuleLost;
            return Fail(fundsFail, out sentence);
        }
        if (rebuild && def.IsDefense) ClearDeadDefendersForModule(b, module);
        EnsureSites(b);
        string arrival = m.State == ModuleStanding ? "in place"
            : $"on its way ({(int)MathF.Ceiling(m.Truck.EtaGameTime - WarState.GameTime)}s)";
        sentence = $"{def.Name} {(rebuild ? "replacement" : "truck")} {arrival}";
        return true;
    }

    private bool TryRelocateBase(ServerBase b, float x, float z, out string sentence)
    {
        if (b.Moving) return Fail("The FOB is already moving", out sentence);
        float gameNow = WarState.GameTime;
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseModule bm = b.Modules[i];
            if (bm.Sortie != null || (bm.State == ModuleOut && bm.ReturnAt - SortieLingerS > gameNow))
                return Fail("A mission is under way. Move after it", out sentence);
        }
        int seed = b.Seed * 31 + 7;
        var modules = new OpsModule[b.Modules.Count];
        for (int i = 0; i < modules.Length; i++) modules[i] = b.Modules[i].Module;
        // Validate siting and layout for the whole base before debiting Money.
        ResetSurveyed();
        bool sited;
        float bx, bz, heading;
        int zoneId;
        try
        {
            sited = TrySiteBase(b.Side, x, z, seed, b, modules, surveyedScratch, out bx, out bz, out heading, out zoneId);
        }
        finally
        {
            ResetSurveyed();
        }
        if (!sited)
            return Fail("No open ground for the whole FOB there", out sentence);
        if (!TryDebitFobFunds(b.Side, b.Owner, OpsEconomy.RelocateCost, founding: false, out string fundsFail))
            return Fail(fundsFail, out sentence);

        DespawnAllDefenders(b);
        bool far = (bx - b.X) * (bx - b.X) + (bz - b.Z) * (bz - b.Z) > LongMoveM * LongMoveM;
        b.X = bx;
        b.Z = bz;
        b.Heading = heading;
        b.Seed = seed;
        b.ZoneId = zoneId;
        b.Moving = b.Modules.Exists(m => m.State != ModuleLost); // a wrecked base has nothing to drive over
        b.NoRoomFor = 0u;
        b.BreachedMask = 0;
        moduleScratch.Clear();
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseModule m = b.Modules[i];
            if (m.Sortie != null)
            {
                RefundPendingSortie(b, m, "FOB relocated");
                m.Sortie = null;
            }
            m.Plot = plotScratch[i];
            m.ReturnAt = 0f;
            if (m.State == ModuleLost) continue;
            m.State = ModuleEnRoute;
            if (m.Truck != null && m.Truck.Unit != null)
            {
                m.Truck.HeldAt = 0f;
                m.Truck.NeedRedrive = false;
                m.Truck.Corrected = false;
                m.Truck.RetryParkingAt = 0f;
                moduleScratch.Add(m);
            }
        }
        for (int i = 0; i < b.Sites.Length; i++)
            if (b.Sites[i] != null) b.Sites[i].Record.ZoneId = zoneId;
        // Routes read every plot (and refill plotScratch), so they come after the whole plan is in. Outer-ring and
        // front-sector trucks set off first so later ones turn off without meeting a truck already parking.
        moduleScratch.Sort((p, q) =>
        {
            int rc = q.Plot.Ring.CompareTo(p.Plot.Ring);
            return rc != 0 ? rc : q.Plot.Z.CompareTo(p.Plot.Z);
        });
        for (int i = 0; i < moduleScratch.Count; i++)
        {
            BaseTruck t = moduleScratch[i].Truck;
            // Trucks drive straight across country: a long haul takes a quarter of an hour and more. A fresh truck
            // comes in from the new site's rear instead, and the old one goes only once it has spawned.
            if (far && SendTruck(b, moduleScratch[i]))
            {
                OpsTruckDrivePatch.Unregister(t.Unit);
                DespawnServerUnit(t.Unit);
                continue;
            }
            // Cancel any old inbound route before the truck waits for its new departure slot.
            if (!t.Unit.disabled && !t.Parked) t.Unit.StopImmediately();
            Route(t, InboundFrom(b, moduleScratch[i], t.Unit.GlobalPosition()), TakeDepartSlot(b));
        }
        sentence = b.Moving
            ? $"FOB packing up, moving to {ResolveZoneName(zoneId)}"
            : $"FOB site moved to {ResolveZoneName(zoneId)}. Rebuild the Command Post from OPS";
        logger?.LogInfo($"[Support.Ops] Side-{b.Side} FOB #{b.Id} moving to ({bx:0}, {bz:0})");
        return true;
    }

    private bool TryDismantleModule(ServerBase b, OpsModule module, out string sentence)
    {
        ref readonly OpsModuleDef def = ref OpsDoctrine.Def(module);
        BaseModule m = FindModule(b, module);
        if (m == null) return Fail(def.Name + " is not built", out sentence);
        if (def.IsCore) return Fail("The core track stays. Move the FOB instead", out sentence);
        if (def.Level < OpsDoctrine.MaxLevel && FindModule(b, OpsDoctrine.BranchModule(def.Branch, def.Level + 1)) != null)
            return Fail($"Dismantle the {OpsDoctrine.Def(OpsDoctrine.BranchModule(def.Branch, def.Level + 1)).Name} first", out sentence);
        if (b.Moving) return Fail("Wait until the FOB finishes moving", out sentence);
        if (m.Sortie != null || m.State == ModuleOut) return Fail(def.Name + " is out on a mission", out sentence);
        // A SOF mission has no sortie: packing up the hide would cancel it without a word and keep the OP.
        if (module == OpsModule.TeamHide && b.Sites[(int)WarOpsSiteKind.SofCamp]?.Record.HasActiveAction == true)
            return Fail($"Your SOF team is on a mission. Dismantle the {def.Name} after it", out sentence);
        b.Modules.Remove(m);
        RemoveDefendersForModule(b, module);
        if (m.Truck != null && m.Truck.Unit != null && !m.Truck.Unit.disabled)
        {
            m.Truck.Leaving = true;
            TakeCover(m.Truck, 1f);
            Route(m.Truck, LeaveRoute(b, m));
            leavingTrucks.Add(m.Truck);
        }
        sentence = def.UsesBranchSlot ? def.Name + " packing up, its slot is free" : def.Name + " packing up";
        return true;
    }

    private bool TryReinforceDefenses(ServerBase b, out string sentence)
    {
        if (b.Moving) return Fail("The FOB is on the move", out sentence);
        OpsDoctrineState state = DoctrineState(b);
        if (state.Fortify == 0 && state.Security == 0)
            return Fail("Build Fortification or Security upgrades first", out sentence);

        int dead = 0, damaged = 0, breached = PopCount(b.BreachedMask);
        for (int i = 0; i < b.Defenders.Count; i++)
        {
            BaseDefender d = b.Defenders[i];
            if (d.Skipped) continue;
            if (d.Unit == null || d.Unit.disabled) dead++;
            else if (ComputeHealth01(d.Unit) < 0.99f) damaged++;
        }
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseModule m = b.Modules[i];
            if (m.State == ModuleStanding && m.Truck != null && m.Truck.Unit != null && !m.Truck.Unit.disabled &&
            ComputeHealth01(m.Truck.Unit) < 0.99f)
                damaged++;
        }
        if (dead == 0 && damaged == 0 && breached == 0) return Fail("All FOB defenses, field works, and standing trucks are intact", out sentence);

        if (!TryDebitFobFunds(b.Side, b.Owner, OpsEconomy.ReinforceCost, founding: false, out string fundsFail))
            return Fail(fundsFail, out sentence);

        b.BreachedMask = 0;
        for (int i = b.Defenders.Count - 1; i >= 0; i--)
        {
            BaseDefender d = b.Defenders[i];
            if (!d.Skipped && (d.Unit == null || d.Unit.disabled))
                b.Defenders.RemoveAt(i);
            else if (d.Unit != null && !d.Unit.disabled)
                RepairUnit(d.Unit, 100f);
        }
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseModule m = b.Modules[i];
            if (m.State == ModuleStanding && m.Truck != null && m.Truck.Unit != null && !m.Truck.Unit.disabled)
                RepairUnit(m.Truck.Unit, 100f);
        }
        SyncBaseDefenders(b);
        sentence = dead > 0 && breached > 0
            ? $"FOB reinforced, {dead} defense position{(dead == 1 ? "" : "s")} and {breached} field work{(breached == 1 ? "" : "s")} restored"
            : dead > 0
                ? $"FOB reinforced, {dead} defense position{(dead == 1 ? "" : "s")} restored"
                : breached > 0
                    ? $"FOB field works rebuilt, {breached} damaged seat{(breached == 1 ? "" : "s")} restored"
                    : "FOB garrison and trucks repaired to full strength";
        logger?.LogInfo($"[Support.Ops] Side-{b.Side} FOB #{b.Id} reinforced ({dead} restored, {damaged} repaired, {breached} works restored)");
        return true;
    }

    /// <summary>Is the launcher in this game at all (the ground vehicles can be switched off)?</summary>
    internal static bool DroneTruckAvailable => FindVehicleDef(DroneTruckKeys) != null;

    private static readonly string[] DroneTruckKeys = { "BS_DLV2Sokolnik" };

    private bool TryCallDroneTruck(ServerBase b, out string sentence)
    {
        if (b.Moving) return Fail("The FOB is on the move", out sentence);
        if (OpsPlanner.EnemyHeld(WarState.Snapshot.Zones, b.Side, b.X, b.Z))
            return Fail("The enemy holds your FOB ground. Move the FOB first", out sentence);
        // By name, so a truck that came back with a saved battle counts too.
        string name = "BSOPS_DLV2_" + b.Side + "_" + b.Id + "_";
        foreach (Unit unit in UnitRegistry.allUnits)
            if (unit != null && !unit.disabled && unit.UniqueName != null && unit.UniqueName.StartsWith(name, StringComparison.Ordinal))
                return Fail("Your Sokolnik is still in service", out sentence);
        VehicleDefinition def = FindVehicleDef(DroneTruckKeys);
        FactionHQ hq = FindHqForSide(b.Side);
        if (def == null || hq == null || Spawner.i == null) return Fail("No drone launcher available", out sentence);
        if (!TryFindSpawnSpot(b.X, b.Z, out GlobalPosition spot, 90f, 40f)) return Fail("No open ground near the FOB", out sentence);
        if (!CanAffordFobFunds(b.Side, b.Owner, OpsEconomy.DroneTruckCost, founding: false, out string fundsFail)) return Fail(fundsFail, out sentence);
        GroundVehicle truck = Spawner.i.SpawnVehicle(def.unitPrefab, OnWheels(spot, def), Quaternion.Euler(0f, b.Heading, 0f), Vector3.zero, hq,
            name + (++truckSerial), 1f, true, b.Player);
        if (truck == null) return Fail("The Sokolnik could not be placed", out sentence);
        TryDebitFobFunds(b.Side, b.Owner, OpsEconomy.DroneTruckCost, founding: false, out _);
        truck.SetHoldPosition(true);
        sentence = "Sokolnik drone launcher standing by at the FOB";
        return true;
    }

    // ---------------------------------------------------------------- siting

    private static readonly OpsModule[] CommandPostOnly = { OpsModule.CommandPost };
    private static readonly float[] SiteRadii = { 0f, 160f, 320f, 520f, 800f, 1150f };
    private static readonly float[] SiteHeadingOffsets = { 0f, 45f, -45f };

    // Ground oracle mirroring OpsTerrain's exact 2 m cell quantization and buildability rules, with a record-then-batch
    // path so TrySiteBase resolves uncached probes via BatchRaycastService.ExecuteBatch instead of serial Physics.Raycast.
    private sealed class BatchedOpsGround : IOpsGround
    {
        private const float MinNormalY = 0.94f, TreeClearM = 8f, CellSizeM = 2f;

        private readonly struct Sample
        {
            public readonly float GlobalY;
            public readonly bool Buildable;

            public Sample(float globalY, bool buildable)
            {
                GlobalY = globalY;
                Buildable = buildable;
            }
        }

        private float ox, oz, c, s;
        private readonly Dictionary<long, Sample> cache = new Dictionary<long, Sample>(256);
        private bool recording;
        private List<long> recordKeys;
        private HashSet<long> recordSeen;

        public void Reset(float originX, float originZ, float headingDeg)
        {
            ox = originX;
            oz = originZ;
            float r = headingDeg * Mathf.Deg2Rad;
            c = MathF.Cos(r);
            s = MathF.Sin(r);
            cache.Clear();
            recording = false;
            recordKeys = null;
            recordSeen = null;
        }

        public void BeginRecord(List<long> keys, HashSet<long> seen)
        {
            keys.Clear();
            seen.Clear();
            recordKeys = keys;
            recordSeen = seen;
            recording = true;
        }

        public void EndRecord()
        {
            recording = false;
            recordKeys = null;
            recordSeen = null;
        }

        public bool TryHeight(float x, float z, out float y)
        {
            int gx = (int)MathF.Round(x / CellSizeM);
            int gz = (int)MathF.Round(z / CellSizeM);
            long key = ((long)gx << 32) ^ (uint)gz;
            if (cache.TryGetValue(key, out Sample cached))
            {
                y = cached.Buildable ? cached.GlobalY : 0f;
                return cached.Buildable;
            }

            if (GameAssets.i == null)
            {
                y = 0f;
                return false;
            }

            float sx = gx * CellSizeM, sz = gz * CellSizeM;
            float wx = ox + sx * c + sz * s, wz = oz - sx * s + sz * c;
            if (ForestIndex.Shared.ContainsWithin(wx, wz, TreeClearM))
            {
                cache[key] = default;
                y = 0f;
                return false;
            }

            if (recording)
            {
                if (recordSeen.Add(key)) recordKeys.Add(key);
                y = 0f;
                return true;
            }

            if (!PathfindingAgent.RaycastTerrain(new GlobalPosition(wx, 0f, wz), out RaycastHit hit) ||
                hit.collider == null ||
                hit.collider.sharedMaterial != GameAssets.i.terrainMaterial ||
                hit.collider.name == "surface")
            {
                cache[key] = default;
                y = 0f;
                return false;
            }

            float globalY = hit.point.ToGlobalPosition().y;
            bool buildable = hit.normal.y >= MinNormalY && hit.point.y > Datum.LocalSeaY + 1f;
            cache[key] = new Sample(globalY, buildable);
            y = buildable ? globalY : 0f;
            return buildable;
        }

        public void ResolveBatch(List<long> keys, ref RaycastRequest[] requests, ref RaycastHit[] hits)
        {
            int count = keys.Count;
            if (count == 0 || GameAssets.i == null) return;

            if (requests.Length < count)
            {
                int cap = Math.Max(count, requests.Length * 2);
                requests = new RaycastRequest[cap];
                hits = new RaycastHit[cap];
            }

            for (int i = 0; i < count; i++)
            {
                long key = keys[i];
                int gx = (int)(key >> 32);
                int gz = (int)key;
                float sx = gx * CellSizeM, sz = gz * CellSizeM;
                float wx = ox + sx * c + sz * s, wz = oz - sx * s + sz * c;
                Vector3 origin = new GlobalPosition(wx, 0f, wz).ToLocalPosition() + Vector3.up * 10000f;
                requests[i] = new RaycastRequest(
                    origin, Vector3.down, 20000f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.UseGlobal, false);
            }

            BatchRaycastService.ExecuteBatch(new ReadOnlySpan<RaycastRequest>(requests, 0, count), new Span<RaycastHit>(hits, 0, count));

            var terrainMat = GameAssets.i.terrainMaterial;
            float seaMinY = Datum.LocalSeaY + 1f;
            Collider lastHit = null;
            bool lastHitIsTerrain = false;
            for (int i = 0; i < count; i++)
            {
                Collider col = hits[i].collider;
                if (!ReferenceEquals(col, lastHit))
                {
                    lastHit = col;
                    lastHitIsTerrain = col != null && col.sharedMaterial == terrainMat && col.name != "surface";
                }
                if (!lastHitIsTerrain)
                {
                    cache[keys[i]] = default;
                    continue;
                }
                float globalY = hits[i].point.ToGlobalPosition().y;
                bool buildable = hits[i].normal.y >= MinNormalY && hits[i].point.y > seaMinY;
                cache[keys[i]] = new Sample(globalY, buildable);
            }
            Array.Clear(hits, 0, count);
        }
    }

    private BatchedOpsGround RentGround(float px, float pz, float hdg)
    {
        BatchedOpsGround ground = groundPool.Count > 0 ? groundPool.Pop() : new BatchedOpsGround();
        ground.Reset(px, pz, hdg);
        return ground;
    }

    private void ResetSurveyed()
    {
        foreach (KeyValuePair<int, BatchedOpsGround> pair in surveyedScratch)
        {
            if (groundPool.Count < 24) groundPool.Push(pair.Value);
        }
        surveyedScratch.Clear();
        probeKeysScratch.Clear();
        probeSeenScratch.Clear();
    }

    private void PrefetchFounding(BatchedOpsGround terrain, int seed)
    {
        terrain.BeginRecord(probeKeysScratch, probeSeenScratch);
        try
        {
            OpsBaseLayout.FoundingFits(terrain, seed, out _);
        }
        finally
        {
            terrain.EndRecord();
        }
        terrain.ResolveBatch(probeKeysScratch, ref rayRequestScratch, ref rayHitScratch);
    }

    private void PrefetchPlanAndScore(BatchedOpsGround terrain, IReadOnlyList<OpsModule> modules, int seed)
    {
        terrain.BeginRecord(probeKeysScratch, probeSeenScratch);
        try
        {
            if (OpsBaseLayout.PlanAll(terrain, modules, seed, plotScratch))
                OpsBaseLayout.ScorePlots(terrain, plotScratch, out _);
        }
        finally
        {
            terrain.EndRecord();
        }
        terrain.ResolveBatch(probeKeysScratch, ref rayRequestScratch, ref rayHitScratch);
    }

    /// <summary>
    /// Finds open ground for a base near (<paramref name="cx"/>, <paramref name="cz"/>): own, quiet territory clear of
    /// airfields and other bases, with its lane facing the front and a plot for each of <paramref name="modules"/>,
    /// which leaves the plan in <c>plotScratch</c>, one plot per module.
    /// </summary>
    private bool TrySiteBase(byte side, float cx, float cz, int seed, ServerBase self, IReadOnlyList<OpsModule> modules,
        Dictionary<int, BatchedOpsGround> surveyed, out float x, out float z, out float heading, out int zoneId)
    {
        x = z = heading = 0f;
        zoneId = 0;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        if (zones == null || zones.Count == 0) return false;
        bestPlotsScratch.Clear();
        float bestScore = float.MaxValue;
        int validFound = 0;
        for (int r = 0; r < SiteRadii.Length && validFound < 6; r++)
        {
            int steps = r == 0 ? 1 : 12;
            for (int k = 0; k < steps && validFound < 6; k++)
            {
                float a = k * (MathF.PI * 2f / steps) + r * 0.37f;
                float px = cx + MathF.Sin(a) * SiteRadii[r], pz = cz + MathF.Cos(a) * SiteRadii[r];
                if (!OwnQuietGround(zones, side, px, pz, out int zone, out float toFront)) continue;
                if (NearOtherBase(self, px, pz)) continue;
                for (int ho = 0; ho < SiteHeadingOffsets.Length; ho++)
                {
                    float hdg = toFront + SiteHeadingOffsets[ho];
                    int spot = (r * 12 + k) * SiteHeadingOffsets.Length + ho;
                    if (!surveyed.TryGetValue(spot, out BatchedOpsGround terrain))
                        surveyed[spot] = terrain = RentGround(px, pz, hdg);
                    PrefetchFounding(terrain, seed);
                    if (!OpsBaseLayout.FoundingFits(terrain, seed, out _)) continue;
                    PrefetchPlanAndScore(terrain, modules, seed);
                    if (!OpsBaseLayout.PlanAll(terrain, modules, seed, plotScratch)) continue;
                    float rawScore = OpsBaseLayout.ScorePlots(terrain, plotScratch, out _);
                    if (!float.IsFinite(rawScore) || rawScore >= float.MaxValue) continue;
                    float score = rawScore + r * 0.18f + (ho == 0 ? 0f : 0.25f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestPlotsScratch.Clear();
                        bestPlotsScratch.AddRange(plotScratch);
                        x = px;
                        z = pz;
                        heading = hdg;
                        zoneId = zone;
                    }
                    validFound++;
                    break;
                }
            }
            if (r == 0 && validFound > 0) break; // the spot that was asked for will do
        }
        if (validFound == 0 || bestPlotsScratch.Count == 0) return false;
        plotScratch.Clear();
        plotScratch.AddRange(bestPlotsScratch);
        return true;
    }

    /// <summary>Own, uncontested territory (the nearest zone is the side's) away from airfields; the bearing to the front.</summary>
    private static bool OwnQuietGround(IReadOnlyList<WarZoneView> zones, byte side, float x, float z, out int zoneId, out float toFront)
    {
        zoneId = 0;
        toFront = 0f;
        float best = float.MaxValue, enemy = float.MaxValue, ex = x, ez = z + 1f;
        WarZoneView nearest = default;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView zv = zones[i];
            float dx = zv.X - x, dz = zv.Z - z, d = dx * dx + dz * dz;
            if (zv.Kind == WarZoneKind.Airbase && d < AirbaseClearSq) return false;
            if (d < best) { best = d; nearest = zv; }
            if (zv.Owner != 0 && zv.Owner != side && d < enemy) { enemy = d; ex = zv.X; ez = zv.Z; }
        }
        if (nearest.Owner != side || nearest.CandidateOwner != 0) return false;
        zoneId = nearest.Id;
        toFront = MathF.Atan2(ex - x, ez - z) * Mathf.Rad2Deg;
        return true;
    }

    private bool NearOtherBase(ServerBase self, float x, float z)
    {
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase o = serverBases[i];
            if (ReferenceEquals(o, self)) continue;
            float dx = o.X - x, dz = o.Z - z;
            if (dx * dx + dz * dz < BaseSpacingSq) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- trucks

    private bool SendTruck(ServerBase b, BaseModule m)
    {
        ref readonly OpsModuleDef def = ref OpsDoctrine.Def(m.Module);
        FactionHQ hq = FindHqForSide(b.Side);
        VehicleDefinition vdef = FindVehicleDef(def.TruckKeys, VehicleType.TRUCK);
        if (hq == null || vdef == null || vdef.unitPrefab == null || Spawner.i == null) return false;
        GlobalPosition[] route = InboundRoute(b, m);
        // Monotonic queue index with staggered 2-file spacing guarantees spawned trucks never overlap on bulk orders.
        int qIdx = b.NextQueueIndex++;
        float back = (qIdx % 6) * ColumnGapM + ((qIdx / 6) % 2) * 11f + ((qIdx / 12) % 2) * 132f; // a whole base spawns at once
        bool hadRear = TryRearSpot(b.Side, b.X, b.Z, back, out GlobalPosition from);
        if (!hadRear) from = route[route.Length - 1];
        var dir = new Vector3(route[0].x - from.x, 0f, route[0].z - from.z);
        Quaternion rot = hadRear && dir.sqrMagnitude > 1f ? Quaternion.LookRotation(dir.normalized) : Quaternion.Euler(0f, b.Heading + m.Plot.Yaw, 0f);
        GroundVehicle truck = Spawner.i.SpawnVehicle(vdef.unitPrefab, OnWheels(from, vdef), rot, Vector3.zero, hq,
            TruckUniquePrefix + b.Side + "_" + b.Id + "_" + (int)m.Module + "_" + (++truckSerial), 1f, true, b.Player);
        if (truck == null) return false;
        TakeOrders(truck);
        OpsTruckDrivePatch.Register(truck);
        m.Truck = new BaseTruck { Unit = truck, Def = vdef, QueueIndex = qIdx };
        m.State = ModuleEnRoute;
        if (hadRear)
        {
            float start = TakeDepartSlot(b);
            Route(m.Truck, route, start);
        }
        else
        {
            // No rear ground: settle cleanly at the pad instead of driving out and back through the camp.
            GlobalPosition pad = route[route.Length - 1];
            m.Truck.Route = new[] { pad };
            m.Truck.Parked = true;
            m.State = ModuleStanding;
            m.ReturnAt = 0f;
            logger?.LogInfo($"[Support.Ops] {vdef.jsonKey} for FOB #{b.Id} {def.Name}: settled directly on pad (no rear ground)");
            return true;
        }
        logger?.LogInfo($"[Support.Ops] {vdef.jsonKey} for FOB #{b.Id} {def.Name}: {(int)Dist(from, route[route.Length - 1])} m out");
        return true;
    }

    /// <summary>The base's next departure time: its trucks set off one at a time and reach its lane spaced out.</summary>
    private static float TakeDepartSlot(ServerBase b)
    {
        float start = MathF.Max(WarState.GameTime, b.NextDepartAt);
        b.NextDepartAt = start + DepartGapS;
        return start;
    }

    /// <summary>Sets a truck's route; it waits where it stands until <paramref name="startAt"/> (game time), then drives.</summary>
    private static void Route(BaseTruck t, GlobalPosition[] route, float startAt = 0f)
    {
        t.Route = route;
        t.Leg = 0;
        t.Parked = false;
        t.Corrected = false;
        t.RetryParkingAt = 0f;
        GlobalPosition at = t.Unit.GlobalPosition();
        t.Progress.Begin(at.x, at.z, WarState.GameTime, Dist(at, route[0]));
        float eta = DriveSeconds(t), now = WarState.GameTime, start = MathF.Max(now, startAt);
        t.StartAt = start > now ? start : 0f;
        t.EtaGameTime = start + eta;
        t.DueAt = start + eta * 1.6f + StuckSlackS;
        if (t.StartAt == 0f) DriveTo(t.Unit, route[0]);
    }

    private static float DriveSeconds(BaseTruck t)
    {
        GlobalPosition at = t.Unit.GlobalPosition();
        float len = 0f;
        for (int i = t.Leg; i < t.Route.Length; i++)
        {
            len += Dist(at, t.Route[i]);
            at = t.Route[i];
        }
        return len / TruckPaceMps;
    }

    /// <summary>The game deletes a waypoint the truck went past or stopped beside. The truck then stands there with no order.</summary>
    private static bool WaypointGone(BaseTruck t, float distance) =>
        distance <= OverrunM && t.Unit.pathfinder != null && t.Unit.pathfinder.waypoints.Count == 0;

    private static void DriveTo(GroundVehicle unit, GlobalPosition goal, bool forceStop = false)
    {
        if (unit == null || unit.disabled || unit.UnitCommand == null) return;
        // Clear PathfindingAgent's cached target when requested or when within the 10 m cache threshold;
        // avoid stop-stutter on normal cruising waypoint handoffs.
        if (forceStop || Dist(unit.GlobalPosition(), goal) < 10.5f)
            unit.StopImmediately();
        unit.UnitCommand.SetDestination(goal, false);
    }

    /// <summary>
    /// Camp trucks drive and park on the base's orders alone. Always strips MobileArtilleryAI AND FireControl/turret
    /// deploy links on every module truck (not just artillery) so parked trucks never unstow or engage independently.
    /// </summary>
    private static void TakeOrders(GroundVehicle truck)
    {
        truck.SetHoldPosition(true);
        MobileArtilleryAI art = truck.GetComponent<MobileArtilleryAI>();
        if (art != null)
        {
            truck.onInitialize -= art.MobileArtilleryAI_OnInitialize;
            UnityEngine.Object.Destroy(art);
        }
        FireControl fc = truck.GetComponentInChildren<FireControl>();
        if (fc != null)
        {
            truck.onInitialize -= fc.FireControl_OnInitialize;
            truck.onDisableUnit -= fc.FireControl_OnUnitDisabled;
            UnityEngine.Object.Destroy(fc);
        }
        if (truck.deployableParts != null)
            foreach (GroundVehicle.DeployablePart part in truck.deployableParts) part.turret = null;
        truck.StowTurrets(true);
        truck.onInitialize += () => { if (truck != null) truck.StowTurrets(true); };
    }

    /// <summary>From the back of the camp up the module's own lane and onto its pad.</summary>
    private GlobalPosition[] InboundRoute(ServerBase b, BaseModule m)
    {
        Plots(b, plotScratch);
        OpsBaseLayout.InboundWaypoints(plotScratch, m.Plot, waypointScratch);
        var route = new GlobalPosition[waypointScratch.Count];
        for (int i = 0; i < waypointScratch.Count; i++)
            route[i] = World(b, waypointScratch[i].X, waypointScratch[i].Z);
        // The heavy trucks roll on for about 4 m: stop them early. A lighter one that stops short gets a second go in TryPark.
        OpsBaseLayout.DriveAim(m.Plot, -4f, out float ax, out float az);
        route[route.Length - 1] = World(b, ax, az);
        return route;
    }

    /// <summary>
    /// In from where the truck stands (back from a mission, or the base moved): one not already behind the base first
    /// drives round the outside of the camp on its own side.
    /// </summary>
    private GlobalPosition[] InboundFrom(ServerBase b, BaseModule m, GlobalPosition from)
    {
        GlobalPosition[] inbound = InboundRoute(b, m);
        // InboundRoute left the base's plots in plotScratch.
        OpsBaseLayout.Bounds(plotScratch, out float xl, out float xr, out float zr, out float zf);
        ToBase(b, from.x, from.z, out float fx, out float fz);
        if (fz < zr - 14f) return inbound;
        float ox = fx < 0f ? xl - 20f : xr + 20f;
        int extra = fz > zf ? 2 : 1;
        var route = new GlobalPosition[inbound.Length + extra];
        if (extra == 2) route[0] = World(b, ox, zf + 16f);
        route[extra - 1] = World(b, ox, zr - 16f);
        Array.Copy(inbound, 0, route, extra, inbound.Length);
        return route;
    }

    /// <summary>Off the pad onto the one-way ring road, out through the front gate, on to <paramref name="end"/>.</summary>
    private GlobalPosition[] OutRoute(ServerBase b, BaseModule m, GlobalPosition end)
    {
        Plots(b, plotScratch);
        OpsBaseLayout.OutboundWaypoints(plotScratch, m.Plot, waypointScratch);
        var route = new GlobalPosition[waypointScratch.Count + 1];
        for (int i = 0; i < waypointScratch.Count; i++)
            route[i] = World(b, waypointScratch[i].X, waypointScratch[i].Z);
        route[waypointScratch.Count] = end;
        return route;
    }

    private GlobalPosition[] LeaveRoute(ServerBase b, BaseModule m)
    {
        Plots(b, plotScratch);
        OpsBaseLayout.Exit(plotScratch, out float xx, out float xz);
        return OutRoute(b, m, World(b, xx, xz + LeaveDespawnM));
    }

    /// <summary>Drives a truck along its route. True when it has just stopped at the end of it.</summary>
    private bool StepTruck(ServerBase b, BaseModule m, BaseTruck t)
    {
        if (t.Parked || t.Route.Length == 0) return false;
        // Game 0.35: a hold the player orders from the map parks the truck where it is until the player lifts it.
        if (t.Unit != null && t.Unit.GetHoldOrderedByPlayer())
        {
            if (t.HeldAt <= 0f) t.HeldAt = WarState.GameTime;
            t.NeedRedrive = true;
            return false;
        }
        if (t.HeldAt > 0f)
        {
            float paused = WarState.GameTime - t.HeldAt;
            t.DueAt += paused;
            t.EtaGameTime += paused;
            t.HeldAt = 0f;
            if (t.NeedRedrive && t.StartAt == 0f)
            {
                t.NeedRedrive = false;
                GlobalPosition resumeStart = t.Unit.GlobalPosition();
                t.Progress.Begin(resumeStart.x, resumeStart.z, WarState.GameTime, Dist(resumeStart, t.Route[t.Leg]));
                DriveTo(t.Unit, t.Route[t.Leg], forceStop: true);
            }
        }
        if (t.StartAt > 0f)
        {
            if (WarState.GameTime < t.StartAt) return false;
            t.StartAt = 0f;
            GlobalPosition start = t.Unit.GlobalPosition();
            t.Progress.Begin(start.x, start.z, WarState.GameTime, Dist(start, t.Route[0]));
            DriveTo(t.Unit, t.Route[0]);
        }
        GlobalPosition at = t.Unit.GlobalPosition();
        bool last = t.Leg >= t.Route.Length - 1;
        GlobalPosition goal = t.Route[t.Leg];
        float d = Dist(at, goal);
        bool inbound = m.State == ModuleEnRoute && m.ReturnAt <= 0f && m.Sortie == null && !t.Leaving;
        OpsTruckStep progress = inbound && !t.Corrected
            ? t.Progress.Observe(at.x, at.z, WarState.GameTime, goal.x, goal.z, d, last ? 0f : WaypointM)
            : OpsTruckStep.Drive;
        if (progress == OpsTruckStep.Repath && WarState.GameTime < t.DueAt)
            DriveTo(t.Unit, goal, forceStop: true);
        if (!last)
        {
            if (d <= WaypointM || progress == OpsTruckStep.Advance || WaypointGone(t, d))
            {
                t.Leg++;
                t.Progress.Begin(at.x, at.z, WarState.GameTime, Dist(at, t.Route[t.Leg]));
                DriveTo(t.Unit, t.Route[t.Leg], forceStop: true);
            }
            else if (WarState.GameTime >= t.DueAt) return GiveUp(b, m, t);
            return false;
        }
        bool stopped = MathF.Abs(t.Unit.speed) < 1.2f;
        if (stopped && (d <= ParkM || WaypointGone(t, d))) return true;
        // Honour the 25s correction grace window before calling Place().
        if (t.Corrected && WarState.GameTime < t.DueAt) return false;
        if (WarState.GameTime >= t.DueAt) return GiveUp(b, m, t);
        return false;
    }

    /// <summary>A truck that never makes it: one going home is placed at its spot, any other stops where it is.</summary>
    private bool GiveUp(ServerBase b, BaseModule m, BaseTruck t)
    {
        if (t.Leaving || m.State == ModuleOut || m.Sortie != null) return true;
        return Place(b, m, t);
    }

    /// <summary>
    /// A truck that stopped at its plot parks if it stands on its pad; one that stopped crooked or short gets one
    /// more go, then is placed on the pad so no truck ever stands in the props.
    /// </summary>
    private bool TryPark(ServerBase b, BaseModule m, BaseTruck t)
    {
        GlobalPosition at = t.Unit.GlobalPosition();
        ToBase(b, at.x, at.z, out float x, out float z);
        OpsBaseLayout.TruckSpot(m.Plot, out float sx, out float sz, out float syaw);
        float yaw = t.Unit.transform.eulerAngles.y - b.Heading;
        float halfW = t.Def != null && t.Def.width > 0.5f ? t.Def.width * 0.5f : OpsBaseLayout.TruckHalfW;
        float halfL = t.Def != null && t.Def.length > 1f ? t.Def.length * 0.5f : OpsBaseLayout.TruckHalfL;
        if (OpsBaseLayout.FitsTruckPad(in m.Plot, x, z, yaw, halfW, halfL)) return true;
        if (!t.Corrected)
        {
            t.Corrected = true;
            t.DueAt = WarState.GameTime + 25f;
            float r = m.Plot.Yaw * Mathf.Deg2Rad;
            float shortBy = (sx - x) * Mathf.Sin(r) + (sz - z) * Mathf.Cos(r);
            OpsBaseLayout.DriveAim(in m.Plot, OpsBaseLayout.SecondGoAhead(shortBy), out float ax, out float az);
            DriveTo(t.Unit, World(b, ax, az), forceStop: true);
            return false;
        }
        if (WarState.GameTime < t.DueAt) return false;
        return Place(b, m, t);
    }

    // Fallback when a truck cannot reach or square up on its pad after the 25s correction grace window.
    private bool Place(ServerBase b, BaseModule m, BaseTruck t)
    {
        if (WarState.GameTime < t.RetryParkingAt) return false;
        FactionHQ hq = t.Unit.NetworkHQ;
        OpsBaseLayout.TruckSpot(m.Plot, out float sx, out float sz, out float syaw);
        GlobalPosition spot = World(b, sx, sz), at = t.Unit.GlobalPosition();
        if (spot.y <= Datum.LocalSeaY + 0.3f || Spawner.i == null || hq == null)
        {
            t.RetryParkingAt = t.DueAt = WarState.GameTime + 15f;
            return false;
        }
        int shortM = (int)Dist(at, spot);
        ToBase(b, at.x, at.z, out float ax, out float az);
        // Strip prior "_p<digits>" suffix so repeated fallbacks never grow unbounded names.
        string baseName = t.Unit.UniqueName ?? (TruckUniquePrefix + b.Side + "_" + b.Id + "_" + (int)m.Module);
        int pIdx = baseName.LastIndexOf("_p", StringComparison.Ordinal);
        if (pIdx > 0)
        {
            bool allDigits = pIdx + 2 < baseName.Length;
            for (int i = pIdx + 2; i < baseName.Length && allDigits; i++)
                if (baseName[i] < '0' || baseName[i] > '9') allDigits = false;
            if (allDigits) baseName = baseName.Substring(0, pIdx);
        }
        string name = baseName + "_p" + (++truckSerial);
        // The truck lost here left its wreck, which would throw the new one off the pad.
        List<Wreckage> wrecks = NetworkSceneSingleton<MissionManager>.i.listWrecks;
        for (int i = wrecks.Count - 1; i >= 0; i--)
            if (wrecks[i] != null && Dist(wrecks[i].transform.GlobalPosition(), spot) < 8f) wrecks[i].Disintegrate();
        GroundVehicle oldUnit = t.Unit;
        // Spawn replacement BEFORE destroying oldUnit so a transient spawn failure never loses the truck.
        GroundVehicle fresh = Spawner.i.SpawnVehicle(t.Def.unitPrefab, OnWheels(spot, t.Def), Quaternion.Euler(0f, b.Heading + syaw, 0f), Vector3.zero, hq, name, 1f, true, b.Player);
        if (fresh == null)
        {
            t.RetryParkingAt = t.DueAt = WarState.GameTime + 15f;
            logger?.LogWarning($"[Support.Ops] FOB #{b.Id} {OpsDoctrine.Def(m.Module).Name} parking failed: no replacement");
            return false;
        }
        OpsTruckDrivePatch.Unregister(oldUnit);
        DespawnServerUnit(oldUnit);
        TakeOrders(fresh);
        OpsTruckDrivePatch.Register(fresh);
        logger?.LogInfo($"[Support.Ops] {t.Def.jsonKey} for FOB #{b.Id} {OpsDoctrine.Def(m.Module).Name} {shortM} m off its pad (stopped at base {ax:0}, {az:0}, leg {t.Leg}): placed on it");
        t.Unit = fresh;
        t.Cover = 1f;
        t.Route = new[] { spot };
        t.Leg = 0;
        t.Corrected = false;
        t.RetryParkingAt = WarState.GameTime + 20f;
        return true;
    }

    private static void Despawn(BaseModule m)
    {
        if (m.Truck != null && m.Truck.Unit != null)
        {
            OpsTruckDrivePatch.Unregister(m.Truck.Unit);
            DespawnServerUnit(m.Truck.Unit);
        }
        m.Truck = null;
    }

    // ---------------------------------------------------------------- server step

    private readonly List<BaseTruck> leavingTrucks = new List<BaseTruck>(4);

    /// <summary>Whether a module's truck stands on its plot: a player can take the wheel and leave the walls behind.</summary>
    private static bool OnPad(ServerBase b, BaseModule m)
    {
        if (m.State != ModuleStanding || m.Truck == null || m.Truck.Unit == null) return false;
        GlobalPosition at = m.Truck.Unit.GlobalPosition();
        ToBase(b, at.x, at.z, out float x, out float z);
        x -= m.Plot.X;
        z -= m.Plot.Z;
        return x * x + z * z < ParkM * ParkM;
    }

    private static void TakeCover(BaseTruck t, float cover)
    {
        if (t.Cover == cover || t.Unit.partLookup == null) return;
        for (int i = 0; i < t.Unit.partLookup.Count; i++)
        {
            UnitPart part = t.Unit.partLookup[i];
            if (part != null && part.armorProperties != null) part.armorProperties.blastTolerance *= Gain(part, cover) / Gain(part, t.Cover);
        }
        t.Cover = cover;

        // Heavy armour takes little of a direct hit already: with all of the cover on top it would survive one.
        static float Gain(UnitPart part, float cover) => MathF.Min(cover, 4000f / part.armorProperties.blastArmor);
    }

    /// <summary>Moves every base's trucks on, runs sorties, and keeps each base's OPS sites current.</summary>
    private bool StepBases(float now, float gameTime)
    {
        bool dirty = false;
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            Player player = FindPlayer(b.Side, b.Owner);
            if (player != null && !ReferenceEquals(player, b.Player))
            {
                // The owner came back as a new player object: hand them their units again.
                b.Player = player;
                for (int k = 0; k < b.Modules.Count; k++)
                {
                    BaseTruck truck = b.Modules[k].Truck;
                    if (truck != null) Credit(truck.Unit, player);
                }
                for (int k = 0; k < b.Defenders.Count; k++) Credit(b.Defenders[k].Unit, player);
            }
            bool anyEnRoute = false;
            float cover = gameTime < b.ShockUntil ? 1f : PadCover[Math.Min(DoctrineState(b).Fortify, (byte)3)];
            for (int k = 0; k < b.Modules.Count; k++)
            {
                BaseModule m = b.Modules[k];
                if (m.State == ModuleLost) continue;
                BaseTruck t = m.Truck;
                if (t == null || t.Unit == null || t.Unit.disabled)
                {
                    LoseModule(b, m);
                    dirty = true;
                    continue;
                }
                TakeCover(t, OnPad(b, m) ? cover : 1f);
                if (t.Leaving) continue;
                bool arrived = StepTruck(b, m, t);
                if (m.Truck == null) { LoseModule(b, m); dirty = true; continue; }
                if (m.State == ModuleEnRoute)
                {
                    anyEnRoute = true;
                    if (arrived && TryPark(b, m, m.Truck))
                    {
                        bool returning = m.ReturnAt > 0f;
                        m.Truck.Parked = true;
                        m.State = ModuleStanding;
                        m.ReturnAt = 0f;
                        dirty = true;
                        logger?.LogInfo($"[Support.Ops] FOB #{b.Id} {OpsDoctrine.Def(m.Module).Name} up");
                        if (!returning && !b.Moving) NotifyOwner(b, HudTone.Ready, $"{OpsDoctrine.Def(m.Module).Name} up at the FOB");
                    }
                    else if (m.Truck == null) { LoseModule(b, m); dirty = true; }
                }
                else if (m.State == ModuleOut)
                {
                    if (m.Sortie != null && (arrived || m.Truck.Parked))
                    {
                        m.Truck.Parked = true;
                        Fire(b, m, now, gameTime);
                        dirty = true;
                    }
                    else if (m.Sortie == null && m.Truck.Parked && gameTime >= m.ReturnAt)
                    {
                        m.State = ModuleEnRoute;
                        Route(m.Truck, InboundFrom(b, m, m.Truck.Unit.GlobalPosition()));
                        dirty = true;
                    }
                    else if (arrived) m.Truck.Parked = true;
                    else if (m.Sortie != null && TimeSortie(b, m, gameTime)) dirty = true;
                }
            }
            if (b.Moving && !anyEnRoute)
            {
                b.Moving = false;
                dirty = true;
                if (b.Modules.Exists(m => m.State != ModuleLost)) // every truck may have died on the way
                    NotifyOwner(b, HudTone.Ready, "FOB set up at " + ResolveZoneName(b.ZoneId));
            }
            if (SyncBaseSites(b, now, gameTime)) dirty = true;
            if (SyncBaseDefenders(b)) dirty = true;
            if (StepBastionRepair(b, gameTime)) dirty = true;
        }
        if (StepCookoffs(Time.time)) dirty = true;
        for (int i = leavingTrucks.Count - 1; i >= 0; i--)
        {
            BaseTruck t = leavingTrucks[i];
            if (t.Unit == null || t.Unit.disabled || t.Parked || WarState.GameTime >= t.DueAt)
            {
                if (t.Unit != null) OpsTruckDrivePatch.Unregister(t.Unit);
                DespawnServerUnit(t.Unit);
                leavingTrucks.RemoveAt(i);
                continue;
            }
            float d = Dist(t.Unit.GlobalPosition(), t.Route[t.Leg]);
            if (d > WaypointM && !WaypointGone(t, d)) continue;
            if (t.Leg >= t.Route.Length - 1) t.Parked = true;
            else DriveTo(t.Unit, t.Route[++t.Leg]);
        }
        return dirty;
    }

    private void LoseModule(ServerBase b, BaseModule m)
    {
        if (m.Truck != null && m.Truck.Leaving) return;
        bool wasUp = m.State == ModuleStanding || m.State == ModuleOut;
        if (m.Sortie != null)
        {
            RefundPendingSortie(b, m, "truck destroyed");
            ServerSite site = b.Sites[(int)m.Sortie.Def.RequiredSite];
            if (site != null) { site.Record.HasActiveAction = false; site.Record.ActiveActionLabel = string.Empty; site.Record.Stage = 0; }
            m.Sortie = null;
        }
        if (m.Truck != null && m.Truck.Unit != null) OpsTruckDrivePatch.Unregister(m.Truck.Unit);
        m.State = ModuleLost;
        m.LostAt = Time.unscaledTime;
        m.ReturnAt = 0f;
        m.Truck = null;
        RemoveDefendersForModule(b, m.Module);
        string name = OpsDoctrine.Def(m.Module).Name;
        if (wasUp)
        {
            OpsBaseLayout.CargoSpot(in m.Plot, out float rx, out float rz);
            GlobalPosition ruinSpot = World(b, rx, rz);
            WorldFireService.TryIgnite(ruinSpot);
            if (IsVolatileModule(m.Module) && pendingCookoffs.Count < 8)
            {
                pendingCookoffs.Add(new PendingCookoff
                {
                    BaseId = b.Id,
                    Pos = ruinSpot,
                    DueAt = Time.time + CookoffDelayS,
                    Yield = m.Module == OpsModule.LaunchComplex || m.Module == OpsModule.LogisticsHub ? 95f : 55f,
                });
            }
        }
        bool anyStanding = false;
        for (int i = 0; i < b.Modules.Count; i++)
            if (b.Modules[i].State != ModuleLost) { anyStanding = true; break; }
        if (!anyStanding)
        {
            string zoneName = ResolveZoneName(b.ZoneId);
            NotifyOwner(b, HudTone.Warning, $"FOB at {zoneName} neutralized, all modules destroyed");
            byte otherSide = b.Side == 1 ? (byte)2 : (byte)1;
            Notify(otherSide, HudTone.Ready, $"Enemy FOB near {zoneName} neutralized");
            TellJoined(otherSide, HudTone.Ready, $"Enemy FOB near {zoneName} neutralized", chime: false);
        }
        else if (m.Module == OpsModule.CommandPost && wasUp)
        {
            NotifyOwner(b, HudTone.Warning, "COMMAND POST destroyed at the FOB, core command and defenses degraded");
        }
        else
        {
            NotifyOwner(b, HudTone.Warning, wasUp ? $"{name} destroyed at the FOB. Rebuild it from OPS" : $"{name} truck lost on the road");
        }
        logger?.LogInfo($"[Support.Ops] Side-{b.Side} FOB #{b.Id} lost its {name}");
    }

    /// <summary>From a truck's loss to its fuel and ammunition going up; the base visual shows it on every machine.</summary>
    internal const float CookoffDelayS = 1.55f;

    internal static bool IsVolatileModule(OpsModule module) => module is
        OpsModule.LogisticsHub or OpsModule.Battery or OpsModule.FireDirection or OpsModule.PrecisionCell or
        OpsModule.LaunchComplex or OpsModule.HardenedBastion or OpsModule.AirCell;

    internal void OnExplosiveImpact(GlobalPosition at, float yield, PersistentID dealer) => DamageFobs(at, yield, dealer, opsRound: false, minFortify: 0);

    /// <summary>
    /// Host: what one explosion does to the FOBs it reaches, softened by their Fortification: field works, standing trucks
    /// and, for an OPS round, defenders. An OPS round spares these units in its own blast (see <see cref="FobBlastScale"/>).
    /// </summary>
    internal void DamageFobs(GlobalPosition at, float yield, PersistentID dealer, bool opsRound, byte minFortify)
    {
        if (!GameAccess.IsServer() || yield < 10f || serverBases.Count == 0) return;
        float now = Time.unscaledTime;
        bool anyChange = false, nuclear = !opsRound && yield >= 10000f;
        // Field works stop no nuclear shock front. The game sends it out at 340 m/s to 13 times the cube root of the yield.
        float front = nuclear ? MathF.Cbrt(yield) * 13f : 0f;

        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            if (b.Modules.Count == 0) continue;
            float ddx = at.x - b.X, ddz = at.z - b.Z;
            if (ddx * ddx + ddz * ddz < front * front)
            {
                b.ShockUntil = MathF.Max(b.ShockUntil, WarState.GameTime + front / 340f + 1.5f); // the war clock's own step
                foreach (BaseModule m in b.Modules)
                    if (m.Truck != null && m.Truck.Unit != null) TakeCover(m.Truck, 1f);
            }
            if (b.Moving || ddx * ddx + ddz * ddz > 145f * 145f) continue;
            OpsDoctrineState state = DoctrineState(b);
            byte fort = state.Fortify;
            if (fort < minFortify) continue;

            ToBase(b, at.x, at.z, out float bx, out float bz);

            // Ignore Nuclear Option's own secondary vehicle-death detonation right on a module that just died:
            // StepCookoffs already models controlled localized fuel/ammo cook-offs without wiping the entire fortified base.
            if (!nuclear && !opsRound)
            {
                bool selfDeathBlast = false;
                for (int k = 0; k < b.Modules.Count; k++)
                {
                    BaseModule lm = b.Modules[k];
                    if (lm.State != ModuleLost || now - lm.LostAt > 3.0f) continue;
                    OpsBaseLayout.CargoSpot(in lm.Plot, out float lcx, out float lcz);
                    float dxm = bx - lm.Plot.X, dzm = bz - lm.Plot.Z;
                    float dxc = bx - lcx, dzc = bz - lcz;
                    if (dxm * dxm + dzm * dzm <= 12f * 12f || dxc * dxc + dzc * dzc <= 12f * 12f) { selfDeathBlast = true; break; }
                }
                if (selfDeathBlast) continue;
            }

            float mit = nuclear ? 1.00f : fort switch { 0 => 1.00f, 1 => 0.85f, 2 => 0.65f, _ => 0.45f };
            float blastR = nuclear ? 140f : fort switch
            {
                0 => Mathf.Clamp(8f + MathF.Cbrt(yield) * 2.8f, 10f, 34f),
                1 => Mathf.Clamp(8f + MathF.Cbrt(yield) * 2.3f, 10f, 26f),
                2 => Mathf.Clamp(7f + MathF.Cbrt(yield) * 1.9f, 9f, 20f),
                _ => Mathf.Clamp(7f + MathF.Cbrt(yield) * 1.6f, 9f, 17f),
            };
            float fullDmg = nuclear ? 200f : MathF.Min(180f, MathF.Sqrt(yield) * 7.8f);

            // 1. Localized field-work slot damage on heavy hits near active work seats (bits 0..11).
            if (fort >= 1 && yield >= 35f)
            {
                Plots(b, plotScratch);
                OpsBaseLayout.WorkSlots(plotScratch, fort, state.Security, b.Seed, workSlotScratch);
                float hitReach = nuclear ? 140f : Mathf.Clamp(8f + MathF.Cbrt(yield) * 2.4f, 10f, 22f);
                bool damagedNow = false;
                for (int s = 0; s < workSlotScratch.Count; s++)
                {
                    int bit = workSlotScratch[s].SlotId;
                    if (bit < 0 || bit >= OpsBaseLayout.WorkSlotCount || ((b.BreachedMask >> bit) & 1) != 0) continue;
                    float dx = bx - workSlotScratch[s].X, dz = bz - workSlotScratch[s].Z;
                    if (dx * dx + dz * dz <= hitReach * hitReach && yield * mit >= 30f)
                    {
                        b.BreachedMask |= (ushort)(1 << bit);
                        damagedNow = true;
                        anyChange = true;
                    }
                }
                if (damagedNow && now - b.LastRaidWarnAt >= 12f)
                {
                    b.LastRaidWarnAt = now;
                    NotifyOwner(b, HudTone.Warning, "FOB field works damaged. Reinforce from OPS to restore");
                }
            }

            // 2. Blast on the standing plots, taken by each module's truck.
            for (int k = 0; k < b.Modules.Count; k++)
            {
                BaseModule m = b.Modules[k];
                if (!OnPad(b, m) || m.Truck.Unit.disabled) continue;
                OpsBaseLayout.CargoSpot(in m.Plot, out float px, out float pz);
                float pd = MathF.Sqrt((bx - px) * (bx - px) + (bz - pz) * (bz - pz));
                float td = MathF.Sqrt((bx - m.Plot.X) * (bx - m.Plot.X) + (bz - m.Plot.Z) * (bz - m.Plot.Z));
                if (!Reaches(MathF.Min(pd, td), blastR, out float dmg)) continue;
                ApplyBlastDamageToUnit(m.Truck.Unit, dmg, dealer);
                if (now - b.LastRaidWarnAt >= 12f)
                {
                    b.LastRaidWarnAt = now;
                    NotifyOwner(b, HudTone.Warning, $"FOB under enemy bombardment near {ResolveZoneName(b.ZoneId)}");
                }
                if (m.Truck.Unit.disabled)
                {
                    LoseModule(b, m);
                    anyChange = true;
                }
            }

            // 3. The perimeter: other explosions already reach these units through the game's own blast.
            if (!opsRound) continue;
            for (int k = 0; k < b.Defenders.Count; k++)
            {
                Unit defUnit = b.Defenders[k].Unit;
                if (defUnit != null && !defUnit.disabled && Reaches(Dist(defUnit.GlobalPosition(), at), blastR * 1.4f, out float dmg))
                    ApplyBlastDamageToUnit(defUnit, dmg, dealer);
            }

            // Walls stop splash, not a round that lands on the truck itself.
            bool Reaches(float d, float radius, out float dmg)
            {
                dmg = nuclear || opsRound && d < 8f ? fullDmg : fullDmg * (1f - d / (radius * 0.95f)) * mit;
                return d <= radius * 0.9f && dmg >= 6f;
            }
        }

        if (anyChange) dirtyFlag = true;
    }

    private bool StepCookoffs(float now)
    {
        if (pendingCookoffs.Count == 0) return false;
        bool changed = false;
        for (int i = pendingCookoffs.Count - 1; i >= 0; i--)
        {
            PendingCookoff c = pendingCookoffs[i];
            if (now < c.DueAt) continue;
            pendingCookoffs.RemoveAt(i);
            WorldFireService.TryIgnite(c.Pos);

            // Localized collateral splash to adjacent parked units/defenders from secondary ammo/fuel cook-off;
            // Fortify L2+ HESCO field works tighten the splash radius and halve spillover damage.
            for (int bIdx = 0; bIdx < serverBases.Count; bIdx++)
            {
                ServerBase b = serverBases[bIdx];
                if (b.Id != c.BaseId) continue;
                byte fort = DoctrineState(b).Fortify;
                float cookR = fort >= 2 ? 12f : 18f;
                float cookScale = fort >= 2 ? 0.5f : 1f;
                for (int k = 0; k < b.Modules.Count; k++)
                {
                    BaseModule m = b.Modules[k];
                    if (m.State != ModuleStanding || m.Truck == null || m.Truck.Unit == null || m.Truck.Unit.disabled) continue;
                    float dist = Dist(m.Truck.Unit.GlobalPosition(), c.Pos);
                    if (dist < cookR)
                    {
                        ApplyBlastDamageToUnit(m.Truck.Unit, (1f - dist / cookR) * 32f * cookScale);
                        if (m.Truck.Unit.disabled) { LoseModule(b, m); changed = true; }
                    }
                }
                for (int k = 0; k < b.Defenders.Count; k++)
                {
                    Unit u = b.Defenders[k].Unit;
                    if (u == null || u.disabled) continue;
                    float dist = Dist(u.GlobalPosition(), c.Pos);
                    if (dist < cookR) ApplyBlastDamageToUnit(u, (1f - dist / cookR) * 28f * cookScale);
                }
            }
        }
        return changed;
    }

    private static void ApplyBlastDamageToUnit(Unit unit, float damage) =>
        ApplyBlastDamageToUnit(unit, damage, PersistentID.None);

    private static void ApplyBlastDamageToUnit(Unit unit, float damage, PersistentID dealerId)
    {
        if (unit == null || unit.disabled) return;
        if (damage >= 135f)
        {
            if (dealerId.IsValid) unit.RecordDamage(dealerId, damage);
            unit.DisableUnit();
            if (dealerId.IsValid) unit.ReportKilled();
            return;
        }
        if (unit.damageables == null) return;
        for (int i = 0; i < unit.damageables.Count; i++)
        {
            if (unit.damageables[i].Removed) continue;
            if (unit.damageables[i].Damageable is UnitPart part && part != null && part.hitPoints > 0f)
                part.TakeDamage(damage * 0.5f, damage * 2.5f, 1f, damage * 0.6f, damage * 0.45f, dealerId);
        }
    }

    private static int PopCount(ushort mask)
    {
        int n = 0;
        while (mask != 0) { n += mask & 1; mask >>= 1; }
        return n;
    }

    /// <summary>
    /// The base's OPS sites follow its modules: a site stands while the family's first module does, its tier is
    /// how many of the family's levels stand in a row, and it acts through that first module's truck.
    /// </summary>
    private bool SyncBaseSites(ServerBase b, float now, float gameTime)
    {
        bool changed = false;
        for (int kind = 0; kind < b.Sites.Length; kind++)
        {
            ServerSite ss = b.Sites[kind];
            if (ss == null) continue;
            OpsSiteRecord rec = ss.Record;
            BaseModule anchor = FindModule(b, AnchorOf((WarOpsSiteKind)kind));
            bool inFlight = rec.Family == WarOpsFamily.Fires && rec.HasActiveAction && rec.Stage == 0;
            if (anchor == null)
            {
                if (inFlight) // packed up: its last mission still ends with its report
                {
                    changed |= rec.Alive;
                    rec.Alive = false;
                    continue;
                }
                RetireSite(b, kind);
                changed = true;
                continue;
            }
            bool alive = anchor.State != ModuleLost;
            if (rec.Alive && !alive)
            {
                HandleSiteDestroyed(ss, now, gameTime);
                changed = true;
            }
            else if (!rec.Alive && alive)
            {
                rec.Alive = true;
                changed = true;
            }
            if (!alive)
            {
                if (!rec.HasActiveAction) ss.Unit = null; // its rounds still in the air report their kills under it
                continue;
            }

            byte tier = StandingLevel(b, rec.Family);
            bool supplying = false;
            float until = 0f;
            for (int k = 0; k < b.Modules.Count; k++)
            {
                BaseModule m = b.Modules[k];
                ref readonly OpsModuleDef d = ref OpsDoctrine.Def(m.Module);
                if (!d.IsOpsBranch || d.Family != rec.Family || m.State != ModuleEnRoute || m.ReturnAt > 0f || m.Truck == null) continue;
                supplying = true;
                if (m.Truck.EtaGameTime > until) until = m.Truck.EtaGameTime;
            }
            byte phase = b.Moving ? WarOpsSiteView.PhaseMoving : supplying ? WarOpsSiteView.PhaseSupply : WarOpsSiteView.PhaseReady;
            if (tier != rec.Tier || phase != rec.Phase) changed = true;
            rec.Tier = tier;
            rec.Phase = phase;
            rec.PhaseUntil = phase == WarOpsSiteView.PhaseReady ? 0f : until;
            Unit unit = anchor.Truck != null ? anchor.Truck.Unit : null;
            bool here = unit != null && !unit.disabled;
            if (here) rec.Health01 = ComputeHealth01(unit);
            if (inFlight && !ReferenceEquals(ss.Unit, unit)) continue; // rebuilt: the mission stays with the gun that fired it
            ss.Unit = unit;
            GlobalPosition p = here ? unit.GlobalPosition() : new GlobalPosition(b.X, 0f, b.Z);
            rec.X = p.x;
            rec.Z = p.z;
        }
        return changed;
    }

    /// <summary>A dismantled or left-behind branch takes its site with it, quietly: nothing was destroyed.</summary>
    private void RetireSite(ServerBase b, int kind)
    {
        BaseModule anchor = FindModule(b, AnchorOf((WarOpsSiteKind)kind));
        if (anchor != null && anchor.Sortie != null)
        {
            RefundPendingSortie(b, anchor, "site retired");
            anchor.Sortie = null;
        }
        ServerSite ss = b.Sites[kind];
        b.Sites[kind] = null;
        OpsSiteRecord rec = ss.Record;
        bool wasAlive = rec.Alive;
        rec.Alive = false;
        rec.HasActiveAction = false;
        WarState.RemoveEffectsBySource(SourceIdFor(rec));
        if (wasAlive) GetHandler(rec.Family)?.OnSiteDestroyed(rec.Id); // handlers look the site up: it leaves the lists after
        serverSites.Remove(ss);
        domainSites.Remove(rec);
    }

    /// <summary>Creates the base's OPS site for each family it has started.</summary>
    private void EnsureSites(ServerBase b)
    {
        for (int kind = 0; kind < b.Sites.Length; kind++)
        {
            if (kind == (int)WarOpsSiteKind.Satellite || b.Sites[kind] != null) continue;
            if (FindModule(b, AnchorOf((WarOpsSiteKind)kind)) == null) continue;
            OpsSiteRecord rec = RegisterSite(b.Side, (WarOpsSiteKind)kind, b.ZoneId, null, b.X, b.Z, tracksUnit: false);
            rec.BaseId = b.Id;
            rec.Tier = 0;
            rec.Phase = WarOpsSiteView.PhaseSupply;
            ServerSite ss = FindServerSite(rec.Id);
            ss.Base = b;
            b.Sites[kind] = ss;
        }
    }

    internal static OpsModule AnchorOf(WarOpsSiteKind kind) => kind switch
    {
        WarOpsSiteKind.Artillery => OpsModule.Battery,
        WarOpsSiteKind.LaunchPad => OpsModule.GroundStation,
        WarOpsSiteKind.EwTruck => OpsModule.EwDetachment,
        WarOpsSiteKind.DataCenter => OpsModule.NetworkCell,
        WarOpsSiteKind.SofCamp => OpsModule.TeamHide,
        _ => OpsModule.CommandPost,
    };

    /// <summary>Trucks that leave the base to work: the battery and the EW detachment.</summary>
    private static bool Sorties(WarOpsSiteKind kind) => kind == WarOpsSiteKind.Artillery || kind == WarOpsSiteKind.EwTruck;

    // ---------------------------------------------------------------- sorties

    /// <summary>
    /// Sends the site's truck out of the base to fire on the target; OP is debited upfront on acceptance and
    /// refunded if the truck/sortie is aborted before firing. A truck already out and idle fires from where it stands;
    /// one heading home turns straight round.
    /// </summary>
    private static bool CanStartSortie(ServerSite ss, in OpsActionDef def)
    {
        if (ss == null || ss.Base == null) return false;
        BaseModule m = FindModule(ss.Base, AnchorOf(def.RequiredSite));
        if (m == null || m.Truck == null || m.Truck.Unit == null || m.Truck.Unit.disabled) return false;
        if (m.State == ModuleEnRoute && !m.Truck.Parked && m.ReturnAt <= 0f) return false;
        return true;
    }

    private WarOpsResult StartSortie(ServerSite ss, in OpsActionDef def, ulong owner, float effectiveOpCost, int zoneId, int linkId, int unitId,
        float tx, float tz, float radiusM, string targetName, bool isAi)
    {
        ServerBase b = ss.Base;
        BaseModule m = FindModule(b, AnchorOf(def.RequiredSite));
        if (m == null || m.Truck == null || m.Truck.Unit == null || m.Truck.Unit.disabled) return new WarOpsResult(false, $"{def.Label} unavailable. Truck lost");
        if (m.State == ModuleEnRoute && !m.Truck.Parked && m.ReturnAt <= 0f) return new WarOpsResult(false, $"{def.Label} unavailable. Truck still on the road");
        bool homeward = m.State == ModuleEnRoute && m.ReturnAt > 0f;

        if (!TrySpendOp(b.Side, owner, effectiveOpCost, out float spentOp, out string opFail))
            return new WarOpsResult(false, opFail);

        m.Sortie = new Sortie
        {
            Def = def, ZoneId = zoneId, LinkId = linkId, UnitId = unitId, X = tx, Z = tz, RadiusM = radiusM,
            TargetName = targetName, IsAi = isAi, PendingOpCost = spentOp, PendingOpOwner = owner,
        };
        bool idleOut = m.State == ModuleOut && m.Truck.Parked;
        m.State = ModuleOut;
        float gameTime = WarState.GameTime;
        OpsSiteRecord rec = ss.Record;
        rec.HasActiveAction = true;
        rec.ActiveAction = def.ActionId;
        rec.Mode = def.Mode;
        rec.ActiveFrom = gameTime;
        rec.ActiveActionLabel = def.Label;
        rec.ActiveTargetZoneId = zoneId;
        rec.ActiveTargetX = tx;
        rec.ActiveTargetZ = tz;
        rec.ActiveTargetRadiusM = radiusM;
        rec.TargetUnit = 0;
        rec.Kills = 0;
        rec.Stage = 1;
        string truck = def.RequiredSite == WarOpsSiteKind.Artillery ? "Battery" : "EW truck";
        if (idleOut)
        {
            rec.EffectAt = gameTime + OpsOrders.FlightSeconds(def.ActionId, Dist(m.Truck.Unit.GlobalPosition(), new GlobalPosition(tx, 0f, tz)));
            rec.ActiveUntilGameTime = rec.EffectAt + def.DurationS;
            return new WarOpsResult(true, $"{truck} laying on {targetName}");
        }
        GlobalPosition firePoint = FirePoint(b, tx, tz);
        Route(m.Truck, homeward ? new[] { firePoint } : OutRoute(b, m, firePoint));
        m.ReturnAt = 0f;
        rec.EffectAt = 0f;
        TimeSortie(b, m, gameTime);
        return new WarOpsResult(true, $"{truck} rolling out to {targetName} ({(int)MathF.Ceiling(m.Truck.EtaGameTime - gameTime)}s to its firing point)");
    }

    /// <summary>
    /// Sets when the mission of a truck on the road takes effect and ends, by the way it still has to go: a late truck's
    /// mission stays open until it has fired. True when the time moved by enough to tell the clients.
    /// </summary>
    private static bool TimeSortie(ServerBase b, BaseModule m, float gameTime)
    {
        Sortie s = m.Sortie;
        OpsSiteRecord rec = b.Sites[(int)s.Def.RequiredSite]?.Record;
        if (rec == null) return false;
        GlobalPosition firePoint = m.Truck.Route[m.Truck.Route.Length - 1];
        float effectAt = gameTime + DriveSeconds(m.Truck) + OpsOrders.FlightSeconds(s.Def.ActionId, Dist(firePoint, new GlobalPosition(s.X, 0f, s.Z)));
        if (MathF.Abs(effectAt - rec.EffectAt) < 3f) return false;
        rec.EffectAt = effectAt;
        rec.ActiveUntilGameTime = effectAt + s.Def.DurationS;
        return true;
    }

    private float RefundPendingSortie(ServerBase b, BaseModule m, string reason)
    {
        if (b == null || m == null || m.Sortie == null) return 0f;
        return RefundSortieOp(b, m.Sortie, reason, notifyLocal: true);
    }

    private float RefundSortieOp(ServerBase b, Sortie s, string reason, bool notifyLocal)
    {
        if (b == null || s == null) return 0f;
        float pending = s.PendingOpCost;
        ulong opOwner = s.PendingOpOwner;
        s.PendingOpCost = 0f;
        if (pending <= 0f) return 0f;
        float refunded = RefundOp(b.Side, opOwner, pending);
        if (refunded > 0f)
        {
            string opStr = OpsEconomy.FormatOp(refunded);
            logger?.LogInfo($"[Support.Ops] Side-{b.Side} refunded {opStr} for aborted {s.Def.Label} ({reason})");
            if (notifyLocal && !s.IsAi)
                NotifyPlayer(b.Side, opOwner, HudTone.Info, $"{s.Def.Label} aborted ({reason}) · {opStr} refunded");
        }
        return refunded;
    }

    /// <summary>Open ground a short drive past the front gate, towards the target.</summary>
    private GlobalPosition FirePoint(ServerBase b, float tx, float tz)
    {
        Plots(b, plotScratch);
        OpsBaseLayout.Exit(plotScratch, out float ex, out float ez);
        GlobalPosition exit = World(b, ex, ez);
        float dx = tx - exit.x, dz = tz - exit.z, n = MathF.Sqrt(dx * dx + dz * dz);
        if (n < 1f) { dx = 0f; dz = 1f; n = 1f; }
        float px = exit.x + dx / n * SortieOutM, pz = exit.z + dz / n * SortieOutM;
        return TryFindSpawnSpot(px, pz, out GlobalPosition spot, 0f, 60f) ? spot : exit;
    }

    private void Fire(ServerBase b, BaseModule m, float now, float gameTime)
    {
        Sortie s = m.Sortie;
        m.Sortie = null;
        ServerSite ss = b.Sites[(int)s.Def.RequiredSite];
        if (ss == null)
        {
            RefundSortieOp(b, s, "site unavailable", notifyLocal: true);
            return;
        }
        OpsSiteRecord site = ss.Record;
        Unit unit = m.Truck.Unit;
        var ctx = new OpsActionContext(this, b.Side, FindHqForSide(b.Side), s.Def, site, unit, s.ZoneId, s.LinkId, s.UnitId,
            s.X, s.Z, s.RadiusM, s.TargetName, gameTime, now, s.IsAi, SourceIdFor(site));
        IOpsFamilyHandler handler = GetHandler(s.Def.Family);
        string sentence = string.Empty;
        site.Stage = 0;
        site.ActiveFrom = site.EffectAt = site.ActiveUntilGameTime = gameTime; // the estimates made on departure end here
        bool ok = handler != null ? handler.TryExecute(ctx, out sentence) : ApplyDefault(ctx, out sentence);
        if (!ok)
        {
            float refunded = RefundSortieOp(b, s, "execution failed", notifyLocal: false);
            site.HasActiveAction = false;
            site.ActiveActionLabel = string.Empty;
            m.ReturnAt = gameTime;
            if (s.IsAi) RestRefusedSite(site, gameTime);
            string baseMsg = string.IsNullOrEmpty(sentence) ? $"{s.Def.Label} failed on {s.TargetName}" : sentence;
            string fullMsg = refunded > 0f ? $"{baseMsg} · {OpsEconomy.FormatOp(refunded)} refunded" : baseMsg;
            if (b.Side == WarState.LocalSide) BroadcastFeedback(b.Side, s.ZoneId, null, fullMsg, s.IsAi, HudTone.Caution);
            if (b.Owner != LocalOwner()) NotifyOwner(b, HudTone.Caution, fullMsg);
            TellJoined(b.Side, HudTone.Caution, fullMsg, b.Owner);
            return;
        }
        s.PendingOpCost = 0f;
        OpsDoctrineState state = DoctrineState(b);
        site.ActiveUntilGameTime = MathF.Max(gameTime + s.Def.DurationS, site.ActiveUntilGameTime);
        site.CooldownUntilGameTime = gameTime + s.Def.CooldownS * OpsDoctrine.CooldownFactor(state);
        m.ReturnAt = site.ActiveUntilGameTime + SortieLingerS;
        RebuildActiveJams(gameTime);
        bool gaveAway = s.Def.Family == WarOpsFamily.Fires || s.Def.ActionId == WarOpsActionId.JamRadar;
        BroadcastFeedback(b.Side, s.ZoneId, OpsDefinitions.SiteLabel(site.Kind), sentence, s.IsAi, HudTone.Ready, gaveAway ? site : null);
        if (b.Owner != LocalOwner()) NotifyOwner(b, HudTone.Ready, sentence);
        TellJoined(b.Side, HudTone.Ready, sentence, b.Owner);
        logger?.LogInfo($"[Support.Ops] Side {b.Side} FOB #{b.Id} {s.Def.Label} on {s.TargetName} from its firing point");
    }

    private static bool ApplyDefault(in OpsActionContext ctx, out string sentence)
    {
        ApplyDefaultZoneEffect(ctx);
        sentence = $"{ctx.Def.Label} active on {ctx.TargetName} ({(int)MathF.Round(ctx.Def.DurationS)}s)";
        return true;
    }

    // ---------------------------------------------------------------- AI commanders

    /// <summary>
    /// A side without players gets an AI-run base, grown one module at a time along the side's doctrine while faction
    /// treasury keeps its reserve (<see cref="OpsEconomy.AiTreasuryReserveM"/>); lost modules are rebuilt first.
    /// </summary>
    private bool GrowAiBases(float now)
    {
        if (now < nextAiGrowAt) return false;
        // A side has no players until the host has picked one, and the AI must not found a FOB for that side.
        // shortcut: a spectating host gets no AI FOBs either; tell the two apart if spectator hosting is ever played.
        if (!GameManager.IsHeadless && WarState.LocalSide == 0) return false;
        nextAiGrowAt = now + AiGrowEveryS;
        bool changed = false;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        if (zones == null) return false;
        int doneMask = 0;
        bool surveyedThisTick = false;
        for (int i = 0; i < zones.Count; i++)
        {
            byte side = zones[i].Owner;
            if (side == 0 || side >= 32 || (doneMask & (1 << side)) != 0) continue;
            doneMask |= 1 << side;
            FactionHQ hq = FindHqForSide(side);
            if (hq == null || hq.GetPlayers(false).Count > 0) continue;
            ServerBase b = FindBase(side, PlayerIdentity.None);
            if (b == null)
            {
                if (surveyedThisTick) continue;
                if (aiFoundRetryAt.TryGetValue(side, out float retryAt) && now < retryAt) continue;
                if (IsBypassActive || OpsEconomy.CanAiSpendFunds(hq.factionFunds, OpsEconomy.FoundCost))
                {
                    surveyedThisTick = true;
                    if (TryFoundBase(side, PlayerIdentity.None, "AI COMMAND", 0f, 0f, out _)) changed = true;
                    // A failed site survey is costly; refusals while the forest index still loads are not held against the side.
                    else if (ForestIndex.SharedCurrent || Time.timeSinceLevelLoad >= 30f) aiFoundRetryAt[side] = now + AiFoundRetryS;
                }
                continue;
            }
            if (b.Moving) continue;
            // Nothing is bought on lost ground; a base with nothing left standing there goes, to be founded again.
            if (OpsPlanner.EnemyHeld(zones, side, b.X, b.Z))
            {
                // A truck out on a mission or driving home still counts: only one not yet built does not.
                bool anyStandingOrReturning = false;
                for (int m = 0; m < b.Modules.Count; m++)
                {
                    BaseModule bm = b.Modules[m];
                    if (bm.State != ModuleLost && (bm.State != ModuleEnRoute || bm.ReturnAt > 0f))
                    {
                        anyStandingOrReturning = true;
                        break;
                    }
                }
                if (!anyStandingOrReturning) { AbandonAiBase(b); changed = true; }
                continue;
            }
            bool busy = false;
            BaseModule lost = null;
            for (int k = 0; k < b.Modules.Count; k++)
            {
                if (b.Modules[k].State == ModuleEnRoute && b.Modules[k].ReturnAt <= 0f) busy = true;
                if (b.Modules[k].State == ModuleLost && lost == null) lost = b.Modules[k];
            }
            if (busy) continue;
            int deadDefs = 0;
            for (int k = 0; k < b.Defenders.Count; k++)
                if (!b.Defenders[k].Skipped && (b.Defenders[k].Unit == null || b.Defenders[k].Unit.disabled)) deadDefs++;
            if ((deadDefs > 0 || b.BreachedMask != 0) &&
                (IsBypassActive || OpsEconomy.CanAiSpendFunds(hq.factionFunds, OpsEconomy.ReinforceCost)))
            {
                if (TryReinforceDefenses(b, out _)) { changed = true; continue; }
            }
            if (!OwnQuietGround(zones, side, b.X, b.Z, out _, out _)) continue; // no rebuilding under a fight
            if (!surveyedThisTick)
            {
                if (FollowFront(b, now, out bool didSurvey)) { changed = true; continue; }
                if (didSurvey) surveyedThisTick = true;
            }
            OpsModule next;
            if (lost != null) next = lost.Module;
            else
            {
                byte core = BuiltLevels(b, levelScratch);
                if (!OpsDoctrine.TryNextAiModule(side, core, levelScratch, out next, b.NoRoomFor)) continue;
            }
            float costM = lost != null ? OpsEconomy.RebuildCostM(next) : OpsEconomy.ModuleCostM(next);
            if (!IsBypassActive && !OpsEconomy.CanAiSpendFunds(hq.factionFunds, costM)) continue;
            if (TryBuildModule(b, next, out _)) changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Host, AI only: the town its general is attacking, or the front while nobody asks, is out of the battery's reach, so the
    /// base should go after it, as a pilot's would. One survey or move in five minutes.
    /// </summary>
    private bool WantsToMove(ServerBase b, float now, out float away, out GlobalPosition? attack)
    {
        attack = WarState.GameTime - b.AskedAt < 60f ? b.Asked : (GlobalPosition?)null;
        away = AwayFrom(b, attack, b.X, b.Z);
        if (float.IsInfinity(away) || !OpsDefinitions.TryGetAction(WarOpsActionId.Barrage, out OpsActionDef barrage) || away <= barrage.RangeM) return false;
        if (aiFoundRetryAt.TryGetValue(b.Side, out float retryAt) && now < retryAt ||
            !OwnQuietGround(WarState.Snapshot.Zones, b.Side, b.X, b.Z, out _, out _)) return false; // it does not pack up under a fight
        FactionHQ hq = FindHqForSide(b.Side);
        return hq != null && hq.GetPlayers(false).Count == 0 && // a side that players have joined gets no more moves (see GrowAiBases)
            (IsBypassActive || OpsEconomy.CanAiSpendFunds(hq.factionFunds, OpsEconomy.RelocateCost));
    }

    private static float AwayFrom(ServerBase b, GlobalPosition? attack, float x, float z) =>
        attack is { } a ? Dist(new GlobalPosition(x, 0f, z), a) : OpsPlanner.FrontDistanceM(WarState.Snapshot.Zones, b.Side, x, z);

    private bool FollowFront(ServerBase b, float now, out bool didSurvey)
    {
        didSurvey = false;
        if (!WantsToMove(b, now, out float away, out GlobalPosition? attack)) return false;
        for (int m = 0; m < b.Modules.Count; m++)
            if (b.Modules[m].Sortie != null || b.Modules[m].State == ModuleOut) return false; // its trucks come home first
        didSurvey = true;
        aiFoundRetryAt[b.Side] = now + AiFoundRetryS;
        return OpsPlacement.TryPlace(domainSites, b.Side, WarOpsSiteKind.Artillery, 0, out GlobalPosition to, out _, out _, attack) &&
            AwayFrom(b, attack, to.x, to.z) < away - LongMoveM && TryRelocateBase(b, to.x, to.z, out _);
    }

    /// <summary>Host, AI only: takes a base off the map with its sorties refunded, its sites, trucks and defenders.</summary>
    private void AbandonAiBase(ServerBase b)
    {
        foreach (BaseModule m in b.Modules)
        {
            if (m.Sortie == null) continue;
            RefundPendingSortie(b, m, "FOB abandoned");
            m.Sortie = null;
        }
        for (int kind = 0; kind < b.Sites.Length; kind++)
            if (b.Sites[kind] != null) RetireSite(b, kind);
        foreach (BaseModule m in b.Modules) Despawn(m);
        DespawnAllDefenders(b);
        serverBases.Remove(b);
        logger?.LogInfo($"[Support.Ops] Side-{b.Side} FOB #{b.Id} abandoned on enemy ground");
    }

    /// <summary>
    /// AI commanders actively hunt and counter-strike discovered enemy FOBs using their standing Fires or SOF
    /// OPS capabilities, forcing players to defend their FOBs with Security/Fortification or relocate under fire.
    /// </summary>
    private bool StepAiCounterFob(float now, float gameTime)
    {
        if (now < nextAiCounterAt || serverBases.Count == 0) return false;
        nextAiCounterAt = now + 45f;
        bool changed = false;

        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase aiBase = serverBases[i];
            if (aiBase.Owner != PlayerIdentity.None || aiBase.Moving) continue;
            byte aiSide = aiBase.Side;
            FactionHQ aiHq = FindHqForSide(aiSide);
            if (aiHq == null) continue;

            OpsDoctrineState doc = DoctrineState(aiBase);
            WarOpsActionId? pick = doc.Fires >= 3 ? WarOpsActionId.PrecisionStrike
                : doc.Fires >= 1 ? WarOpsActionId.Barrage
                : doc.Sof >= 3 ? WarOpsActionId.Sabotage
                : (WarOpsActionId?)null; // no jamming: it cannot hurt a FOB
            if (!pick.HasValue || !OpsDefinitions.TryGetAction(pick.Value, out OpsActionDef ad)) continue;

            float effOp = OpsEconomy.EffectiveOpCost(ad.Cost, 1f, WarState.GetOpsCostFactor(aiSide));
            if (!IsBypassActive && GetOpBalance(aiSide, PlayerIdentity.None) < effOp + 10f) continue;

            // Strike the first tracked hostile FOB with a standing module that the call can be made on.
            for (int t = 0; t < serverBases.Count; t++)
            {
                ServerBase cand = serverBases[t];
                if (cand.Side == aiSide || cand.Moving) continue;
                bool hasUp = false;
                for (int m = 0; m < cand.Modules.Count; m++)
                    if (cand.Modules[m].State == ModuleStanding) { hasUp = true; break; }
                if (!hasUp || !IsTrackedBy(aiHq, cand)) continue;

                WarOpsResult res = ExecuteActionServer(aiSide, PlayerIdentity.None, pick.Value, cand.ZoneId, 0, 0, cand.X, cand.Z, isAi: true, restRefused: false);
                if (!res.Accepted) continue; // out of range or no way in: try the next one
                // No warning here: the truck has only set off. "INCOMING on your FOB" goes out with the first round.
                changed = true;
                logger?.LogInfo($"[Support.Ops] AI Side-{aiSide} counter-FOB {pick.Value} -> Side-{cand.Side} FOB #{cand.Id} ({cand.X:0}, {cand.Z:0})");
                break;
            }
        }
        return changed;
    }

    // ---------------------------------------------------------------- doctrine views

    private static BaseModule FindModule(ServerBase b, OpsModule module)
    {
        for (int i = 0; i < b.Modules.Count; i++) if (b.Modules[i].Module == module) return b.Modules[i];
        return null;
    }

    private ServerBase FindBase(byte side, ulong owner)
    {
        for (int i = 0; i < serverBases.Count; i++)
            if (serverBases[i].Side == side && serverBases[i].Owner == owner) return serverBases[i];
        return null;
    }

    /// <summary>Levels built per branch line, the skill line last (lost ones too, they keep their slot); returns the core level built.</summary>
    private static byte BuiltLevels(ServerBase b, byte[] levels)
    {
        Array.Clear(levels, 0, levels.Length);
        byte core = 0;
        for (int i = 0; i < b.Modules.Count; i++)
        {
            ref readonly OpsModuleDef d = ref OpsDoctrine.Def(b.Modules[i].Module);
            if (d.IsCore) { if (d.Level > core) core = d.Level; }
            else if (d.Level > levels[d.Branch]) levels[d.Branch] = d.Level;
        }
        return core;
    }

    /// <summary>How many of a family's levels stand in a row from the first: a lost module cuts the ones above it.</summary>
    private static byte StandingLevel(ServerBase b, WarOpsFamily family) => StandingLine(b, (int)family);

    /// <summary>The same count for any branch line: an OPS family's number, or the skill line's.</summary>
    private static byte StandingLine(ServerBase b, int branch)
    {
        byte level = 0;
        for (int l = 1; l <= OpsDoctrine.MaxLevel; l++)
        {
            BaseModule m = FindModule(b, OpsDoctrine.BranchModule(branch, l));
            if (m == null || m.State == ModuleLost || m.State == ModuleEnRoute && m.ReturnAt <= 0f) break;
            level = (byte)l;
        }
        return level;
    }

    /// <summary>Follows the owners' grades: a pick made since the last tick changes what their bases may build and run.</summary>
    private bool RefreshAuthorities()
    {
        bool changed = false;
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            OpsAuthority now = ResolveAuthority(b.Owner);
            OpsAuthority was = b.Authority;
            if (ReferenceEquals(now, was)) continue;
            b.Authority = now;
            changed = true;
            bool picked = now.Space != was.Space || now.Cyber != was.Cyber || now.Sof != was.Sof; // a mast going up is the aircraft's to report
            if (picked && b.Owner != PlayerIdentity.None) NotifyOwner(b, HudTone.Info, "Authorizations updated: " + now.Summary);
        }
        return changed;
    }

    /// <summary>
    /// Works out which wing perks each owner's standing SKILL buildings grant and tells Wing when that changed. A
    /// building that is packed up, driving in or wrecked grants nothing; the owner's own aircraft and wing get the rest.
    /// </summary>
    private void RefreshBenefits()
    {
        perkScratch.Clear();
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            if (b.Owner == PlayerIdentity.None || b.Moving) continue;
            uint mask = 0u;
            for (int k = 0; k < b.Modules.Count; k++)
                if (b.Modules[k].State == ModuleStanding) mask |= OpsSkillPerks.Grants(b.Modules[k].Module);
            if (mask == 0u) continue;
            perkScratch.TryGetValue(b.Owner, out uint have);
            perkScratch[b.Owner] = have | mask;
        }
        PublishBenefits();
    }

    // A joined game builds the same table from the bases the host sent: their aircraft flies on it too.
    private void RefreshRemoteBenefits()
    {
        perkScratch.Clear();
        for (int i = 0; i < baseCache.Count; i++)
        {
            OpsBaseWire b = baseCache[i];
            if (b.Owner == PlayerIdentity.None || b.Moving) continue;
            uint mask = 0u;
            for (int k = 0; k < b.Modules.Length; k++)
                if (b.Modules[k].State == ModuleStanding) mask |= OpsSkillPerks.Grants((OpsModule)b.Modules[k].Module);
            if (mask == 0u) continue;
            perkScratch.TryGetValue(b.Owner, out uint have);
            perkScratch[b.Owner] = have | mask;
        }
        PublishBenefits();
    }

    private void PublishBenefits()
    {
        bool changed = perkScratch.Count != perkMasks.Count;
        if (!changed)
        {
            foreach (KeyValuePair<ulong, uint> pair in perkScratch)
            {
                if (perkMasks.TryGetValue(pair.Key, out uint existing) && existing == pair.Value) continue;
                changed = true;
                break;
            }
        }
        if (!changed) return;
        perkMasks.Clear();
        foreach (KeyValuePair<ulong, uint> pair in perkScratch) perkMasks[pair.Key] = pair.Value;
        BaseBenefitState.Changed(perkMasks.Count > 0);
    }

    private uint PerkMaskOf(ulong owner) => perkMasks.TryGetValue(owner, out uint mask) ? mask : 0u;

    private static OpsDoctrineState DoctrineState(ServerBase b)
    {
        byte core = 0;
        for (int l = 1; l <= OpsDoctrine.MaxLevel; l++)
        {
            BaseModule m = FindModule(b, OpsDoctrine.Core(l));
            if (m == null || m.State != ModuleStanding) break;
            core = (byte)l;
        }
        int built = 0;
        for (int i = 0; i < b.Modules.Count; i++)
            if (OpsDoctrine.Def(b.Modules[i].Module).UsesBranchSlot) built++;
        return new OpsDoctrineState(core, StandingLevel(b, WarOpsFamily.Fires), StandingLevel(b, WarOpsFamily.Space),
            StandingLevel(b, WarOpsFamily.Cyber), StandingLevel(b, WarOpsFamily.Sof), (byte)built,
            StandingLine(b, OpsDoctrine.SkillBranch), StandingLine(b, OpsDoctrine.FortifyBranch), StandingLine(b, OpsDoctrine.SecurityBranch));
    }

    // ---------------------------------------------------------------- perimeter defenders & bastion repair

    /// <summary>
    /// Spawns live defensive emplacements (MG / 23mm AAA / ATGM / MANPADS) and security escort vehicles (AA picket /
    /// early-warning radar / SPAAG2) around the compound perimeter as Fortification and Security upgrades stand up.
    /// Destroyed defenders stay destroyed until reinforced via <see cref="OrderReinforce"/> or module rebuild.
    /// </summary>
    private bool SyncBaseDefenders(ServerBase b)
    {
        if (b.Moving || Spawner.i == null) return false;
        OpsDoctrineState state = DoctrineState(b);
        bool changed = false;

        // Track casualties among already-deployed defenders so clients see DefendersAlive drop promptly.
        for (int i = 0; i < b.Defenders.Count; i++)
        {
            BaseDefender d = b.Defenders[i];
            if (d.Skipped) continue;
            bool alive = d.Unit != null && !d.Unit.disabled;
            if (d.WasAlive != alive)
            {
                d.WasAlive = alive;
                changed = true;
            }
        }

        if (state.Fortify == 0 && state.Security == 0)
        {
            if (b.Defenders.Count > 0) { DespawnAllDefenders(b); changed = true; }
            return changed;
        }
        FactionHQ hq = FindHqForSide(b.Side);
        if (hq == null) return changed;

        Plots(b, plotScratch);
        OpsBaseLayout.DefenseSlots(plotScratch, state.Fortify, state.Security, defenseSlotScratch);
        // Remove orphaned defenders whose slot is no longer active.
        for (int i = b.Defenders.Count - 1; i >= 0; i--)
        {
            int sid = b.Defenders[i].SlotId;
            bool active = false;
            for (int s = 0; s < defenseSlotScratch.Count; s++)
                if (defenseSlotScratch[s].SlotId == sid) { active = true; break; }
            if (!active)
            {
                if (b.Defenders[i].Unit != null && !b.Defenders[i].Unit.disabled) DespawnServerUnit(b.Defenders[i].Unit);
                b.Defenders.RemoveAt(i);
                changed = true;
            }
        }
        for (int i = 0; i < defenseSlotScratch.Count; i++)
        {
            OpsDefenseSlot slot = defenseSlotScratch[i];
            BaseDefender existing = FindDefenderSlot(b, slot.SlotId);
            if (existing != null)
            {
                if (existing.Skipped)
                {
                    // Retry skipped slots periodically instead of losing them forever.
                    if (WarState.GameTime < existing.NextRetryAt) continue;
                    b.Defenders.Remove(existing);
                }
                else
                {
                    float dx = slot.X - existing.PlacedX, dz = slot.Z - existing.PlacedZ;
                    if (dx * dx + dz * dz > 36f)
                    {
                        if (existing.Unit != null && !existing.Unit.disabled) DespawnServerUnit(existing.Unit);
                        b.Defenders.Remove(existing);
                    }
                    else continue;
                }
            }
            Unit spawned = SpawnDefenseUnit(b, slot, hq);
            if (spawned != null)
            {
                b.Defenders.Add(new BaseDefender
                {
                    SlotId = slot.SlotId, Kind = slot.Kind, SourceModule = slot.SourceModule,
                    PlacedX = slot.X, PlacedZ = slot.Z, Unit = spawned, WasAlive = true,
                });
                return true; // one a tick: a dozen units at once stall the frame
            }
            else
            {
                b.Defenders.Add(new BaseDefender
                {
                    SlotId = slot.SlotId, Kind = slot.Kind, SourceModule = slot.SourceModule,
                    PlacedX = slot.X, PlacedZ = slot.Z, Skipped = true, NextRetryAt = WarState.GameTime + 20f,
                });
            }
        }
        return changed;
    }

    private Unit SpawnDefenseUnit(ServerBase b, in OpsDefenseSlot slot, FactionHQ hq)
    {
        if (Spawner.i == null || hq == null) return null;
        Quaternion rot = Quaternion.Euler(0f, b.Heading + slot.Yaw, 0f);
        string unique = DefenderUniquePrefix + b.Side + "_" + b.Id + "_" + slot.SlotId + "_" + (++defenderSerial);

        if (slot.IsBuilding)
        {
            BuildingDefinition bdef = FindDefenseBuildingDef(slot.Kind);
            if (bdef == null || bdef.unitPrefab == null) return null;
            if (!TryFindDefenseGround(b, slot.X, slot.Z, out GlobalPosition ground)) return null;
            Vector3 offset = rot * bdef.spawnOffset;
            Building bldg = Spawner.i.SpawnBuilding(bdef.unitPrefab, ground + Vector3.up * offset.y, rot,
                hq, null, unique, false, null);
            Credit(bldg, b.Player);
            return bldg;
        }

        VehicleDefinition vdef = FindDefenseVehicleDef(slot.Kind);
        if (vdef == null || vdef.unitPrefab == null) return null;
        if (!TryFindDefenseGround(b, slot.X, slot.Z, out GlobalPosition vGround)) return null;
        GroundVehicle veh = Spawner.i.SpawnVehicle(vdef.unitPrefab, OnWheels(vGround, vdef), rot, Vector3.zero, hq,
            unique, 1f, true, b.Player);
        if (veh != null) veh.SetHoldPosition(true);
        return veh;
    }

    private static BuildingDefinition FindDefenseBuildingDef(OpsDefenseKind kind) => kind switch
    {
        OpsDefenseKind.MgEmplacement => FindBuildingDef("Emplacement1_MG"),
        OpsDefenseKind.Aaa23mmEmplacement => FindBuildingDef("Emplacement1_23mm", "Emplacement1_MG"),
        OpsDefenseKind.AtgmEmplacement => FindBuildingDef("Emplacement1_ATGM", "Emplacement1_MG"),
        OpsDefenseKind.ManpadsEmplacement => FindBuildingDef("Emplacement1_MANPADS", "Emplacement1_23mm"),
        _ => null,
    };

    private static VehicleDefinition FindDefenseVehicleDef(OpsDefenseKind kind) => kind switch
    {
        OpsDefenseKind.AaTruckEscort => FindVehicleDef(new[] { "LightTruck1_AA", "SPAAG1", "Truck2-MRAP" }, VehicleType.AAA, VehicleType.LCV),
        OpsDefenseKind.RadarTruckEscort => FindVehicleDef(new[] { "HLT-R", "Truck2-R" }, VehicleType.RDR),
        OpsDefenseKind.SpaagEscort => FindVehicleDef(new[] { "SPAAG2", "SPAAG1", "LightTruck1_AA" }, VehicleType.AAA, VehicleType.IR_SAM),
        _ => null,
    };

    private static bool TryFindDefenseGround(ServerBase b, float bx, float bz, out GlobalPosition spot)
    {
        // Try exact perimeter slot first, then small local nudges so steep banks or water don't lose the emplacement.
        float[] dx = { 0f, 3.5f, -3.5f, 0f, 0f };
        float[] dz = { 0f, 0f, 0f, 3.5f, -3.5f };
        for (int i = 0; i < dx.Length; i++)
        {
            float r = b.Heading * Mathf.Deg2Rad, c = MathF.Cos(r), s = MathF.Sin(r);
            float lx = bx + dx[i], lz = bz + dz[i];
            var probe = new GlobalPosition(b.X + lx * c + lz * s, 0f, b.Z - lx * s + lz * c);
            if (!PathfindingAgent.RaycastTerrain(probe, out RaycastHit hit)) continue;
            if (hit.point.y < Datum.LocalSeaY + 0.5f || hit.normal.y < 0.72f) continue;
            spot = hit.point.ToGlobalPosition();
            return true;
        }
        spot = default;
        return false;
    }

    private static BaseDefender FindDefenderSlot(ServerBase b, int slotId)
    {
        for (int i = 0; i < b.Defenders.Count; i++)
            if (b.Defenders[i].SlotId == slotId) return b.Defenders[i];
        return null;
    }

    private static void ClearDeadDefendersForModule(ServerBase b, OpsModule module)
    {
        for (int i = b.Defenders.Count - 1; i >= 0; i--)
        {
            BaseDefender d = b.Defenders[i];
            if (d.SourceModule == module && (d.Skipped || d.Unit == null || d.Unit.disabled))
                b.Defenders.RemoveAt(i);
        }
    }

    private static void RemoveDefendersForModule(ServerBase b, OpsModule module)
    {
        for (int i = b.Defenders.Count - 1; i >= 0; i--)
        {
            BaseDefender d = b.Defenders[i];
            if (d.SourceModule != module) continue;
            if (d.Unit != null && !d.Unit.disabled) DespawnServerUnit(d.Unit);
            b.Defenders.RemoveAt(i);
        }
    }

    private static void DespawnAllDefenders(ServerBase b)
    {
        for (int i = 0; i < b.Defenders.Count; i++)
            if (b.Defenders[i].Unit != null && !b.Defenders[i].Unit.disabled)
                DespawnServerUnit(b.Defenders[i].Unit);
        b.Defenders.Clear();
    }

    /// <summary>Fortification L3 (Hardened Bastion) slowly field-repairs surviving FOB trucks, defenders, and breached walls.</summary>
    private static bool StepBastionRepair(ServerBase b, float gameTime)
    {
        if (b.Moving || gameTime < b.NextRepairAt) return false;
        if (StandingLine(b, OpsDoctrine.FortifyBranch) < OpsDoctrine.MaxLevel) return false;
        b.NextRepairAt = gameTime + BastionRepairIntervalS;
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseModule m = b.Modules[i];
            if (m.State == ModuleStanding && m.Truck != null && m.Truck.Unit != null && !m.Truck.Unit.disabled)
                RepairUnit(m.Truck.Unit, BastionRepairHp);
        }
        for (int i = 0; i < b.Defenders.Count; i++)
        {
            Unit u = b.Defenders[i].Unit;
            if (u != null && !u.disabled) RepairUnit(u, BastionRepairHp);
        }
        if (b.BreachedMask != 0 && (++b.BastionRepairTicks & 1) == 0)
        {
            // Slowly restore 1 damaged localized field-work seat every ~30 s while Hardened Bastion stands.
            for (int e = 0; e < OpsBaseLayout.WorkSlotCount; e++)
            {
                if (((b.BreachedMask >> e) & 1) == 0) continue;
                b.BreachedMask &= (ushort)~(1 << e);
                return true;
            }
        }
        return false;
    }

    private static void RepairUnit(Unit unit, float amount)
    {
        if (unit == null || unit.disabled || unit.damageables == null) return;
        var parts = unit.damageables;
        bool repaired = false;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Removed) continue;
            if (parts[i].Damageable is UnitPart part && part != null && part.hitPoints > 0f && part.hitPoints < 100f)
            {
                FieldRepair.Set(part, part.hitPoints + amount);
                repaired = true;
            }
        }
        if (repaired) FieldRepair.Send(unit);
    }

    private static void Plots(ServerBase b, List<OpsPlot> into)
    {
        into.Clear();
        for (int i = 0; i < b.Modules.Count; i++) into.Add(b.Modules[i].Plot);
    }

    // ---------------------------------------------------------------- space helpers

    internal static GlobalPosition World(float originX, float originZ, float heading, float x, float z)
    {
        float r = heading * Mathf.Deg2Rad, c = MathF.Cos(r), s = MathF.Sin(r);
        var p = new GlobalPosition(originX + x * c + z * s, 0f, originZ - x * s + z * c);
        return PathfindingAgent.RaycastTerrain(p, out RaycastHit hit) ? hit.point.ToGlobalPosition() : p;
    }

    private static GlobalPosition World(ServerBase b, float x, float z) => World(b.X, b.Z, b.Heading, x, z);

    private static void ToBase(ServerBase b, float wx, float wz, out float x, out float z)
    {
        float r = b.Heading * Mathf.Deg2Rad, c = MathF.Cos(r), s = MathF.Sin(r);
        float dx = wx - b.X, dz = wz - b.Z;
        x = dx * c - dz * s;
        z = dx * s + dz * c;
    }

    /// <summary>Where a base's ASAT lifts off: the launch complex's erector rail.</summary>
    internal bool TryGetAsatRail(int siteId, out Vector3 local)
    {
        local = default;
        ServerSite ss = FindServerSite(siteId);
        ServerBase b = ss != null ? ss.Base : null;
        BaseModule m = b != null ? FindModule(b, OpsModule.LaunchComplex) : null;
        if (m == null || m.State != ModuleStanding) return false;
        OpsBaseLayout.AsatRail(m.Plot, out float x, out float z);
        local = World(b, x, z).ToLocalPosition();
        return true;
    }

    /// <summary>Where a base's SOF helicopter lifts: the air cell's landing zone, else the team's hide.</summary>
    internal bool TryGetSofLift(int siteId, out GlobalPosition at)
    {
        at = default;
        ServerSite ss = FindServerSite(siteId);
        ServerBase b = ss != null ? ss.Base : null;
        BaseModule m = b != null ? FindModule(b, OpsModule.AirCell) : null;
        if (m == null || m.State != ModuleStanding) return false;
        OpsBaseLayout.LandingZone(m.Plot, out float x, out float z);
        at = World(b, x, z);
        return true;
    }

    /// <summary>Supply comes up from the rear: open ground behind the base, away from the nearest hostile zone.</summary>
    private static bool TryRearSpot(byte side, float x, float z, float back, out GlobalPosition spot)
    {
        float dx = 0f, dz = -1f, best = float.MaxValue;
        IReadOnlyList<WarZoneView> zones = WarState.Snapshot.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView e = zones[i];
            if (e.Owner == 0 || e.Owner == side) continue;
            float ex = x - e.X, ez = z - e.Z, d = ex * ex + ez * ez;
            if (d < best && d > 1f) { best = d; float n = MathF.Sqrt(d); dx = ex / n; dz = ez / n; }
        }
        for (int k = 0; k < 3; k++)
        {
            float r = 1100f - k * 350f + back;
            if (TryFindSpawnSpot(x + dx * r, z + dz * r, out spot, 0f, 120f)) return true;
        }
        spot = default;
        return false;
    }

    /// <summary>A ground point raised by the vehicle's spawn offset, as the stock VehicleDepot spawns: at the bare
    /// ground point the wheels start inside the terrain and the truck can sink or stick.</summary>
    internal static GlobalPosition OnWheels(GlobalPosition ground, VehicleDefinition def) => ground + Vector3.up * (def.spawnOffset.y + 0.2f);

    private static float Dist(GlobalPosition a, GlobalPosition b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private static void Notify(byte side, HudTone tone, string msg)
    {
        if (string.IsNullOrEmpty(msg) || side == 0 || side != WarState.LocalSide) return;
        WarState.RecordCausalFeedback(msg, WarState.GameTime);
        CommandOverlayState.TacticalLog.Radio(msg); // the HUD ticker is not drawn while the map is open
        if (HudBus.Bound) HudBus.Notice("support", tone, msg, null);
    }

    /// <summary>Host: tells every player on the other sides, here and joined.</summary>
    internal void TellEnemies(byte side, HudTone tone, string msg)
    {
        if (WarState.LocalSide != side) Notify(WarState.LocalSide, tone, msg);
        TellJoined(s => s != side, tone, msg);
    }

    /// <summary>Host: warns whoever owns a FOB that a round is on its way to it.</summary>
    internal void WarnFobUnder(GlobalPosition at, byte shooter, float seconds, float reachM = 145f)
    {
        float now = Time.unscaledTime;
        for (int i = 0; i < serverBases.Count; i++)
        {
            ServerBase b = serverBases[i];
            float dx = at.x - b.X, dz = at.z - b.Z;
            if (b.Side == shooter || b.Moving || now - b.LastRaidWarnAt < 12f || dx * dx + dz * dz > reachM * reachM) continue;
            b.LastRaidWarnAt = now;
            NotifyOwner(b, HudTone.Warning, $"INCOMING on your FOB, {(int)MathF.Round(seconds)}s");
        }
    }

    private void NotifyOwner(ServerBase b, HudTone tone, string msg) => NotifyPlayer(b.Side, b.Owner, tone, msg);

    /// <summary>Host: tells one player, on this machine or on theirs.</summary>
    private void NotifyPlayer(byte side, ulong owner, HudTone tone, string msg)
    {
        if (owner == PlayerIdentity.None) return;
        if (owner == LocalOwner()) Notify(side, tone, msg);
        else if (net != null) net.SendNotice(FindPlayer(side, owner), tone, msg);
    }

    /// <summary>Host: tells whoever owns the FOB behind a site; a site without one (the host's cheat) reports here.</summary>
    internal void NotifySiteOwner(int siteId, byte side, HudTone tone, string msg)
    {
        ServerBase b = FindServerSite(siteId)?.Base;
        if (b != null) NotifyOwner(b, tone, msg);
        else Notify(side, tone, msg);
    }

    internal Player SitePlayer(int siteId) => FindServerSite(siteId)?.Base?.Player;

    /// <summary>Host: what this unit destroys counts as the player's, as with the vehicles they deliver themselves.</summary>
    private static void Credit(Unit unit, Player player)
    {
        if (unit == null) return;
        if (unit is GroundVehicle vehicle) vehicle.Networkowner = player;
        if (UnitRegistry.TryGetPersistentUnit(unit.persistentID, out PersistentUnit record)) record.player = player;
    }

    internal static void DespawnServerUnit(Unit unit)
    {
        if (unit == null) return;
        NetworkManagerNuclearOption netMgr = GameAccess.NetworkManagerOrNull;
        var som = netMgr != null ? netMgr.ServerObjectManager : null;
        if (som != null && unit.Identity != null)
            som.Destroy(unit.Identity, !unit.Identity.IsSceneObject);
        else if (unit.gameObject != null)
            UnityEngine.Object.Destroy(unit.gameObject);
    }

    // ---------------------------------------------------------------- views

    /// <summary>A base is on a faction's map once it tracks any of the base's trucks or perimeter defenders.</summary>
    private static bool IsTrackedBy(FactionHQ hq, ServerBase b)
    {
        if (hq == null) return false;
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseTruck t = b.Modules[i].Truck;
            if (t != null && t.Unit != null && !t.Unit.disabled && hq.trackingDatabase.ContainsKey(t.Unit.persistentID)) return true;
        }
        for (int i = 0; i < b.Defenders.Count; i++)
        {
            Unit u = b.Defenders[i].Unit;
            if (u != null && !u.disabled && hq.trackingDatabase.ContainsKey(u.persistentID)) return true;
        }
        return false;
    }

    private static bool IsTrackedBy(FactionHQ hq, ServerSite ss) =>
        ss.Base != null ? IsTrackedBy(hq, ss.Base)
        : hq != null && ss.Unit != null && !ss.Unit.disabled && hq.trackingDatabase.ContainsKey(ss.Unit.persistentID);

    /// <summary>Every base, as a peer on <paramref name="peerSide"/> sees it: enemy bases carry Tracked only once found.</summary>
    internal OpsBaseWire[] ExportBasesForSide(byte peerSide)
    {
        if (serverBases.Count == 0) return Array.Empty<OpsBaseWire>();
        FactionHQ peerHq = FindHqForSide(peerSide);
        var list = new OpsBaseWire[serverBases.Count];
        for (int i = 0; i < serverBases.Count; i++)
        {
            bool own = serverBases[i].Side == peerSide;
            list[i] = WireOf(serverBases[i], own || IsTrackedBy(peerHq, serverBases[i]));
            if (own) AddOwnSecrets(list[i], serverBases[i]);
        }
        return list;
    }

    /// <summary>What only the FOB's own side is told: how far its line is traced, and where its SOF team waits.</summary>
    private static void AddOwnSecrets(OpsBaseWire w, ServerBase b)
    {
        OpsSiteRecord dataCenter = b.Sites[(int)WarOpsSiteKind.DataCenter]?.Record, camp = b.Sites[(int)WarOpsSiteKind.SofCamp]?.Record;
        if (dataCenter != null) (w.Trace, w.TraceAt) = (dataCenter.Trace, dataCenter.TraceAt);
        if (camp != null && SofOpsHandler.TryHeldTeam(camp.Id, out GlobalPosition at, out w.TeamUntil)) (w.TeamX, w.TeamZ) = (at.x, at.z);
    }

    private static OpsBaseWire WireOf(ServerBase b, bool tracked)
    {
        var modules = new OpsModuleWire[b.Modules.Count];
        float until = 0f;
        for (int i = 0; i < b.Modules.Count; i++)
        {
            BaseModule m = b.Modules[i];
            BaseTruck t = m.Truck;
            bool homeward = m.State == ModuleEnRoute && m.ReturnAt > 0f;
            float eta = m.State == ModuleEnRoute && !homeward && t != null ? t.EtaGameTime : 0f;
            if (eta > until) until = eta;
            modules[i] = new OpsModuleWire
            {
                // A truck heading home from a mission still counts as standing, as it does on the host.
                Module = (byte)m.Module, State = homeward ? ModuleOut : m.State,
                PlotRing = m.Plot.Ring, PlotSide = m.Plot.Side, PlotX = m.Plot.X, PlotZ = m.Plot.Z, PlotYaw = m.Plot.Yaw,
                TruckId = t != null && t.Unit != null ? t.Unit.persistentID.Id : 0u, Eta = eta,
            };
        }
        int defAlive = 0, defTotal = 0;
        for (int i = 0; i < b.Defenders.Count; i++)
        {
            BaseDefender d = b.Defenders[i];
            if (d.Skipped) continue;
            defTotal++;
            if (d.Unit != null && !d.Unit.disabled) defAlive++;
        }
        var sites = new int[b.Sites.Length];
        for (int k = 0; k < sites.Length; k++) sites[k] = b.Sites[k] != null ? b.Sites[k].Record.Id : 0;
        return new OpsBaseWire
        {
            Id = b.Id, Owner = b.Owner, OwnerName = b.OwnerName, Side = b.Side, X = b.X, Z = b.Z, Heading = b.Heading,
            Seed = b.Seed, ZoneId = b.ZoneId, Moving = b.Moving, Tracked = tracked, Until = until, Doctrine = DoctrineState(b),
            DefendersAlive = (byte)Math.Min(defAlive, 255), DefendersTotal = (byte)Math.Min(defTotal, 255),
            BreachedMask = b.BreachedMask,
            Modules = modules, SiteIds = sites, Authority = b.Authority,
        };
    }

    private void RebuildBaseCache()
    {
        baseCache.Clear();
        OpsBaseWire[] all = ExportBasesForSide(WarState.LocalSide);
        for (int i = 0; i < all.Length; i++) baseCache.Add(all[i]);
    }

    /// <summary>The sites a player calls OPS through: their own base's, and their side's satellite.</summary>
    private List<OpsSiteRecord> SitesOf(byte side, int baseId)
    {
        ownerSites.Clear();
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            if (r.Side == side && (r.Kind == WarOpsSiteKind.Satellite || baseId != 0 && r.BaseId == baseId)) ownerSites.Add(r);
        }
        return ownerSites;
    }

    /// <summary>Client side: the local player's base id and its sites' ids, to filter the synced sites.</summary>
    private int LocalBaseId(byte side)
    {
        if (!TryGetBase(side, LocalOwner(), out OpsBaseWire own)) return 0;
        for (int i = 0; i < domainSites.Count; i++)
        {
            OpsSiteRecord r = domainSites[i];
            r.BaseId = 0;
            for (int k = 0; k < own.SiteIds.Length; k++) if (own.SiteIds[k] == r.Id && r.Id != 0) r.BaseId = own.Id;
        }
        return own.Id;
    }
}
