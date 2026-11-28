using System.Collections.Generic;
using BoscaliSummer.Modules.Support.Domain.Ops;

namespace BoscaliSummer.Modules.Support.Runtime
{
    internal sealed partial class SupportManager
    {
        private OverlordService overlord;

        internal void AttachOverlord(OverlordService service) => overlord = service;

        internal int CopyOverlordLog(FactionHQ owner, List<WatchLogRow> into)
        {
            into.Clear();
            return overlord != null ? overlord.CopyLog(owner, into) : 0;
        }
    }
}
