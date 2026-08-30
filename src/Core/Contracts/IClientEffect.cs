using System.Collections.Generic;

namespace BoscaliSummer.Core.Contracts
{
    internal interface IClientEffect
    {
        string EffectId { get; }

        void ReleaseFx();

        void DescribeFx(IDictionary<string, object> state);
    }
}
