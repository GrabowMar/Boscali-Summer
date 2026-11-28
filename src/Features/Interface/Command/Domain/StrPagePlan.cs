namespace BoscaliSummer.Features.Command.Domain
{
    internal readonly struct StrPagePlan
    {
        public readonly bool Hero;

        public readonly bool ProposalTickets;

        public readonly bool Lanes;

        public readonly bool Posture;

        private StrPagePlan(bool hero, bool tickets, bool lanes, bool posture)
        {
            Hero = hero; ProposalTickets = tickets; Lanes = lanes; Posture = posture;
        }

        public static StrPagePlan For(StrBoardMode mode)
        {
            switch (mode)
            {
                case StrBoardMode.Operation: return new StrPagePlan(true, false, true, true);
                case StrBoardMode.Proposals: return new StrPagePlan(false, true, true, true);
                case StrBoardMode.Assessing: return new StrPagePlan(false, false, true, true);
                case StrBoardMode.NoOpening: return new StrPagePlan(false, false, true, true);
                case StrBoardMode.Reduced: return new StrPagePlan(false, false, true, false);
                default: return new StrPagePlan(false, false, false, false);
            }
        }

        public static bool ShowsLane(StrBoardMode mode, StrFrontRow row) =>
            row != null && !(mode == StrBoardMode.Proposals && !row.Offer.IsNone);
    }
}
