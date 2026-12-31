using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Multiplayer.Domain;
using Mirage;
using Mirage.Serialization;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

/// <summary>
/// Unit and contract tests for Wave 3 <c>Core.Net</c> and <c>Features.Multiplayer</c> performance and safety fixes.
/// </summary>
internal static class NetMpPerfTests
{
    private sealed class StubPeer : INetworkPlayer
    {
        public bool IsHost { get; set; }
        public bool IsConnected { get; set; } = true;
        public bool IsAuthenticated { get; set; } = true;
        public bool SceneIsReady { get; set; } = true;
        public bool HasCharacter { get; set; } = true;
        public int SentCount { get; private set; }
        public void Send<T>(T message) => SentCount++;
    }

    public static void Run()
    {
        TestRunner.BeginSuite("NetMpPerf (Core.Net & Multiplayer Wave 3)");

        TestRunner.Run("SenderThrottle rejects non-finite timestamps and empty Prune leaves nextPrune armed", () =>
        {
            var throttle = new SenderThrottle(capacity: 2);
            throttle.Prune(100f);
            TestRunner.Assert(!throttle.Allow(1UL, float.NaN, 1f), "NaN timestamp rejected");
            TestRunner.Assert(!throttle.Allow(1UL, float.PositiveInfinity, 1f), "Inf timestamp rejected");
            TestRunner.Assert(!throttle.Allow(1UL, float.NegativeInfinity, 1f), "-Inf timestamp rejected");
            TestRunner.AssertEqual(0, throttle.Count, "no poisoned entries added");

            TestRunner.Assert(throttle.Allow(1UL, 1f, 1f), "sender 1 allowed");
            TestRunner.Assert(throttle.Allow(2UL, 1f, 1f), "sender 2 allowed");
            throttle.Prune(33f);
            TestRunner.AssertEqual(0, throttle.Count, "stale entries pruned on time despite earlier empty Prune");
        });

        TestRunner.Run("FieldRepairMessage.Write handles null and >255 HitPoints without corrupting reader stream", () =>
        {
            var nullWriter = new NetworkWriter();
            FieldRepairMessage.Write(nullWriter, new FieldRepairMessage
            {
                Protocol = FieldRepairMessage.ProtocolVersion,
                Unit = 42u,
                HitPoints = null,
            });
            var nullReader = new NetworkReader(nullWriter.Bytes.ToArray());
            FieldRepairMessage nullRead = FieldRepairMessage.Read(nullReader);
            TestRunner.AssertEqual(0, nullRead.HitPoints.Length, "null HitPoints encodes as 0");
            TestRunner.AssertEqual(nullWriter.Bytes.Count, nullReader.Position, "null stream fully consumed");

            var oversized = new float[260];
            for (int i = 0; i < oversized.Length; i++) oversized[i] = i * 0.25f;
            var overWriter = new NetworkWriter();
            FieldRepairMessage.Write(overWriter, new FieldRepairMessage
            {
                Protocol = FieldRepairMessage.ProtocolVersion,
                Unit = 99u,
                HitPoints = oversized,
            });
            var overReader = new NetworkReader(overWriter.Bytes.ToArray());
            FieldRepairMessage overRead = FieldRepairMessage.Read(overReader);
            TestRunner.AssertEqual(255, overRead.HitPoints.Length, "oversized HitPoints capped at 255");
            TestRunner.AssertEqual(overWriter.Bytes.Count, overReader.Position, "capped stream fully consumed");
        });

        TestRunner.Run("NetHub.SendTo gates connected/authenticated peers and ResetForScene clears stale peers on server stop", () =>
        {
            var root = new GameObject("NetMpPerfHub");
            var net = root.AddComponent<NetHub>();
            MethodInfo update = typeof(NetHub).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            float savedTime = Time.unscaledTime;
            try
            {
                var serverHandler = new MessageHandler();
                var server = new NetworkServer { Active = true, MessageHandler = serverHandler };
                GameAccess.NetworkManagerOverride = new NetworkManagerNuclearOption { Server = server };
                net.Poll();

                var dead = new StubPeer { IsConnected = false, IsAuthenticated = true };
                var unauth = new StubPeer { IsConnected = true, IsAuthenticated = false };
                var live = new StubPeer { IsConnected = true, IsAuthenticated = true };
                net.SendTo(dead, (byte)1);
                net.SendTo(unauth, (byte)1);
                net.SendTo(live, (byte)1);
                TestRunner.AssertEqual(0, dead.SentCount, "disconnected peer skipped");
                TestRunner.AssertEqual(0, unauth.SentCount, "unauthenticated peer skipped");
                TestRunner.AssertEqual(1, live.SentCount, "live authenticated peer sent");

                net.MarkModded(live);
                TestRunner.AssertEqual(1, net.Modded.Count, "modded peer tracked");

                server.Active = false;
                server.MessageHandler = null;
                net.ResetForScene();
                TestRunner.AssertEqual(0, net.Modded.Count, "ResetForScene clears Modded when server stopped across scene load");

                server.Active = true;
                server.MessageHandler = new MessageHandler();
                net.Poll();
                var peerA = new StubPeer();
                var peerB = new StubPeer();
                net.MarkModded(peerA);
                net.MarkModded(peerB);
                var disconnected = new List<INetworkPlayer>();
                Action unreg = null;
                net.PeerDisconnected += p =>
                {
                    disconnected.Add(p);
                    if (disconnected.Count == 1)
                        unreg = net.RegisterMessage<byte>((w, b) => w.WriteByte(b), r => r.ReadByte());
                };
                peerA.IsConnected = false;
                peerB.IsConnected = false;
                net.Poll();
                unreg?.Invoke();
                TestRunner.AssertEqual(2, disconnected.Count, "re-entrant Poll inside PeerDisconnected preserves both disconnect notifications");

                var replayPeer = new StubPeer();
                Time.unscaledTime = 50f;
                net.ScheduleJoinReplay(replayPeer, _ => net.ResetForScene(), 1f, 2f);
                Time.unscaledTime = 55f;
                update?.Invoke(net, null);
                TestRunner.Assert(true, "DrainScheduledReplays survives re-entrant ResetForScene");
            }
            finally
            {
                Time.unscaledTime = savedTime;
                GameAccess.ServerActiveOverride = false;
                GameAccess.NetworkManagerOverride = null;
                UnityEngine.Object.Destroy(root);
            }
        });

        TestRunner.Run("TokenBucket.Clear resets nextPrune and CommsText.Bearing guards NaN/Infinity", () =>
        {
            var bucket = new TokenBucket(capacity: 2f, refillPerSecond: 1f, maxSenders: 2);
            TestRunner.Assert(bucket.TryTake(1UL, 100f, 1f), "sender 1 takes token at t=100");
            bucket.Clear();
            TestRunner.Assert(bucket.TryTake(2UL, 1f, 1f), "sender 2 allowed at t=1");
            TestRunner.Assert(bucket.TryTake(3UL, 1f, 1f), "sender 3 allowed at t=1");
            TestRunner.Assert(!bucket.TryTake(4UL, 2f, 1f), "capacity 2 blocks sender 4 at t=2");
            TestRunner.Assert(bucket.TryTake(4UL, 32f, 1f), "nextPrune reset lets stale senders prune at lower clock t=32 (<130)");

            TestRunner.AssertEqual(0, CommsText.Bearing(float.NaN, 0f, 10f, 10f), "NaN fromX returns 0");
            TestRunner.AssertEqual(0, CommsText.Bearing(0f, 0f, float.PositiveInfinity, 10f), "Inf toX returns 0");
            TestRunner.AssertEqual(90, CommsText.Bearing(0f, 0f, 100f, 0f), "due east remains 90");
        });

        TestRunner.Run("HostValueChunks.Fits keeps +1 clipped values rejected while restoring HostValueLedger symmetry", () =>
        {
            string maxKey = new string('k', HostValueChunks.MaximumKeyLength);
            string overKey = new string('k', HostValueChunks.MaximumKeyLength + 1);
            string maxVal = new string('v', HostValueChunks.MaximumValueLength);
            string overVal = new string('v', HostValueChunks.MaximumValueLength + 1);
            TestRunner.Assert(HostValueChunks.Fits(maxKey, maxVal), "exact max key/value fits");
            TestRunner.Assert(!HostValueChunks.Fits(overKey, maxVal), "max+1 key remains rejected");
            TestRunner.Assert(!HostValueChunks.Fits(maxKey, overVal), "max+1 value remains rejected");

            var store = new Dictionary<string, string>(StringComparer.Ordinal) { ["A/B"] = "local" };
            var ledger = new HostValueLedger();
            TestRunner.Assert(ledger.Apply("A/B", "host1", k => store[k], (k, v) => store[k] = v), "first host override applied");
            TestRunner.Assert(ledger.Apply("A/B", "host2", k => store[k], (k, v) => store[k] = v), "second host override applied");
            TestRunner.AssertEqual("host2", store["A/B"], "latest host value active");
            ledger.Restore((k, v) => store[k] = v);
            TestRunner.AssertEqual("local", store["A/B"], "original local value restored");
            TestRunner.AssertEqual(0, ledger.Count, "ledger cleared after restore");
        });

        TestRunner.EndSuite();
    }
}
