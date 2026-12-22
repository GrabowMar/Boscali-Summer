using System;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Theater.Domain.War;
using static BoscaliSummer.Tests.TestRunner;

namespace BoscaliSummer.Tests.Suites;

internal static class StrMapTests
{
    public static void Run()
    {
        BeginSuite("STR map");
        TestRunner.Run("Counters stack on the first shown one of their side", CountersStack);
        TestRunner.Run("What already goes on at first sight is no news", FirstSightIsSilent);
        TestRunner.Run("One line a minute for each group", OneLineAMinutePerGroup);
        TestRunner.Run("One line in eight seconds, the heaviest first", HeaviestFirst);
        TestRunner.Run("News that is over is dropped", StaleNewsIsDropped);
        TestRunner.Run("A flickering fight is one fight", FlickeringFightIsOne);
        TestRunner.Run("Heavy losses are more than a third since the last line", HeavyLosses);
        TestRunner.Run("A vanished group is lost, a merged or empty one is not", LostGroups);
        TestRunner.Run("A town reports while an enemy takes it", TownAttacked);
        EndSuite();
    }

    private static void CountersStack()
    {
        var stack = new CounterStack();
        for (int round = 0; round < 2; round++)
        {
            stack.Begin(10f);
            stack.Add(7, 1, 0f, 0f);
            stack.Add(8, 1, 9f, 0f);
            stack.Add(9, 2, 1f, 0f);
            stack.Add(10, 1, 18f, 0f); // near the second, but that one is hidden
            stack.Add(11, 1, 0f, 10f);
        }
        AssertEqual(5, stack.Count, "count");
        int[] heads = { 0, 0, 2, 3, 0 };
        for (int i = 0; i < heads.Length; i++) AssertEqual(heads[i], stack[i].Head, "head of " + i);
        AssertEqual(8, stack[1].Item, "item");
        AssertEqual(9f, stack[1].X, "a member keeps its own place");
    }

    private static void FirstSightIsSilent()
    {
        var reports = new GroupReports();
        for (float t = 0f; t < 200f; t += 1f)
            Assert(Tell(reports, t, Group(1, WarGroupActivity.Fight), Group(2, WarGroupActivity.Withdraw)) == null, "line at " + t);
    }

    private static void OneLineAMinutePerGroup()
    {
        var reports = new GroupReports();
        Tell(reports, 0f, Group(1));
        AssertEqual("3RD ARMOR: Contact near Harmon.", Tell(reports, 1f, Group(1, WarGroupActivity.Fight)));
        for (float t = 2f; t < 61f; t += 1f)
            Assert(Tell(reports, t, Group(1, WarGroupActivity.Withdraw, 5)) == null, "line at " + t);
        AssertEqual("3RD ARMOR: Falling back near Harmon. 5 left.", Tell(reports, 61f, Group(1, WarGroupActivity.Withdraw, 5)));
        Assert(Tell(reports, 200f, Group(1, WarGroupActivity.Withdraw, 5)) == null, "said once");
    }

    private static void HeaviestFirst()
    {
        var reports = new GroupReports();
        Tell(reports, 0f, Group(1), Group(2), Group(3));
        WarGroupView[] now = { Group(1, WarGroupActivity.Assault), Group(2, WarGroupActivity.Withdraw), Group(3, WarGroupActivity.Hold, 5) };
        AssertEqual("3RD ARMOR: Falling back near Harmon. 9 left.", Tell(reports, 1f, now));
        Assert(Tell(reports, 8.5f, now) == null, "too early");
        AssertEqual("3RD ARMOR: Heavy losses near Harmon. 5 left.", Tell(reports, 9f, now));
        AssertEqual("3RD ARMOR: Contact near Harmon.", Tell(reports, 17f, now));
        Assert(Tell(reports, 300f, now) == null, "nothing new");
    }

