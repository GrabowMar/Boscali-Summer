using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Ops
{
    internal static class OpsWords
    {
        public const byte MaxOutcome = (byte)OpOutcome.Offline;

        public static string Short(OpKind kind) => kind == OpKind.Asat ? "ASAT" : kind == OpKind.ZeroDay ? "ZERO-DAY" : kind == OpKind.Fob ? "FOB" : "NONE";

        public static string Bird(int id) => id >= 0 && id < GeoSpace.Names.Length ? GeoSpace.Names[id] : "UNKNOWN";

        public static string Of(OpOutcome outcome, int detail = 0)
        {
            switch (outcome)
            {
                case OpOutcome.None: return "";
                case OpOutcome.NoTarget: return "NEGATIVE: NO SUCH TARGET — PICK ONE FROM THE LIST";
                case OpOutcome.RateLimited: return "NEGATIVE: RATE LIMITED — SLOW DOWN";
                case OpOutcome.Unavailable: return "NEGATIVE: OPERATIONS UNAVAILABLE — TRY AGAIN";
                default: return "NEGATIVE: OPERATIONS OFFLINE — NO CYBER OR SOF ASSETS";
            }
        }

        public static string Ping(OpKind kind, OpPingPhase phase, string name, int detail = 0)
        {
            string who = string.IsNullOrWhiteSpace(name) ? "ENEMY" : name.Trim().ToUpperInvariant();
            switch (kind)
            {
                case OpKind.Asat:
                    return phase == OpPingPhase.Half ? who + " IS DECRYPTING YOUR SATELLITE TRACK" :
                        phase == OpPingPhase.Execute ? "ASAT STRIKE COUNTDOWN — " + who + " LAUNCHER IS UP" :
                        phase == OpPingPhase.Launch ? "ASAT LAUNCH DETECTED" : "SAT LOST: " + Bird(detail);
                case OpKind.ZeroDay:
                    return phase == OpPingPhase.Half ? who + " IS PROBING YOUR SAM NET" : "SAM NET FAILURE IMMINENT — " + who + " ZERO-DAY";
                case OpKind.Fob:
                    return phase == OpPingPhase.Half ? who + " IS PREPARING A FORWARD BASE" : who + " FORWARD BASE GOING LIVE";
                default:
                    return "ENEMY OPERATION";
            }
        }

        public static string Event(OpEventKind kind, OpKind op)
        {
            string tag = Short(op);
            switch (kind)
            {
                case OpEventKind.Started: return tag + " OPERATION STARTED";
                case OpEventKind.Half: return tag + " BAR PAST 50 % — ENEMY MAY HAVE NOTICED";
                case OpEventKind.Execute: return tag + " EXECUTE T-60 — PROTECT THE ANCHOR";
                case OpEventKind.Fired: return tag + " EXECUTED";
                case OpEventKind.Broken: return tag + " BROKEN — HALF RETURNED, RESTART AT 50 %";
                case OpEventKind.CounterTrace: return tag + " COUNTER-TRACED — BAR -10 %";
                case OpEventKind.Stalled: return tag + " NEEDS FUNDING";
                case OpEventKind.Resumed: return tag + " FUNDING RESUMED";
                case OpEventKind.Cancelled: return tag + " CANCELLED";
                case OpEventKind.Retargeted: return tag + " TARGET CHANGED";
                default: return tag + " COMPLETE";
            }
        }
    }
}
