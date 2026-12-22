using System;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

/// <summary>What the war tick rests on: who takes a town, what a side knows of the enemy, orders while a tick is open.</summary>
internal static class WarTickTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("War tick (capture lead, known hostiles, open tick)");

        TestRunner.Run("a town falls to the side that clearly outweighs its defenders, however many they are", () =>
        {
            TestRunner.Assert(ZoneCaptureRules.HasCaptureLead(2f, 0f), "a lone tank takes an empty town");
            TestRunner.Assert(!ZoneCaptureRules.HasCaptureLead(1f, 0f), "a damaged truck does not");
            TestRunner.Assert(!ZoneCaptureRules.HasCaptureLead(0f, 0f), "nor does nobody");
            foreach (float defenders in new[] { 2f, 10f, 60f, 400f })
            {
                TestRunner.Assert(ZoneCaptureRules.HasCaptureLead(defenders * 1.6f, defenders), $"1.6 to 1 against {defenders}");
                TestRunner.Assert(!ZoneCaptureRules.HasCaptureLead(defenders * 1.4f, defenders), $"1.4 to 1 against {defenders}");
                TestRunner.Assert(!ZoneCaptureRules.HasCaptureLead(defenders, defenders * 1.6f), $"the weaker side against {defenders}");
            }
            TestRunner.Assert(!ZoneCaptureRules.HasCaptureLead(float.NaN, 5f) && !ZoneCaptureRules.HasCaptureLead(50f, float.NaN), "no number, no lead");
        });

        TestRunner.Run("the lead has to last twelve seconds and starts over when it is lost", () =>
        {
            WarModel model = TwoTowns();
            Zone east = model.Zones[1];
            for (int i = 0; i < 7; i++) TestRunner.Assert(!Step(model, attack: 90f, defence: 50f), "10.5 s is too short");
            TestRunner.Assert(!Step(model, attack: 60f, defence: 50f), "the lead is lost");
            TestRunner.AssertNear(0f, east.CaptureHoldSeconds, 1e-4f, "clock back to zero");
            for (int i = 0; i < 7; i++) TestRunner.Assert(!Step(model, attack: 90f, defence: 50f), "and again 10.5 s");
            TestRunner.Assert(Step(model, attack: 90f, defence: 50f), "taken after 12 s");
            TestRunner.AssertEqual((byte)1, east.Owner, "new owner");
        });

        TestRunner.Run("a side can know two whole armies, and asking around a point finds what a full scan finds", () =>
        {
            var random = new Random(4711);
            var table = new KnownHostileTable();
            for (uint id = 1; id <= 1900; id++)
                TestRunner.AssertEqual(UpsertResult.Added, table.Upsert(Sighting(random, id)), "there is room");
            AssertFindsLikeFullScan(table, random, "fresh");

            for (int i = 0; i < table.Count; i += 3)
            {
                table[i].X += 5000f;
                table[i].Z -= 3000f;
            }
            table.MarkMoved();
            AssertFindsLikeFullScan(table, random, "after they moved");

            for (uint id = 1; id <= 1900; id += 4) table.Remove(id);
            for (uint id = 2; id <= 1900; id += 7) table.Upsert(Sighting(random, id));
            AssertFindsLikeFullScan(table, random, "after losses and new sightings");

            table.Clear();
            AssertFindsLikeFullScan(table, random, "empty");
        });

        TestRunner.Run("a full table still finds what it holds", () =>
        {
            var random = new Random(12);
            var table = new KnownHostileTable(64);
            for (uint id = 1; id <= 500; id++)
            {
                table.Upsert(Sighting(random, id));
                if (id % 50 == 0) AssertFindsLikeFullScan(table, random, $"after {id}");
            }
            TestRunner.AssertEqual(64, table.Count, "full");
        });

        TestRunner.Run("an order given while a tick is open goes out at once, the tick's own changes at its end", () =>
        {
            WarModel model = TwoTowns();
            int start = model.Revision;
            model.BeginBatch();
            model.MarkDirty();
            TestRunner.AssertEqual(start, model.Revision, "the open tick is not visible");

            model.BeginBatch();
            model.MarkCountersDirty();
            model.EndBatch();
            TestRunner.AssertEqual(start, model.Revision, "the order's own batch is inside it");
            model.EndBatch();
            model.BeginBatch();
            TestRunner.AssertEqual(start + 1, model.Revision, "published with the order");

            model.EndBatch();
            TestRunner.AssertEqual(start + 1, model.Revision, "a tick that changes nothing more says nothing");
            model.BeginBatch();
            model.MarkDirty();
            model.MarkTopologyDirty();
            model.EndBatch();
            TestRunner.AssertEqual(start + 2, model.Revision, "one revision for a whole tick");
        });

        TestRunner.EndSuite();
    }

    private static bool Step(WarModel model, float attack, float defence) =>
        model.StepZoneCapture(2, ZoneCaptureRules.HasCaptureLead(attack, defence) ? (byte)1 : (byte)0, 1f, 0f, 1.5f);

    private static KnownHostile Sighting(Random random, uint id) => new KnownHostile
    {
        Id = id,
        X = (float)random.NextDouble() * 120000f - 60000f,
        Z = (float)random.NextDouble() * 80000f - 40000f,
        SpottedAt = (float)random.NextDouble() * 1000f,
        Priority = (byte)random.Next(3),
        Static = random.Next(4) == 0,
        Class = (UnitClass)random.Next(1, 5),
        Role = (ForceRole)random.Next(9),
    };

    private static void AssertFindsLikeFullScan(KnownHostileTable table, Random random, string when)
    {
        const float now = 1000f;
        var grid = new ObservationGrid();
        foreach (float radius in new[] { 0f, 900f, 4200f, 15000f, 60000f })
        {
            for (int n = 0; n < 40; n++)
            {
                float x = (float)random.NextDouble() * 160000f - 80000f, z = (float)random.NextDouble() * 120000f - 60000f;
                float power = 0f, antiTank = 0f, contact = 0f, best = float.PositiveInfinity;
                for (int i = 0; i < table.Count; i++)
                {
                    KnownHostile entry = table[i];
                    float dx = entry.X - x, dz = entry.Z - z, sq = dx * dx + dz * dz, age = now - entry.SpottedAt;
                    if (entry.Class != UnitClass.GroundVehicle && entry.Class != UnitClass.Building || sq > radius * radius) continue;
                    float weight = ForceRoles.GroundWeight(entry.Role);
                    if (entry.Static || age <= AreaIntelReader.MobileMemorySeconds)
                    {
                        power += weight;
                        if (entry.Role == ForceRole.AntiTank) antiTank += weight;
                    }
                    if (!entry.Static && age > AreaIntelReader.ContactMemorySeconds) continue;
                    contact += weight;
                    if (entry.Class == UnitClass.GroundVehicle && entry.Role != ForceRole.Truck) best = MathF.Min(best, sq);
                }

                string at = $"{when}, {radius} m round {x:0}/{z:0}";
                AreaIntel intel = AreaIntelReader.Read(table, grid, x, z, radius, now);
                TestRunner.AssertNear(power, intel.Power, 0.05f, "strength " + at);
                TestRunner.AssertNear(antiTank, intel.AntiTank, 0.05f, "anti-tank " + at);
                bool found = AreaIntelReader.TryNearestThreat(table, x, z, radius, now, out float atX, out float atZ, out float known);
                TestRunner.AssertEqual(best < float.PositiveInfinity, found, "a threat " + at);
                TestRunner.AssertNear(contact, known, 0.05f, "contact strength " + at);
                if (found) TestRunner.AssertNear(MathF.Sqrt(best), MathF.Sqrt((atX - x) * (atX - x) + (atZ - z) * (atZ - z)), 0.1f, "nearest " + at);
            }
        }
    }

    private static WarModel TwoTowns()
    {
        var model = new WarModel();
        model.SetGraph(
            new[]
            {
                new Zone(1, "West", WarZoneKind.Airbase, 0f, 0f, owner: 1, strength: 0.5f, supply: 1f),
                new Zone(2, "East", WarZoneKind.Airbase, 10000f, 0f, owner: 2, strength: 0.5f, supply: 1f),
            },
            new[] { new Link(1, 1, 2, supplyFlow: 1f) },
            gameTime: 10f);
        return model;
    }
}
