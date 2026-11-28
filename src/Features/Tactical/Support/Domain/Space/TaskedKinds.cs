using BoscaliSummer.Features.Support.Domain.Calls;
using BoscaliSummer.Features.Support.Domain.Cyber;
using BoscaliSummer.Features.Support.Domain.Sof;
using BoscaliSummer.Features.Support.Runtime;

namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal enum TaskedDomain : byte { Space = 0, Cyber = 1, Sof = 2 }

    internal readonly struct TaskedKind
    {
        public readonly SupportActionId Action;
        public readonly TaskedDomain Domain;
        public readonly string Label;

        public TaskedKind(SupportActionId action, TaskedDomain domain, string label)
        { Action = action; Domain = domain; Label = label; }
    }

    internal static class TaskedKinds
    {
        public static bool TryGet(SupportActionId action, out TaskedKind kind)
        {
            if (action == SupportActionId.OrbitalIntel)
            {
                kind = new TaskedKind(action, TaskedDomain.Space, "ORBITAL INTEL");
                return true;
            }
            if (CyberPackages.TryOfAction(action, out PackageDef def))
            {
                kind = new TaskedKind(action, TaskedDomain.Cyber, def.Label);
                return true;
            }
            if (SofPosts.IsPost(action))
            {
                kind = new TaskedKind(action, TaskedDomain.Sof, SofPosts.Label(action));
                return true;
            }
            if (CallSheet.TryGet(action, out CallRow row))
            {
                kind = new TaskedKind(action, row.Front == Fronts.Front.Cyber ? TaskedDomain.Cyber : row.Front == Fronts.Front.Sof ? TaskedDomain.Sof : TaskedDomain.Space,
                    row.Label);
                return true;
            }
            kind = default;
            return false;
        }

        public static bool IsHostPost(SupportActionId action) => SofPosts.IsPost(action) || CyberPackages.TryOfAction(action, out _);

        public static TaskedDomain DomainOf(SupportActionId action) => TryGet(action, out TaskedKind kind) ? kind.Domain : TaskedDomain.Space;

        public static string Label(SupportActionId action) => TryGet(action, out TaskedKind kind) ? kind.Label : "TASKED";

        public static string Slab(TaskedDomain domain) => domain == TaskedDomain.Cyber ? "CYB" : domain == TaskedDomain.Sof ? "SOF" : "SPC";
    }
}
