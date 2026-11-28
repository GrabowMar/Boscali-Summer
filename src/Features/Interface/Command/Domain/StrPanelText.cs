using System;
using System.Globalization;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class StrPanelText
    {
        private static readonly char[] Space = { ' ' };

        public static StrInkRole BannerInk(StrBoardMode mode, bool stale)
        {
            switch (mode)
            {
                case StrBoardMode.Operation: return stale ? StrInkRole.Caution : StrInkRole.Muted;
                case StrBoardMode.Proposals: return StrInkRole.Effort;
                case StrBoardMode.Assessing: return StrInkRole.Offered;
                case StrBoardMode.StaffOff:
                case StrBoardMode.HostLacksStaff: return StrInkRole.Effort;
                case StrBoardMode.Waiting: return StrInkRole.Offered;
                case StrBoardMode.NoAnswer: return StrInkRole.Caution;
                default: return StrInkRole.Muted;
            }
        }

        public static string Flap(int seconds)
        {
            if (seconds < 0) return "";
            int s = Math.Min(seconds, 99 * 60 + 59);
            return (s / 60).ToString("00", CultureInfo.InvariantCulture) + (s % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static string SortiesCaption(StrViewModel vm)
        {
            if (vm == null) return "";
            string tie = vm.Effort.FrontTag.Length > 0 ? "TIED TO " + vm.Effort.FrontTag : "TIED TO THE OPERATION";
            int n = vm.SortieCount + vm.SortieMore;
            string text = tie + StrWords.Dot + n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " SORTIE" : " SORTIES");
            if (vm.Wave.Present && vm.Wave.StateText.StartsWith("EARNING", StringComparison.Ordinal))
            {
                int left = vm.Wave.PerWave - vm.Wave.Credits;
                if (left > 0) text += StrWords.Dot + left.ToString(CultureInfo.InvariantCulture) + (left == 1 ? " MORE DONE LAUNCHES THE WAVE" : " MORE DONE LAUNCH THE WAVE");
            }
            return text;
        }

        public static string MoreOnTheMap(StrViewModel vm)
        {
            int more = StrViewBuilder.MoreOnTheMap(vm);
            return more > 0 ? "+" + more.ToString(CultureInfo.InvariantCulture) + " MORE ON THE MAP" : "";
        }

        public static string WaveLine(StrViewModel vm)
        {
            StrWaveView w = vm?.Wave;
            if (w == null || !w.Present) return "";
            string pool = w.PoolText ?? "";
            bool priced = pool.Contains("COST") || pool.Contains("NEEDS");
            string text = w.GroupText ?? "";
            if (!priced) text += (text.Length > 0 ? StrWords.Dot : "") + "COST " + (w.Cost >= 0 ? w.Cost.ToString("N0", CultureInfo.InvariantCulture) : StrWords.Dash);
            if (pool.Length > 0) text += (text.Length > 0 ? StrWords.Dot : "") + pool;
            return text;
        }

        public static string WaveCheck(StrViewModel vm)
        {
            if (vm == null || vm.Wave == null || !vm.Wave.Present) return "";
            switch (vm.Wave.Affordable)
            {
                case StrTri.Yes: return "AFFORDABLE";
                case StrTri.No: return StrWords.No + " SHORT OF FUNDS";
                default: return "";
            }
        }

        public const string NotchCaption = "NOTCH = HOSTILE SHARE NEARBY";

        public static string FrontLength(string frontText)
        {
            if (string.IsNullOrEmpty(frontText)) return StrWords.Dash;
            int dot = frontText.IndexOf(StrWords.Dot, StringComparison.Ordinal);
            return dot < 0 ? frontText : frontText.Substring(0, dot);
        }

        public static string LaneCaption(StrViewModel vm)
        {
            string length = FrontLength(vm?.FrontText);
            return length == StrWords.Dash ? NotchCaption : NotchCaption + StrWords.Dot + "FRONT " + length;
        }

        public static string ReplanLabel(StrViewModel vm)
        {
            if (vm == null || !vm.Effort.ReplanArmed) return "REPLAN";
            return vm.Effort.FrontTag.Length > 0 ? "CALLS OFF " + vm.Effort.FrontTag : "CALLS OFF";
        }

        public static string TicketReason(StrSortieRow row)
        {
            return row != null && row.Offered && !row.Accept.Allowed ? row.Accept.Text : "";
        }

        public static string LayerLine(StrViewModel vm)
        {
            if (vm == null) return "NO BOARD";
            string faction = string.IsNullOrEmpty(vm.FactionCode) ? "" : StrWords.Dot + vm.FactionCode;
            bool report = vm.Mode == StrBoardMode.Operation || vm.Mode == StrBoardMode.Proposals || vm.Mode == StrBoardMode.Assessing ||
                          vm.Mode == StrBoardMode.NoOpening || vm.Mode == StrBoardMode.Reduced;
            if (!report) return (vm.Banner.Chip.Length > 0 ? vm.Banner.Chip : "NO BOARD") + faction;
            string age = float.IsNaN(vm.AgeSeconds) ? "AGE UNKNOWN" : vm.AgeText.ToUpperInvariant() + " OLD";
            return "BOARD " + (vm.Stale ? "STALE " : "") + age + faction;
        }

        public static string PlateState(StrProposalRow row) => row != null && row.Recommended ? "DEFAULT" : "OPEN";

        public static void PlateWave(StrProposalRow row, out string word, out string price)
        {
            string text = row?.WaveText ?? "";
            string[] parts = text.Split(Space, 2);
            word = parts.Length > 0 ? parts[0] : "";
            price = parts.Length > 1 ? parts[1] : "";
        }

        public static string RiskChip(StrProposalRow row) => "RISK " + (row == null || string.IsNullOrEmpty(row.RiskText) ? StrWords.Dash : row.RiskText);

        public static string StaffCount(StrStaffView s, bool enemy)
        {
            int n = enemy ? s.EnemyCount : s.OwnCount;
            return enemy ? n + " CONFIRMED" : n + (n == 1 ? " POST" : " POSTS");
        }    }

    internal static class StrControlIds
    {
        public static string Tab(int page) => page == 0 ? "tab.board" : page == 1 ? "tab.sitrep" : page == 2 ? "tab.info" : "tab.supply";

        public static string SupplyGive(int percent) => "supply.give." + percent.ToString(CultureInfo.InvariantCulture);
        public static string SupplyBuy(int n) => "supply.buy." + n.ToString(CultureInfo.InvariantCulture);

        public static string Posture(TheaterWarPosture posture) =>
            posture == TheaterWarPosture.Cautious ? "posture.cautious" : posture == TheaterWarPosture.Bold ? "posture.bold" : "posture.steady";

        public static string Prop(int n, string verb) => "prop." + n.ToString(CultureInfo.InvariantCulture) + "." + verb;
        public static string Front(int n, string verb) => "front." + n.ToString(CultureInfo.InvariantCulture) + "." + verb;
        public static string Sortie(int n, string verb) => "sortie." + n.ToString(CultureInfo.InvariantCulture) + "." + verb;

        public const string Replan = "replan", HeroLocate = "hero.locate", InfoLocate = "info.locate";
        public static string InfoSide(bool enemy) => enemy ? "info.side.enemy" : "info.side.own";
        public static string InfoPost(int n) => "info.post." + n.ToString(CultureInfo.InvariantCulture);

        public static bool TryItem(StrViewModel vm, string id, out StrItemId item)
        {
            item = StrItemId.None;
            if (vm == null || string.IsNullOrEmpty(id)) return false;
            if (id.StartsWith("map.tag.", StringComparison.Ordinal)) id = id.Substring(8);
            string[] parts = id.Split('.');
            if (parts.Length < 1 || parts.Length > 2) return false;
            int n = 1;
            if (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out n)) return false;
            int i = n - 1;
            if (i < 0) return false;
            switch (parts[0])
            {
                case "effort": if (!vm.Effort.Live || parts.Length == 2 && n != 1) return false; item = vm.Effort.Id; return true;
                case "prop": if (parts.Length != 2 || i >= vm.ProposalCount) return false; item = vm.Proposals[i].Id; return true;
                case "front": if (parts.Length != 2 || i >= vm.FrontCount) return false; item = vm.Fronts[i].Id; return true;
                case "sortie": if (parts.Length != 2 || i >= vm.SortieCount) return false; item = vm.Sorties[i].Id; return true;
                case "post": if (parts.Length != 2 || i >= vm.PostCount) return false; item = vm.Posts[i].Id; return true;
                default: return false;
            }
        }

        public static int RedirectLane(StrViewModel vm, int index)
        {
            if (vm == null || index < 1) return 0;
            int seen = 0;
            for (int i = 0; i < vm.FrontCount && i < StrViewModel.MaxFronts; i++)
                if (!vm.Fronts[i].Offer.IsNone && ++seen == index) return i + 1;
            return 0;
        }
    }
}
