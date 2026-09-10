using BoscaliSummer.Core.Contracts;

namespace BoscaliSummer.Features.Support.Runtime
{
    internal sealed partial class SupportManager : ISupportCast
    {
        string ISupportCast.CastAt(byte actionId, GlobalPosition target)
        {
            RequestAt((SupportActionId)actionId, target);
            return Status;
        }
    }
}