    private static void StaleNewsIsDropped()
    {
        var reports = new GroupReports();
        Tell(reports, 0f, Group(1), Group(2));
        Tell(reports, 1f, Group(1, WarGroupActivity.Fight), Group(2, WarGroupActivity.Fight));
        for (float t = 2f; t < 100f; t += 1f)
            Assert(Tell(reports, t, Group(1), Group(2)) == null, "line at " + t);
    }

    private static void FlickeringFightIsOne()
    {
        var reports = new GroupReports();
        Tell(reports, 0f, Group(1));
        Assert(Tell(reports, 1f, Group(1, WarGroupActivity.Fight)) != null, "first contact");
        for (float t = 2f; t < 400f; t += 1f)
            Assert(Tell(reports, t, Group(1, t % 50f < 10f ? WarGroupActivity.Fight : WarGroupActivity.March)) == null, "line at " + t);
        for (float t = 400f; t < 470f; t += 1f) Tell(reports, t, Group(1));
        Assert(Tell(reports, 470f, Group(1, WarGroupActivity.Fight)) != null, "a new fight after a calm minute");
    }

    private static void HeavyLosses()
    {
        var reports = new GroupReports();
        Tell(reports, 0f, Group(1));
        Assert(Tell(reports, 100f, Group(1, alive: 6)) == null, "a third is not enough");
        AssertEqual("3RD ARMOR: Heavy losses near Harmon. 5 left.", Tell(reports, 101f, Group(1, alive: 5)));
        Assert(Tell(reports, 200f, Group(1, alive: 4)) == null, "counted from the last line");
        AssertEqual("3RD ARMOR: Heavy losses near Harmon. 3 left.", Tell(reports, 201f, Group(1, alive: 3)));
        Tell(reports, 300f, Group(1, alive: 9));
        Assert(Tell(reports, 301f, Group(1, alive: 5)) != null, "replacements count as strength");
    }

    private static void LostGroups()
    {
        var reports = new GroupReports();
        Tell(reports, 0f, Group(1), Group(2), Group(3, alive: 0));
        Assert(Tell(reports, 10f, Group(1), Group(2, alive: 0), Group(3, alive: 0)) == null, "an empty group may still get its vehicles back");
        AssertEqual("COMMAND: Lost contact with 3rd Armor near Harmon.", Tell(reports, 20f, Group(1)), "2 is lost, 3 never had vehicles");
        Assert(Tell(reports, 100f, Group(1)) == null, "said once");
        Assert(Tell(reports, 200f, new WarGroupView(4, 1, "9th Mech", WarGroupTemplate.Mechanized, 1, 0, 0, default, default, 1f, 12, 12, 0f, 0f,
            unitIds: new[] { 100, 101 })) == null, "1 went on in 4");
    }

    private static void TownAttacked()
    {
        var reports = new GroupReports();
        reports.Town(Town(attacked: false));
        reports.TryTake(0f, out _);
        reports.Town(Town(attacked: true));
        Assert(reports.TryTake(1f, out GroupReport report), "a line");
        AssertEqual("COMMAND: Harmon is under attack.", report.Line("Harmon"));
        AssertEqual(700f, report.X, "place");
        Assert(!reports.TryTake(100f, out _), "a town that changed hands is not reported as attacked");
    }

    private static WarGroupView Group(int id, WarGroupActivity activity = WarGroupActivity.Hold, int alive = 9) =>
        new WarGroupView(id, 1, "3rd Armor", WarGroupTemplate.Armor, 1, 0, 0, default, default, 1f, alive, 9, 5f, 6f,
            unitIds: alive > 0 ? new[] { id * 100 } : null, activity: activity);

    private static WarZoneView Town(bool attacked) =>
        new WarZoneView(1, "Harmon", default, 700f, 0f, 1000f, 1, (byte)(attacked ? 2 : 1), 1f, default, attacked ? 5f : 0f);

    private static string Tell(GroupReports reports, float now, params WarGroupView[] groups)
    {
        for (int i = 0; i < groups.Length; i++) reports.Group(in groups[i]);
        return reports.TryTake(now, out GroupReport report) ? report.Line("Harmon") : null;
    }
}
