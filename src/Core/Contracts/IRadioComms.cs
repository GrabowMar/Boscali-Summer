namespace BoscaliSummer.Core.Contracts
{
    internal interface IRadioComms
    {
        bool ReceiveMilitary { get; }
        float MilitaryVolume { get; }
    }
}
