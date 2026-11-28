using System;
using System.Globalization;
using BoscaliSummer.Features.Support.Domain.Space;

namespace BoscaliSummer.Features.Support.Domain.Cyber
{
    internal static class CyberNetWords
    {
        public static string Code(NodeKind kind) =>
            kind == NodeKind.Radar ? "RDR" : kind == NodeKind.SamC2 ? "SAM" : kind == NodeKind.Relay ? "RLY" : kind == NodeKind.Uplink ? "UPL" : "DC";

        public static string Name(NodeKind kind) =>
            kind == NodeKind.Radar ? "RADAR" : kind == NodeKind.SamC2 ? "SAM C2" : kind == NodeKind.Relay ? "RELAY" : kind == NodeKind.Uplink ? "UPLINK" : "DATA CENTER";

        public static string Node(NodeKind kind, int id) => Name(kind) + " #" + id.ToString(CultureInfo.InvariantCulture);

        public static int TraceTone(int trace) => trace >= 80 ? 2 : trace >= 50 ? 1 : 0;

        public static float HopProgress(in CyberIntrusionRow x, float now)
        {
            if (x.Phase != IntrusionPhase.Hopping || x.HopSeconds == 0) return 0f;
            float left = x.HopEndsAt - now;
            return Math.Clamp(1f - left / x.HopSeconds, 0f, 1f);
        }
    }

    internal enum CyberNoticeKind : byte { None, Held, Traced }

    internal sealed class CyberNoticeTracker : NoticeTrackerBase
    {
        private int lastSeq = -1;

        public void Reset() { lastSeq = -1; ResetGate(); }

        public CyberNoticeKind Observe(bool known, CyberStateData state, float now, bool quiet)
        {
            if (!known || state == null) { Reset(); return CyberNoticeKind.None; }
            int newest = 0;
            foreach (CyberEventRow e in state.Events) newest = Math.Max(newest, e.Seq);
            if (lastSeq < 0) { lastSeq = newest; return CyberNoticeKind.None; }
            CyberNoticeKind found = CyberNoticeKind.None;
            foreach (CyberEventRow e in state.Events)
            {
                if (e.Seq <= lastSeq || !e.Own) continue;
                if (e.Kind == CyberEventKind.Traced) found = CyberNoticeKind.Traced;
                else if (e.Kind == CyberEventKind.NodeHeld && found != CyberNoticeKind.Traced) found = CyberNoticeKind.Held;
            }
            lastSeq = Math.Max(lastSeq, newest);
            return Admit(found != CyberNoticeKind.None, now, quiet) ? found : CyberNoticeKind.None;
        }
    }
}
