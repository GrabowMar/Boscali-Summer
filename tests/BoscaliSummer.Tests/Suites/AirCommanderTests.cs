using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

public static class AirCommanderTests
{
    private const int Base = 1, Town = 2, Quiet = 3;

    public static void Run()
    {
        TestRunner.BeginSuite("Air commander");

        TestRunner.Run("A raid on an own base gets fighters over it first, as many as the raid", () =>
        {
            AirSituation s = Situation();
            for (int i = 0; i < 5; i++) s.Contacts.Add(new AirContact(4000f + 500f * i, 1000f, i < 2));
            for (int seed = 0; seed < 20; seed++)
            {
                WarAutoSortiePlan p = AirCommander.Plan(War(), 1, null, s, seed);
                TestRunner.Assert(p.Valid && p.Kind == WarAirPackageKind.CapSweep && p.TargetZoneId == Base, "fighters over the base, not " + p.Kind);
                TestRunner.AssertEqual(WarFormationSize.Package6, p.Size, "five raiders need more than four fighters");
            }
            WarModel busy = War();
            Up(busy, WarAirPackageKind.CapSweep, Base);
            Up(busy, WarAirPackageKind.CapSweep, Base);
            TestRunner.Assert(AirCommander.Plan(busy, 1, null, s, 0).Kind != WarAirPackageKind.CapSweep, "two flights are on it: the war goes on");
        });

        TestRunner.Run("SAM hunters open the way, then the strikers follow to the same place", () =>
        {
            AirSituation s = Situation();
            s.Defences.Add(new AirDefenceSite(21000f, 3000f, 15000f, 6000f));
            for (int seed = 0; seed < 20; seed++)
            {
                WarAutoSortiePlan p = AirCommander.Plan(War(attack: true), 1, null, s, seed);
                TestRunner.Assert(p.Kind == WarAirPackageKind.Sead && p.TargetZoneId == Town, "first the air defences, not " + p.Kind);
                TestRunner.AssertEqual(WarFormationSize.Pair2, p.Size, "a pair for a single site");
                WarModel opened = War(attack: true);
                Up(opened, WarAirPackageKind.Sead, Town);
                p = AirCommander.Plan(opened, 1, null, s, seed);
                TestRunner.Assert(p.Kind == WarAirPackageKind.CasStrike || p.Kind == WarAirPackageKind.EscortedStrike, "then strikers, not " + p.Kind);
                TestRunner.AssertEqual(Town, p.TargetZoneId, "where the way is open");
            }
        });

        TestRunner.Run("The army's attack and a town being taken come before a quiet front", () =>
        {
            TestRunner.AssertEqual(Town, AirCommander.Plan(War(attack: true), 1, null, Situation(), 0).TargetZoneId, "support for the attack");
            WarModel falling = War(attack: true);
            falling.TryGetZone(Quiet, out Zone own);
            own.CandidateOwner = 2;
            own.CaptureHoldSeconds = 20f;
            AirSituation s = Situation();
            s.EnemyPower = (x, z) => x < 10000f && z > 10000f ? 10f : 0f;
            TestRunner.AssertEqual(Quiet, AirCommander.Plan(falling, 1, null, s, 0).TargetZoneId, "help for the town first");
        });

        TestRunner.Run("Helicopters are not sent into air defences or into enemy fighters", () =>
        {
            AirSituation s = Situation();
            s.ReadyFixed = 0;
            s.Defences.Add(new AirDefenceSite(20000f, 0f, 9000f, 7000f));
            WarModel war = War(attack: true, strength: 0.3f);
            TestRunner.Assert(AirCommander.Plan(war, 1, null, s, 3).Kind != WarAirPackageKind.HeloAirAssault, "no landing under fire");
            s.ReadyFixed = 12;
            for (int seed = 0; seed < 20; seed++)
                TestRunner.Assert(!WarAirDoctrine.IsRotaryKind(AirCommander.Plan(war, 1, null, s, seed).Kind), "planes go when there is a choice");
        });

        TestRunner.Run("Places that cost aircraft are left alone for a while", () =>
        {
            WarModel war = War(attack: true, second: true);
            AirSituation s = Situation();
            for (int i = 0; i < 6; i++) s.Losses.Add((20000f, 500f * i));
            int back = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                WarAutoSortiePlan p = AirCommander.Plan(war, 1, null, s, seed);
                if (p.TargetZoneId == Town && p.Kind != WarAirPackageKind.CapSweep) back++;
            }
            TestRunner.AssertEqual(0, back, "six lost over the town: try the other one");
        });

