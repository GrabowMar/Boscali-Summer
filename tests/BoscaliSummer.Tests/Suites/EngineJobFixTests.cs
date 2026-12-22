using System;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Tests.Suites;

internal static class EngineJobFixTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Engine job fix (writes only into the engine build it was written for)");

        TestRunner.Run("Any other engine build is left alone", () =>
        {
            byte[] shipped = EngineJobFix.Shipped.ToArray();
            var image = new byte[EngineJobFix.Room + EngineJobFix.Patch.Length];
            shipped.CopyTo(image, EngineJobFix.Hook);
            TestRunner.Assert(EngineJobFix.IsKnownEngine(image), "the shipped code is recognised");
            TestRunner.Assert(!EngineJobFix.IsKnownEngine(image.AsSpan(0, image.Length - 1)), "a smaller engine is not read past its end");
            for (int i = 0; i < shipped.Length; i++)
            {
                image[EngineJobFix.Hook + i] ^= 1;
                TestRunner.Assert(!EngineJobFix.IsKnownEngine(image), $"byte {i} differs");
                image[EngineJobFix.Hook + i] ^= 1;
            }
            image[^1] = 1;
            TestRunner.Assert(!EngineJobFix.IsKnownEngine(image), "the room for the patch is in use");
        });

        TestRunner.Run("The patch is the engine's own code in another order", () =>
        {
            byte[] shipped = EngineJobFix.Shipped.ToArray(), patch = EngineJobFix.Patch.ToArray(), hook = BitConverter.GetBytes(EngineJobFix.Jump);
            int write = shipped.Length - 14;
            TestRunner.Assert(patch.AsSpan(9, 14).SequenceEqual(shipped.AsSpan(write)), "the list entry is written first");
            TestRunner.Assert(patch.AsSpan(23, 22).SequenceEqual(shipped.AsSpan(8, 22)), "then the dependency is unlocked");
            TestRunner.Assert(EngineJobFix.Hook % 8 == 0 && hook.AsSpan(0, 2).SequenceEqual(shipped.AsSpan(0, 2)), "only the spare bytes change, in one write");
            TestRunner.AssertEqual(EngineJobFix.Room, EngineJobFix.Hook + 7 + BitConverter.ToInt32(hook, 3), "the way into the patch");
            TestRunner.AssertEqual(EngineJobFix.Unlock, EngineJobFix.Room + 9 + BitConverter.ToInt32(patch, 5), "the way back for a scheduled job");
            TestRunner.AssertEqual(EngineJobFix.Next, EngineJobFix.Room + 50 + BitConverter.ToInt32(patch, 46), "the way back for a batch job");
        });
    }
}
