using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Tests.Suites;

internal static class WarNoticeTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("War notices");

        TestRunner.Run("Only a base that was ours is lost, and it is lost once", () =>
        {
            const byte us = 1, them = 2;
            string Text(byte before, byte owner) => WarNotices.Capture(7, "Alpha", before, owner, us).Text;

            TestRunner.AssertEqual("Alpha: ENEMY DRIVEN OUT", Text(them, 0), "we are taking their base");
            TestRunner.AssertEqual("Alpha SECURED!", Text(0, us), "and now we hold it");
            TestRunner.AssertEqual("Alpha LOST!", Text(us, 0), "they are taking ours");
            TestRunner.AssertEqual("ENEMY HOLDS Alpha", Text(0, them), "a neutral base falls to them without a second loss");
            TestRunner.AssertEqual("Alpha LOST!", Text(us, them), "a base taken in one step is still lost");
        });

        TestRunner.EndSuite();
    }
}
