namespace BoscaliSummer.Core.Contracts
{
    internal interface IAircraftTaskExclusion
    {
        bool IsExcluded(int persistentIdHash);
    }
}
