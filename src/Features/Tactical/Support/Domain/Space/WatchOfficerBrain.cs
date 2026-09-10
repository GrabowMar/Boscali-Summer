using System.Collections.Generic;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal interface IWatchHost
    {
        int Humans { get; }

        void Gather(float now, ref WatchInputs inputs, List<WatchTarget> targets, List<WatchSite> sites);

        MarkVerdict Mark(int contactId);

        TaskedOutcome Send(int[] markIds, int count);

        bool Scan(WatchScan kind, in WatchSite site);
    }

    internal sealed class WatchOfficerBrain
    {
        private readonly List<WatchTarget> targets = new List<WatchTarget>(SpaceContacts.MaxReveals);
        private readonly List<WatchSite> sites = new List<WatchSite>(8);
        private readonly int[] marked = new int[WatchOfficerPolicy.MaxTargets];
        private readonly int[] one = new int[1];

        public WatchOfficerPolicy Policy { get; } = new WatchOfficerPolicy();
        public int Posts, Marks, Scans, Failures, Thinks;
        public WatchWhy LastWhy { get; private set; }
        public WatchPlan LastPlan { get; private set; }

        public void Reset()
        {
            Policy.Reset();
            targets.Clear(); sites.Clear();
            Posts = Marks = Scans = Failures = Thinks = 0;
            LastWhy = WatchWhy.None; LastPlan = default;
        }

        public WatchPlan Step(IWatchHost host, float now)
        {
            if (!Policy.Due(now)) return WatchPlan.Idle(WatchWhy.NotDue);
            var inputs = new WatchInputs { Now = now, Humans = host.Humans };
            targets.Clear(); sites.Clear();
            host.Gather(now, ref inputs, targets, sites);
            WatchPlan plan = Policy.Think(inputs, targets, sites);
            Thinks++;
            if (plan.Why != WatchWhy.NotDue && Policy.HasStranded) RetryStranded(host, now);
            else if (plan.Action == WatchAction.Post) Post(host, plan, now);
            else if (plan.Action == WatchAction.Scan) Scan(host, plan, now);
            LastPlan = plan;
            LastWhy = plan.Why;
            return plan;
        }

        private void Post(IWatchHost host, in WatchPlan plan, float now)
        {
            int ok = 0;
            for (int i = 0; i < plan.Count; i++)
            {
                int id = plan.Id(i);
                Policy.NoteMarkAttempt(now);
                MarkVerdict verdict = host.Mark(id);
                if (verdict == MarkVerdict.Confirmed) { marked[ok++] = id; Marks++; continue; }
                one[0] = id;
                Policy.NoteFailed(one, 1, now);
            }
            if (ok == 0) { Failures++; return; }
            TaskedOutcome outcome = host.Send(marked, ok);
            if (outcome == TaskedOutcome.Posted) { Posts++; Policy.NotePosted(marked, ok, now); }
            else
            {
                Failures++; Policy.NoteFailed(marked, ok, now); Policy.NoteStranded(marked, ok);
            }
        }

        private void RetryStranded(IWatchHost host, float now)
        {
            int n = Policy.CopyStranded(marked);
            TaskedOutcome outcome = n > 0 ? host.Send(marked, n) : TaskedOutcome.NotPosted;
            bool posted = outcome == TaskedOutcome.Posted;
            if (posted) { Posts++; Policy.NotePosted(marked, n, now); }
            else { Failures++; Policy.Defer(now, WatchOfficerPolicy.FailureBackoffSeconds); }
            Policy.NoteStrandedTry(posted);
        }

        private void Scan(IWatchHost host, in WatchPlan plan, float now)
        {
            var site = new WatchSite(plan.SiteKey, plan.SiteX, plan.SiteZ);
            if (host.Scan(plan.Scan, site)) { Scans++; Policy.NoteScan(now, plan.SiteKey); }
            else { Failures++; Policy.NoteScanFailed(now, plan.SiteKey); }
        }
    }
}
