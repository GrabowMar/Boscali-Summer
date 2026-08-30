namespace BoscaliSummer.Core.Contracts
{
    internal interface IQuickCalls
    {
        bool CanCall { get; }
        int CallCount { get; }
        string CallLabel(int index);
        void Call(int index);
    }
}
