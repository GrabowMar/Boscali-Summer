using System;
using System.Collections.Generic;
using System.IO;
using BoscaliSummer.Core.Ai.Flight.Ground;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Tests.Suites;

internal static class CoreUiAiPerfTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Core UI / AI / State Perf & Stability");

        TestRunner.Run("BezelRegistry.CanAutoInstall blocks MainMenu and non-playable states", () =>
        {
            TestRunner.Assert(!BezelRegistry.CanAutoInstall("MainMenu", false), "MainMenu + non-playable blocked");
            TestRunner.Assert(!BezelRegistry.CanAutoInstall("MainMenu", true), "MainMenu blocked even if gameState flips early");
            TestRunner.Assert(!BezelRegistry.CanAutoInstall("mainmenu", true), "scene comparison is case-insensitive");
            TestRunner.Assert(!BezelRegistry.CanAutoInstall("GameWorld", false), "Editor/Encyclopedia/Menu on GameWorld blocked");
            TestRunner.Assert(BezelRegistry.CanAutoInstall("GameWorld", true), "GameWorld + playable allowed");
            TestRunner.Assert(BezelRegistry.CanAutoInstall("", true), "empty scene name allowed when playable");
            TestRunner.Assert(BezelRegistry.CanAutoInstall(null, true), "null scene name allowed when playable");
        });

        TestRunner.Run("AvBindMath.HashChars returns non-zero basis for empty buffers and separates content", () =>
        {
            ulong emptyNull = AvBindMath.HashChars(null, 0);
            ulong emptyArr = AvBindMath.HashChars(Array.Empty<char>(), 0);
            char[] a = "READY".ToCharArray();
            char[] b = "HOLD!".ToCharArray();
            ulong hashA = AvBindMath.HashChars(a, a.Length);
            ulong hashB = AvBindMath.HashChars(b, b.Length);

            TestRunner.Assert(emptyNull != 0UL, "empty null buffer hash is non-zero");
            TestRunner.AssertEqual(emptyNull, emptyArr, "empty buffer hash is stable");
            TestRunner.Assert(hashA != emptyArr, "non-empty hash differs from empty");
            TestRunner.Assert(hashA != hashB, "distinct strings produce distinct hashes");
            TestRunner.AssertEqual(hashA, AvBindMath.HashChars("READY".ToCharArray(), 5), "identical content matches");
        });

        TestRunner.Run("MinHeap<int> pops ascending and Clear resets count cleanly", () =>
        {
            var heap = new MinHeap<int>();
            heap.Push(30, 30f);
            heap.Push(10, 10f);
            heap.Push(20, 20f);
            heap.Push(5, 5f);
            TestRunner.AssertEqual(4, heap.Count, "count after pushes");
            TestRunner.AssertEqual(5, heap.Pop(out float k0), "first pop smallest");
            TestRunner.AssertNear(5f, k0, 1e-6f, "first key");
            TestRunner.AssertEqual(10, heap.Pop(out _), "second pop");
            heap.Clear();
            TestRunner.AssertEqual(0, heap.Count, "count after Clear");
            heap.Push(42, 1f);
            TestRunner.AssertEqual(42, heap.Peek(out _), "reusable after Clear");
        });

        TestRunner.Run("RoadGraphPathfinder finds optimal path, NearestReached, and survives generation rollover", () =>
        {
            // Nodes 0-1-2 connected, node 3 disconnected near node 2.
            float[] x = { 0f, 100f, 200f, 250f };
            float[] y = { 0f, 0f, 0f, 0f };
            float[] z = { 0f, 0f, 0f, 0f };
            int[] offset = { 0, 1, 3, 4, 4 };
            int[] to = { 1, 0, 2, 1 };
            float[] len = { 100f, 100f, 100f, 100f };
            var graph = new RoadGraphCsr(4, x, y, z, offset, to, len, admissibleHeuristic: true);
            var finder = new RoadGraphPathfinder();
            var path = new List<int>();

            TestRunner.AssertEqual(2, graph.FindNearestNode(190f, 0f, 0f), "nearest node");
            TestRunner.Assert(finder.FindPath(graph, 0, 2, path), "connected path found");
            TestRunner.AssertEqual(3, path.Count, "3-node path");
            TestRunner.AssertEqual(0, path[0], "starts at 0");
            TestRunner.AssertEqual(1, path[1], "passes 1");
            TestRunner.AssertEqual(2, path[2], "ends at 2");

            TestRunner.Assert(!finder.FindPath(graph, 0, 3, path), "disconnected path fails");
            TestRunner.AssertEqual(0, path.Count, "failed search clears path");
            TestRunner.AssertEqual(2, finder.NearestReached(graph, 3), "nearest reached node to 3 is 2");

            // Rollover guard must clear seenGen/closedGen and continue returning correct paths.
            finder.SetGenerationForTest(int.MaxValue);
            TestRunner.Assert(finder.FindPath(graph, 0, 2, path), "path succeeds across generation rollover");
            TestRunner.AssertEqual(1, finder.Generation, "generation wraps cleanly to 1");
            TestRunner.AssertEqual(3, path.Count, "rolled-over path intact");
        });

        TestRunner.Run("StateSlot<T> enforces reference-checked lease unbind and clean unregister", () =>
        {
            const string slotName = "Test.CoreUiAiPerf.Slot";
            var slot = new StateSlot<string>(slotName);
            try
            {
                Action releaseFirst = slot.Bind("first", "OwnerA");
                TestRunner.Assert(slot.Available, "slot bound");
                TestRunner.AssertEqual("OwnerA", slot.ProviderName, "provider name recorded");

                Action releaseSecond = slot.Bind("second", "OwnerB");
                releaseFirst();
                TestRunner.AssertEqual("second", slot.Current, "stale lease cannot unbind newer provider");
                releaseSecond();
                TestRunner.Assert(!slot.Available, "current lease unbinds cleanly");
            }
            finally
            {
                slot.Unregister();
            }
            TestRunner.Assert(!StateHub.IsRegistered(slotName), "slot unregistered from StateHub");
        });

        TestRunner.Run("ExtensionRegistry<T> orders entries, deduplicates keys, and advances revision", () =>
        {
            var reg = new ExtensionRegistry<string>(
                sameKey: (a, b) => string.Equals(a, b, StringComparison.Ordinal),
                order: (a, b) => string.Compare(a, b, StringComparison.Ordinal));
            TestRunner.Assert(reg.Add("beta"), "add beta");
            int rev1 = reg.Revision;
            TestRunner.Assert(!reg.Add("beta"), "duplicate rejected");
            TestRunner.AssertEqual(rev1, reg.Revision, "rejected add does not bump revision");
            TestRunner.Assert(reg.Add("alpha"), "add alpha");
            TestRunner.AssertEqual("alpha", reg.Items[0], "alpha sorted first");
            TestRunner.AssertEqual("beta", reg.Items[1], "beta sorted second");
            TestRunner.Assert(reg.Remove("alpha"), "remove alpha");
            TestRunner.AssertEqual(1, reg.Items.Count, "one item left");
            reg.Clear();
            TestRunner.AssertEqual(0, reg.Items.Count, "cleared");
        });

        TestRunner.Run("Wave 3 Core UI / State source contracts hold", () =>
        {
            string mfdPage = Read("src", "Core", "Ui", "MfdPage.cs");
            AssertContains(mfdPage, "BezelRegistry.CanAutoInstall(scene.name, isPlayableState: true);", "MfdPageHost gates auto-install via BezelRegistry");
            AssertContains(mfdPage, "GameState.SinglePlayer && state != GameState.Multiplayer", "MfdPageHost requires playable gameState");
            AssertContains(mfdPage, "BoscaliSummer.Core.Game.MfdPanelInstaller.ClearSharedMfd();", "MfdPageHost clears shared MFD cache");

            string avBundle = Read("src", "Core", "Ui", "AvBundle.cs");
            int loadIconsIdx = avBundle.IndexOf("LoadIcons(log, sdf);", StringComparison.Ordinal);
            int uiFontsIdx = avBundle.IndexOf("uiBundle.LoadAllAssets<TMP_FontAsset>()", StringComparison.Ordinal);
            TestRunner.Assert(loadIconsIdx >= 0 && uiFontsIdx > loadIconsIdx, "AvBundle loads icon bundle before uiBundle fonts");
            AssertContains(avBundle, "if (f == null || Fonts.ContainsKey(f.name) || !Usable(f, sdf, log)) continue;", "AvBundle skips already-loaded font names before rebuilding material");

            string avNote = Read("src", "Core", "Ui", "Fui", "AvNote.cs");
            AssertContains(avNote, "AvBindMath.HashChars(textBuffer, len)", "AvNote hashes StringBuilder buffer before SetCharArray");
            AssertContains(avNote, "text.SetCharArray(textBuffer, 0, len);", "AvNote retains zero-alloc SetCharArray path");

            string keyHints = Read("src", "Core", "Ui", "KeyHints.cs");
            AssertContains(keyHints, "pen.Place(", "KeyHints renders on GlassPen");
            AssertContains(keyHints, "pen.Begin();", "KeyHints opens GlassPen batch before drawing");
            AssertContains(keyHints, "pen.Quiet = drawnQuiet;", "KeyHints applies focus quiet state on GlassPen");

            string cmdOverlay = Read("src", "Core", "State", "CommandOverlayState.cs");
            AssertContains(cmdOverlay, "internal static void ClearEvents() => GameLine = null;", "TacticalLog exposes ClearEvents");
            AssertContains(cmdOverlay, "TacticalLog.ClearEvents();", "CommandOverlayState.ClearBindings clears TacticalLog.GameLine");

            string pilotTier = Read("src", "Core", "State", "PilotTierState.cs");
            AssertContains(pilotTier, "nextPruneAt = System.Math.Max(PruneAt, pilots.Count + 64);", "PilotTierState backs off prune threshold when >256 alive aircraft");

            string jobBoard = Read("src", "Core", "State", "JobBoardState.cs");
            AssertNotContains(jobBoard, "providers", "JobBoardState drops dead providers field");
        });

        TestRunner.EndSuite();
    }

    private static string Read(params string[] parts) => File.ReadAllText(TestRepo.Path(parts));

    private static void AssertContains(string text, string expected, string label)
    {
        TestRunner.Assert(text.Contains(expected, StringComparison.Ordinal), label);
    }

    private static void AssertNotContains(string text, string forbidden, string label)
    {
        TestRunner.Assert(!text.Contains(forbidden, StringComparison.Ordinal), label);
    }
}
