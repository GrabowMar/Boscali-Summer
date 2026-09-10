using BoscaliSummer.Features.Support.Domain.Fronts;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal interface IFrontPower
    {
        float Power(FactionHQ hq, Front front);

        FrontSides Facts(FactionHQ hq);
    }

    internal sealed class DefaultFrontPower : IFrontPower
    {
        public float Power(FactionHQ hq, Front front) => 1f;
        public FrontSides Facts(FactionHQ hq) => default;
    }
}
