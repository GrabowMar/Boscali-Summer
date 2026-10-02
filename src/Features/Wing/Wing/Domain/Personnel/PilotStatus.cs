namespace BoscaliSummer.Features.Wing.Domain.Personnel
{
    internal enum PilotStatus : byte { Free, Inbound, Flying, Downed, Rescue, Missing, LocalSar, Captured, Kia }

    internal static class PilotStatuses
    {
        public static PilotStatus Of(bool lost, PilotRecoveryStatus recovery, bool flying, bool reserved, bool localSar, bool rescueGoing)
        {
            if (lost) return PilotStatus.Kia;
            if (recovery == PilotRecoveryStatus.Captured) return PilotStatus.Captured;
            if (localSar) return PilotStatus.LocalSar;
            if (recovery == PilotRecoveryStatus.Downed) return rescueGoing ? PilotStatus.Rescue : PilotStatus.Downed;
            if (recovery == PilotRecoveryStatus.Missing) return PilotStatus.Missing;
            if (flying) return PilotStatus.Flying;
            return reserved ? PilotStatus.Inbound : PilotStatus.Free;
        }
    }
}