        TestRunner.Run("One sortie after another is a mix of arms, and follows the doctrine", () =>
        {
            WarModel war = War(attack: true, strength: 0.4f);
            AirSituation s = Situation();
            s.Contacts.Add(new AirContact(24000f, 0f, true));
            var kinds = new HashSet<WarAirPackageKind>();
            for (int seed = 0; seed < 5; seed++)
            {
                WarAutoSortiePlan p = AirCommander.Plan(war, 1, null, s, seed);
                TestRunner.Assert(p.Valid, "sortie " + seed);
                kinds.Add(p.Kind);
                Up(war, p.Kind, p.TargetZoneId);
            }
            TestRunner.Assert(kinds.Count >= 4, $"only {kinds.Count} kinds of mission in five sorties");

            (WarAirPriority Wish, WarAirPackageKind Kind)[] doctrines =
            {
                (WarAirPriority.AirSuperiority, WarAirPackageKind.CapSweep), (WarAirPriority.AirAssault, WarAirPackageKind.HeloAirAssault),
            };
            foreach ((WarAirPriority wish, WarAirPackageKind kind) in doctrines)
                TestRunner.AssertEqual(kind, AirCommander.Plan(War(attack: true, strength: 0.4f), 1, new WarAirDoctrineState(1) { Priority = wish }, s, 1).Kind, wish + " first");
        });

        TestRunner.Run("Never more than there is room and stock for, and never one alone", () =>
        {
            AirSituation s = Situation();
            s.Aircraft = 13;
            s.MaxAircraft = 16;
            WarAutoSortiePlan p = AirCommander.Plan(War(attack: true), 1, new WarAirDoctrineState(1) { FormationSize = WarFormationSize.Package6 }, s, 0);
            TestRunner.Assert(p.Valid && p.Size == WarFormationSize.Pair2, "room for three: a pair");
            s.Aircraft = 15;
            TestRunner.Assert(!AirCommander.Plan(War(attack: true), 1, null, s, 0).Valid, "room for one: nobody");
            s.Aircraft = 0;
            s.ReadyFixed = s.ReadyRotary = 1;
            TestRunner.Assert(!AirCommander.Plan(War(attack: true), 1, null, s, 0).Valid, "one aircraft in stock: nobody");

            s = Situation();
            s.Defences.Add(new AirDefenceSite(21000f, 3000f, 15000f, 6000f));
            s.CanFly = kind => kind != WarAirPackageKind.Sead;
            WarAutoSortiePlan second = AirCommander.Plan(War(attack: true), 1, null, s, 0);
            TestRunner.Assert(second.Valid && second.Kind != WarAirPackageKind.Sead, "nothing that hunts radars in stock: something else");
        });

        TestRunner.EndSuite();
    }

    private static AirSituation Situation() => new AirSituation { ReadyFixed = 16, ReadyRotary = 16, MaxAircraft = 16 };

    /// <summary>An own base at the origin, an own town to the north, and an enemy town 20 km east (a second one south of it).</summary>
    private static WarModel War(bool attack = false, float strength = 0.8f, bool second = false)
    {
        var zones = new List<Zone>
        {
            new Zone(Base, "Base", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.8f),
            new Zone(Town, "Town", WarZoneKind.Town, 20000f, 0f, owner: 2, strength: strength),
            new Zone(Quiet, "Quiet", WarZoneKind.Town, 0f, 18000f, owner: 1, strength: 0.6f),
        };
        var links = new List<Link> { new Link(1, Base, Town), new Link(2, Base, Quiet) };
        if (second)
        {
            zones.Add(new Zone(4, "Other", WarZoneKind.Town, 18000f, -25000f, owner: 2, strength: strength));
            links.Add(new Link(3, Base, 4));
        }
        var model = new WarModel();
        model.SetGraph(zones.ToArray(), links.ToArray(), gameTime: 100f);
        if (attack) model.UpsertOffensive(new Offensive(1, 1, 0, new[] { Town }, WarOffensivePhase.Attack));
        if (second) model.UpsertOffensive(new Offensive(2, 1, 0, new[] { 4 }, WarOffensivePhase.Attack));
        return model;
    }

    private static void Up(WarModel model, WarAirPackageKind kind, int zoneId) =>
        model.UpsertAirPackage(new WarAirPackage(model.AllocateAirPackageId(), 1, "TEST", kind, "vic", WarAirDoctrine.IsRotaryKind(kind),
            targetFrontId: 0, targetZoneId: zoneId, baseZoneId: Base, plannedCount: 4, aliveCount: 4, phase: WarAirPhase.Ingress));
}
