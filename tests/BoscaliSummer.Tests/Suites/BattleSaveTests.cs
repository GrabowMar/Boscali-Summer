using System;
using System.IO;
using System.Linq;
using BoscaliSummer.Core.Game;
using Newtonsoft.Json.Linq;

namespace BoscaliSummer.Tests.Suites;

internal static class BattleSaveTests
{
    private static JObject Save(string mod = "1.0", string game = "0.35", params string[] types)
    {
        var save = new JObject { ["vehicles"] = new JArray(types.Select(t => new JObject { ["type"] = t })) };
        save[BattleSaveFiles.StateKey] = new JObject { ["version"] = BattleSaveFiles.VersionStamp(mod, game) };
        return save;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("Battle saves: files, autosave ring and load warnings");
        bool Known(string type) => type != "gone" && type != "also_gone";

        TestRunner.Run("A save of this game and mod with known types warns of nothing", () =>
            TestRunner.Assert(BattleSaveFiles.Warning(Save("1.0", "0.35", "tank"), Known, "1.0", "0.35") == null, "no warning"));

        TestRunner.Run("Unknown unit types are counted and named", () =>
        {
            string warning = BattleSaveFiles.Warning(Save("1.0", "0.35", "tank", "gone", "gone", "also_gone"), Known, "1.0", "0.35");
            TestRunner.Assert(warning != null && warning.StartsWith("3 units would be missing") && warning.Contains("gone, also_gone"), warning);
        });

        TestRunner.Run("Another game version and another mod version are both said", () =>
        {
            string warning = BattleSaveFiles.Warning(Save("0.9", "0.34", "tank"), Known, "1.0", "0.35");
            TestRunner.Assert(warning != null && warning.Contains("game 0.34") && warning.Contains("Boscali 0.9"), warning);
        });

        TestRunner.Run("A save from before the version stamp warns of nothing about versions", () =>
        {
            var old = new JObject { [BattleSaveFiles.StateKey] = new JObject() };
            TestRunner.Assert(BattleSaveFiles.Warning(old, Known, "1.0", "0.35") == null, "no warning");
        });

        TestRunner.Run("Only autosaves past the newest of their own mission expire", () =>
        {
            string[] keys =
            {
                "2026-01-01 12.05.00~Escalation", "2026-01-01 12.04.00 Escalation", "2026-01-01 12.03.00~Escalation",
                "2026-01-01 12.02.00~Other", "2026-01-01 12.01.00~Escalation", "2026-01-01 12.00.00 ~odd name",
            };
            string[] expired = BattleSaveFiles.Expired(keys, 2);
            TestRunner.AssertEqual("2026-01-01 12.01.00~Escalation", string.Join("|", expired), "expired");
        });

        TestRunner.Run("Publish marks autosaves, never replaces a save and reads its block back", () =>
        {
            string folder = Path.Combine(Path.GetTempPath(), "boscali_saves_" + Guid.NewGuid().ToString("N"));
            try
            {
                var files = new BattleSaveFiles();
                var when = new DateTime(2026, 1, 2, 3, 4, 5);
                string auto = files.Publish(folder, when, "First/Battle", Save(), auto: true);
                string manual = files.Publish(folder, when, "First/Battle", Save());
                string again = files.Publish(folder, when, "First/Battle", Save(), auto: true);
                TestRunner.AssertEqual("2026-01-02 03.04.05~First_Battle", Path.GetFileNameWithoutExtension(auto), "auto key");
                TestRunner.AssertEqual("2026-01-02 03.04.05 First_Battle", Path.GetFileNameWithoutExtension(manual), "manual key");
                TestRunner.Assert(again != auto && File.Exists(again) && File.Exists(auto), "second autosave kept the first");
                TestRunner.Assert(BattleSaveFiles.IsAuto(Path.GetFileNameWithoutExtension(again)), "numbered copy is still an autosave");
                TestRunner.Assert(files.ReadState(manual)?["version"] != null, "state block read back");
                TestRunner.Assert(!Directory.GetFiles(folder, "*.tmp").Any(), "no staging file left");
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        });

        TestRunner.EndSuite();
    }
}
