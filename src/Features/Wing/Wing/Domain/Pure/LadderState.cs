using System;

namespace BoscaliSummer.Features.Wing.Domain.Pure
{
    internal enum LadderStep : byte { Who, Do, Where }

    internal enum LadderKind : byte { None, Moved, Close, Send }

    internal sealed class LadderState
    {
        public const int MaxPerPage = 8, SinglePage = 9;

        public LadderStep Step { get; private set; }
        public int Who { get; private set; } = -1;
        public int Do { get; private set; } = -1;
        public int Where { get; private set; } = -1;
        private readonly int[] pages = new int[3];

        public int Page => pages[(int)Step];

        public void Reset()
        {
            Step = LadderStep.Who;
            Who = Do = Where = -1;
            Array.Clear(pages, 0, pages.Length);
        }

        public void OpenAt(int doIndex, int perPageOfDo)
        {
            Reset();
            Who = 0;
            Do = doIndex;
            Step = LadderStep.Where;
            pages[(int)LadderStep.Do] = perPageOfDo > 0 ? doIndex / perPageOfDo : 0;
        }

        public static int AutoPerPage(int total) => total <= SinglePage ? SinglePage : MaxPerPage;

        public static int PageCount(int total, int perPage) => total <= 0 || perPage <= 0 ? 1 : (total + perPage - 1) / perPage;

        public static int OnPage(int total, int perPage, int page)
        {
            int left = total - page * perPage;
            return left < 0 ? 0 : left < perPage ? left : perPage;
        }

        public static int MoreDigit(int total, int perPage) => PageCount(total, perPage) > 1 ? perPage + 1 : 0;

        public LadderKind Press(int digit, int total, int perPage, Func<int, bool> needsWhere)
        {
            if (digit < 0 || digit > 9) return LadderKind.None;
            if (digit == 0) return Back();
            int step = (int)Step;
            if (digit == MoreDigit(total, perPage))
            {
                pages[step] = (pages[step] + 1) % PageCount(total, perPage);
                return LadderKind.Moved;
            }
            if (digit > OnPage(total, perPage, pages[step])) return LadderKind.None;
            int index = pages[step] * perPage + digit - 1;
            switch (Step)
            {
                case LadderStep.Who:
                    Who = index;
                    Step = LadderStep.Do;
                    return LadderKind.Moved;
                case LadderStep.Do:
                    Do = index;
                    if (needsWhere != null && needsWhere(index))
                    {
                        Step = LadderStep.Where;
                        pages[(int)LadderStep.Where] = 0;
                        return LadderKind.Moved;
                    }
                    return LadderKind.Send;
                default:
                    Where = index;
                    return LadderKind.Send;
            }
        }

        private LadderKind Back()
        {
            switch (Step)
            {
                case LadderStep.Where:
                    Where = -1;
                    Step = LadderStep.Do;
                    return LadderKind.Moved;
                case LadderStep.Do:
                    Do = -1;
                    Step = LadderStep.Who;
                    return LadderKind.Moved;
                default:
                    Who = -1;
                    return LadderKind.Close;
            }
        }
    }
}
