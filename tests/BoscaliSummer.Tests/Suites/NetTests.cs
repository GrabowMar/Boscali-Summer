using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Net;
using Mirage.Serialization;

namespace BoscaliSummer.Tests.Suites;

internal static class NetTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("6. Core.Net (SenderThrottle, NetText, FieldRepairMessage)");

        TestRunner.Run("SenderThrottle.Allow rate-limits per sender with exact expiry boundary", () =>
        {
            var throttle = new SenderThrottle(capacity: 4);

            TestRunner.Assert(throttle.Allow(1001UL, 10f, 2f), "first request from 1001 allowed");

            TestRunner.Assert(!throttle.Allow(1001UL, 10.5f, 2f), "1001 rejected at 10.5 < 12");
            TestRunner.Assert(!throttle.Allow(1001UL, 11.99f, 2f), "1001 rejected at 11.99 < 12");

            TestRunner.Assert(throttle.Allow(1002UL, 10.5f, 2f), "1002 allowed independently");
            TestRunner.Assert(!throttle.Allow(1002UL, 11.0f, 2f), "1002 rate-limited on repeat");

            TestRunner.Assert(throttle.Allow(1001UL, 12.0f, 2f), "1001 allowed at exact expiry 12.0");
            TestRunner.Assert(!throttle.Allow(1001UL, 13.5f, 2f), "1001 rate-limited under new window < 14");
            TestRunner.Assert(throttle.Allow(1001UL, 14.0f, 2f), "1001 allowed at 14.0");

            TestRunner.Assert(throttle.Allow(1003UL, 5f, 0f), "zero interval first call");
            TestRunner.Assert(throttle.Allow(1003UL, 5f, 0f), "zero interval immediate second call");
        });

        TestRunner.Run("SenderThrottle.Allow enforce=false bypasses rate limit for tracked senders while preserving capacity cap", () =>
        {
            var throttle = new SenderThrottle(capacity: 2);

            TestRunner.Assert(throttle.Allow(1UL, 5f, 10f), "sender 1 initial allow (until=15)");
            TestRunner.Assert(!throttle.Allow(1UL, 6f, 10f, enforce: true), "sender 1 blocked when enforce=true");

            TestRunner.Assert(throttle.Allow(1UL, 6f, 10f, enforce: false), "sender 1 allowed when enforce=false");
            TestRunner.Assert(!throttle.Allow(1UL, 15.5f, 10f, enforce: true), "bypass pushed lockout window to 16");
            TestRunner.Assert(throttle.Allow(1UL, 16.0f, 10f, enforce: true), "sender 1 allowed at 16.0");

            TestRunner.Assert(throttle.Allow(2UL, 6f, 5f), "sender 2 occupies second slot");

            TestRunner.Assert(!throttle.Allow(3UL, 6f, 1f, enforce: true), "sender 3 rejected at capacity (enforce=true)");
            TestRunner.Assert(!throttle.Allow(3UL, 6f, 1f, enforce: false), "sender 3 rejected at capacity even with enforce=false");

            TestRunner.Assert(throttle.Allow(2UL, 7f, 5f, enforce: false), "tracked sender 2 still bypasses at capacity");
        });

        TestRunner.Run("SenderThrottle.Prune evicts stale entries after StaleAfter, respects PruneInterval, and invokes callback", () =>
        {
            var throttle = new SenderThrottle(capacity: 2);
            var removed = new List<ulong>();

            TestRunner.Assert(throttle.Allow(10UL, 1f, 1f), "sender 10 allowed (until=2)");
            TestRunner.Assert(throttle.Allow(20UL, 20f, 5f), "sender 20 allowed (until=25)");
            TestRunner.Assert(!throttle.Allow(30UL, 20f, 1f), "table full at capacity 2");

            throttle.Prune(32f, id => removed.Add(id));
            TestRunner.AssertEqual(0, removed.Count, "exact StaleAfter boundary (30s) not yet stale");

            throttle.Prune(35f, id => removed.Add(id));
            TestRunner.AssertEqual(0, removed.Count, "PruneInterval gates pruning before t=42");

            throttle.Prune(42f, id => removed.Add(id));
            TestRunner.AssertEqual(1, removed.Count, "1 stale sender pruned at t=42");
            TestRunner.AssertEqual(10UL, removed[0], "sender 10 evicted");

            TestRunner.Assert(throttle.Allow(30UL, 42f, 1f), "freed slot admits sender 30");
            TestRunner.Assert(throttle.Allow(20UL, 42f, 1f), "sender 20 still tracked and refreshes");

            throttle.Prune(100f);
            TestRunner.Assert(throttle.Allow(40UL, 100f, 1f), "slot 1 available after null-callback Prune");
            TestRunner.Assert(throttle.Allow(50UL, 100f, 1f), "slot 2 available after null-callback Prune");
            TestRunner.Assert(!throttle.Allow(60UL, 100f, 1f), "capacity 2 enforced again");
        });

        TestRunner.Run("SenderThrottle.Clear resets active throttles and capacity", () =>
        {
            var throttle = new SenderThrottle(capacity: 2);

            TestRunner.Assert(throttle.Allow(1UL, 10f, 100f), "sender 1 allowed");
            TestRunner.Assert(throttle.Allow(2UL, 10f, 100f), "sender 2 allowed");
            TestRunner.Assert(!throttle.Allow(1UL, 11f, 1f), "sender 1 throttled");
            TestRunner.Assert(!throttle.Allow(3UL, 11f, 1f), "sender 3 blocked by capacity");

            throttle.Clear();

            TestRunner.Assert(throttle.Allow(1UL, 11f, 1f), "sender 1 allowed immediately after Clear");
            TestRunner.Assert(throttle.Allow(3UL, 11f, 1f), "sender 3 allowed after Clear freed capacity");
            TestRunner.Assert(!throttle.Allow(2UL, 11f, 1f), "capacity 2 still applies after Clear");
        });

        TestRunner.Run("NetText.Clip handles null, empty, exact, under-limit, and truncated strings", () =>
        {
            TestRunner.AssertEqual("", NetText.Clip(null, 10), "null returns empty");
            TestRunner.AssertEqual("", NetText.Clip("", 10), "empty returns empty");
            TestRunner.AssertEqual("alpha", NetText.Clip("alpha", 10), "shorter string preserved");
            TestRunner.AssertEqual("alpha", NetText.Clip("alpha", 5), "exact-length string preserved");
            TestRunner.AssertEqual("alpha", NetText.Clip("alphabet", 5), "over-limit string clipped");
            TestRunner.AssertEqual("", NetText.Clip("alpha", 0), "max 0 clips to empty");
        });

        TestRunner.Run("FieldRepairMessage reads back what the host wrote and stops at another protocol", () =>
        {
            foreach (int parts in new[] { 0, 5, 255 })
            {
                var hitPoints = new float[parts];
                for (int i = 0; i < parts; i++) hitPoints[i] = i == 1 ? float.NaN : 100f - i * 1.5f;
                var writer = new NetworkWriter();
                FieldRepairMessage.Write(writer, new FieldRepairMessage
                {
                    Protocol = FieldRepairMessage.ProtocolVersion, Unit = 3_000_000_000u, HitPoints = hitPoints,
                });
                var reader = new NetworkReader(writer.Bytes.ToArray());
                FieldRepairMessage read = FieldRepairMessage.Read(reader);

                TestRunner.AssertEqual(FieldRepairMessage.ProtocolVersion, read.Protocol, "protocol");
                TestRunner.AssertEqual(3_000_000_000u, read.Unit, "unit");
                TestRunner.AssertEqual(parts, read.HitPoints.Length, "part count");
                for (int i = 0; i < parts; i++) TestRunner.AssertEqual(hitPoints[i], read.HitPoints[i], $"part {i} of {parts}");
                TestRunner.AssertEqual(writer.Bytes.Count, reader.Position, "every byte read");
            }

            var newer = new NetworkReader(new byte[] { FieldRepairMessage.ProtocolVersion + 1 });
            TestRunner.AssertEqual(FieldRepairMessage.ProtocolVersion + 1, (int)FieldRepairMessage.Read(newer).Protocol, "other protocol");
        });

        TestRunner.EndSuite();
    }
}
