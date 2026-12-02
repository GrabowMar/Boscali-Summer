using System.Collections.Generic;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Fronts;
using BoscaliSummer.Features.Support.Domain.Ops;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed class SpaceCommandHost
    {
        public const int Channel = 2;

        public const float PendingSeconds = 60f;

        private readonly byte protocol;
        private readonly SpaceNetHost ports;
        private readonly SpaceCommandLimiter limiter = new SpaceCommandLimiter();
        private readonly SpaceReplayCache cache = new SpaceReplayCache();
        private readonly List<int> stale = new List<int>(SpaceReplayCache.PerPlayer);

        public SpaceCommandHost(byte protocol, SpaceNetHost ports) { this.protocol = protocol; this.ports = ports; }
        public SpaceReplayCache Cache => cache;

        public bool Admit(ulong player, float wall) => limiter.Admit(player, wall);

        public void ResetForScene() { limiter.Clear(); cache.Clear(); }

        public bool Handle(ulong player, in SpaceCommand command, int epoch, float wall, out SpaceReply reply)
        {
            reply = default;
            if (player == 0 || command.Protocol != protocol || !command.Mutating || command.RequestId <= 0) return false;
            if (!limiter.Admit(player, wall)) { reply = Refusal(command, RefusalKind.Limited); return true; }
            switch (cache.Find(player, epoch, Channel, command, out SpaceReply known))
            {
                case SpaceReplayCache.Lookup.Mismatch: reply = Refusal(command, RefusalKind.Changed); return true;
                case SpaceReplayCache.Lookup.Replay: reply = known.AsReplay(); return true;
                case SpaceReplayCache.Lookup.Pending:

                    if (ports.TryTaskedResult(player, command.RequestId, out TaskedResult now) && now.Final)
                    {
                        SpaceReply final = ForTasked(command.Kind, command.RequestId, now);
                        cache.Resolve(player, epoch, Channel, command.RequestId, final);
                        reply = final.AsReplay();
                    }
                    else reply = known.AsReplay();
                    return true;
            }
            if (!cache.Begin(player, epoch, Channel, command, ports.Now) && !(SettleStale(player, epoch) && cache.Begin(player, epoch, Channel, command, ports.Now)))
            {
                reply = Refusal(command, RefusalKind.Busy);
                return true;
            }
            try
            {
                reply = Execute(player, command);
                cache.Complete(player, epoch, Channel, command.RequestId, reply, reply.Pending);
            }
            catch
            {
                cache.Abort(player, epoch, Channel, command.RequestId);
                throw;
            }
            return true;
        }

        private bool SettleStale(ulong player, int epoch)
        {
            if (cache.StalePending(player, ports.Now, PendingSeconds, stale) == 0) return false;
            for (int i = 0; i < stale.Count; i++)
            {
                int request = stale[i];
                if (ports.TryTaskedResult(player, request, out TaskedResult result) && result.Final)
                    cache.Resolve(player, epoch, Channel, request, ForTasked(SpaceCommandKind.ClaimTasked, request, result));
                else
                    cache.Abort(player, epoch, Channel, request);
            }
            return true;
        }

        public SpaceReply Resolved(ulong player, int epoch, int requestId, in TaskedResult result)
        {
            SpaceReply final = ForTasked(SpaceCommandKind.ClaimTasked, requestId, result);
            cache.Resolve(player, epoch, Channel, requestId, final);
            return final;
        }

        private SpaceReply Execute(ulong player, in SpaceCommand c)
        {
            switch (c.Kind)
            {
                case SpaceCommandKind.Mark:
                    MarkVerdict verdict = ports.Mark(player, c.Target);
                    if (verdict == MarkVerdict.Capacity) verdict = MarkVerdict.NoContact;
                    return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)verdict);
                case SpaceCommandKind.SendTasked:
                    return ForTasked(c.Kind, c.RequestId, ports.Send(player, c.RequestId, c.Ids));
                case SpaceCommandKind.SendOrbitalIntel:
                    return ForTasked(c.Kind, c.RequestId, ports.OrbitalIntel(player, c.RequestId, c.Target));
                case SpaceCommandKind.CyberHop:
                case SpaceCommandKind.CyberBurn:
                case SpaceCommandKind.CyberDrop:
                case SpaceCommandKind.CyberPurge:

                    CyberResult done = ports.Cyber(player, c.Kind, c.Target);
                    return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)done.Outcome, done.NodeId, done.Charged, done.Detail);
                case SpaceCommandKind.SofRaise:
                case SpaceCommandKind.SofOrder:
                case SpaceCommandKind.SofMission:
                case SpaceCommandKind.SofDivert:
                case SpaceCommandKind.SofSweep:

                    SofResult ran = ports.Sof(player, c);
                    return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)ran.Outcome, ran.Slot, ran.Charged, ran.Detail);
                case SpaceCommandKind.OpFund:
                case SpaceCommandKind.OpPlan:
                case SpaceCommandKind.OpCancel:

                    OpResult did = ports.Ops(player, c);
                    return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)did.Outcome, (int)did.Kind, did.Charged, did.Detail);
                case SpaceCommandKind.FrontDirective:
                case SpaceCommandKind.FrontPriority:
                case SpaceCommandKind.FrontFocus:
                case SpaceCommandKind.FrontQueue:
                case SpaceCommandKind.FrontDonate:
                case SpaceCommandKind.RelocateBird:
                case SpaceCommandKind.TruckMove:
                case SpaceCommandKind.RephaseBird:
                case SpaceCommandKind.BookPass:
                case SpaceCommandKind.CancelPass:
                case SpaceCommandKind.Deorbit:
                case SpaceCommandKind.SetAutoEvade:
                case SpaceCommandKind.Rehome:
                case SpaceCommandKind.SetAutoRebuild:
                case SpaceCommandKind.AirIntercept:

                    FrontResult fronted = ports.Front(player, c);
                    return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)fronted.Outcome, 0, fronted.Charged, fronted.Detail, false, SpaceWire.Clean(fronted.By, SpaceReply.MaxClaimant));
                case SpaceCommandKind.ClaimTasked:
                    return ForTasked(c.Kind, c.RequestId, ports.Claim(player, c.RequestId, c.Target));
                default:

                    return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)TaskedOutcome.Unavailable);
            }
        }

        private SpaceReply ForTasked(SpaceCommandKind kind, int requestId, in TaskedResult r)
        {
            string claimant = r.Outcome == TaskedOutcome.ClaimedByOther ? SpaceWire.Clean(ports.Claimant(r.CallId), SpaceReply.MaxClaimant) : "";
            return new SpaceReply(protocol, kind, requestId, (byte)r.Outcome, r.CallId, r.Charged, r.Detail, r.Replayed, claimant);
        }

        private enum RefusalKind : byte { Limited, Changed, Busy }

        private SpaceReply Refusal(in SpaceCommand c, RefusalKind why)
        {
            if (c.IsCyberVerb)
                return new SpaceReply(protocol, c.Kind, c.RequestId,
                    (byte)(why == RefusalKind.Limited ? CyberOutcome.RateLimited : why == RefusalKind.Changed ? CyberOutcome.NoTarget : CyberOutcome.Unavailable));
            if (c.IsSofVerb)
                return new SpaceReply(protocol, c.Kind, c.RequestId,
                    (byte)(why == RefusalKind.Limited ? SofOutcome.RateLimited : why == RefusalKind.Changed ? SofOutcome.NoTarget : SofOutcome.Unavailable));
            if (c.IsOpsVerb)
                return new SpaceReply(protocol, c.Kind, c.RequestId,
                    (byte)(why == RefusalKind.Limited ? OpOutcome.RateLimited : why == RefusalKind.Changed ? OpOutcome.NoTarget : OpOutcome.Unavailable));
            if (c.IsFrontVerb)
                return new SpaceReply(protocol, c.Kind, c.RequestId,
                    (byte)(why == RefusalKind.Limited ? FrontOutcome.RateLimited : why == RefusalKind.Changed ? FrontOutcome.BadAmount : FrontOutcome.Unavailable));
            if (c.Kind == SpaceCommandKind.Mark)
                return new SpaceReply(protocol, c.Kind, c.RequestId, (byte)(why == RefusalKind.Limited ? MarkVerdict.RateLimited : MarkVerdict.NoContact));
            return new SpaceReply(protocol, c.Kind, c.RequestId,
                (byte)(why == RefusalKind.Changed ? TaskedOutcome.Unavailable : TaskedOutcome.Busy), c.Kind == SpaceCommandKind.ClaimTasked ? c.Target : 0);
        }
    }
}
