namespace BoscaliSummer.Core.Contracts
{
    internal enum WingSortieIntent : byte
    {
        None,

        Destroy,

        Cover,

        Observe,
    }

    internal enum WingSortieState : byte
    {
        None,
        Tasked,
        OnStation,
        Done,
        Failed,
        Recalled,
    }

    internal readonly struct WingSortieOrder
    {
        public readonly int SortieId;
        public readonly WingSortieIntent Intent;
        public readonly bool Accepted;
        public readonly float X, Z;
        public readonly uint TargetId;
        public readonly float SecondsRemaining;
        public readonly string Why;

        public WingSortieOrder(int sortieId, WingSortieIntent intent, bool accepted, float x, float z,
            uint targetId, float secondsRemaining, string why)
        {
            SortieId = sortieId; Intent = intent; Accepted = accepted; X = x; Z = z;
            TargetId = targetId; SecondsRemaining = secondsRemaining; Why = why ?? "";
        }
    }

    internal readonly struct WingSortieStatus
    {
        public readonly int SortieId;
        public readonly WingSortieState State;
        public readonly int Wingmen;
        public readonly bool TargetDown;
        public readonly string Words;

        public WingSortieStatus(int sortieId, WingSortieState state, int wingmen, bool targetDown, string words)
        { SortieId = sortieId; State = state; Wingmen = wingmen; TargetDown = targetDown; Words = words ?? ""; }
    }

    internal interface IWingSortieOrders
    {
        string Refusal(in WingSortieOrder order);

        bool Send(in WingSortieOrder order, out string answer);

        bool Recall(int sortieId, out string answer);

        void Release(int sortieId);

        bool TryGetStatus(int sortieId, out WingSortieStatus status);
    }

    internal interface ISortieWingOrderSource
    {
        bool TryGetWingOrder(int sortieId, out WingSortieOrder order);
    }
}
