using System;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Tests.Suites;

internal static class EngineHeapFixTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Engine heap fix (writes only into the engine build it was written for)");

        TestRunner.Run("Any other engine build is left alone", () =>
        {
            byte[] shipped = { 0x48, 0x85, 0xF6, 0x0F, 0x84, 0xE7, 0x00, 0x00, 0x00 };
            var image = new byte[EngineHeapFix.Offset + shipped.Length];
            shipped.CopyTo(image, EngineHeapFix.Offset);
            TestRunner.Assert(EngineHeapFix.IsKnownEngine(image), "the shipped code is recognised");
            TestRunner.Assert(!EngineHeapFix.IsKnownEngine(image.AsSpan(0, image.Length - 1)), "a smaller engine is not read past its end");
            for (int i = 0; i < shipped.Length; i++)
            {
                image[EngineHeapFix.Offset + i] ^= 1;
                TestRunner.Assert(!EngineHeapFix.IsKnownEngine(image), $"byte {i} differs");
                image[EngineHeapFix.Offset + i] ^= 1;
            }
        });
    }
}
