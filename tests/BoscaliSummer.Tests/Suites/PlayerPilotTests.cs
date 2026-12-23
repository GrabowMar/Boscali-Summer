using System;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

public static class PlayerPilotTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Player pilot");

        TestRunner.Run("A host takes a name, callsign, voice and background from a client, nothing more", () =>
        {
            CustomPilotRecord ok = PlayerPilot.Accept("Jane Doe", "viper", (int)ChatterPersona.Veteran, "Flies cargo.");
            TestRunner.AssertEqual("VIPER", ok.Callsign, "callsign in the studio's form");
            TestRunner.AssertEqual(0, ok.Xp + ok.Kills + ok.Sorties + ok.Missions, "no experience crosses the wire");
            TestRunner.Assert(!ok.HasCustomPortrait, "no look crosses the wire");
            TestRunner.Assert(PlayerPilot.Accept("", "VIPER", 0, "") == null && PlayerPilot.Accept("Jane", "", 0, "") == null &&
                PlayerPilot.Accept(null, null, 0, null) == null && PlayerPilot.Accept("Jane", "<<<>>>", 0, "") == null, "unusable pilots are refused");
            CustomPilotRecord big = PlayerPilot.Accept(new string('a', 500), new string('b', 500), 200, new string('c', 5000));
            TestRunner.Assert(big.Name.Length <= PilotText.NameChars && big.Callsign.Length <= PilotText.CallsignChars &&
                big.Background.Length <= PilotText.BioChars, "lengths are capped");
            TestRunner.AssertEqual(ChatterPersona.Veteran, big.Persona, "an unknown voice falls back");
            TestRunner.AssertEqual(ChatterPersona.Veteran, PlayerPilot.Accept("J", "K", -1, "").Persona, "a negative voice falls back");
        });

        TestRunner.Run("A saved pick takes the seat once, and only before the first flight", () =>
        {
            CustomPilotRecord pick = PlayerPilot.Accept("Jane Doe", "VIPER", 1, "Bio.");
            var seat = new PilotSeat { Name = "R. Random", Callsign = "RND" };
            seat.Declare(null, null);
            TestRunner.Assert(seat.Callsign == "RND" && !seat.Declared, "no saved pick: the random pilot stays");
            seat.Declare(pick, null);
            TestRunner.Assert(seat.Name == "Jane Doe" && seat.Callsign == "VIPER" && seat.Persona == 1 && seat.Saved, "the saved pilot returns");
            seat.Declare(PlayerPilot.Accept("Other", "OTHER", 0, ""), null);
            TestRunner.AssertEqual("VIPER", seat.Callsign, "one pick per war");
            seat.Saved = false; seat.Callsign = "SUCCESSOR";
            seat.Declare(pick, null);
            TestRunner.AssertEqual("SUCCESSOR", seat.Callsign, "a successor stays random");

            var flown = new PilotSeat { Name = "R. Random", Callsign = "RND", Flown = true };
            flown.Declare(pick, null);
            TestRunner.Assert(flown.Callsign == "RND" && !flown.Saved, "a pilot who has flown stays for the war");

            var clash = new PilotSeat { Callsign = "RND" };
            clash.Declare(pick, c => c == "VIPER");
            TestRunner.AssertEqual("VIPER-2", clash.Callsign, "a wingman keeps their callsign");
        });

        TestRunner.Run("A saved pilot is known under their own or a numbered callsign", () =>
        {
            CustomPilotRecord saved = PlayerPilot.Accept("Jane Doe", "VIPER", 0, "");
            TestRunner.Assert(PlayerPilot.Is(saved, "Jane Doe", "viper") && PlayerPilot.Is(saved, "Jane Doe", "VIPER-2"), "their callsign");
            TestRunner.Assert(!PlayerPilot.Is(saved, "Jane Doe", "VIPERS") && !PlayerPilot.Is(saved, "Jane Doe", "VIPER-1") &&
                !PlayerPilot.Is(saved, "John Doe", "VIPER") && !PlayerPilot.Is(saved, "Jane Doe", null) && !PlayerPilot.Is(null, "Jane Doe", "VIPER"),
                "someone else");
            var clone = PlayerPilot.Accept("Jane Doe", "VIPER-2", 0, "");
            var both = new[] { saved, clone };
            TestRunner.Assert(ReferenceEquals(PlayerPilot.Find(both, "Jane Doe", "VIPER-2"), clone) &&
                ReferenceEquals(PlayerPilot.Find(both, "Jane Doe", "VIPER"), saved), "a flown clone is the clone, not the original");
            TestRunner.Assert(ReferenceEquals(PlayerPilot.Find(new[] { clone }, "Jane Doe", "VIPER"), clone), "saved under a number, still found");
            TestRunner.Assert(PlayerPilot.Find(both, "John Doe", "VIPER") == null, "unsaved");
            string longest = PilotText.Numbered("ABCDEFGHIJKLMN", 2);
            TestRunner.Assert(longest.Length == PilotText.CallsignChars && longest.EndsWith("-2", StringComparison.Ordinal), "a number fits: " + longest);
            TestRunner.Assert(PlayerPilot.Is(PlayerPilot.Accept("J", "ABCDEFGHIJKLMN", 0, ""), "J", longest), "and still matches");
        });

        TestRunner.Run("Your flying goes into the saved pilot: a war once, the best experience", () =>
        {
            var store = new SavedPilotStore();
            TestRunner.Assert(store.Save(PlayerPilot.Accept("Jane Doe", "VIPER", 0, ""), null, null, out string why), why);
            TestRunner.Assert(store.Credit("viper", 7, 1, 0, 40), "first sortie");
            TestRunner.Assert(store.Credit("VIPER", 7, 0, 2, 50), "two kills in the same war");
            TestRunner.Assert(store.Credit("VIPER", 8, 1, 0, 40), "the next war");
            CustomPilotRecord r = store.Find("VIPER");
            TestRunner.Assert(r.Missions == 2 && r.Sorties == 2 && r.Kills == 2 && r.Xp == 90 && r.WarXp == 40,
                "missions, sorties, kills; a war's experience adds up and the best war stays");
            TestRunner.Assert(!store.Credit("NOBODY", 8, 1, 0, 40) && !store.Credit("VIPER", 8, 0, 0, 0), "nothing to add");

            CustomPilotRecord read = SavedPilotStore.FromJson(store.ToJson(), null).Find("VIPER");
            TestRunner.Assert(read.War == 8 && read.WarXp == 40 && read.Missions == 2 && read.Xp == 90, "survives the file");
            TestRunner.Assert(store.Save(read.Clone(), "VIPER", null, out why) && store.Find("VIPER").War == 8, "and an edit");
        });

        TestRunner.Run("A loaded battle puts the pilot's career back", () =>
        {
            var career = new AceCareer();
            career.Restore(3, 250, 2, true);
            TestRunner.Assert(career.Generation == 3 && career.ScoreOrigin == 250 && career.Deaths == 2 && career.ReplacementPending, "as saved");
            career.Restore(0, -1, -5, false);
            TestRunner.Assert(career.Generation == 1 && career.ScoreOrigin == 0 && career.Deaths == 0, "junk is clamped");
        });
    }
}
