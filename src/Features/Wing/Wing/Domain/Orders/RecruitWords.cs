namespace BoscaliSummer.Features.Wing.Domain.Orders
{
    internal static class RecruitWords
    {
        public static string Ack(int joined, int asked, string first, string reason)
        {
            if (joined <= 0) return null;
            if (joined >= asked) return joined == 1 ? first + " joins the wing" : joined + " aircraft join the wing";
            return joined + " of " + asked + " joined" + (string.IsNullOrEmpty(reason) ? "" : ": " + reason);
        }

        public static string Refusal(string reason) =>

            string.IsNullOrEmpty(reason) ? "No friendly aircraft to adopt" : "Cannot adopt: " + reason;
    }
}
