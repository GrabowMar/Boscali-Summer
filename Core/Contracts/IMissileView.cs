namespace BoscaliSummer.Core.Contracts
{
    internal interface IMissileView
    {
        bool Active { get; }

        int Count { get; }

        string Status { get; }

        string CurrentLabel { get; }

        bool CanEnter { get; }

        void Enter();

        void Next();

        void Prev();

        void Exit();
    }
}
