using System;
using System.Globalization;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class StrGate
    {
        private static readonly StrAct Allowed = new StrAct(StrWhy.None, "");

        public static StrAct Check(StrViewModel vm, StrActionKind kind, StrItemId id, int arg = 0)
        {
            if (vm == null) return new StrAct(StrWhy.NoBoard, "NO BOARD YET");
            switch (kind)
            {
                case StrActionKind.Pick: return Pick(vm, id);
                case StrActionKind.Replan: return Replan(vm);
                case StrActionKind.Posture: return Posture(vm, arg);
                case StrActionKind.Accept: return Accept(vm, id);
                case StrActionKind.BuyConvoy: return Buy(vm, arg);
                case StrActionKind.Donate: return Donate(vm, arg);
                default: return new StrAct(StrWhy.NoBoard, "NOT AN ACTION");
            }
        }

        private static StrAct Pick(StrViewModel vm, StrItemId id)
        {
            if (vm.Mode != StrBoardMode.Operation && vm.Mode != StrBoardMode.Proposals) return NoBoard(vm);
            StrAct war = WarGate(vm);
            if (!war.Allowed) return war;
            if (Locked(vm.Effort, out StrAct locked)) return locked;
            return Proposal(vm, id) != null ? Allowed : Gone();
        }

        private static bool Locked(StrEffortView e, out StrAct act)
        {
            act = Allowed;
            if (e == null || !(e.LockSeconds > 0) || e.PickedByLocal || e.PickedByStaff) return false;
            act = new StrAct(StrWhy.Locked, "LOCKED" + (string.IsNullOrEmpty(e.PickedBy) ? "" : " BY " + e.PickedBy.ToUpperInvariant()) +
                                            (string.IsNullOrEmpty(e.LockText) ? "" : StrWords.Dot + e.LockText));
            return true;
        }

        private static StrAct Replan(StrViewModel vm)
        {
            if (vm.Mode != StrBoardMode.Operation || !vm.Effort.Live) return new StrAct(StrWhy.NoOperation, "NO OPERATION TO CALL OFF" + StrWords.Dot + "PICK A PROPOSAL FIRST");
            return WarGate(vm);
        }

        private static StrAct Posture(StrViewModel vm, int arg)
        {
            if (vm.Mode != StrBoardMode.Operation && vm.Mode != StrBoardMode.Proposals &&
                vm.Mode != StrBoardMode.Assessing && vm.Mode != StrBoardMode.NoOpening) return NoBoard(vm);
            StrAct war = WarGate(vm);
            if (!war.Allowed) return war;
            if (arg == (int)vm.Posture) return new StrAct(StrWhy.SamePosture, "THE STAFF IS ALREADY " + PostureName(vm.Posture));
            return Allowed;
        }

        private static StrAct Accept(StrViewModel vm, StrItemId id)
        {
            if (!vm.SortiesAvailable) return new StrAct(StrWhy.NoBoard, "NO SORTIE LIST FROM THE HOST YET");
            if (!vm.SortiesLive) return SortiesStale();
            if (vm.SortieActionPending) return new StrAct(StrWhy.Pending, "ACCEPT SENT" + StrWords.Dot + "WAITING FOR THE HOST");
            StrSortieRow row = Sortie(vm, id);
            if (row == null || !row.Offered) return new StrAct(StrWhy.NotOffered, "THIS SORTIE IS NOT OFFERED");
            if (vm.SortieActiveLimit > 0 && vm.SortieActiveCount >= vm.SortieActiveLimit)
                return new StrAct(StrWhy.BoardFull, "YOUR SIDE HOLDS " + vm.SortieActiveCount + " OF " + vm.SortieActiveLimit + " SORTIES" + StrWords.Dot + "FINISH ONE FIRST");
            return Allowed;
        }

        private static StrAct Buy(StrViewModel vm, int index)
        {
            StrSupplyView s = vm.Supply;
            if (!s.Known) return NoAccount();
            if (s.Forbidden) return new StrAct(StrWhy.Forbidden, "THIS MISSION FORBIDS BUYING UNITS");
            StrSupplyRow r = SupplyRow(vm, index);
            if (r == null || float.IsNaN(r.Cost)) return new StrAct(StrWhy.Gone, "THAT GROUP IS NOT ON THE MISSION'S LIST");
            if (r.Cooldown < 0) return new StrAct(StrWhy.Pending, "ASKING THE HOST WHETHER THIS GROUP IS AVAILABLE");
            if (r.Cooldown > 0) return new StrAct(StrWhy.Cooldown, "JUST BOUGHT" + StrWords.Dot + "AVAILABLE AGAIN IN " + r.Cooldown + " S");
            if (s.Funds < r.Cost) return new StrAct(StrWhy.NoFunds, "YOU HOLD " + s.FundsText + StrWords.Dot + "THIS GROUP COSTS " + r.CostText);
            return Allowed;
        }

        private static StrAct Donate(StrViewModel vm, int percent)
        {
            StrSupplyView s = vm.Supply;
            if (!s.Known) return NoAccount();
            if (percent < 1 || percent > 100) return new StrAct(StrWhy.NoBoard, "NOT A SHARE");
            if (!(s.Funds > 0f)) return new StrAct(StrWhy.NoFunds, "YOU HAVE NO ALLOCATION TO GIVE");
            if (s.DonateCooldown < 0) return new StrAct(StrWhy.Pending, "ASKING THE HOST WHEN IT TAKES THE NEXT DONATION");
            if (s.DonateCooldown > 0) return new StrAct(StrWhy.Cooldown, "ONE DONATION A MINUTE" + StrWords.Dot + "NEXT IN " + s.DonateCooldown + " S");
            return Allowed;
        }

        internal static StrSupplyRow SupplyRow(StrViewModel vm, int index) =>
            index >= 0 && index < vm.Supply.RowCount && index < vm.Supply.Rows.Length ? vm.Supply.Rows[index] : null;

        private static StrAct NoAccount() => new StrAct(StrWhy.NoBoard, "JOIN A FACTION TO SPEND YOUR ALLOCATION");

        internal static StrProposalRow Proposal(StrViewModel vm, StrItemId id)
        {
            if (id.Kind != StrItemKind.Proposal) return null;
            for (int i = 0; i < vm.ProposalCount && i < vm.Proposals.Length; i++)
                if (vm.Proposals[i] != null && vm.Proposals[i].Id == id) return vm.Proposals[i];
            return null;
        }

        internal static StrSortieRow Sortie(StrViewModel vm, StrItemId id)
        {
            if (id.Kind != StrItemKind.Sortie) return null;
            for (int i = 0; i < vm.SortieCount && i < vm.Sorties.Length; i++)
                if (vm.Sorties[i] != null && vm.Sorties[i].Id == id) return vm.Sorties[i];
            return null;
        }

        private static StrAct NoBoard(StrViewModel vm) =>
            new StrAct(StrWhy.NoBoard, string.IsNullOrEmpty(vm.Banner.Head) ? "NO BOARD YET" : vm.Banner.Head);

        private static StrAct WarStale(StrViewModel vm) => new StrAct(StrWhy.Stale, StrWords.StaleReport(vm.AgeSeconds));

        private static StrAct SortiesStale() => new StrAct(StrWhy.Stale, "SORTIE LIST NOT CURRENT" + StrWords.Dot + "WAIT FOR THE HOST TO REFRESH");

        private static StrAct WarGate(StrViewModel vm) =>
            vm.Stale ? WarStale(vm) : vm.WarPending ? Pending() : vm.CanCommand ? Allowed : NotTakingOrders();

        private static StrAct Pending() => new StrAct(StrWhy.Pending, "ORDER SENT" + StrWords.Dot + "WAITING FOR THE HOST TO ANSWER");

        private static StrAct NotTakingOrders() => new StrAct(StrWhy.NoBoard, "THE STAFF IS NOT TAKING ORDERS RIGHT NOW");

        private static StrAct Gone() => new StrAct(StrWhy.Gone, "THAT PROPOSAL IS NO LONGER ON THE BOARD");

        private static string PostureName(TheaterWarPosture posture) =>
            posture == TheaterWarPosture.Cautious ? "CAUTIOUS" : posture == TheaterWarPosture.Bold ? "BOLD" : "STEADY";
    }

    internal static class StrActions
    {
        public const float ReplanWindowSeconds = 4f, NoticeSeconds = 6f;

        public static StrAct Run(StrActionKind kind, StrItemId id, int arg, StrViewModel vm, IStrVerbs verbs, ref StrUiState ui, float nowUnscaled)
        {
            StrAct gate = StrGate.Check(vm, kind, id, arg);
            if (!gate.Allowed)
            {
                if (kind == StrActionKind.Replan) ui.ReplanArmedUntil = 0f;
                return gate;
            }
            if (verbs == null) return Declined();

            switch (kind)
            {
                case StrActionKind.Pick:
                {
                    StrProposalRow p = StrGate.Proposal(vm, id);
                    return verbs.Pick(p.ProposalId, p.Revision) ? Sent("ORDER SENT") : Declined();
                }
                case StrActionKind.Replan:
                {
                    if (!float.IsFinite(nowUnscaled)) return Declined();
                    if (!(nowUnscaled < ui.ReplanArmedUntil))
                    {
                        ui.ReplanArmedUntil = nowUnscaled + ReplanWindowSeconds;
                        return new StrAct(StrWhy.None, "PRESS AGAIN TO CALL OFF");
                    }
                    ui.ReplanArmedUntil = 0f;
                    return verbs.Cancel(vm.Effort.OperationId, vm.Effort.Revision) ? Sent("OPERATION CALLED OFF") : Declined();
                }
                case StrActionKind.Posture:
                    if (arg < 0 || arg > (int)TheaterWarPosture.Bold) return new StrAct(StrWhy.NoBoard, "NOT A POSTURE");
                    return verbs.Posture((TheaterWarPosture)arg) ? Sent("ORDER SENT") : Declined();
                case StrActionKind.Accept:
                    verbs.Accept(StrGate.Sortie(vm, id).ContractId);
                    return Noted(ref ui, StrWhy.None, "ACCEPT SENT" + StrWords.Dot + "THE HOST ANSWERS NEXT", nowUnscaled, true);
                case StrActionKind.BuyConvoy:
                {
                    string name = StrGate.SupplyRow(vm, arg).Name;
                    return verbs.BuyConvoy(arg)
                        ? Noted(ref ui, StrWhy.None, "BOUGHT " + name + StrWords.Dot + "A DEPOT DELIVERS IT", nowUnscaled, true)
                        : new StrAct(StrWhy.NoBoard, "THE PURCHASE WAS NOT SENT" + StrWords.Dot + "TRY AGAIN");
                }
                case StrActionKind.Donate:
                {
                    float amount = vm.Supply.Funds * arg / 100f;
                    return verbs.Donate(amount)
                        ? Noted(ref ui, StrWhy.None, "GAVE " + Math.Floor(amount).ToString("N0", CultureInfo.InvariantCulture) + " TO FUNDS", nowUnscaled, true)
                        : new StrAct(StrWhy.NoBoard, "THE DONATION WAS NOT SENT" + StrWords.Dot + "TRY AGAIN");
                }
                default:
                    return gate;
            }
        }

        private static StrAct Sent(string text) => new StrAct(StrWhy.None, text, true);

        private static StrAct Declined() => new StrAct(StrWhy.NoBoard, "THE STAFF DID NOT TAKE THE ORDER" + StrWords.Dot + "TRY AGAIN");

        private static StrAct Noted(ref StrUiState ui, StrWhy why, string text, float now, bool sent)
        {
            ui.Notice = text;
            ui.NoticeUntil = now + NoticeSeconds;
            return new StrAct(why, text, sent);
        }
    }
}
