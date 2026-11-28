using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;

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
