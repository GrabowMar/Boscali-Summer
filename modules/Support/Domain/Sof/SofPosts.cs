using BoscaliSummer.Modules.Support.Runtime;

namespace BoscaliSummer.Modules.Support.Domain.Sof
{
    internal static class SofPosts
    {
        public static bool IsPost(SupportActionId action) => action == SupportActionId.SofCover || action == SupportActionId.SofLase;

        public static string Label(SupportActionId action) => action == SupportActionId.SofCover ? "COVER TEAM" : "LASE TARGET";
    }
}
