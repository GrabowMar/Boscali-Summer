using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

/// <summary>Tests seat governance, RTS sector verbs, standard odds curve, AI hysteresis, and PlantStrike / live urban SiegeSupport contracts.</summary>
internal static class WarSectorRtsTests
{
    private const byte Blu = 1, Red = 2;

    public static void Run()
    {
        TestRunner.BeginSuite("War Sector RTS (Seats, Orders, Generals, AI Hysteresis & Contracts)");

        TestRunner.Run("commander seat enforces lock, host appoint, release, and SeatsClosed", () =>
        {
            var ctrl = new WarCommandController();
            ctrl.SeatsClosed = true;
            TestRunner.Assert(!ctrl.TakeSeat(Blu, 10UL, "A", null).Accepted, "SeatsClosed rejects claim");
            ctrl.SeatsClosed = false;

            TestRunner.Assert(ctrl.TakeSeat(Blu, 10UL, "Alpha", null, isHost: false).Accepted, "claim open seat");
            TestRunner.Assert(!ctrl.TakeSeat(Blu, 20UL, "Bravo", null, isHost: false).Accepted, "occupied seat blocks second pilot");
            TestRunner.Assert(!ctrl.SetSeatLocked(Blu, 10UL, isHost: false, locked: true).Accepted, "non-host cannot lock");
            TestRunner.Assert(ctrl.SetSeatLocked(Blu, 1UL, isHost: true, locked: true).Accepted, "host locks");
            TestRunner.Assert(ctrl.ReleaseSeat(Blu, 10UL, isHost: false, ai: null).Accepted, "holder releases");
            TestRunner.Assert(!ctrl.TakeSeat(Blu, 20UL, "Bravo", null, isHost: false).Accepted, "locked blocks non-host");
            TestRunner.Assert(ctrl.AppointSeat(Blu, 20UL, "Bravo", isHost: true, ai: null).Accepted, "host appoints Bravo");
            TestRunner.AssertEqual(20UL, ctrl.GetSeatView(Blu, 20UL, false).HolderPlayerId, "Bravo holds seat");
        });

        TestRunner.Run("RTS sector verbs: deploy, free multi-select command, fortify, assign general", () =>
        {
            WarModel model = TwoSectorLine();
            int bluSec = model.GetSectorIdOfZone(1);
            int redSec = model.GetSectorIdOfZone(2);
            model.SetPool(Blu, new Pool(200f, 0f, 0f));
            model.UpsertGroup(new BattleGroup(1, Blu, "1st Armor", WarGroupTemplate.Armor, aliveCount: 8, maxCount: 10));
            model.UpsertGroup(new BattleGroup(2, Blu, "2nd Mech", WarGroupTemplate.Mechanized, aliveCount: 8, maxCount: 10));

            var ctrl = new WarCommandController();
            var ai = new WarGeneralAi();
            ctrl.BindAi(ai);
            TestRunner.Assert(ctrl.TakeSeat(Blu, 10UL, "Alpha", ai, isHost: true).Accepted, "take seat");

            float poolBefore = model.Pools[Blu].Balance;
            WarOrderResult move = ctrl.CommandGroupsToSector(model, Blu, 10UL, false, new[] { 1, 2 }, redSec, WarSectorOrderKind.Attack, WarGroupStance.Aggressive);
            TestRunner.Assert(move.Accepted, "multi-select Attack accepted");
            TestRunner.AssertNear(poolBefore, model.Pools[Blu].Balance, 1e-4f, "right-click command is free");
            TestRunner.AssertEqual(redSec, model.FindGroup(1).AssignedSectorId, "group 1 assigned red sector");
            TestRunner.AssertEqual(WarSectorOrderKind.Attack, model.FindGroup(2).SectorOrder, "group 2 ordered Attack");
            TestRunner.AssertEqual(WarGroupStance.Aggressive, model.FindGroup(1).Stance, "stance applied");

            bool deployed = false;
            WarOrderResult dep = ctrl.DeployGroupInSector(model, Blu, 10UL, false, WarGroupTemplate.Armor, bluSec, false,
                (side, spawnZone, sec, tpl, rush) => { deployed = side == Blu && sec == bluSec; return new WarOrderResult(true, "Spawned"); });
            TestRunner.Assert(dep.Accepted && deployed, "deploy targets owned sector");
            TestRunner.Assert(!ctrl.DeployGroupInSector(model, Blu, 10UL, false, WarGroupTemplate.Armor, redSec, false,
                (_, _, _, _, _) => new WarOrderResult(true, "nope")).Accepted, "cannot deploy into enemy sector");

            WarOrderResult fort = ctrl.FortifySector(model, Blu, 10UL, false, bluSec,
                (side, zId) => new WarOrderResult(true, $"Fortified {zId}"));
            TestRunner.Assert(fort.Accepted, "fortify owned sector succeeds");

            WarTheaterRules.EnsureSideGeneralsAndEffects(model);
            TestRunner.Assert(model.Generals.Count > 0, "generals seeded");
            WarGeneral gen = model.Generals[0];
            WarOrderResult assigned = ctrl.AssignGeneral(model, gen.Side, gen.Side == Blu ? 10UL : 99UL, true, gen.Id,
                WarGeneralAttachmentKind.Sector, gen.Side == Blu ? bluSec : redSec, requiresAirTransit: false);
            TestRunner.Assert(assigned.Accepted, "general assigned to sector");
            TestRunner.AssertEqual(WarGeneralAttachmentKind.Sector, gen.AttachmentKind, "sector attachment kind");
        });

        TestRunner.Run("WarAttackRules uses single standard odds curve 1.35 -> 0.90", () =>
        {
            TestRunner.AssertNear(1.35f, WarAttackRules.NeededOdds(0f), 1e-4f, "start odds 1.35");
            TestRunner.AssertNear(1.10f, WarAttackRules.NeededOdds(150f), 1e-4f, "decays over wait");
            TestRunner.AssertNear(0.90f, WarAttackRules.NeededOdds(600f), 1e-4f, "floor odds 0.90");
            TestRunner.AssertNear(0.90f, WarAttackRules.LeastOdds(), 1e-4f, "LeastOdds == 0.90");
        });

        TestRunner.Run("WarGeneralAi holds sector assignment under hysteresis window without thrashing", () =>
        {
            WarModel model = TwoSectorLine();
            model.UpsertGroup(new BattleGroup(1, Blu, "1st Armor", WarGroupTemplate.Armor, aliveCount: 10, maxCount: 10)
            {
                Power = 12f,
                Readiness = 1f,
                X = 0f,
                Z = 0f,
            });
            var ai = new WarGeneralAi();
            ai.Tick(model, 5f, living: true);
            int initialSector = model.FindGroup(1).AssignedSectorId;
            TestRunner.Assert(initialSector > 0, "AI assigns group to a sector");

            int flips = 0;
            int prev = initialSector;
            for (int t = 0; t < 20; t++)
            {
                model.SetGameTime(model.GameTime + 5f);
                ai.Tick(model, 5f, living: true);
                int cur = model.FindGroup(1).AssignedSectorId;
                if (cur != prev) { flips++; prev = cur; }
            }
            TestRunner.Assert(flips <= 1, $"zero thrashing over 100s (flips={flips})");
        });

        TestRunner.Run("TickContracts generates PlantStrike=9 for standing enemy plant and checks live urban nests", () =>
        {
            WarModel model = TwoSectorLine();
            int redSecId = model.GetSectorIdOfZone(2);
            TestRunner.Assert(model.TryGetSector(redSecId, out Sector redSec), "red sector found");
            redSec.PlantMask = (byte)(1 << (int)WarResource.Fuel);
            redSec.PlantStandingMask = (byte)(1 << (int)WarResource.Fuel);
            redSec.UrbanTier = 2;

            model.Zones[1].Strength = 0.8f;
            WarTheaterRules.TickContracts(model, hasLiveUrbanNests: id => id == 2);
            bool foundPlant = false, foundSiege = false;
            foreach (WarContract c in model.Contracts)
            {
                if (c.Side == Blu && c.Kind == WarContractKind.PlantStrike && c.SectorId == redSecId) foundPlant = true;
                if (c.Side == Blu && c.Kind == WarContractKind.SiegeSupport && c.TargetZoneId == 2) foundSiege = true;
            }
            TestRunner.Assert(foundPlant, "PlantStrike=9 emitted for standing enemy plant");
            TestRunner.Assert(foundSiege, "SiegeSupport emitted when hasLiveUrbanNests is true");
            TestRunner.AssertEqual(9, (int)WarContractKind.PlantStrike, "PlantStrike ordinal == 9");
        });

        TestRunner.Run("ScoreSectorValue boosts sectors supplying deficit resources (<0.85 efficiency) and values airbases and cash", () =>
        {
            var model = TwoSectorLine();
            WarSideEconomyState econ = model.GetOrCreateSideState(Blu).Economy;
            var secFuel = new Sector(1, "S1", "Fuel Hub", WarSectorArchetype.FuelBasin, 1, new[] { 1 }, Array.Empty<int>(), 0f, 0f, airbaseCount: 1, factoryCount: 1, portCount: 0)
            {
                Owner = Red,
                Fuel = 12,
                CashPerMin = 15,
                FactoryIntact = 1,
                PlantStandingMask = (byte)(1 << (int)WarResource.Fuel),
            };
            econ.Resources[(int)WarResource.Fuel].Efficiency = 1.0f;
            float healthyScore = WarGeneralAi.ScoreSectorValue(econ, secFuel);
            econ.Resources[(int)WarResource.Fuel].Efficiency = 0.5f;
            float deficitScore = WarGeneralAi.ScoreSectorValue(econ, secFuel);
            TestRunner.Assert(deficitScore > healthyScore * 1.2f, $"deficit boosted score {deficitScore:0.00} > healthy {healthyScore:0.00}");

            // Intact Fortress anchor boosts AI strategic value (+1.20) and emits SiegeSupport without urban nests.
            var fortSec = new Sector(1, "S1", "Fuel Fort", WarSectorArchetype.FuelBasin, 1, new[] { 1 }, Array.Empty<int>(), 0f, 0f, airbaseCount: 1, factoryCount: 1, portCount: 0, anchorKind: WarSectorAnchorKind.Fortress)
            {
                Owner = Red,
                Fuel = 12,
                CashPerMin = 15,
                FactoryIntact = 1,
                PlantStandingMask = (byte)(1 << (int)WarResource.Fuel),
                FortressIntact = true,
            };
            float fortScore = WarGeneralAi.ScoreSectorValue(econ, fortSec);
            TestRunner.Assert(fortScore > deficitScore, $"intact Fortress boosts score ({fortScore:0.00} > {deficitScore:0.00})");

            var fortModel = new WarModel();
            fortModel.SetGraph(new[]
            {
                new Zone(10, "West", WarZoneKind.Town, 0f, 0f, owner: Blu, strength: 0.7f),
                new Zone(11, "East Fort", WarZoneKind.Town, 6000f, 0f, owner: Red, strength: 0.7f),
            }, new[] { new Link(1, 10, 11, lengthM: 6000f) }, gameTime: 10f);
            int eastFortSecId = fortModel.GetSectorIdOfZone(11);
            TestRunner.Assert(fortModel.TryGetSector(eastFortSecId, out Sector redFort), "red fortress sector");
            TestRunner.AssertEqual(WarSectorAnchorKind.Fortress, redFort.AnchorKind, "town-only sector anchored by Fortress");
            redFort.FortressIntact = true;
            WarTheaterRules.TickContracts(fortModel, hasLiveUrbanNests: _ => false);
            bool foundFortSiege = false;
            foreach (WarContract c in fortModel.Contracts)
                if (c.Side == Blu && c.Kind == WarContractKind.SiegeSupport && c.SectorId == eastFortSecId && c.Money == 120)
                    foundFortSiege = true;
            TestRunner.Assert(foundFortSiege, "standing enemy Fortress emits SiegeSupport ($120M) without urban nests");
        });

        TestRunner.EndSuite();
    }

    private static WarModel TwoSectorLine()
    {
        var model = new WarModel();
        var zones = new[]
        {
            new Zone(1, "Alpha", WarZoneKind.Airbase, 0f, 0f, owner: Blu, strength: 0.8f),
            new Zone(2, "Bravo", WarZoneKind.Town, 6000f, 0f, owner: Red, strength: 0.5f),
            new Zone(3, "Charlie", WarZoneKind.Factory, -4000f, 0f, owner: Blu, strength: 0.7f),
            new Zone(4, "Delta", WarZoneKind.Airbase, 12000f, 0f, owner: Red, strength: 0.8f),
        };
        var links = new[]
        {
            new Link(1, 3, 1, lengthM: 4000f),
            new Link(2, 1, 2, lengthM: 6000f),
            new Link(3, 2, 4, lengthM: 6000f),
        };
        model.SetGraph(zones, links, gameTime: 10f);
        return model;
    }
}
