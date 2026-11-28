using System.Collections.Generic;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Wing.Runtime
{
    internal static class WingPresence
    {
        internal const string Guid = "com.marci.wingcommand";
    }

    internal static class WingMembership
    {
        internal static void Publish(List<WingMember> members)
        {
            int n = members?.Count ?? 0;
            var snapshot = new int[n];
            for (int i = 0; i < n; i++)
            {
                Aircraft aircraft = members[i].Aircraft;
                snapshot[i] = aircraft == null ? 0 : aircraft.persistentID.GetHashCode();
            }
            PresenceBoard.SetString(PresenceBoard.WingGuid, WingPresence.Guid);
            PresenceBoard.SetInts(PresenceBoard.WingMemberIds, snapshot);
        }
    }
}
